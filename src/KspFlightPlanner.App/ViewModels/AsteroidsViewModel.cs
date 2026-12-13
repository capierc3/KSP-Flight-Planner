using System.Collections.ObjectModel;
using System.ComponentModel;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>One asteroid or comet in the Asteroids pane. The *Sort values order the columns (missing ones last).</summary>
public sealed class AsteroidRow
{
    public override string ToString() => Name;

    public required SavedVessel Vessel { get; init; }
    public required string Name { get; init; }
    public string Class { get; init; } = "?";
    public int ClassSort { get; init; } = 99;
    public string Signal { get; init; } = "";
    public double SignalSort { get; init; } = double.MaxValue;
    public string Known { get; init; } = "";
    public AsteroidTracking Tracking { get; init; }
    /// <summary>Tracked (or yours): KSP shows its class and orbit, so its passes can be shown and planned for.</summary>
    public bool IsKnown => Tracking is AsteroidTracking.Tracked or AsteroidTracking.Owned;

    /// <summary>The pass shown: the next one by the body picked, or the next of all.</summary>
    public BodyPass? Pass { get; init; }
    public IReadOnlyList<BodyPass> Passes { get; init; } = [];
    public string PassBody => Pass?.Body ?? "—";
    public string PassWhen { get; init; } = "—";
    public double PassSort => Pass?.Ut ?? double.MaxValue;
    public string Closest { get; init; } = "—";
    public double ClosestSort { get; init; } = double.MaxValue;
    public string VInfinity => Pass is { } p ? $"{p.VInfinityMs:#,0} m/s" : "—";
    public double VInfinitySort => Pass?.VInfinityMs ?? double.MaxValue;
    public string Capture => Pass?.CaptureDvMs is { } dv ? $"{dv:#,0} m/s" : Pass is { Hits: true } ? "hits" : Pass is { InAir: true } ? "in the air" : "—";
    public double CaptureSort => Pass?.CaptureDvMs ?? double.MaxValue;
    public string Mass { get; init; } = "—";

    /// <summary>From low Kerbin orbit to it at the pass, matching its speed (MATH.md §13.4); only for a pass by Kerbin.</summary>
    public double? ReachDvMs { get; init; }
    public string Reach => ReachDvMs is { } dv ? $"{dv:#,0} m/s" : "—";
    public double ReachSort => ReachDvMs is { } dv && Pass?.CaptureDvMs is { } c ? dv + c : double.MaxValue;

    /// <summary>What the picked tug makes of it: catches it, only a light one, too heavy, can't reach.</summary>
    public string Tug { get; init; } = "";
    public double TugSort { get; init; } = double.MaxValue;
    public bool TugOk { get; init; }
    public bool TugMaybe { get; init; }
    public string? TugDetail { get; init; }

    /// <summary>A warning for the row: it fades (not tracked) before the pass, or it hits.</summary>
    public string? Warning { get; init; }
    public bool HasWarning => Warning is not null;
}

/// <summary>What the Asteroids pane lists.</summary>
public sealed record AsteroidView(string Key, string Label, string Hint);

/// <summary>
/// The Asteroids pane (docs/ASTEROIDS.md "Asteroids pane"): every asteroid and comet in the save in one table, with
/// their passes through any planet's or moon's sphere of influence, to pick capture targets, see what comes by a body,
/// and keep the signal of the ones worth having. Picked rows make a draft mission, or a program with a mission each.
/// Shows only what KSP shows: unknown objects keep their class and passes hidden.
/// </summary>
public sealed class AsteroidsViewModel : ObservableObject
{
    private readonly SaveSync _sync;
    private readonly GameCalendar _calendar = GameCalendar.Kerbin;
    private List<AsteroidRow> _all = [];
    private AsteroidView _view;
    private string _body = AnyBody;
    private string _within;
    private IReadOnlyList<AsteroidRow> _picked = [];
    private string _summary = "";
    private string _hiddenNote = "";
    private int _rebuild;

    public const string AnyBody = "Any body";

    public static readonly IReadOnlyList<AsteroidView> Views =
    [
        new("capture", "Capture candidates", "Tracked, and passing a planet or moon high enough to catch: cheapest catch first"),
        new("passing", "Passing a body", "Every pass through the body's sphere of influence, soonest first"),
        new("fading", "Fading (not tracked)", "Objects nobody tracks fade and KSP removes them: press Start Tracking in KSP's Tracking Station to keep one"),
        new("tracked", "All tracked", "Every asteroid and comet KSP shows you"),
        new("unknown", "Unknown objects", "Detected only: track them in KSP's Tracking Station to see their class and passes, and to keep them"),
    ];

    public static readonly IReadOnlyList<string> WithinChoices = ["30 days", "100 days", "1 year", "2 years"];

    private readonly DesignLibrary? _designs;
    private readonly Func<double?> _launchDv;
    private TugChoice _tug = TugChoice.None;
    private bool _startsInOrbit;

    public AsteroidsViewModel(SaveSync sync, DesignLibrary? designs = null, Func<double?>? launchDv = null)
    {
        _sync = sync;
        _designs = designs;
        _launchDv = launchDv ?? (() => null);
        if (designs is not null)
        {
            designs.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DesignLibrary.Entries)) RefreshTugs(); };
            RefreshTugs();
        }
        _view = Views[0];
        _within = WithinChoices[2];
        sync.PropertyChanged += OnSaveChanged;
        OpenReportCommand = new RelayCommand(() => { if (Single is { } r) OpenReportRequested?.Invoke(r.Vessel.Id); }, () => Single is not null);
        PlanMissionCommand = new RelayCommand(PlanMission, () => Single is { IsKnown: true });
        MakeProgramCommand = new RelayCommand(MakeProgram, () => _picked.Any(r => r.IsKnown));
        RefreshCommand = new RelayCommand(Rebuild);
        Rebuild();
    }

    public ObservableCollection<AsteroidRow> Rows { get; } = [];
    /// <summary>The bodies a pass can be shown for: Any body, then those with a pass (and home), Sun outwards.</summary>
    public IReadOnlyList<string> Bodies { get => _bodies; private set => SetProperty(ref _bodies, value); }
    private IReadOnlyList<string> _bodies = [AnyBody];

    public AsteroidView View
    {
        get => _view;
        set
        {
            if (value is null || !SetProperty(ref _view, value)) return;
            OnPropertyChanged(nameof(ShowsBody));
            Filter();
        }
    }

    /// <summary>The body the passes are shown for (Any body: the next of all).</summary>
    public string Body
    {
        get => _body;
        set
        {
            if (value is null || !SetProperty(ref _body, value)) return;
            Filter();
        }
    }

    public bool ShowsBody => _view.Key is "capture" or "passing" or "tracked";

    /// <summary>How far ahead passes are looked for.</summary>
    public string Within
    {
        get => _within;
        set
        {
            if (value is null || !SetProperty(ref _within, value)) return;
            Rebuild();
        }
    }

    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }

    /// <summary>What this view leaves out, and why ("8 unknown objects aren't shown…").</summary>
    public string HiddenNote { get => _hiddenNote; private set => SetProperty(ref _hiddenNote, value); }

    public bool IsEmpty => Rows.Count == 0;

    public string EmptyText => _sync.Save is null ? "No save read yet: pick your KSP save (KSP › Save) to list its asteroids."
        : _all.Count == 0 ? "No asteroids or comets in the save yet. KSP finds them over time; the Tracking Station shows the new ones."
        : "Nothing in this view.";

    /// <summary>The rows picked in the table (several with Ctrl or Shift).</summary>
    public IReadOnlyList<AsteroidRow> Picked
    {
        get => _picked;
        set
        {
            _picked = value ?? [];
            OnPropertyChanged(nameof(PickedText));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    private AsteroidRow? Single => _picked.Count == 1 ? _picked[0] : null;

    public string PickedText => _picked.Count switch
    {
        0 => "Pick an asteroid (Ctrl or Shift for several) to plan a mission or make a program.",
        1 => _picked[0].IsKnown ? $"{_picked[0].Name}: plan a mission to catch or meet it." : "Not tracked: press Start Tracking in KSP's Tracking Station before planning for it.",
        _ => $"{_picked.Count} picked: make a program with a mission for each" + (_picked.Any(r => !r.IsKnown) ? " (ones not tracked are left out)." : "."),
    };

    public RelayCommand OpenReportCommand { get; }
    public RelayCommand PlanMissionCommand { get; }
    public RelayCommand MakeProgramCommand { get; }
    public RelayCommand RefreshCommand { get; }

    /// <summary>Open the asteroid's report in Tracking (by vessel id).</summary>
    public event Action<string>? OpenReportRequested;

    /// <summary>A draft mission to save and open in Mission Planning.</summary>
    public event Action<AsteroidMission>? PlanMissionRequested;

    /// <summary>A program to make (name, code, report) with a draft mission for each asteroid.</summary>
    public event Action<string, string, ProgramReport, IReadOnlyList<AsteroidMission>>? MakeProgramRequested;

    /// <summary>Said after a mission or program is made ("Program “Asteroid captures” made with 3 missions").</summary>
    public string Status { get => _status; set { if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(HasStatus)); } }
    private string _status = "";
    public bool HasStatus => _status.Length > 0;

    private void OnSaveChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SaveSync.Save)) System.Windows.Application.Current?.Dispatcher.BeginInvoke(Rebuild);
    }

    private double WithinS => _within switch
    {
        "30 days" => 30 * _calendar.SecondsPerDay,
        "100 days" => 100 * _calendar.SecondsPerDay,
        "2 years" => 2 * _calendar.SecondsPerYear,
        _ => _calendar.SecondsPerYear,
    };

    /// <summary>Reads the save's asteroids and works out their passes, off the UI thread.</summary>
    private async void Rebuild()
    {
        var run = ++_rebuild;
        if (_sync.Save is not { } save)
        {
            _all = [];
            Filter();
            return;
        }
        var bodies = _sync.StockBodies();
        var within = WithinS;
        var rows = await Task.Run(() => BuildRows(save, bodies, within));
        if (run != _rebuild) return;
        _all = rows;
        var names = rows.SelectMany(r => r.Passes).Select(p => p.Body).Distinct().ToList();
        var order = bodies.Values.OrderBy(b => b.ParentId is null ? 0 : 1).ThenBy(b => b.Orbit?.SemiMajorAxisM ?? 0).Select(b => b.Name).ToList();
        var wanted = new[] { AnyBody }.Concat(order.Where(n => names.Contains(n) || bodies[n].IsDefault)).ToList();
        if (!Bodies.SequenceEqual(wanted))
        {
            var keep = _body;
            Bodies = wanted;
            _body = wanted.Contains(keep) ? keep : AnyBody;
            OnPropertyChanged(nameof(Body));
        }
        Filter();
    }

    private List<AsteroidRow> BuildRows(KspSave save, IReadOnlyDictionary<string, CelestialBody> bodies, double within)
    {
        var sun = bodies.Values.FirstOrDefault(b => b.ParentId is null && !b.IsCustomLocation);
        var finder = sun is null ? null : new PassFinder(sun, bodies.Values, save.Ut, save.Ut + within);
        var rows = new List<AsteroidRow>();
        foreach (var v in save.Vessels.Where(Asteroids.IsSpaceObject))
        {
            var d = v.Discovery;
            var tracking = d is null ? AsteroidTracking.Owned : Asteroids.TrackingOf(d, save.Ut);
            var knowsSize = Asteroids.KnowsSize(v) && d is { Size: >= 0 and <= 8 };
            var aroundSun = sun is not null && string.Equals(v.Orbit?.BodyName, sun.Name, StringComparison.OrdinalIgnoreCase);
            var passes = finder is not null && aroundSun && Asteroids.KnowsOrbit(v) && v.Orbit is { } o ? finder.Passes(o.ToElements()) : [];
            var left = d is not null && Asteroids.SignalEndsUt(d) is { } end ? end - save.Ut : double.MaxValue;
            rows.Add(new AsteroidRow
            {
                Vessel = v,
                Name = Asteroids.DisplayName(v),
                Tracking = tracking,
                Class = knowsSize ? Asteroids.ClassLetter(d!.Size) : "?",
                ClassSort = knowsSize ? d!.Size : 99,
                Known = tracking switch
                {
                    AsteroidTracking.Tracked => Asteroids.IsComet(v) ? "Comet" : "Asteroid",
                    AsteroidTracking.Owned => "Yours",
                    AsteroidTracking.SignalLost => "Faded",
                    AsteroidTracking.Untracked => "Not tracked",
                    _ => "Unknown",
                },
                Signal = tracking == AsteroidTracking.Owned ? "yours" : tracking == AsteroidTracking.Tracked ? "tracked"
                    : left <= 0 ? "faded" : $"fades in {VesselDetailViewModel.ShortDuration(left)}",
                SignalSort = left,
                Passes = passes,
                Mass = knowsSize ? MassText(v, d!.Size) : "—",
            });
        }
        return rows;
    }

    private static string MassText(SavedVessel v, int size) =>
        v.AsteroidLoaded && v.Parts.FirstOrDefault() is { MassT: > 0 } part ? Units.Tonnes(part.MassT)
        : Asteroids.MassRangeT(size) is { } r ? $"{r.Low:#,0.#}–{r.High:#,0} t"
        : $">{Asteroids.HeaviestD:#,0} t";

    /// <summary>The rows of the view, each with the pass that matters for it.</summary>
    private void Filter()
    {
        var ut = _sync.Save?.Ut ?? 0;
        var bodies = _sync.StockBodies();
        var home = bodies.Values.FirstOrDefault(b => b.IsDefault);
        var launch = _startsInOrbit ? 0 : _launchDv() ?? 3_400;
        AsteroidRow Shown(AsteroidRow r, Func<BodyPass, bool> which)
        {
            var pass = r.Passes.FirstOrDefault(which);
            string closest = "—", when = "—";
            var closestSort = double.MaxValue;
            if (pass is not null && bodies.TryGetValue(pass.Body, out var body))
            {
                closest = pass.Hits ? "hits" : Units.Km(Math.Round((pass.PeriapsisM - body.EquatorialRadiusM) / 1000) * 1000) + (pass.InAir ? " (air)" : "");
                closestSort = pass.PeriapsisM - body.EquatorialRadiusM;
                when = $"{DayOf(pass.Ut)}  ({VesselDetailViewModel.ShortDuration(Math.Max(0, pass.Ut - ut))})";
            }
            var signalEnd = r.Vessel.Discovery is { } d ? Asteroids.SignalEndsUt(d) : null;
            var warning = pass is null ? null
                : pass.Hits ? $"Hits {pass.Body} unless it's pushed aside"
                : signalEnd is { } end && end < pass.Ut ? "Fades out before this pass unless tracked" : null;
            double? reach = pass is { CaptureDvMs: not null } && home is not null && pass.Body == home.Name
                ? AsteroidCapture.ReachDv(home.EquatorialRadiusM + AsteroidMissions.LowOrbitAltitudeM, pass.PeriapsisM, pass.VInfinityMs, home.Mu)
                : null;
            var tug = TugVerdict(r, pass, reach, launch);
            return new AsteroidRow
            {
                Vessel = r.Vessel, Name = r.Name, Class = r.Class, ClassSort = r.ClassSort, Signal = r.Signal, SignalSort = r.SignalSort,
                Known = r.Known, Tracking = r.Tracking, Passes = r.Passes, Mass = r.Mass,
                Pass = pass, PassWhen = when, Closest = closest, ClosestSort = closestSort, Warning = warning,
                ReachDvMs = reach, Tug = tug.Text, TugSort = tug.Sort, TugOk = tug.Ok, TugMaybe = tug.Maybe, TugDetail = tug.Detail,
            };
        }
        bool ByBody(BodyPass p) => _body == AnyBody || p.Body == _body;

        var known = _all.Where(r => r.IsKnown).ToList();
        IEnumerable<AsteroidRow> rows = _view.Key switch
        {
            "capture" => known.Where(r => r.Tracking != AsteroidTracking.Owned)
                .Select(r => Shown(r, p => ByBody(p) && p.CaptureDvMs is not null)).Where(r => r.Pass is not null)
                .OrderBy(r => _tug.Stages is null ? r.ReachSort : r.TugSort).ThenBy(r => r.ReachSort).ThenBy(r => r.CaptureSort),
            "passing" => known.Select(r => Shown(r, ByBody)).Where(r => r.Pass is not null).OrderBy(r => r.PassSort),
            "fading" => _all.Where(r => r.Vessel.Discovery is { } d && Asteroids.Fades(d)).Select(r => Shown(r, _ => false)).OrderBy(r => r.SignalSort),
            "unknown" => _all.Where(r => r.Tracking == AsteroidTracking.DetectedOnly).Select(r => Shown(r, _ => false)).OrderBy(r => r.SignalSort),
            _ => known.Select(r => Shown(r, ByBody)).OrderBy(r => r.PassSort),
        };
        var list = rows.ToList();
        Rows.Clear();
        foreach (var r in list) Rows.Add(r);
        Picked = [];

        var unknown = _all.Count(r => !r.IsKnown);
        var passing = known.Count(r => r.Passes.Any(ByBody));
        Summary = _sync.Save is null ? "" :
            $"{_all.Count} in the save: {known.Count} tracked, {unknown} not tracked · {passing} pass {(_body == AnyBody ? "a planet or moon" : _body)} within {_within}";
        HiddenNote = _view.Key == "unknown"
            ? "KSP's save keeps every object it has spotted, with its name, class and orbit; KSP shows these only as Unknown objects, and so does this pane. Track one in KSP's Tracking Station to see it here."
            : unknown > 0 && _view.Key != "fading" ? $"{unknown} object{(unknown == 1 ? " isn't" : "s aren't")} tracked, so not listed here: KSP hasn't shown you their class or orbit, and removes them when their signal fades (see Fading)." : "";
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
    }

    // ---------------- The tug ----------------

    /// <summary>A design to check captures against (or none).</summary>
    public sealed record TugChoice(string Title, string? Path, IReadOnlyList<StageResult>? Stages, string Detail)
    {
        public static readonly TugChoice None = new("No tug picked", null, null, "Pick a design to see whether it can make each catch");
        public override string ToString() => Title;
    }

    /// <summary>The saved designs with engines, and "No tug picked" first.</summary>
    public IReadOnlyList<TugChoice> Tugs { get => _tugs; private set => SetProperty(ref _tugs, value); }
    private IReadOnlyList<TugChoice> _tugs = [TugChoice.None];

    public TugChoice Tug
    {
        get => _tug;
        set
        {
            if (value is null || !SetProperty(ref _tug, value)) return;
            OnPropertyChanged(nameof(HasTug));
            Filter();
        }
    }

    public bool HasTug => _tug.Stages is not null;

    /// <summary>The tug starts full in low Kerbin orbit (refuelled there) rather than on the launch pad.</summary>
    public bool StartsInOrbit
    {
        get => _startsInOrbit;
        set
        {
            if (!SetProperty(ref _startsInOrbit, value)) return;
            Filter();
        }
    }

    private void RefreshTugs()
    {
        if (_designs is null) return;
        var keep = _tug.Path;
        Tugs = new[] { TugChoice.None }.Concat(_designs.Entries
                .Where(d => d.Report is { Stages.Count: > 0 } r && r.TotalDeltaVVacuum > 0)
                .OrderBy(d => d.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(d => new TugChoice(d.Title, d.File.Path, d.Report!.Stages,
                    $"{Units.Tonnes(d.Report.LaunchMassT)}, {Units.Dv(d.Report.TotalDeltaVVacuum)} in vacuum, {d.Report.Stages.Count} stage{(d.Report.Stages.Count == 1 ? "" : "s")}")))
            .ToList();
        _tug = Tugs.FirstOrDefault(t => t.Path == keep) ?? TugChoice.None;
        OnPropertyChanged(nameof(Tug));
        OnPropertyChanged(nameof(HasTug));
    }

    /// <summary>The rock's mass to check against: its real mass once KSP has loaded it, else its class's range (null high: no top).</summary>
    private static (double Low, double? High) RockMass(SavedVessel v)
    {
        if (v.AsteroidLoaded && v.Parts.FirstOrDefault() is { MassT: > 0 } part) return (part.MassT, part.MassT);
        if (v.Discovery is not { Size: >= 0 and <= 8 } d) return (0, null);
        return Asteroids.MassRangeT(d.Size) is { } r ? (r.Low, r.High) : (Asteroids.HeaviestD, null);
    }

    private (string Text, double Sort, bool Ok, bool Maybe, string? Detail) TugVerdict(AsteroidRow r, BodyPass? pass, double? reach, double launch)
    {
        if (_tug.Stages is not { } stages) return ("", double.MaxValue, false, false, null);
        if (pass?.CaptureDvMs is not { } catchDv || reach is not { } reachDv) return ("—", double.MaxValue - 1, false, false, null);
        var (low, high) = RockMass(r.Vessel);
        var check = AsteroidCapture.Check(stages, launch + reachDv, catchDv, high ?? low);
        var alone = launch > 0 ? $"launch {launch:#,0} + reach {reachDv:#,0} m/s" : $"reach {reachDv:#,0} m/s";
        if (!check.Reaches)
            return ($"can't reach it ({check.ShortDv:#,0} m/s short)", 4e6 + check.ShortDv, false, false, $"Not enough Δv for {alone} on its own.");
        if (high is { } top && check.Catches)
            return ($"catches it · {check.SpareDvWithRock:#,0} m/s spare", -check.SpareDvWithRock, true, false,
                $"{alone}, then {catchDv:#,0} m/s pushing {top:#,0} t, with {check.SpareDvWithRock:#,0} m/s left over (with the rock).");
        if (check.MaxRockT >= low)
            return ($"only if under {check.MaxRockT:#,0} t", 1e6 - check.MaxRockT, false, true,
                $"It catches a rock up to {check.MaxRockT:#,0} t; this one is {(high is { } h ? $"{low:#,0}–{h:#,0} t" : $"over {low:#,0} t")} (its real mass shows once a ship gets close).");
        return ($"too heavy (up to {check.MaxRockT:#,0} t)", 2e6 - check.MaxRockT, false, false,
            $"It reaches it, but can only catch a rock up to {check.MaxRockT:#,0} t; this one is at least {low:#,0} t.");
    }

    private string DayOf(double ut) => string.Join(",", _calendar.FormatDate(ut).Split(',').Take(2));

    private AsteroidMission MissionFor(AsteroidRow row)
    {
        // The pass to plan for: the one shown if it can be caught, else the first catchable one, else the one shown.
        var pass = row.Pass is { CaptureDvMs: not null } shown ? shown : row.Passes.FirstOrDefault(p => p.CaptureDvMs is not null) ?? row.Pass;
        return AsteroidMissions.Plan(row.Vessel, pass, _sync.SaveName ?? "", _sync.StockBodies(), _calendar,
            _tug.Path is { } path ? new CaptureTug(_tug.Title, path) : null);
    }

    private void PlanMission()
    {
        if (Single is not { IsKnown: true } row) return;
        var mission = MissionFor(row);
        PlanMissionRequested?.Invoke(mission);
        Status = $"Mission “{mission.Name}” made as a draft and opened in Mission Planning.";
    }

    private void MakeProgram()
    {
        var rows = _picked.Where(r => r.IsKnown).ToList();
        if (rows.Count == 0) return;
        // Each mission's objectives serve its own objective in the program (OBJ-01, OBJ-02… in order).
        var missions = rows.Select(MissionFor)
            .Select((m, i) => m with
            {
                Report = m.Report with { Objectives = m.Report.Objectives.Select(o => o with { Serves = $"OBJ-{i + 1:00} {m.Objective.Title}" }).ToList() },
            })
            .ToList();
        var name = missions.All(m => m.Name.StartsWith("Capture", StringComparison.Ordinal)) ? "Asteroid captures" : "Asteroid program";
        var report = new ProgramReport
        {
            Motto = "Catch them while they pass",
            Status = ProgramStatus.Proposed,
            Classification = "Resource mining",
            EstablishedUt = _sync.Save?.Ut,
            Objectives = missions.Select(m => m.Objective).ToList(),
            Risks = rows.Where(r => r.HasWarning).Select(r => new ProgramRisk($"{r.Name}: {r.Warning!.ToLowerInvariant()}")).ToList(),
            SuccessCriteria = $"Every asteroid caught (or met) before its pass is gone: {string.Join(", ", rows.Select(r => r.Name))}.",
        };
        var overview = $"Asteroids picked on the Asteroids pane on {DayOf(_sync.Save?.Ut ?? 0)}, one mission each: "
            + string.Join("; ", rows.Select(r => r.Pass is { } p ? $"{r.Name} (class {r.Class}, passes {p.Body} {DayOf(p.Ut)})" : $"{r.Name} (class {r.Class})"))
            + ". Each mission is a draft: give it a craft and check its Δv in Mission Planning.";
        MakeProgramRequested?.Invoke(name, overview, report, missions);
        Status = $"Program “{name}” made with {missions.Count} draft mission{(missions.Count == 1 ? "" : "s")}: see Programs.";
    }
}
