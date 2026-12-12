using System.Collections.ObjectModel;
using KspFlightPlanner.Core;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// The New Mission wizard (docs/PROGRAMS-AND-MISSIONS.md, "New Mission wizard"): who and what the mission is, a rough
/// route built from a few picks, its spacecraft, objectives tied to the program's, and the missions it needs first.
/// Only a name is needed; it's created as a Draft and opened in Mission Planning to refine.
/// </summary>
public sealed class MissionWizardViewModel : ObservableObject
{
    public static readonly string[] PageTitles = ["Identity", "Route", "Spacecraft", "Objectives", "Needs", "Review"];

    private readonly DeltaVMap _map;
    private readonly Func<MissionProgram, string> _nextNumber;
    private readonly IReadOnlyList<SavedMission> _missions;
    private int _page;
    private string _name = "";
    private ProgramChoice _program;
    private string _number = "";
    private bool _numberTyped;
    private MissionType _type = MissionType.Other;
    private bool _typePicked;
    private string _purpose = "";
    private RouteStart _start = RouteStart.Surface;
    private RouteReturn _return = RouteReturn.None;
    private string _successCriteria = "";
    private bool _visitsTouched;
    private bool _underWay;
    private CraftOption? _flying;
    private readonly IReadOnlyList<WizardCraft> _craftInfo;
    private readonly double? _now;
    private static readonly GameCalendar Calendar = GameCalendar.Kerbin;

    /// <param name="map">The Δv map the route's stops are on.</param>
    /// <param name="programs">Programs to put it in.</param>
    /// <param name="programId">The program it starts in (picked in the tree, or just made); null for none.</param>
    /// <param name="nextNumber">The next mission number in a program (FROST-03).</param>
    /// <param name="missions">Saved missions, for what it needs first.</param>
    /// <param name="designs">Saved designs: (path, title).</param>
    /// <param name="craft">Craft in the save a vessel can be, with where each is now.</param>
    /// <param name="now">The game time, for the done ticks of a mission already flying.</param>
    /// <param name="flyingCraftId">Starts as a mission already flown by this craft ("Make a mission for it").</param>
    public MissionWizardViewModel(DeltaVMap map, IReadOnlyList<MissionProgram> programs, long? programId, Func<MissionProgram, string> nextNumber,
        IReadOnlyList<SavedMission> missions, IReadOnlyList<(string Path, string Title)> designs, IReadOnlyList<WizardCraft> craft,
        double? now = null, string? flyingCraftId = null)
    {
        _craftInfo = craft;
        _now = now;
        _map = map;
        _nextNumber = nextNumber;
        _missions = missions;
        Home = map.Root.BodyName;
        // Bodies to go to, in map order (nearest first round each parent), not home's surface and no custom places.
        Bodies = map.Nodes.Where(n => !n.IsCustom && n.BodyName != Home).Select(n => n.BodyName).Distinct().ToList();
        Programs = [ProgramChoice.None, .. programs.Select(p => new ProgramChoice(p))];
        Designs = [new DesignOption(null, "— none yet —"), .. designs.Select(d => new DesignOption(d.Path, d.Title))];
        Craft = [new CraftOption(null, "— not flying yet —"), .. craft.Select(c => new CraftOption(c.Id, c.UsedBy is null ? c.Name : $"{c.Name} (in {c.UsedBy})"))];
        FlyingCraft = Craft.Skip(1).Where(c => craft.First(w => w.Id == c.Id).Now is not null).ToList();
        _program = Programs.FirstOrDefault(p => p.Program?.Id == programId) ?? ProgramChoice.None;
        _number = _program.Program is { } program ? nextNumber(program) : "";

        NextCommand = new RelayCommand(() => Page++, () => Page < PageTitles.Length - 1 && CanCreate);
        BackCommand = new RelayCommand(() => Page--, () => Page > 0);
        CreateCommand = new RelayCommand(() => Close?.Invoke(), () => CanCreate);
        AddVisitCommand = new RelayCommand(() => AddVisit(NextBody(), RouteAction.Orbit));
        UseProgramDestinationsCommand = new RelayCommand(UseProgramDestinations, () => ProgramDestinations.Count > 0);
        AddVesselCommand = new RelayCommand(() => Vessels.Add(new VesselRow(this)));
        AddObjectiveCommand = new RelayCommand(() => Objectives.Add(new ObjectiveRow(this)));

        Vessels.Add(new VesselRow(this));
        // A program's main destination is the likely first stop.
        AddVisit(ProgramDestinations.FirstOrDefault() ?? Bodies.FirstOrDefault(b => b == "Mun") ?? Bodies.FirstOrDefault() ?? "", RouteAction.Orbit);
        Visits.CollectionChanged += (_, _) => VisitsEdited();
        Objectives.CollectionChanged += (_, _) => OnPropertyChanged(nameof(Summary));
        RefreshNeeds();
        RouteChanged();
        if (flyingCraftId is not null && FlyingCraft.FirstOrDefault(c => c.Id == flyingCraftId) is { } flying)
        {
            Flying = flying;
            StartUnderWay = true;
        }
    }

    /// <summary>Set by the window: closes it with OK.</summary>
    public Action? Close { get; set; }

    public IReadOnlyList<string> Pages => PageTitles;
    public string Home { get; }
    public string StartPadText => $"On the launch pad ({Home})";
    public string StartOrbitText => $"Already in low {Home} orbit";
    public string ReturnOrbitText => $"Back to low {Home} orbit";
    public string ReturnSurfaceText => $"Lands on {Home}";
    public IReadOnlyList<string> Bodies { get; }
    public IReadOnlyList<ProgramChoice> Programs { get; }
    public IReadOnlyList<MissionType> Types { get; } = Enum.GetValues<MissionType>();
    public IReadOnlyList<RouteAction> Actions { get; } = Enum.GetValues<RouteAction>();
    public IReadOnlyList<DesignOption> Designs { get; }
    public IReadOnlyList<CraftOption> Craft { get; }

    public RelayCommand NextCommand { get; }
    public RelayCommand BackCommand { get; }
    public RelayCommand CreateCommand { get; }
    public RelayCommand AddVisitCommand { get; }
    public RelayCommand UseProgramDestinationsCommand { get; }
    public RelayCommand AddVesselCommand { get; }
    public RelayCommand AddObjectiveCommand { get; }

    // ---------------- Pages ----------------

    public int Page
    {
        get => _page;
        set
        {
            if (!SetProperty(ref _page, Math.Clamp(value, 0, PageTitles.Length - 1))) return;
            OnPropertyChanged(nameof(PageTitle));
            OnPropertyChanged(nameof(Summary));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    public string PageTitle => $"Step {Page + 1} of {PageTitles.Length}: {PageTitles[Page]}";

    /// <summary>A name is all a mission needs to be made; the route always has somewhere to go.</summary>
    public bool CanCreate => !string.IsNullOrWhiteSpace(_name) && StopKeys.Count >= 2;

    // ---------------- Identity ----------------

    public string Name
    {
        get => _name;
        set { if (SetProperty(ref _name, value)) Requery(); }
    }

    public ProgramChoice Program
    {
        get => _program;
        set
        {
            if (!SetProperty(ref _program, value ?? ProgramChoice.None)) return;
            if (!_numberTyped) SetNumber(_program.Program is { } p ? _nextNumber(p) : "");
            // The route as first offered (one stop, untouched) moves to the program's main destination.
            if (!_visitsTouched && Visits.Count == 1 && ProgramDestinations.FirstOrDefault() is { } main)
            {
                Visits[0].Body = main;
                _visitsTouched = false;
            }
            OnPropertyChanged(nameof(ProgramDestinations));
            OnPropertyChanged(nameof(ServesChoices));
            RefreshNeeds();
        }
    }

    /// <summary>The next number in the program until typed over.</summary>
    public string Number
    {
        get => _number;
        set { _numberTyped = !string.IsNullOrWhiteSpace(value); SetNumber(value.Trim()); }
    }

    private void SetNumber(string number) => SetProperty(ref _number, number, nameof(Number));

    /// <summary>Follows the route (lands and comes home: sample return) until picked.</summary>
    public MissionType Type
    {
        get => _type;
        set { _typePicked = true; SetProperty(ref _type, value); }
    }

    public string Purpose { get => _purpose; set => SetProperty(ref _purpose, value); }

    // ---------------- Route ----------------

    public ObservableCollection<VisitRow> Visits { get; } = [];

    /// <summary>The program's destinations, main one first.</summary>
    public IReadOnlyList<string> ProgramDestinations =>
        _program.Program?.Report.Destinations.Select(d => d.Body).Where(Bodies.Contains).ToList() ?? [];

    public bool StartOnSurface { get => !_underWay && _start == RouteStart.Surface; set { if (value) SetStart(RouteStart.Surface, false); } }
    public bool StartInOrbit { get => !_underWay && _start == RouteStart.LowOrbit; set { if (value) SetStart(RouteStart.LowOrbit, false); } }

    /// <summary>The mission is already flying: written up from a craft in the save, with the stops it has flown ticked.</summary>
    public bool StartUnderWay
    {
        get => _underWay;
        set
        {
            if (!value) return;
            Flying ??= FlyingCraft.FirstOrDefault();
            SetStart(RouteStart.Surface, true);
        }
    }

    /// <summary>Craft in the save that are off the pad or flying (with a place to start from).</summary>
    public IReadOnlyList<CraftOption> FlyingCraft { get; }
    public bool HasFlyingCraft => FlyingCraft.Count > 0;
    public string UnderWayLabel => HasFlyingCraft ? "Already flying:" : "Already flying (link a save to pick the craft)";

    /// <summary>The craft flying it; vessel A becomes it.</summary>
    public CraftOption? Flying
    {
        get => _flying;
        set
        {
            if (!SetProperty(ref _flying, value)) return;
            if (value is not null && Vessels.Count > 0 && (Vessels[0].Craft.Id is null || Vessels[0].Craft.Id == _lastFlyingId))
                Vessels[0].Craft = Craft.First(c => c.Id == value.Id);
            _lastFlyingId = value?.Id;
            if (value is not null && !_underWay) { SetStart(RouteStart.Surface, true); return; }
            RouteChanged();
        }
    }

    private string? _lastFlyingId;

    private WizardCraft? FlyingInfo => _underWay && _flying is { Id: { } id } ? _craftInfo.FirstOrDefault(c => c.Id == id) : null;

    /// <summary>"Already flying: DOS-01 is in orbit around Kerbol: ticked up to Kerbin — Escape…"; empty otherwise.</summary>
    public string UnderWayText
    {
        get
        {
            if (!_underWay) return "";
            if (FlyingInfo is not { } c) return "Pick the craft flying it.";
            var launched = c.LaunchUt > 0 ? $"Launched {Calendar.FormatDate(c.LaunchUt)}. " : "";
            return launched + (UnderWayRoute?.Text ?? "");
        }
    }

    public bool HasUnderWayText => UnderWayText.Length > 0;

    private UnderWayRoute? UnderWayRoute => FlyingInfo is { Now: { } now } ? UnderWay.Build(_map, now, RouteVisits, _return) : null;

    private void SetStart(RouteStart start, bool underWay)
    {
        _start = start;
        _underWay = underWay;
        OnPropertyChanged(nameof(StartOnSurface));
        OnPropertyChanged(nameof(StartInOrbit));
        OnPropertyChanged(nameof(StartUnderWay));
        RouteChanged();
    }

    public bool StaysOut { get => _return == RouteReturn.None; set { if (value) SetReturn(RouteReturn.None); } }
    public bool ReturnsToOrbit { get => _return == RouteReturn.LowOrbit; set { if (value) SetReturn(RouteReturn.LowOrbit); } }
    public bool ReturnsToSurface { get => _return == RouteReturn.Surface; set { if (value) SetReturn(RouteReturn.Surface); } }

    private void SetReturn(RouteReturn back)
    {
        _return = back;
        OnPropertyChanged(nameof(StaysOut));
        OnPropertyChanged(nameof(ReturnsToOrbit));
        OnPropertyChanged(nameof(ReturnsToSurface));
        RouteChanged();
    }

    private IReadOnlyList<RouteVisit> RouteVisits => Visits.Where(v => v.Body.Length > 0).Select(v => new RouteVisit(v.Body, v.Action)).ToList();

    /// <summary>The stops the route makes, as node keys on the Δv map.</summary>
    public IReadOnlyList<string> StopKeys => UnderWayRoute?.Keys ?? RoughRoute.Stops(_map, _start, RouteVisits, _return);

    /// <summary>How many stops after the start are flown already (a mission already flying), else 0.</summary>
    public int DoneThrough => UnderWayRoute?.DoneThrough ?? 0;

    /// <summary>"Kerbin — Surface ✓ › Kerbin — Escape ✓ › Duna — Low orbit (…)"</summary>
    public string RoutePreview => string.Join("  ›  ", StopKeys.Select((k, i) => _map[k].DisplayName + (i > 0 && i <= DoneThrough ? " ✓" : "")));

    public string? RouteProblems
    {
        get
        {
            var problems = RoughRoute.Problems(_map, RouteVisits).ToList();
            if (StopKeys.Count < 2) problems.Add("Add somewhere to go.");
            return problems.Count == 0 ? null : string.Join(Environment.NewLine, problems);
        }
    }

    private void AddVisit(string body, RouteAction action) => Visits.Add(new VisitRow(this, body, action));

    private string NextBody() =>
        ProgramDestinations.FirstOrDefault(b => Visits.All(v => v.Body != b)) ?? Bodies.FirstOrDefault(b => Visits.All(v => v.Body != b)) ?? "";

    /// <summary>One visit per program destination, in the program's order, orbiting each.</summary>
    private void UseProgramDestinations()
    {
        Visits.Clear();
        foreach (var body in ProgramDestinations) AddVisit(body, RouteAction.Orbit);
    }

    private void VisitsEdited()
    {
        _visitsTouched = true;
        RouteChanged();
    }

    private void RouteChanged()
    {
        OnPropertyChanged(nameof(StopKeys));
        OnPropertyChanged(nameof(RoutePreview));
        OnPropertyChanged(nameof(RouteProblems));
        OnPropertyChanged(nameof(UnderWayText));
        OnPropertyChanged(nameof(HasUnderWayText));
        if (!_typePicked) SetProperty(ref _type, RoughRoute.SuggestType(RouteVisits, _return), nameof(Type));
        Requery();
    }

    // ---------------- Spacecraft ----------------

    public ObservableCollection<VesselRow> Vessels { get; } = [];

    private string TagOf(VesselRow row) => ((char)('A' + Vessels.IndexOf(row))).ToString();

    // ---------------- Objectives ----------------

    public ObservableCollection<ObjectiveRow> Objectives { get; } = [];
    public string SuccessCriteria { get => _successCriteria; set => SetProperty(ref _successCriteria, value); }

    /// <summary>What an objective can serve: "—", the program's objectives (OBJ-01 …) and its milestones.</summary>
    public IReadOnlyList<string> ServesChoices
    {
        get
        {
            var list = new List<string> { NoServes };
            if (_program.Program?.Report is { } report)
            {
                list.AddRange(report.Objectives.Select((o, i) => $"OBJ-{i + 1:00} {o.Title}"));
                list.AddRange(report.Milestones.Select(m => m.Title));
            }
            return list;
        }
    }

    public const string NoServes = "—";

    // ---------------- Needs ----------------

    public ObservableCollection<NeedRow> Needs { get; } = [];
    public bool HasNoNeedChoices => Needs.Count == 0;

    private void RefreshNeeds()
    {
        var ticked = Needs.Where(n => n.IsChecked).Select(n => n.Id).ToHashSet();
        Needs.Clear();
        if (_program.Program is { } program)
            foreach (var m in _missions.Where(m => m.Info.ProgramId == program.Id).OrderBy(m => m.Info.Number, StringComparer.Ordinal))
                Needs.Add(new NeedRow(m.Id, $"{(m.Info.Number is { } n ? n + "  " : "")}{m.Name}", MissionStateChoice.TextOf(m.Info.State))
                    { IsChecked = ticked.Contains(m.Id) });
        OnPropertyChanged(nameof(HasNoNeedChoices));
    }

    // ---------------- Review ----------------

    public string Summary
    {
        get
        {
            var lines = new List<string>
            {
                $"{(_number.Length > 0 ? _number + "  " : "")}{_name.Trim()}",
                $"{ProgramWizardViewModel.Words(_type.ToString())}" + (_program.Program is { } p ? $" in {p.Name}" : ", no program"),
            };
            if (_purpose.Trim().Length > 0) lines.Add(_purpose.Trim());
            if (FlyingInfo is { } flying) lines.Add($"Already flying: {flying.Name}{(flying.LaunchUt > 0 ? $", launched {Calendar.FormatDate(flying.LaunchUt)}" : "")}.");
            lines.Add("Route: " + RoutePreview);
            var vessels = Vessels.Select(v => $"{TagOf(v)} {v.ShownName}{(v.Design.Path is null ? "" : $" ({v.Design.Title})")}").ToList();
            lines.Add("Spacecraft: " + string.Join(", ", vessels));
            var objectives = Objectives.Count(o => o.Title.Trim().Length > 0);
            lines.Add(objectives == 1 ? "1 objective" : $"{objectives} objectives");
            var needs = Needs.Where(n => n.IsChecked).Select(n => n.Title).ToList();
            if (needs.Count > 0) lines.Add("Needs first: " + string.Join(", ", needs));
            lines.Add(FlyingInfo is not null
                ? "It's made In flight, with the stops flown ticked, and opens in Mission Planning, where its legs, phases and steps can be refined."
                : "It's made as a Draft and opens in Mission Planning, where its legs, phases and steps can be refined.");
            return string.Join(Environment.NewLine, lines);
        }
    }

    // ---------------- Result ----------------

    public string ResultName => _name.Trim();

    public MissionDefinition ToDefinition()
    {
        var done = DoneThrough;
        return new(
            StopKeys.Select((k, i) => new MissionStop(k) { Done = i > 0 && i <= done ? new StepDone(DoneHow.Marked, _now) : null }).ToList(), [], [],
            // A craft with no design is checked as it is now ("In flight: DOS-01" in the Rocket pane).
            Vessels: Vessels.Select(v => new MissionVessel(TagOf(v), v.ShownName,
                v.Design.Path ?? (v.Craft.Id is { } craft ? "vessel:" + craft : null), v.Craft.Id)).ToList());
    }

    public MissionInfo ToInfo() => new(_program.Program?.Id, _number.Length > 0 ? _number : null,
        FlyingInfo is not null ? MissionState.InFlight : MissionState.Draft,
        FlyingInfo is { LaunchUt: > 0 } f ? f.LaunchUt : FlyingInfo is not null ? _now : null)
    {
        Needs = Needs.Where(n => n.IsChecked).Select(n => n.Id).ToList(),
        Report = new MissionReport
        {
            Type = _type,
            Purpose = Text(_purpose),
            Objectives = Objectives.Where(o => o.Title.Trim().Length > 0)
                .Select(o => new MissionObjective(o.Title.Trim(), o.Serves == NoServes ? null : o.Serves)).ToList(),
            SuccessCriteria = Text(_successCriteria),
        },
    };

    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private void Requery()
    {
        OnPropertyChanged(nameof(CanCreate));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    // ---------------- Rows ----------------

    public sealed record ProgramChoice(MissionProgram? Program)
    {
        public static readonly ProgramChoice None = new((MissionProgram?)null);
        public override string ToString() => Program is { } p ? (p.Code.Length > 0 ? $"{p.Name} ({p.Code})" : p.Name) : "— no program —";
    }

    public sealed record DesignOption(string? Path, string Title)
    {
        public override string ToString() => Title;
    }

    public sealed record CraftOption(string? Id, string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>A craft in the save: its id, name, the mission already using it (or null), where it is and when it launched.</summary>
    public sealed record WizardCraft(string Id, string Name, string? UsedBy, CraftNow? Now = null, double LaunchUt = 0);

    public sealed class VisitRow(MissionWizardViewModel owner, string body, RouteAction action) : ObservableObject
    {
        private string _body = body;
        private RouteAction _action = action;
        public string Body { get => _body; set { if (SetProperty(ref _body, value ?? "")) owner.VisitsEdited(); } }
        public RouteAction Action { get => _action; set { if (SetProperty(ref _action, value)) owner.VisitsEdited(); } }
        public RelayCommand RemoveCommand => new(() => owner.Visits.Remove(this));
    }

    public sealed class VesselRow : ObservableObject
    {
        private readonly MissionWizardViewModel _owner;
        private string _name = "";
        private DesignOption _design;
        private CraftOption _craft;

        public VesselRow(MissionWizardViewModel owner)
        {
            _owner = owner;
            _design = owner.Designs[0];
            _craft = owner.Craft[0];
            owner.Vessels.CollectionChanged += (_, _) => { OnPropertyChanged(nameof(Tag)); OnPropertyChanged(nameof(ShownName)); };
        }

        public string Tag => _owner.TagOf(this);

        /// <summary>Typed, else the craft's or design's name, else "Vessel A".</summary>
        public string ShownName => _name.Trim().Length > 0 ? _name.Trim()
            : _craft.Id is not null ? _craft.Name.Split(" (in ")[0]
            : _design.Path is not null ? _design.Title
            : $"Vessel {Tag}";

        public string Name { get => _name; set { if (SetProperty(ref _name, value)) OnPropertyChanged(nameof(ShownName)); } }
        public DesignOption Design { get => _design; set { if (SetProperty(ref _design, value ?? _owner.Designs[0])) OnPropertyChanged(nameof(ShownName)); } }
        public CraftOption Craft { get => _craft; set { if (SetProperty(ref _craft, value ?? _owner.Craft[0])) OnPropertyChanged(nameof(ShownName)); } }

        public RelayCommand RemoveCommand => new(() => { if (_owner.Vessels.Count > 1) _owner.Vessels.Remove(this); });
    }

    public sealed class ObjectiveRow(MissionWizardViewModel owner) : ObservableObject
    {
        private string _title = "";
        private string _serves = NoServes;
        public string Title { get => _title; set => SetProperty(ref _title, value); }
        public string Serves { get => _serves; set => SetProperty(ref _serves, value ?? NoServes); }
        public IReadOnlyList<string> ServesChoices => owner.ServesChoices;
        public RelayCommand RemoveCommand => new(() => owner.Objectives.Remove(this));
    }

    public sealed class NeedRow(long id, string title, string state) : ObservableObject
    {
        private bool _isChecked;
        public long Id { get; } = id;
        public string Title { get; } = title;
        public string State { get; } = state;
        public bool IsChecked { get => _isChecked; set => SetProperty(ref _isChecked, value); }
    }
}
