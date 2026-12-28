using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A flight log of a mission vessel's craft: its id and "Moho Sat · Year 1, Day 223 · 3,428 m/s used".</summary>
public sealed record CraftLogRow(long Id, string Text);

/// <summary>One of the mission's ships in the Mission pane: its tag, name, design, the save vessel it's linked to and its Δv.</summary>
public sealed class MissionVesselViewModel : ObservableObject
{
    private readonly Action _changed;
    private readonly Action<string?> _firstDesignChanged;
    private string _tag;
    private string _name;
    private string? _designPath;
    private string? _saveVesselId;
    private string? _rootUid;
    private string _dvText = "";

    public MissionVesselViewModel(MissionVessel vessel, Action changed, Action<string?> firstDesignChanged)
    {
        _tag = vessel.Tag;
        _name = vessel.Name;
        _designPath = vessel.DesignPath;
        _saveVesselId = vessel.SaveVesselId;
        _rootUid = vessel.RootUid;
        JoinsAtStop = vessel.JoinsAtStop;
        _changed = changed;
        _firstDesignChanged = firstDesignChanged;
    }

    /// <summary>The short name steps use (A, B, S…).</summary>
    public string Tag
    {
        get => _tag;
        set
        {
            var tag = (value ?? "").Trim().ToUpperInvariant();
            if (tag.Length == 0 || !SetProperty(ref _tag, tag)) return;
            _changed();
        }
    }

    public string Name { get => _name; set { if (SetProperty(ref _name, value ?? "")) _changed(); } }

    /// <summary>The first vessel flies the design the Rocket pane checks.</summary>
    public bool IsFirst { get; internal set; }

    public string? DesignPath
    {
        get => _designPath;
        set
        {
            if (!SetProperty(ref _designPath, string.IsNullOrEmpty(value) ? null : value)) return;
            OnPropertyChanged(nameof(DesignKey));
            if (IsFirst) _firstDesignChanged(_designPath);
            _changed();
        }
    }

    /// <summary>The design picker's value: "" for no design (the "— No design —" entry's path).</summary>
    public string DesignKey { get => _designPath ?? ""; set => DesignPath = value; }

    internal void SyncDesign(string? path)
    {
        if (!SetProperty(ref _designPath, path, nameof(DesignPath))) return;
        OnPropertyChanged(nameof(DesignKey));
        _changed();
    }

    public string? SaveVesselId
    {
        get => _saveVesselId;
        internal set
        {
            if (!SetProperty(ref _saveVesselId, value)) return;
            _rootUid = null; // another ship: read from the save again
            OnPropertyChanged(nameof(IsLinked));
            _changed();
        }
    }

    /// <summary>The same ship under its id of now. Its design moves along when that's the craft itself.</summary>
    internal void FollowShip(string id, string? rootUid)
    {
        if (_designPath == "vessel:" + _saveVesselId) _designPath = "vessel:" + id;
        _saveVesselId = id;
        _rootUid = rootUid;
        foreach (var name in new[] { nameof(SaveVesselId), nameof(DesignPath), nameof(DesignKey) }) OnPropertyChanged(name);
    }

    internal string? RootUid => _rootUid;

    public bool IsLinked => _saveVesselId is not null;

    /// <summary>"Linked to Relay B in the save", or why the link is broken.</summary>
    public string LinkText { get; private set; } = "";

    internal void SetLinkText(string text)
    {
        LinkText = text;
        OnPropertyChanged(nameof(LinkText));
    }

    public int? JoinsAtStop { get; }

    /// <summary>The linked craft's flight logs (open one in the Flight report).</summary>
    public IReadOnlyList<CraftLogRow> CraftLogs { get; private set; } = [];

    /// <summary>The linked craft's KSP alarms and, while it's the one flown, its next maneuver node.</summary>
    public IReadOnlyList<string> CraftNotes { get; private set; } = [];

    public bool HasCraftLogs => CraftLogs.Count > 0;
    public bool HasCraftNotes => CraftNotes.Count > 0;

    internal void SetCraftInfo(IReadOnlyList<CraftLogRow> logs, IReadOnlyList<string> notes)
    {
        if (!logs.SequenceEqual(CraftLogs))
        {
            CraftLogs = logs;
            OnPropertyChanged(nameof(CraftLogs));
            OnPropertyChanged(nameof(HasCraftLogs));
        }
        if (!notes.SequenceEqual(CraftNotes))
        {
            CraftNotes = notes;
            OnPropertyChanged(nameof(CraftNotes));
            OnPropertyChanged(nameof(HasCraftNotes));
        }
    }

    /// <summary>Δv this vessel flies, and what's left of it.</summary>
    public string DvText { get => _dvText; internal set => SetProperty(ref _dvText, value); }

    private string _stackText = "";
    private bool _isShort;

    /// <summary>"design 4,200 m/s · 3,100 with Relay B aboard": its design's Δv, with the vessels it carries as payload.</summary>
    public string StackText { get => _stackText; internal set { if (SetProperty(ref _stackText, value)) OnPropertyChanged(nameof(HasStackText)); } }

    public bool HasStackText => _stackText.Length > 0;

    /// <summary>The design's Δv (with what it carries) is less than the vessel flies.</summary>
    public bool IsShort { get => _isShort; internal set => SetProperty(ref _isShort, value); }

    public MissionVessel ToDefinition() => new(_tag, string.IsNullOrWhiteSpace(_name) ? $"Vessel {_tag}" : _name.Trim(), _designPath, _saveVesselId, JoinsAtStop, _rootUid);
}

/// <summary>A save vessel in the Link vessels picker.</summary>
public sealed class LinkVesselRow(SavedVessel vessel, string? usedBy) : ObservableObject
{
    private bool _isChecked;

    public SavedVessel Vessel { get; } = vessel;
    public string Name => Vessel.Name;
    public string Detail => $"{Vessel.Type} · {Vessel.Situation.ToLowerInvariant().Replace('_', ' ')}" + (usedBy is null ? "" : $" · in {usedBy}");
    public bool IsUsed => usedBy is not null;
    public bool IsChecked { get => _isChecked; set => SetProperty(ref _isChecked, value); }
}

/// <summary>A mission state with the words shown for it.</summary>
public sealed record MissionStateChoice(MissionState State, string Text)
{
    public static readonly IReadOnlyList<MissionStateChoice> All =
    [
        new(MissionState.Draft, "Draft"),
        new(MissionState.Ready, "Ready"),
        new(MissionState.InFlight, "In flight"),
        new(MissionState.Done, "Done"),
        new(MissionState.Failed, "Failed"),
    ];

    public static string TextOf(MissionState state) => All.First(c => c.State == state).Text;
    public override string ToString() => Text;
}

/// <summary>
/// The mission beyond its route (docs/UI-OVERHAUL.md phase 2): its program, number, state and dates, the vessels it
/// flies (linked to the save's), which vessel flies each step, and the steps already done. Saved with the mission.
/// </summary>
public sealed partial class MissionBuilderViewModel
{
    private static readonly GameCalendar Calendar = GameCalendar.Kerbin;

    private MissionInfo _info = new();
    private string _startedText = "";
    private string _finishedText = "";

    /// <summary>Set by the window: shows the Link vessels picker and returns the vessels chosen (null: cancelled).</summary>
    public Func<IReadOnlyList<LinkVesselRow>, IReadOnlyList<SavedVessel>?>? PickVessels { get; set; }

    public ObservableCollection<MissionVesselViewModel> Vessels { get; } = [];

    /// <summary>Tags a step can be flown by.</summary>
    public IReadOnlyList<string> VesselTags => Vessels.Select(v => v.Tag).ToList();

    public bool HasSeveralVessels => Vessels.Count > 1;

    public RelayCommand AddVesselCommand { get; private set; } = null!;
    public RelayCommand<MissionVesselViewModel> RemoveVesselCommand { get; private set; } = null!;
    public RelayCommand<MissionVesselViewModel> UnlinkVesselCommand { get; private set; } = null!;
    public RelayCommand LinkVesselsCommand { get; private set; } = null!;
    public RelayCommand<StopViewModel> MarkDoneUpToCommand { get; private set; } = null!;
    public RelayCommand<StopViewModel> AddReleaseCommand { get; private set; } = null!;
    public RelayCommand<StopViewModel> AddDockCommand { get; private set; } = null!;
    public RelayCommand<StopViewModel> AddTaskCommand { get; private set; } = null!;
    public RelayCommand<StopEventViewModel> RemoveEventCommand { get; private set; } = null!;
    public RelayCommand<StopViewModel> StartFromHereCommand { get; private set; } = null!;

    // ---------------- Header ----------------

    /// <summary>The programs to pick from; the first entry is "No program".</summary>
    public ObservableCollection<ProgramChoice> ProgramChoices { get; } = [];

    public ProgramChoice? SelectedProgram
    {
        get => ProgramChoices.FirstOrDefault(p => p.Id == _info.ProgramId) ?? ProgramChoices.FirstOrDefault();
        set
        {
            if (value is null || value.Id == _info.ProgramId) return;
            _info = _info with { ProgramId = value.Id, Needs = [] }; // needs are within a program
            RefreshNeeds();
            // A mission joining a program gets its next number, unless it already has one.
            if (value.Program is { } program && string.IsNullOrWhiteSpace(_info.Number) && _missions is not null)
                _info = _info with { Number = _missions.NextNumber(program) };
            HeaderChanged();
            LoadReport(); // what objectives can serve comes from the program
        }
    }

    public string Number
    {
        get => _info.Number ?? "";
        set
        {
            var number = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (number == _info.Number) return;
            _info = _info with { Number = number };
            HeaderChanged();
        }
    }

    public IReadOnlyList<MissionStateChoice> StateChoices => MissionStateChoice.All;

    public MissionStateChoice SelectedState
    {
        get => MissionStateChoice.All.First(c => c.State == _info.State);
        set
        {
            if (value is null || value.State == _info.State) return;
            _info = _info with { State = value.State };
            HeaderChanged();
        }
    }

    /// <summary>The game date it started ("Year 1, Day 23"); typed by hand for a mission written after the fact.</summary>
    public string StartedText
    {
        get => _startedText;
        set
        {
            _startedText = value ?? "";
            if (TryParseDate(_startedText, out var ut)) { _info = _info with { StartedUt = ut }; HeaderChanged(); }
            OnPropertyChanged(nameof(DateError));
        }
    }

    public string FinishedText
    {
        get => _finishedText;
        set
        {
            _finishedText = value ?? "";
            if (TryParseDate(_finishedText, out var ut)) { _info = _info with { FinishedUt = ut }; HeaderChanged(); }
            OnPropertyChanged(nameof(DateError));
        }
    }

    public string? DateError =>
        !TryParseDate(_startedText, out _) || !TryParseDate(_finishedText, out _) ? "Dates are game dates: Year 1, Day 23 (a time like 3:15 is optional)." : null;

    public string Outcome
    {
        get => _info.Outcome ?? "";
        set
        {
            var outcome = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (outcome == _info.Outcome) return;
            _info = _info with { Outcome = outcome };
            HeaderChanged();
        }
    }

    /// <summary>A past mission kept as a record: no steps to plan, only what happened.</summary>
    public bool IsRecord => _info.IsRecord;

    /// <summary>Finished and outcome show once a mission has ended (or is a record).</summary>
    public bool ShowsEnd => _info.IsRecord || _info.State is MissionState.Done or MissionState.Failed;

    public MissionInfo Info => _info;

    private void HeaderChanged()
    {
        foreach (var name in new[] { nameof(SelectedProgram), nameof(Number), nameof(SelectedState), nameof(Outcome), nameof(IsRecord), nameof(ShowsEnd) })
            OnPropertyChanged(name);
        RefreshReportHeader();
        UpdateDirty();
    }

    /// <summary>"Year 1, Day 23, 3:15:00", "Y1 D23", "1/23 3:15": a year, a day and an optional time. Empty is no date.</summary>
    internal static bool TryParseDate(string text, out double? ut)
    {
        ut = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        var numbers = Regex.Matches(text, @"\d+").Select(m => int.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
        if (numbers.Count < 2 || numbers[0] < 1 || numbers[1] < 1 || numbers[1] > Calendar.DaysPerYear) return false;
        var hours = numbers.Count > 2 ? numbers[2] + (numbers.Count > 3 ? numbers[3] / 60.0 : 0) + (numbers.Count > 4 ? numbers[4] / 3600.0 : 0) : 0;
        if (hours >= Calendar.HoursPerDay) return false;
        ut = Calendar.ToUniversalTime(numbers[0], numbers[1], hours);
        return true;
    }

    private static string DateText(double? ut) => ut is { } t ? Calendar.FormatDate(t) : "";

    // ---------------- Vessels ----------------

    private void InitVessels()
    {
        InitTree();
        InitPackages();
        AddVesselCommand = new RelayCommand(AddVessel);
        RemoveVesselCommand = new RelayCommand<MissionVesselViewModel>(RemoveVessel, v => v is not null && Vessels.Count > 1);
        TakeDoneHintCommand = new RelayCommand(() => { if (DoneHint is { } h && h.StopIndex < Stops.Count) MarkDoneUpTo(Stops[h.StopIndex]); });
        DismissDoneHintCommand = new RelayCommand(() =>
        {
            if (DoneHint is { } h) _dismissedHints.Add((_missionId, h.StopIndex));
            RefreshDoneHint();
        });
        UnlinkVesselCommand = new RelayCommand<MissionVesselViewModel>(v => v.SaveVesselId = null, v => v is { IsLinked: true });
        LinkVesselsCommand = new RelayCommand(LinkVessels, () => _sync?.Save is not null && PickVessels is not null);
        MarkDoneUpToCommand = new RelayCommand<StopViewModel>(MarkDoneUpTo, s => s is not null && Stops.IndexOf(s) > 0);
        // Releases and dockings are between two vessels; a task can be done by the only one.
        AddReleaseCommand = new RelayCommand<StopViewModel>(s => s!.AddEvent(StopEventKind.Release), s => s is not null && Vessels.Count > 1);
        AddDockCommand = new RelayCommand<StopViewModel>(s => s!.AddEvent(StopEventKind.Dock), s => s is not null && Vessels.Count > 1);
        AddTaskCommand = new RelayCommand<StopViewModel>(s => s!.AddEvent(StopEventKind.Task), s => s is not null);
        RemoveEventCommand = new RelayCommand<StopEventViewModel>(e => Stops.FirstOrDefault(s => s.Events.Contains(e!))?.RemoveEvent(e!), e => e is not null);
        StartFromHereCommand = new RelayCommand<StopViewModel>(StartFromHere, s => s is not null && Stops.IndexOf(s) > 0);
        PropertyChanged += (_, e) =>
        {
            // The Rocket pane's design is the first vessel's.
            if (e.PropertyName == nameof(SelectedDesign) && Vessels.Count > 0) Vessels[0].SyncDesign(_designPath);
        };
        if (_sync is not null) _sync.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SaveSync.Save)) { RefreshLinkTexts(); RefreshReportHeader(); }
            if (e.PropertyName == nameof(SaveSync.SaveName)) OnPropertyChanged(nameof(WindowTitle));
        };
        if (_sync is not null) _sync.ShipsFollowed += _ => FollowShips();
        // The craft being flown's maneuver nodes come with each read of the game.
        if (_sync is not null) _sync.Link.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(KspLink.Game)) RefreshCraftInfo(); };
        // Every stop added to the route answers to this mission for its vessel and done mark.
        Stops.CollectionChanged += (_, e) =>
        {
            foreach (var stop in e.NewItems?.OfType<StopViewModel>() ?? []) stop.Attach(this, VesselTags);
        };
        RefreshPrograms();
    }

    /// <summary>Called by Load: the mission's vessels, header and step marks.</summary>
    private void LoadVessels(MissionDefinition definition, MissionInfo info)
    {
        _info = info;
        _startedText = DateText(info.StartedUt);
        _finishedText = DateText(info.FinishedUt);
        Vessels.Clear();
        foreach (var vessel in definition.AllVessels) Vessels.Add(NewVessel(vessel));
        Vessels[0].SyncDesign(_designPath);
        VesselsChanged(updateDirty: false);
        RefreshPrograms();
        RefreshNeeds();
        foreach (var name in new[] { nameof(StartedText), nameof(FinishedText), nameof(DateError) }) OnPropertyChanged(name);
        HeaderChanged();
        LoadReport();
    }

    private MissionVesselViewModel NewVessel(MissionVessel vessel) =>
        new(vessel, () => VesselsChanged(), path => SelectedDesign = SelectDesign(path));

    private void VesselsChanged(bool updateDirty = true)
    {
        for (var i = 0; i < Vessels.Count; i++) Vessels[i].IsFirst = i == 0;
        var tags = VesselTags;
        foreach (var stop in Stops) stop.SetVesselTags(tags);
        OnPropertyChanged(nameof(VesselTags));
        OnPropertyChanged(nameof(HasSeveralVessels));
        RefreshLinkTexts();
        RefreshVesselDv();
        if (updateDirty) UpdateDirty();
    }

    private void AddVessel()
    {
        var tag = NextTag();
        Vessels.Add(NewVessel(new MissionVessel(tag, $"Vessel {tag}")));
        VesselsChanged();
    }

    private void RemoveVessel(MissionVesselViewModel vessel)
    {
        if (Vessels.Count <= 1) return;
        Vessels.Remove(vessel);
        if (Vessels[0].DesignPath != _designPath) SelectedDesign = SelectDesign(Vessels[0].DesignPath);
        VesselsChanged();
        RefreshLegs(); // steps it flew go to the first vessel
    }

    private string NextTag()
    {
        var used = Vessels.Select(v => v.Tag).ToHashSet();
        for (var c = 'A'; c <= 'Z'; c++)
            if (!used.Contains(c.ToString())) return c.ToString();
        return (Vessels.Count + 1).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Link vessels from the save: the picker lists the save's vessels (hiding those other missions use unless asked);
    /// each one chosen becomes a vessel of this mission, or fills the first if it's still the unnamed, unlinked default.
    /// </summary>
    private void LinkVessels()
    {
        if (_sync?.Save is not { } save || PickVessels is null) return;
        var used = _missions?.LinkedVessels(_missionId) ?? new Dictionary<string, string>();
        var mine = Vessels.Select(v => v.SaveVesselId).OfType<string>().ToHashSet();
        var rows = save.Vessels
            .Where(v => v.Id.Length > 0 && !mine.Contains(v.Id) && v.Type is not ("Debris" or "Flag" or "SpaceObject" or "Unknown"))
            .OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => new LinkVesselRow(v, used.GetValueOrDefault(v.Id)))
            .ToList();
        if (PickVessels(rows) is not { Count: > 0 } chosen) return;
        foreach (var vessel in chosen)
        {
            if (Vessels is [{ IsLinked: false } only] && only.Name == $"Vessel {only.Tag}")
            {
                only.Name = vessel.Name;
                only.SaveVesselId = vessel.Id;
                // No design yet: check the craft as it is now.
                only.DesignPath ??= "vessel:" + vessel.Id;
                OnPropertyChanged(nameof(Vessels));
                continue;
            }
            var tag = NextTag();
            Vessels.Add(NewVessel(new MissionVessel(tag, vessel.Name, "vessel:" + vessel.Id, vessel.Id)));
        }
        VesselsChanged();
    }

    // ---------------- Done ticks suggested from the save (phase 4) ----------------

    public RelayCommand TakeDoneHintCommand { get; private set; } = null!;
    public RelayCommand DismissDoneHintCommand { get; private set; } = null!;

    // "Not now" per mission and stop, for this run of the app.
    private readonly HashSet<(long?, int)> _dismissedHints = [];

    /// <summary>"Relay B is in orbit around Mun in the save: tick the steps up to stop 3?"; null when there's nothing to suggest.</summary>
    public DoneHint? DoneHint { get; private set; }

    public bool HasDoneHint => DoneHint is not null;

    /// <summary>Looks for a linked vessel already further along than the ticks say.</summary>
    private void RefreshDoneHint()
    {
        DoneHint? hint = null;
        if (_map is not null && _sync?.Save is not null && Stops.Count > 1 && !IsRecord)
        {
            var definition = DefinitionForBudget();
            var where = definition.AllVessels.ToDictionary(v => v.Tag, v => v.SaveVesselId is { } id && _sync.FindVessel(id) is { } saved
                && saved.Situation is not "PRELAUNCH" ? WhereOf(saved) : null);
            hint = MissionDoneHints.Suggest(definition, _map, t => where.GetValueOrDefault(t));
            if (hint is not null && _dismissedHints.Contains((_missionId, hint.StopIndex))) hint = null;
        }
        DoneHint = hint;
        OnPropertyChanged(nameof(DoneHint));
        OnPropertyChanged(nameof(HasDoneHint));
    }

    private static VesselWhere? WhereOf(Core.Ksp.SavedVessel vessel)
    {
        var landed = vessel.Situation is "LANDED" or "SPLASHED";
        if (vessel.Orbit?.BodyName is not { } body) return null;
        // Only settled craft: landed, or in a closed orbit (not on the way somewhere).
        return landed || vessel.IsOrbiting ? new VesselWhere(body == "Sun" ? "Kerbol" : body, landed) : null;
    }

    /// <summary>
    /// Takes the open mission's linked vessels' ids of now from the saved copy, which each reading of the save keeps on its
    /// ships. One linked to another ship here, unsaved, stays. A mission that was saved stays saved.
    /// </summary>
    private void FollowShips()
    {
        if (_missionId is not { } id || _sync is null || _missions is null || !Vessels.Any(v => v.IsLinked)) return;
        if (_missions.Get(id) is not { } saved) return;
        var stored = saved.Definition.AllVessels.ToDictionary(v => v.Tag);
        var behind = Vessels.Where(v => v.SaveVesselId is { } mine && stored.TryGetValue(v.Tag, out var s) && s.SaveVesselId is { } theirs
            && (mine == theirs ? v.RootUid != s.RootUid : _sync.FindVessel(mine)?.Id != mine)).ToList();
        if (behind.Count == 0) return;
        var wasSaved = !IsDirty;
        _suspend = true;
        try
        {
            foreach (var v in behind) v.FollowShip(stored[v.Tag].SaveVesselId!, stored[v.Tag].RootUid);
            if (Vessels[0].DesignPath != _designPath)
            {
                _designPath = Vessels[0].DesignPath;
                RefreshDesignChoices();
            }
        }
        finally
        {
            _suspend = false;
        }
        RefreshLinkTexts();
        if (wasSaved) MarkSaved();
    }

    private void RefreshLinkTexts()
    {
        RefreshDoneHint();
        var save = _sync?.Save;
        foreach (var vessel in Vessels)
        {
            vessel.SetLinkText(vessel.SaveVesselId is not { } id ? "Not linked to a save vessel"
                : save is null ? "Linked (no save read)"
                : _sync!.FindVessel(id) is { } found ? "Linked: " + WhereText(found)
                : "Linked vessel isn't in the save any more");
        }
        RefreshCraftInfo();
    }

    /// <summary>"DOS-01 · orbiting Kerbol · launched Year 1, Day 223"</summary>
    private static string WhereText(SavedVessel v)
    {
        var situation = v.Situation switch
        {
            "ORBITING" => "orbiting",
            "SUB_ORBITAL" => "sub-orbital over",
            "ESCAPING" => "escaping",
            "LANDED" => "landed on",
            "SPLASHED" => "splashed down on",
            "PRELAUNCH" => "on the pad at",
            "FLYING" => "flying over",
            "DOCKED" => "docked at",
            _ => v.Situation.ToLowerInvariant().Replace('_', ' '),
        };
        var where = v.Orbit?.BodyName is { } body ? $"{situation} {body}" : situation;
        return $"{v.Name} · {where}" + (v.LaunchUt > 0 ? $" · launched {Calendar.FormatDate(v.LaunchUt)}" : "");
    }

    // ---------------- The linked craft: flight logs, alarms, nodes ----------------

    private IReadOnlyList<(string Title, double Ut)> _alarms = [];

    /// <summary>A linked craft's flight logs, found as the Vessels pane finds them (set by the app).</summary>
    public Func<SavedVessel, IReadOnlyList<FlightLogSummary>> FlightsOf { get; set; } = _ => [];

    /// <summary>Opens a flight log in the Flight report (the app shows it).</summary>
    public event Action<long>? OpenLogRequested;

    public RelayCommand<CraftLogRow> OpenCraftLogCommand => new(r => { if (r is not null) OpenLogRequested?.Invoke(r.Id); }, r => r is not null);

    /// <summary>KSP's alarms as Mission Control last read them (live, or the kept copy).</summary>
    public void SetAlarms(IReadOnlyList<(string Title, double Ut)> alarms)
    {
        _alarms = alarms;
        RefreshCraftInfo();
    }

    /// <summary>Each linked vessel's flight logs, its alarms (titles naming it) and, while it's flown, its next node.</summary>
    public void RefreshCraftInfo()
    {
        var save = _sync?.Save;
        var now = _sync?.Now ?? 0;
        var live = _sync?.Link.Game;
        foreach (var vessel in Vessels)
        {
            if (vessel.SaveVesselId is not { } id || save?.FindVessel(id) is not { } craft)
            {
                vessel.SetCraftInfo([], []);
                continue;
            }
            var logs = FlightsOf(craft).Select(l => new CraftLogRow(l.Id,
                $"{l.VesselName} · {Calendar.FormatDate(l.LaunchUt)} · {Format.Speed0(l.DeltaVUsed)} used" +
                (l.Outcome == FlightLogOutcome.InFlight ? " · still flying" : ""))).ToList();
            var notes = new List<string>();
            foreach (var (title, ut) in _alarms.Where(a => a.Ut >= now && a.Title.Contains(craft.Name, StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.Ut))
                notes.Add($"⏰ {title} · {Calendar.FormatDate(ut)} ({Countdown(ut - now)})");
            if (live?.Active is { } active && active.Name == craft.Name &&
                live.ActiveNodes.Where(n => n.Ut >= live.Ut).MinBy(n => n.Ut) is { } node)
            {
                var dv = Math.Sqrt(node.Prograde * node.Prograde + node.Normal * node.Normal + node.Radial * node.Radial);
                notes.Add($"◆ Maneuver node: {Format.Speed0(dv)} · {Calendar.FormatDate(node.Ut)} ({Countdown(node.Ut - live.Ut)})");
            }
            vessel.SetCraftInfo(logs, notes);
        }
    }

    private static string Countdown(double seconds) => seconds <= 0 ? "now" : "T−" + (seconds < 60 ? $"{seconds:0} s" : Calendar.FormatDuration(seconds));

    /// <summary>Each vessel's Δv: what it flies over the whole mission, and what's left after the steps done.</summary>
    private void RefreshVesselDv()
    {
        RefreshStepTexts();
        RefreshDoneHint();
        if (Vessels.Count == 0 || Stops.Count == 0) return;
        var definition = DefinitionForBudget();
        var segments = Legs.GroupBy(l => l.ToStop).Select(g => new RouteSegment(g.Key, g.Select(l => l.Leg).ToList())).ToList();
        var settings = Legs.Select(l => l.Setting(Phases)).ToList();
        var steps = Legs.Where(l => l.Deploy is not null).Select(l => (l.ToStop, l.Deploy!.Result.CarrierDv)).ToList();
        var all = MissionPlanner.DvByVessel(definition, segments, settings, steps);
        var left = MissionPlanner.DvByVessel(definition, segments, settings, steps, leftOnly: true);
        foreach (var vessel in Vessels)
        {
            var total = all.GetValueOrDefault(vessel.Tag);
            var rest = left.GetValueOrDefault(vessel.Tag);
            vessel.DvText = Math.Abs(total - rest) < 0.5 ? Format.Speed0(total) : $"{Format.Speed0(rest)} left of {Format.Speed0(total)}";
            RefreshStack(vessel, definition, total);
        }
    }

    /// <summary>
    /// The vessel's design checked as a stack: the vessels it carries at any stop counted as payload the whole way
    /// (on the safe side: it may drop them before the end).
    /// </summary>
    private void RefreshStack(MissionVesselViewModel vessel, MissionDefinition definition, double needed)
    {
        DesignReport? ReportOf(string? path) => path is null ? null : DesignChoices.FirstOrDefault(c => c.Path == path)?.Report;
        if (ReportOf(vessel.DesignPath) is not { Stages.Count: > 0 } report)
        {
            vessel.StackText = "";
            vessel.IsShort = false;
            return;
        }
        var carried = definition.AllVessels.Where(v => v.Tag != vessel.Tag
            && Enumerable.Range(1, Math.Max(0, definition.Stops.Count - 1)).Any(i => definition.CarrierOf(v.Tag, i) == vessel.Tag)).ToList();
        var payload = carried.Sum(v => ReportOf(v.DesignPath)?.LaunchMassT ?? 0);
        var alone = report.TotalDeltaVVacuum;
        var stacked = payload > 0 ? StackDeltaV.WithPayload(report.Stages, payload) : alone;
        var names = string.Join(", ", carried.Select(v => v.Name));
        vessel.StackText = "design " + Format.Speed0(alone)
            + (carried.Count == 0 ? "" : payload > 0 ? $" · {Format.Speed0(stacked)} with {names} aboard ({payload:0.0} t)" : $" · {names} has no design: not counted");
        vessel.IsShort = needed > 0 && stacked < needed;
    }

    /// <summary>The Legs &amp; phases grid's step lines: who flies each step and whether it's done.</summary>
    private void RefreshStepTexts()
    {
        var definition = DefinitionForBudget();
        for (var i = 0; i < Stops.Count; i++) Stops[i].FlyerNote = i > 0 ? definition.FlyerNote(i) : null;
        foreach (var row in Legs.Where(l => l.HasSectionHeader))
        {
            if (row.ToStop >= Stops.Count) continue;
            var stop = Stops[row.ToStop];
            var who = HasSeveralVessels ? Vessels.FirstOrDefault(v => v.Tag == stop.FlownBy) is { } v ? $"flown by {v.Tag} {v.Name}" : "" : "";
            var done = stop.IsDone ? stop.DoneText : "";
            row.StepText = string.Join("  ·  ", new[] { who, done }.Where(t => t.Length > 0));
        }
    }

    // The stops and vessels as they are now, without the work ToDefinition does for places.
    private MissionDefinition DefinitionForBudget() =>
        new(Stops.Select(s => s.ToDefinition()).ToList(), [], [], Vessels: Vessels.Select(v => v.ToDefinition()).ToList());

    /// <summary>The vessels as saved: null for a mission with only the default vessel (so plain missions read as before).</summary>
    private IReadOnlyList<MissionVessel>? VesselsForSave() =>
        Vessels.Count == 0 ? null : Vessels.Select(v => v.ToDefinition()).ToList();

    // ---------------- Done marks ----------------

    /// <summary>Called by a stop's Done box: ticks or clears it, as marked by you at the game time now.</summary>
    internal StepDone? MarkNow() => new(DoneHow.Marked, _sync?.Now);

    /// <summary>Ticks every step up to and including <paramref name="stop"/> that isn't done yet.</summary>
    private void MarkDoneUpTo(StopViewModel stop)
    {
        var index = Stops.IndexOf(stop);
        _suspend = true;
        for (var i = 0; i <= index; i++)
        {
            if (i > 0 && Stops[i].Done is null) Stops[i].Done = MarkNow();
            // What happens at the stops before it is done too; its own events are left for after it.
            if (i < index)
                foreach (var e in Stops[i].Events.Where(e => e.Done is null)) e.Done = MarkNow();
        }
        _suspend = false;
        StepsMarked();
    }

    /// <summary>
    /// Starts the mission from <paramref name="stop"/> as things are now: the stops before it go, it becomes the start,
    /// and the mission is in flight from now (unless it already has a start date).
    /// </summary>
    private void StartFromHere(StopViewModel stop)
    {
        var index = Stops.IndexOf(stop);
        if (index <= 0) return;
        if (Confirm is not null && !Confirm($"Start the mission from stop {index + 1} as things are now? The {index} stop(s) before it are taken off the route.")) return;
        _suspend = true;
        for (var i = 0; i < index; i++) Stops.RemoveAt(0);
        Stops[0].Done = null;
        _suspend = false;
        if (_info.StartedUt is null && _sync?.Now is { } now)
        {
            _info = _info with { StartedUt = now };
            _startedText = DateText(now);
            OnPropertyChanged(nameof(StartedText));
        }
        if (_info.State is MissionState.Draft or MissionState.Ready) _info = _info with { State = MissionState.InFlight };
        HeaderChanged();
        StopChanged();
    }

    /// <summary>A step's done mark or vessel changed: the budgets per vessel and the save state follow.</summary>
    /// <summary>
    /// The open mission was moved on while flying it (stops flown, now In flight): the pane shows the stored marks and
    /// state. Still unsaved if it had changes; otherwise it stays saved.
    /// </summary>
    private void ShowProgress(long id)
    {
        if (id != _missionId || _missions?.Get(id) is not { } saved) return;
        var wasSaved = !IsDirty;
        _suspend = true;
        try
        {
            var stored = saved.Definition.Stops;
            for (var i = 0; i < Stops.Count && i < stored.Count; i++)
            {
                if (Stops[i].ToDefinition().NodeKey != stored[i].NodeKey) continue;
                if (Stops[i].Done is null && stored[i].Done is { How: DoneHow.Flown } done) Stops[i].Done = done;
                var events = stored[i].Events ?? [];
                for (var e = 0; e < Stops[i].Events.Count && e < events.Count; e++)
                    if (Stops[i].Events[e].Done is null && events[e] is { Done: { How: DoneHow.Flown } flown } && events[e].Kind == Stops[i].Events[e].Kind)
                        Stops[i].Events[e].Done = flown;
            }
            if (saved.Info.State != _info.State || saved.Info.StartedUt != _info.StartedUt)
            {
                _info = _info with { State = saved.Info.State, StartedUt = saved.Info.StartedUt };
                _startedText = DateText(_info.StartedUt);
                OnPropertyChanged(nameof(StartedText));
            }
        }
        finally
        {
            _suspend = false;
        }
        RefreshVesselDv();
        HeaderChanged();
        if (wasSaved) MarkSaved();
    }

    internal void StepsMarked()
    {
        if (_suspend) return;
        RefreshVesselDv();
        RefreshReportHeader();
        // A craft in flight is checked against the legs it hasn't flown, so a tick changes the Rocket pane's check.
        if (SelectedDesign?.Vessel is not null && Phases.Count > 0) CheckDesign(Phases.Sum(p => p.TotalDv));
        UpdateDirty();
    }

    // ---------------- Programs ----------------

    // ---------------- Needs: missions it needs done first (phase 4) ----------------

    /// <summary>The program's other missions (all missions without a program), each ticked when this one needs it.</summary>
    public ObservableCollection<NeedChoice> NeedChoices { get; } = [];

    public bool HasNeedChoices => NeedChoices.Count > 0;

    /// <summary>"Needs JE I (draft) first." while a needed mission isn't done or flying.</summary>
    public string? NeedsWarning { get; private set; }

    public bool HasNeedsWarning => NeedsWarning is not null;

    /// <summary>"JE I, JE II" or "nothing": the Needs line's summary.</summary>
    public string NeedsText => NeedChoices.Where(c => c.IsChecked).Select(c => c.Title).DefaultIfEmpty("nothing").Aggregate((a, b) => a + ", " + b);

    /// <summary>The missions this one could need (same program, saved, not itself), as stored now.</summary>
    private void RefreshNeeds()
    {
        NeedChoices.Clear();
        var all = _missions?.GetAll() ?? [];
        foreach (var m in all.Where(m => m.Id != _missionId && m.Info.ProgramId == _info.ProgramId)
                     .OrderBy(m => m.Info.Number is null).ThenBy(m => NumberKey(m.Info.Number)).ThenBy(m => m.Name))
            NeedChoices.Add(new NeedChoice(m.Id, m.Info.Number is { } n ? $"{n}  {m.Name}" : m.Name, MissionStateChoice.TextOf(m.Info.State),
                _info.Needs.Contains(m.Id), ToggleNeed));
        _needInfos = all.ToDictionary(m => m.Id, m => new MissionNeedInfo(m.Id, m.Info.Number ?? m.Name, m.Info.State));
        OnPropertyChanged(nameof(HasNeedChoices));
        RefreshNeedsWarning();
    }

    private IReadOnlyDictionary<long, MissionNeedInfo> _needInfos = new Dictionary<long, MissionNeedInfo>();

    private void RefreshNeedsWarning()
    {
        NeedsWarning = MissionNeeds.Unmet(_info.Needs, _needInfos);
        foreach (var name in new[] { nameof(NeedsWarning), nameof(HasNeedsWarning), nameof(NeedsText) }) OnPropertyChanged(name);
    }

    private void ToggleNeed(long id, bool on)
    {
        var needs = _info.Needs.Where(n => n != id).ToList();
        if (on) needs.Add(id);
        _info = _info with { Needs = needs };
        RefreshNeedsWarning();
        HeaderChanged();
    }

    private void RefreshPrograms()
    {
        ProgramChoices.Clear();
        ProgramChoices.Add(new ProgramChoice(null, "No program"));
        foreach (var program in _missions?.GetPrograms() ?? []) ProgramChoices.Add(new ProgramChoice(program, program.Name));
        OnPropertyChanged(nameof(SelectedProgram));
    }

    /// <summary>The step index a flight of this mission starts at: the first step of a stop not done yet.</summary>
    private static int FirstStepToFly(MissionDefinition definition, IReadOnlyList<MissionStep> steps)
    {
        var index = steps.ToList().FindIndex(s => !definition.StepDone(s.StopIndex, s.EventIndex));
        return index < 0 ? steps.Count : index;
    }
}

/// <summary>A program in the Mission pane's picker, or none.</summary>
/// <summary>A mission this one may need first, with a tick.</summary>
public sealed class NeedChoice(long id, string title, string stateText, bool isChecked, Action<long, bool> toggled) : ObservableObject
{
    private bool _isChecked = isChecked;

    public long Id { get; } = id;
    public string Title { get; } = title;
    public string StateText { get; } = stateText;

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (!SetProperty(ref _isChecked, value)) return;
            toggled(Id, value);
        }
    }
}

public sealed record ProgramChoice(MissionProgram? Program, string Text)
{
    public long? Id => Program?.Id;
    public override string ToString() => Text;
}
