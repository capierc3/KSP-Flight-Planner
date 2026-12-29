using System.Collections.ObjectModel;
using System.Globalization;
using KspFlightPlanner.Core.Dispatch;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>Always, If, Under the same If, Otherwise.</summary>
public sealed record WhenChoice(string When, string Text)
{
    public override string ToString() => Text;
}

/// <summary>Which of the ship's tanks a Refuel uses.</summary>
public sealed record TankChoice(string Tanks, string Text)
{
    public override string ToString() => Text;
}

/// <summary>What an If looks at.</summary>
public sealed record IfChoice(string Kind, string Text, string Unit)
{
    public override string ToString() => Text;
}

/// <summary>One thing an If looks at; it holds when any one of them does.</summary>
public sealed class IfTest(StepEdit step, IfChoice look, string value) : ObservableObject
{
    private IfChoice _if = look;
    private string _value = value;

    public StepEdit Step { get; } = step;
    public IfChoice If { get => _if; set
    {
        if (value is null || !SetProperty(ref _if, value)) return;
        if (value.Kind == StepIf.CargoOver && StepEdit.Num(Value) is null or >= 100) Value = "80";
        OnPropertyChanged(nameof(HasValue));
        OnPropertyChanged(nameof(Unit));
        Step.TestChanged();
    } }
    public string Value { get => _value; set { if (SetProperty(ref _value, value)) Step.TestChanged(); } }
    public bool HasValue => _if.Unit.Length > 0;
    public string Unit => _if.Unit;
    public bool IsOr => Step.Tests.IndexOf(this) > 0;
}

/// <summary>
/// A step being edited (docs/DISPATCHER.md "Building one"): its Job, the ship and places that Job's action asks for, when it's
/// done, and what to be told when it stops.
/// </summary>
public sealed class StepEdit : ObservableObject
{
    private readonly DispatcherViewModel _owner;
    private DispatchJob? _job;
    private DispatchChoice? _ship, _orbit, _pad, _from, _to;
    private WhenChoice _when = Whens[0];
    private string _needMono = "70", _keepDv = "400", _keepMono = "70", _alert = "", _check = "", _level = "";
    private bool _liquid = true, _oxidizer = true, _mono = true, _goOn;
    private TankChoice _tanks = TankChoices[0];
    private int _index;

    public StepEdit(DispatcherViewModel owner, DispatchJob? job)
    {
        _owner = owner;
        _job = job;
        Tests = [new IfTest(this, Ifs[0], "500")];
        AddOrCommand = new RelayCommand(() =>
        {
            var next = Ifs.FirstOrDefault(i => i.Kind is StepIf.CargoOver or StepIf.MonoUnder or StepIf.DvUnder && Tests.All(t => t.If != i)) ?? Ifs[0];
            Tests.Add(new IfTest(this, next, next.Kind == StepIf.CargoOver ? "80" : next.Kind == StepIf.MonoUnder ? "100" : "500"));
            TestChanged();
        });
        RemoveOrCommand = new RelayCommand<IfTest>(t => { if (t.IsOr && Tests.Remove(t)) TestChanged(); });
    }

    /// <summary>What its If looks at, any one of which will do. Always at least one, used or not.</summary>
    public ObservableCollection<IfTest> Tests { get; }
    public RelayCommand AddOrCommand { get; }
    public RelayCommand<IfTest> RemoveOrCommand { get; }
    internal void TestChanged() => _owner.StepChanged();

    public static IReadOnlyList<WhenChoice> Whens { get; } = [new(StepIf.Always, "Always"), new(StepIf.If, "If"), new(StepIf.Same, "Under the same If"), new(StepIf.Else, "Otherwise")];
    public static IReadOnlyList<TankChoice> TankChoices { get; } =
        [new(FuelPick.AnyTank, "all the ship's tanks"), new(FuelPick.Engine, "its engine tanks (not cargo)"), new(FuelPick.Cargo, "its cargo tanks")];
    public static IReadOnlyList<IfChoice> Ifs { get; } = StepIf.Kinds.Select(k => new IfChoice(k.Kind, k.Text, k.Unit)).ToList();

    public int Index { get => _index; set { if (SetProperty(ref _index, value)) OnPropertyChanged(nameof(Number)); } }
    public string Number => (Index + 1).ToString(CultureInfo.CurrentCulture);

    public DispatchJob? Job { get => _job; set { if (Set(ref _job, value)) Shape(); } }
    private string Action => _job?.Action ?? "";
    public bool IsRefuel => Action == JobActions.Refuel;
    public bool HasShip => !IsRefuel;
    public bool IsRendezvous => Action == JobActions.Rendezvous;
    public bool IsLand => Action == JobActions.Land;
    public bool IsCleanUp => Action == JobActions.CleanUp;

    /// <summary>Refuel fills the ship, or the ship hands its fuel over: what else it asks goes by that.</summary>
    public bool FillsShip => IsRefuel && _to is { IsPlace: false };
    public bool FillsPlace => IsRefuel && _to is { IsPlace: true };

    /// <summary>The fuels it moves, and the ship's tanks they go into or come out of (docs/DISPATCHER.md "What a Refuel moves").</summary>
    public bool MovesLiquid { get => _liquid; set { if (Set(ref _liquid, value)) Shape(); } }
    public bool MovesOxidizer { get => _oxidizer; set { if (Set(ref _oxidizer, value)) Shape(); } }
    public bool MovesMono { get => _mono; set { if (Set(ref _mono, value)) Shape(); } }
    public TankChoice Tanks { get => _tanks; set { if (value is not null && Set(ref _tanks, value)) Shape(); } }

    /// <summary>A full station ends the step, in place of waiting there for room.</summary>
    public bool GoesOnIfFull { get => _goOn; set => Set(ref _goOn, value); }
    private FuelPick Pick => new(_liquid, _oxidizer, _mono, _tanks.Tanks);
    private bool CargoOnly => _tanks.Tanks == FuelPick.Cargo;

    /// <summary>The number boxes that count for what it moves: cargo tanks are filled and emptied whole.</summary>
    public bool AsksMono => FillsShip && _mono && !CargoOnly;
    public string AsksMonoText => _liquid || _oxidizer ? "Till full, with at least" : "Till it has at least";
    public bool KeepsDv => FillsPlace && (_liquid || _oxidizer) && !CargoOnly;
    public bool KeepsMono => FillsPlace && _mono && !CargoOnly;

    public DispatchChoice? Ship { get => _ship; set => Set(ref _ship, value); }

    /// <summary>Where a Rendezvous goes, and a Land at: two, as each has its own list to pick from.</summary>
    public DispatchChoice? OrbitTarget { get => _orbit; set => Set(ref _orbit, value); }
    public DispatchChoice? PadTarget { get => _pad; set => Set(ref _pad, value); }
    public DispatchChoice? From { get => _from; set { if (Set(ref _from, value)) Shape(); } }
    public DispatchChoice? To { get => _to; set { if (Set(ref _to, value)) Shape(); } }
    public string NeedMono { get => _needMono; set => Set(ref _needMono, value); }
    public string KeepDv { get => _keepDv; set => Set(ref _keepDv, value); }
    public string KeepMono { get => _keepMono; set => Set(ref _keepMono, value); }

    public WhenChoice When { get => _when; set { if (value is not null && Set(ref _when, value)) Shape(); } }
    public bool HasIf => _when.When == StepIf.If;

    /// <summary>It hangs on the If above it: shown indented under it.</summary>
    public bool IsUnder => _when.When is StepIf.Same or StepIf.Else;

    public string Alert { get => _alert; set { if (Set(ref _alert, value)) Shape(); } }
    public bool HasNoAlert => _alert.Length == 0;

    /// <summary>What's said when it stops and no words of the player's own are set.</summary>
    public string DefaultAlert => $"{_job?.Name} alert: {(_owner.EditName.Trim() is { Length: > 0 } n ? n : "its name")} - what's wrong";
    public void NameChanged() => OnPropertyChanged(nameof(DefaultAlert));

    /// <summary>What the check says of it, and how bad: "Problem", "Warning" or "Fine".</summary>
    public string Check { get => _check; private set => SetProperty(ref _check, value); }
    public string Level { get => _level; private set => SetProperty(ref _level, value); }

    public void Say(CheckLine? line) => (Check, Level) = (line?.Text ?? "", line?.Level.ToString() ?? "");

    private bool Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!SetProperty(ref field, value, name)) return false;
        _owner.StepChanged();
        return true;
    }

    private void Shape()
    {
        foreach (var n in new[] { nameof(IsRefuel), nameof(HasShip), nameof(IsRendezvous), nameof(IsLand), nameof(IsCleanUp), nameof(FillsShip), nameof(FillsPlace), nameof(AsksMono), nameof(AsksMonoText), nameof(KeepsDv), nameof(KeepsMono), nameof(HasIf), nameof(IsUnder),
                     nameof(HasNoAlert), nameof(DefaultAlert) }) OnPropertyChanged(n);
    }

    internal static double? Num(string text) => double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var x) && x >= 0 ? x : null;

    /// <summary>A number box that can't be read, in words; null when they're all fine.</summary>
    public string? BadNumber =>
        AsksMono && Num(NeedMono) is null ? "Enter the monopropellant it must have, in units."
        : KeepsDv && Num(KeepDv) is null ? "Enter the Δv it keeps, in m/s."
        : KeepsMono && Num(KeepMono) is null ? "Enter the monopropellant it keeps, in units."
        : HasIf && Tests.Any(t => t.HasValue && Num(t.Value) is null) ? "Enter a number for the If." : null;

    public AutomationStep ToStep()
    {
        var settings = new Dictionary<string, string>(_job?.Settings ?? new Dictionary<string, string>());
        void Put(string key, string text) => settings[key] = (Num(text) ?? 0).ToString("0.###", CultureInfo.InvariantCulture);
        var (ship, place) = (_ship, IsLand ? _pad : IsRendezvous ? _orbit : null);
        if (IsRefuel)
        {
            // Exactly one side is a station or base; otherwise nothing is set and the check says so.
            (ship, place) = (_from, _to) switch
            {
                ({ IsPlace: true } f, { IsPlace: false } t) => (t, f),
                ({ IsPlace: false } f, { IsPlace: true } t) => (f, t),
                ({ IsPlace: false } f, _) => (f, null),
                (_, { IsPlace: false } t) => (t, null),
                _ => (null, null),
            };
            settings[StepSettings.To] = FillsPlace ? StepSettings.ToPlace : StepSettings.ToShip;
            Pick.Put(settings);
            if (FillsPlace)
            {
                Put(StepSettings.KeepDv, KeepsDv ? KeepDv : "0");
                Put(StepSettings.KeepMono, KeepsMono ? KeepMono : "0");
                if (GoesOnIfFull) settings[StepSettings.IfFull] = StepSettings.GoOn;
            }
            else Put(StepSettings.NeedMono, AsksMono ? NeedMono : "0");
        }
        if (IsLand && place?.Pad.Length > 0) settings[StepSettings.Pad] = place.Pad;
        if (Alert.Trim().Length > 0) settings[StepSettings.Alert] = Alert.Trim();
        return new AutomationStep(_job?.Id ?? "", ship?.Id ?? "", ship?.Name ?? "", place?.Id ?? "", place?.Name ?? "", settings,
            (HasIf ? StepIf.AnyOf(Tests.Select(t => (t.If.Kind, t.HasValue ? Num(t.Value) ?? 0 : 0))) : new StepIf(_when.When)).ToConditions());
    }

    /// <summary>Fills this in from a saved step; <paramref name="ship"/> and <paramref name="place"/> find its choices, also when they're gone from the save.</summary>
    public void Load(AutomationStep s, Func<string, string, DispatchChoice?> ship, Func<string, string, string, DispatchChoice?> place)
    {
        string Shown(string key, string otherwise) =>
            double.TryParse(s.Settings.GetValueOrDefault(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x.ToString("0.###", CultureInfo.CurrentCulture) : otherwise;
        _ship = ship(s.CraftId, s.CraftName);
        var at = place(s.PlaceId, s.PlaceName, s.Settings.GetValueOrDefault(StepSettings.Pad) ?? "");
        if (IsRendezvous) _orbit = at;
        if (IsLand) _pad = at;
        if (IsRefuel) (_from, _to) = s.Settings.GetValueOrDefault(StepSettings.To) == StepSettings.ToPlace ? (_ship, at) : (at, _ship);
        (_needMono, _keepDv, _keepMono) = (Shown(StepSettings.NeedMono, "70"), Shown(StepSettings.KeepDv, "400"), Shown(StepSettings.KeepMono, "70"));
        var pick = FuelPick.Of(s);
        (_liquid, _oxidizer, _mono) = (pick.Liquid, pick.Oxidizer, pick.Mono);
        _tanks = TankChoices.FirstOrDefault(t => t.Tanks == pick.Tanks) ?? TankChoices[0];
        _goOn = s.Settings.GetValueOrDefault(StepSettings.IfFull) == StepSettings.GoOn;
        _alert = s.Settings.GetValueOrDefault(StepSettings.Alert) ?? "";
        var when = StepIf.Of(s);
        _when = Whens.First(w => w.When == when.When);
        if (when.When == StepIf.If)
        {
            Tests.Clear();
            foreach (var t in when.Any)
                Tests.Add(new IfTest(this, Ifs.FirstOrDefault(i => i.Kind == t.Kind) ?? Ifs[0], t.HasValue ? t.Value.ToString("0.###", CultureInfo.CurrentCulture) : "500"));
        }
    }

    /// <summary>Sets where it goes without checking after each: for a new step's first guess.</summary>
    public void Guess(DispatchChoice? ship, DispatchChoice? orbit, DispatchChoice? pad, DispatchChoice? from, DispatchChoice? to) => (_ship, _orbit, _pad, _from, _to) = (ship, orbit, pad, from, to);
}
