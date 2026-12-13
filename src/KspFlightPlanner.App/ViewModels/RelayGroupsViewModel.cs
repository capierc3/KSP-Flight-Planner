using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using KRPC.Client;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>One member's line in a group: its name, where it sits and drifts, its plane, and its fuel.</summary>
public sealed record RelayMemberRow(string Id, string Name, string Detail, string Fuel, bool NoFuel, bool Missing, bool NotRelay);

/// <summary>A ring <i>Find relays in a matching orbit</i> suggests.</summary>
public sealed record RelaySuggestionRow(IReadOnlyList<RelayCraftInfo> Craft, string Summary, IReadOnlyList<RelayMemberRow> Members);

/// <summary>A check on the planned ring, with its tick or cross.</summary>
public sealed record RelayCheckRow(string Text, bool Ok, string Detail)
{
    public string Mark => Ok ? "✓" : "✗";
}

/// <summary>A choice in a drop-down: what's stored, and what's shown.</summary>
public sealed record RelayChoice(string Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A relay of a job in the game: its name, state and note.</summary>
public sealed record RelayJobMemberRow(string Name, string State, string Note, bool Bad);

/// <summary>One member's line in the plan: where it goes, what it costs, and the player's decision for it.</summary>
public sealed class RelayPlanRow(RelayMemberPlan plan, Action<string, string> decide) : ObservableObject
{
    public static readonly IReadOnlyList<RelayChoice> DecisionChoices =
    [
        new(nameof(RelayDecision.Move), "Move to its slot"),
        new(nameof(RelayDecision.LockInPlace), "Lock where it sits"),
        new(nameof(RelayDecision.LeaveOut), "Leave out"),
    ];

    public RelayMemberPlan Plan { get; } = plan;
    public string Name => Plan.Name;

    public RelayChoice Decision
    {
        get => DecisionChoices.First(c => c.Value == Plan.Decision.ToString());
        set { if (value is not null && value.Value != Plan.Decision.ToString()) decide(Plan.Id, value.Value); }
    }

    public string Detail => Plan.Decision switch
    {
        RelayDecision.LeaveOut => "",
        RelayDecision.LockInPlace => $"stays at {Plan.SlotDeg:0.0}° · Δv {Dv(Plan.DeltaV)} of {Dv(Plan.AvailableDv)}",
        _ => $"to {Plan.SlotDeg:0.0}° ({Plan.MoveDeg:+0.0;−0.0}°) · Δv {Dv(Plan.DeltaV)} of {Dv(Plan.AvailableDv)} · {Plan.Burns.Count} burn{(Plan.Burns.Count == 1 ? "" : "s")}",
    };

    public string Note => Plan.Note + (Plan.IsShort && Plan.Decision == RelayDecision.Move && Plan.CanLockInPlace ? " · it can be locked where it sits" : "");
    public bool IsShort => Plan.IsShort && Plan.Decision != RelayDecision.LeaveOut;

    private static string Dv(double v) => v < 10 ? $"{v:0.00} m/s" : $"{v:0} m/s";
}

/// <summary>
/// A relay group round the picked body: its members as they are now, the plan for spacing them (the orbit, checks, each
/// member's move and decision), the job in the game, and <i>Space in background</i>. Kept between reads so the boxes being
/// typed in aren't swept away.
/// </summary>
public sealed class RelayGroupRow : ObservableObject
{
    private readonly RelayGroupsViewModel _owner;
    private string _name;
    private string _summary = "";
    private IReadOnlyList<RelayMemberRow> _members = [];
    private string _targetText = "";
    private IReadOnlyList<RelayCheckRow> _checks = [];
    private IReadOnlyList<RelayPlanRow> _planRows = [];
    private string _planSummary = "";
    private string _spaceHint = "";
    private bool _canSpace;
    private string _jobText = "";
    private IReadOnlyList<RelayJobMemberRow> _jobMembers = [];
    private bool _hasJob;
    private IReadOnlyList<SavedConstellation> _constellations = [];
    private string _altitudeText = "";
    private string _timeLimitText = "";
    private string _ringTurnText = "";

    public RelayGroupRow(RelayGroup group, RelayGroupsViewModel owner)
    {
        Group = group;
        _owner = owner;
        _name = group.Name;
        LoadFormationText();
    }

    public RelayGroup Group { get; private set; }

    internal void Replace(RelayGroup group)
    {
        var formationChanged = group.Formation != Group.Formation;
        Group = group;
        if (_name != group.Name) { _name = group.Name; OnPropertyChanged(nameof(Name)); }
        if (formationChanged) LoadFormationText();
    }

    private void LoadFormationText()
    {
        var f = Group.Formation;
        _altitudeText = f.AltitudeM is { } a ? (a / 1000).ToString("0.###", CultureInfo.CurrentCulture) : "";
        _timeLimitText = f.TimeLimitDays.ToString("0.##", CultureInfo.CurrentCulture);
        _ringTurnText = f.RingTurnDeg is { } t ? t.ToString("0.#", CultureInfo.CurrentCulture) : "";
        foreach (var n in new[] { nameof(AltitudeText), nameof(TimeLimitText), nameof(RingTurnText), nameof(OrbitChoice), nameof(Constellation), nameof(IsSetAltitude), nameof(IsConstellation) })
            OnPropertyChanged(n);
    }

    /// <summary>Editable: saved when the box loses focus.</summary>
    public string Name
    {
        get => _name;
        set
        {
            var trimmed = value.Trim();
            if (trimmed.Length == 0 || !SetProperty(ref _name, trimmed)) return;
            _owner.Save(this, Group with { Name = trimmed });
        }
    }

    public string Summary { get => _summary; set => SetProperty(ref _summary, value); }
    public IReadOnlyList<RelayMemberRow> Members { get => _members; set => SetProperty(ref _members, value); }

    // ---------------- The formation ----------------

    public static readonly IReadOnlyList<RelayChoice> OrbitChoices =
    [
        new(nameof(RelayOrbitChoice.WhereTheyAre), "Where they are"),
        new(nameof(RelayOrbitChoice.Synchronous), "Synchronous"),
        new(nameof(RelayOrbitChoice.SemiSynchronous), "Semi-synchronous"),
        new(nameof(RelayOrbitChoice.SetAltitude), "Set altitude"),
        new(nameof(RelayOrbitChoice.Constellation), "A saved constellation"),
    ];

    public RelayChoice OrbitChoice
    {
        get => OrbitChoices.FirstOrDefault(c => c.Value == Group.Formation.OrbitChoice) ?? OrbitChoices[0];
        set
        {
            if (value is null || value.Value == Group.Formation.OrbitChoice) return;
            _owner.SaveFormation(this, Group.Formation with { OrbitChoice = value.Value });
            OnPropertyChanged(nameof(IsSetAltitude));
            OnPropertyChanged(nameof(IsConstellation));
        }
    }

    public bool IsSetAltitude => Group.Formation.OrbitChoice == nameof(RelayOrbitChoice.SetAltitude);
    public bool IsConstellation => Group.Formation.OrbitChoice == nameof(RelayOrbitChoice.Constellation);

    /// <summary>Altitude in km for a set altitude; saved when the box loses focus.</summary>
    public string AltitudeText
    {
        get => _altitudeText;
        set
        {
            if (!SetProperty(ref _altitudeText, value)) return;
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out var km) && km > 0)
                _owner.SaveFormation(this, Group.Formation with { AltitudeM = km * 1000 });
        }
    }

    /// <summary>The saved constellations round this body, to follow one's altitude.</summary>
    public IReadOnlyList<SavedConstellation> Constellations { get => _constellations; set { if (SetProperty(ref _constellations, value)) OnPropertyChanged(nameof(Constellation)); } }

    public SavedConstellation? Constellation
    {
        get => Constellations.FirstOrDefault(c => c.Id == Group.Formation.ConstellationId);
        set
        {
            if (value is null || value.Id == Group.Formation.ConstellationId) return;
            _owner.SaveFormation(this, Group.Formation with { ConstellationId = value.Id });
        }
    }

    /// <summary>Days the job may take; saved when the box loses focus.</summary>
    public string TimeLimitText
    {
        get => _timeLimitText;
        set
        {
            if (!SetProperty(ref _timeLimitText, value)) return;
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out var days) && days > 0)
                _owner.SaveFormation(this, Group.Formation with { TimeLimitDays = days });
        }
    }

    /// <summary>Slot 0's angle by hand (degrees); empty to let the planner turn the ring for the fuel.</summary>
    public string RingTurnText
    {
        get => _ringTurnText;
        set
        {
            if (!SetProperty(ref _ringTurnText, value)) return;
            if (string.IsNullOrWhiteSpace(value)) _owner.SaveFormation(this, Group.Formation with { RingTurnDeg = null });
            else if (double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out var deg))
                _owner.SaveFormation(this, Group.Formation with { RingTurnDeg = RelayRing.Wrap360(deg) });
        }
    }

    // ---------------- The plan ----------------

    /// <summary>The ring the choice gives ("2,863 km, period 5h 59m"), or why it can't be used.</summary>
    public string TargetText { get => _targetText; set => SetProperty(ref _targetText, value); }

    public IReadOnlyList<RelayCheckRow> Checks { get => _checks; set => SetProperty(ref _checks, value); }
    public IReadOnlyList<RelayPlanRow> PlanRows { get => _planRows; set { if (SetProperty(ref _planRows, value)) OnPropertyChanged(nameof(HasPlan)); } }
    public bool HasPlan => PlanRows.Count > 0;
    public string PlanSummary { get => _planSummary; set => SetProperty(ref _planSummary, value); }

    /// <summary>The plan as last worked out (sent as it is when <i>Space in background</i> is pressed, after a fresh read).</summary>
    internal RelayPlan? Plan { get; set; }

    public bool CanSpace { get => _canSpace; set => SetProperty(ref _canSpace, value); }

    /// <summary>What <i>Space in background</i> will do, or what it's waiting for.</summary>
    public string SpaceHint { get => _spaceHint; set => SetProperty(ref _spaceHint, value); }

    // ---------------- The job in the game ----------------

    public bool HasJob { get => _hasJob; set => SetProperty(ref _hasJob, value); }
    public string JobText { get => _jobText; set => SetProperty(ref _jobText, value); }
    public IReadOnlyList<RelayJobMemberRow> JobMembers { get => _jobMembers; set => SetProperty(ref _jobMembers, value); }
}

/// <summary>
/// Tools › Relay groups (docs/RELAY-KEEPING.md): relay groups round a body, kept per save, read from the game over the live
/// link; finding and picking them; planning their spacing (the orbit, checks, each member's move, the short ones'
/// decisions); and <i>Space in background</i>, which hands the plan to a Traffic Controller in the game, who flies the trips
/// and locks the ring.
/// </summary>
public sealed class RelayGroupsViewModel : ObservableObject
{
    private readonly RelayGroupRepository _repo;
    private readonly ConstellationRepository _constellations;
    private readonly SaveSync _sync;
    private readonly KspLink _link;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<long, RelayGroupRow> _rows = [];
    private string _body = "Kerbin";
    private IReadOnlyList<RelayCraftInfo> _craft = [];
    private IReadOnlyList<RelaySpacingJob> _jobs = [];
    private string? _controller; // null: not known (no link, or an older add-on)
    private IReadOnlyList<RelayGroupRow> _groups = [];
    private IReadOnlyList<RelaySuggestionRow> _suggestions = [];
    private IReadOnlyList<RelayPickRow> _picks = [];
    private RelayGroup? _editing;
    private bool _picking;
    private bool _reading;
    private bool _sending;
    private string _status = "";
    private string _gameNote = "";

    public RelayGroupsViewModel(RelayGroupRepository repo, ConstellationRepository constellations, SaveSync sync, KspLink link)
    {
        _repo = repo;
        // A group named in the fleet list (or changed here) shows here once the change is done.
        repo.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(Rebuild);
        _constellations = constellations;
        _sync = sync;
        _link = link;
        ReadGameCommand = new RelayCommand(() => _ = ReadGameAsync(), () => _link.IsConnected && !_reading);
        FindCommand = new RelayCommand(Find, () => _craft.Count > 0);
        PickCommand = new RelayCommand(() => StartPicking(null), () => _craft.Count > 0);
        SavePickCommand = new RelayCommand(SavePick, () => _picks.Count(p => p.IsTicked) >= (_editing is null ? 2 : 1));
        CancelPickCommand = new RelayCommand(StopPicking);
        MakeSuggestionCommand = new RelayCommand<RelaySuggestionRow>(MakeSuggestion);
        DismissSuggestionCommand = new RelayCommand<RelaySuggestionRow>(s => Suggestions = Suggestions.Where(x => x != s).ToList());
        EditGroupCommand = new RelayCommand<RelayGroupRow>(g => StartPicking(g.Group), _ => _craft.Count > 0);
        DeleteGroupCommand = new RelayCommand<RelayGroupRow>(DeleteGroup);
        RemoveMemberCommand = new RelayCommand<RelayMemberRow>(RemoveMember);
        SpaceCommand = new RelayCommand<RelayGroupRow>(g => _ = SpaceAsync(g), g => g.CanSpace && !_sending);
        CancelJobCommand = new RelayCommand<RelayGroupRow>(g => _ = CancelJobAsync(g), g => g.HasJob && _link.IsConnected && !_sending);

        Bodies = sync.StockBodies().Values.Where(b => b.ParentId is not null).OrderBy(b => b.Name == "Kerbin" ? 0 : 1).ThenBy(b => b.Name).Select(b => b.Name).ToList();
        sync.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SaveSync.Save)) { _rows.Clear(); Rebuild(); } };
        link.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(KspLink.State)) return;
            if (_link.IsConnected) _ = ReadGameAsync();
            else Rebuild();
        };
        // The craft move: read again now and then while linked (a few small calls).
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _timer.Tick += (_, _) => { if (_link.IsConnected && !_picking && !_sending) _ = ReadGameAsync(); };
        _timer.Start();
        Rebuild();
        if (_link.IsConnected) _ = ReadGameAsync();
    }

    public IReadOnlyList<string> Bodies { get; }

    public string Body
    {
        get => _body;
        set
        {
            if (!SetProperty(ref _body, value)) return;
            _craft = [];
            _controller = null;
            Suggestions = [];
            StopPicking();
            Status = "";
            Rebuild();
            if (_link.IsConnected) _ = ReadGameAsync();
        }
    }

    public IReadOnlyList<RelayGroupRow> Groups
    {
        get => _groups;
        private set { if (SetProperty(ref _groups, value)) OnPropertyChanged(nameof(HasNoGroups)); }
    }

    public bool HasNoGroups => Groups.Count == 0;

    public IReadOnlyList<RelaySuggestionRow> Suggestions
    {
        get => _suggestions;
        private set { if (SetProperty(ref _suggestions, value)) OnPropertyChanged(nameof(HasSuggestions)); }
    }

    public bool HasSuggestions => Suggestions.Count > 0;

    public IReadOnlyList<RelayPickRow> Picks { get => _picks; private set => SetProperty(ref _picks, value); }

    public bool IsPicking
    {
        get => _picking;
        private set { if (SetProperty(ref _picking, value)) OnPropertyChanged(nameof(PickTitle)); }
    }

    public string PickTitle => _editing is { } g ? $"Members of {g.Name}" : $"Pick relays round {Body} (two or more, in one plane)";

    public string SavePickText => _editing is null ? "Make group" : "Save members";

    /// <summary>What the last button did.</summary>
    public string Status { get => _status; private set { if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(HasStatus)); } }

    public bool HasStatus => Status.Length > 0;

    /// <summary>Where the readings come from: the live game, or why there are none.</summary>
    public string GameNote { get => _gameNote; private set => SetProperty(ref _gameNote, value); }

    public RelayCommand ReadGameCommand { get; }
    public RelayCommand FindCommand { get; }
    public RelayCommand PickCommand { get; }
    public RelayCommand SavePickCommand { get; }
    public RelayCommand CancelPickCommand { get; }
    public RelayCommand<RelaySuggestionRow> MakeSuggestionCommand { get; }
    public RelayCommand<RelaySuggestionRow> DismissSuggestionCommand { get; }
    public RelayCommand<RelayGroupRow> EditGroupCommand { get; }
    public RelayCommand<RelayGroupRow> DeleteGroupCommand { get; }
    public RelayCommand<RelayMemberRow> RemoveMemberCommand { get; }
    public RelayCommand<RelayGroupRow> SpaceCommand { get; }
    public RelayCommand<RelayGroupRow> CancelJobCommand { get; }

    // ---------------- Reading the game ----------------

    private async Task ReadGameAsync()
    {
        if (_reading) return;
        _reading = true;
        var body = Body;
        try
        {
            var craft = await _link.RelayCraftAsync(body);
            if (body != Body) return; // the player picked another body meanwhile
            _craft = craft;
            var ut = craft.Count > 0 ? craft[0].Ut : _sync.Now ?? 0;
            GameNote = $"Read from the game at {GameCalendar.Kerbin.FormatDate(ut)}: {craft.Count} craft in orbit round {body}, {craft.Count(c => c.IsRelay)} with a relay antenna.";
            try
            {
                if (_link.AddOnsRunHere) _jobs = await _link.SpacingJobsAsync(); // elsewhere it lists none: keep the last
                _controller = await _link.SpacingControllerAsync(body);
            }
            catch (RPCException)
            {
                _jobs = [];
                _controller = null;
            }
        }
        catch (RPCException e)
        {
            _craft = [];
            GameNote = e.Message.Contains("RelayCraft", StringComparison.Ordinal) || e.Message.Contains("procedure", StringComparison.OrdinalIgnoreCase)
                ? "The planner's add-on in the game is older than this pane: install the new one (build the add-on with -p:Install=true) and restart KSP."
                : "The game couldn't list the craft: " + e.Message;
        }
        catch (Exception e)
        {
            _craft = [];
            GameNote = "Couldn't read the game: " + e.Message;
        }
        finally
        {
            _reading = false;
        }
        Rebuild();
    }

    // ---------------- Building the rows ----------------

    private void Rebuild()
    {
        if (!_link.IsConnected)
        {
            _craft = [];
            _jobs = [];
            _controller = null;
            GameNote = "Connect to KSP (KSP › Connect) to read where the relays are and what fuel they have. Groups are kept per save.";
        }
        var bodies = _sync.StockBodies();
        if (!bodies.TryGetValue(Body, out var body)) return;
        var ut = _craft.Count > 0 ? _craft[0].Ut : _sync.Now ?? 0;
        var constellations = _constellations.GetAll().Where(c => c.BodyName == Body).ToList();
        var groups = _repo.GetAll().Where(g => g.BodyName == Body).ToList();
        foreach (var id in _rows.Keys.Where(id => groups.All(g => g.Id != id)).ToList()) _rows.Remove(id);
        Groups = groups.Select(g =>
        {
            if (!_rows.TryGetValue(g.Id, out var row)) _rows[g.Id] = row = new RelayGroupRow(g, this);
            else row.Replace(g);
            var reading = RelayRing.Read(g, _craft, body.Mu, body.EquatorialRadiusM, ut, GameCalendar.Kerbin.SecondsPerDay);
            row.Summary = Summary(reading, g.BodyName);
            row.Members = Rows(reading);
            row.Constellations = constellations;
            UpdatePlan(row, body, ut);
            UpdateJob(row);
            return row;
        }).ToList();
        if (IsPicking) RefreshPickRules();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Works the group's plan out again from what the game last reported, and says whether it can be sent.</summary>
    private void UpdatePlan(RelayGroupRow row, CelestialBody body, double ut)
    {
        var g = row.Group;
        var f = g.Formation;
        var members = g.MemberIds.Select(id => _craft.FirstOrDefault(c => c.Id == id)).OfType<RelayCraftInfo>().ToList();
        row.Plan = null;
        if (_craft.Count == 0 || members.Count == 0)
        {
            row.TargetText = _craft.Count == 0 ? "" : "None of its members are in orbit round " + Body + " now.";
            row.Checks = [];
            row.PlanRows = [];
            row.PlanSummary = "";
            row.CanSpace = false;
            row.SpaceHint = _link.IsConnected ? "Nothing to plan." : "Connect to KSP to plan the spacing.";
            return;
        }
        var decisions = g.MemberIds.ToDictionary(id => id, id => f.Decisions.TryGetValue(id, out var d) && Enum.TryParse<RelayDecision>(d, out var dec) ? dec : RelayDecision.Move);
        var choice = Enum.TryParse<RelayOrbitChoice>(f.OrbitChoice, out var c) ? c : RelayOrbitChoice.WhereTheyAre;
        double? given = choice switch
        {
            RelayOrbitChoice.SetAltitude => f.AltitudeM,
            RelayOrbitChoice.Constellation => row.Constellations.FirstOrDefault(x => x.Id == f.ConstellationId)?.AltitudeM,
            _ => null,
        };
        var included = members.Where(m => decisions[m.Id] != RelayDecision.LeaveOut).ToList();
        var (altitude, why) = RelayPlanner.TargetAltitude(choice, body, included.Count > 0 ? included : members, given);
        if (altitude is not { } alt)
        {
            row.TargetText = choice switch
            {
                RelayOrbitChoice.SetAltitude when given is null => "Type the altitude for the ring.",
                RelayOrbitChoice.Constellation when given is null => row.Constellations.Count == 0 ? $"No saved constellations round {Body}: save one in Resonant Orbits." : "Pick a constellation.",
                _ => $"Can't use this orbit: {why}.",
            };
            row.Checks = [];
            row.PlanRows = [];
            row.PlanSummary = "";
            row.CanSpace = false;
            row.SpaceHint = "Choose an orbit the ring can use.";
            return;
        }
        var plan = RelayPlanner.Plan(new RelayPlanRequest(members, alt, ut)
        {
            Decisions = decisions,
            TimeLimitS = f.TimeLimitDays * GameCalendar.Kerbin.SecondsPerDay,
            RingTurnDeg = f.RingTurnDeg,
        }, body);
        row.Plan = plan;
        row.TargetText = $"Ring at {Km(plan.TargetAltitudeM)} · period {GameCalendar.Kerbin.FormatDuration(plan.PeriodS)} · {plan.SlotCount} slots {360.0 / Math.Max(1, plan.SlotCount):0.#}° apart" +
                         (f.RingTurnDeg is null ? $" · ring turned to {plan.RingTurnDeg:0.0}° for the fuel" : "");
        row.Checks = plan.Checks.Select(k => new RelayCheckRow(k.Text, k.Ok, k.Detail)).ToList();
        row.PlanRows = plan.Members.Select(m => new RelayPlanRow(m, (id, decision) => Decide(row, id, decision))).ToList();
        var moving = plan.Members.Where(m => m.Decision != RelayDecision.LeaveOut).ToList();
        row.PlanSummary = moving.Count == 0 ? "" :
            $"Δv {moving.Sum(m => m.DeltaV):0.0} m/s in all · done by {GameCalendar.Kerbin.FormatDate(plan.DoneUt)} (in {GameCalendar.Kerbin.FormatDuration(plan.DoneUt - ut)})";

        var missing = g.MemberIds.Count - members.Count;
        string hint;
        if (!_link.IsConnected) hint = "Connect to KSP to send it.";
        else if (plan.Undecided.Count > 0) hint = $"Decide for {string.Join(", ", plan.Undecided.Select(m => m.Name))}: short of fuel (leave out, lock where it sits, or change the plan).";
        else if (plan.Checks.FirstOrDefault(k => !k.Ok) is { } failed) hint = $"Fix the ring first: {failed.Text.ToLowerInvariant()} ({failed.Detail}).";
        else if (!plan.IsReady) hint = "Every relay in the ring must be able to make its move.";
        else if (_controller is null) hint = "The planner's add-on in the game is older than this pane: install the new one and restart KSP.";
        else if (_controller.Length == 0) hint = $"No Traffic Controller on duty covers {Body}: put a pilot on duty in a station round it{(Body == "Kerbin" ? " or at KSC" : "")}.";
        else
            hint = (_controller == "-" ? "Sends the trips to the game (controller rules are off)." : $"Hands the job to {_controller}, who flies each relay's trip and locks the ring.") +
                   (missing > 0 ? $" {missing} member{(missing == 1 ? " isn't" : "s aren't")} in orbit round {Body} now and won't be spaced." : "") +
                   (_jobs.Any(j => j.Id == JobId(g) && j.State == "spacing") ? " It replaces the job running now." : "");
        row.SpaceHint = hint;
        row.CanSpace = _link.IsConnected && plan.IsReady && !string.IsNullOrEmpty(_controller);
    }

    /// <summary>The job in the game for this group, and whether the group has changed since.</summary>
    private void UpdateJob(RelayGroupRow row)
    {
        var job = _jobs.FirstOrDefault(j => j.Id == JobId(row.Group));
        row.HasJob = job is not null;
        if (job is null)
        {
            row.JobText = "";
            row.JobMembers = [];
            return;
        }
        var locked = job.Members.Count(m => m.State == "Locked");
        var included = row.Group.MemberIds.Where(id => !(row.Group.Formation.Decisions.TryGetValue(id, out var d) && d == nameof(RelayDecision.LeaveOut))).ToHashSet();
        var changed = !included.SetEquals(job.Members.Select(m => m.VesselId));
        row.JobText = job.State switch
        {
            "spacing" => $"Being spaced by {(job.Controller.Length > 0 ? job.Controller : "the game")} since {GameCalendar.Kerbin.FormatDate(job.StartedUt)}: {locked} of {job.Members.Count} locked.",
            "locked" => $"Spaced and locked: {locked} relays on the shared orbit, they won't drift.",
            _ => $"Needs spacing again: {job.Members.Count(m => m.State is "Failed" or "Moved" or "Gone")} of {job.Members.Count} aren't in their slots.",
        } + (changed ? " The group has changed since it was spaced: plan it again." : "");
        row.JobMembers = job.Members.Select(m => new RelayJobMemberRow(m.Name, m.State, m.Note, m.State is "Failed" or "Moved" or "Gone")).ToList();
    }

    private static string JobId(RelayGroup g) => "relaygroup-" + g.Id.ToString(CultureInfo.InvariantCulture);

    private string Summary(RelayRingReading r, string body)
    {
        if (_craft.Count == 0) return $"{r.Members.Count} members · not read from the game yet";
        if (r.InOrbit == 0) return $"{r.Members.Count} members, none in orbit round {body} now";
        return $"{r.Members.Count} members at {Km(r.AltitudeM)} average · period {GameCalendar.Kerbin.FormatDuration(r.PeriodS)}" +
               (r.Equatorial ? " · equatorial" : $" · inclination {r.InclinationDeg:0.0}°, LAN {r.LanDeg:0.0}°") +
               (r.InOrbit > 1 ? $" · worst spacing error {r.WorstSlotErrorDeg:0.0}°" : "");
    }

    private IReadOnlyList<RelayMemberRow> Rows(RelayRingReading r)
    {
        var known = _craft.ToDictionary(c => c.Id);
        return r.Members.OrderBy(m => m.Problem is null ? m.AngleDeg : 999).Select(m =>
        {
            var name = known.TryGetValue(m.Id, out var c) ? c.Name : _craft.Count == 0 ? $"craft {m.Id}" : m.Name;
            if (m.Problem is not null)
                return new RelayMemberRow(m.Id, name, _craft.Count == 0 ? "" : m.Problem, "", false, _craft.Count > 0, false);
            var parts = new List<string> { Km(m.AltitudeM) + (m.Eccentricity >= RelayRing.EccentricityMax ? $" (eccentricity {m.Eccentricity:0.000})" : "") };
            if (r.InOrbit > 1)
            {
                parts.Add($"slot {Signed(m.SlotErrorDeg, "0.0")}°" + (Math.Abs(m.SlotErrorDeg) < 0.05 ? "" : m.SlotErrorDeg > 0 ? " ahead" : " behind"));
                parts.Add($"period {Signed(m.PeriodErrorS, "0.00")} s, drifting {Signed(m.DriftDegPerDay, "0.000")}°/day");
                if (Math.Abs(m.InclinationErrorDeg) >= 0.05 || Math.Abs(m.LanErrorDeg) >= 0.05)
                    parts.Add($"plane off by {Math.Abs(m.InclinationErrorDeg):0.0}° incl." + (r.Equatorial ? "" : $", {Math.Abs(m.LanErrorDeg):0.0}° LAN"));
            }
            return new RelayMemberRow(m.Id, name, string.Join(" · ", parts), FuelText(m), m.TotalDv <= 0.005, false, !m.IsRelay);
        }).ToList();
    }

    private static string FuelText(RelayMemberReading m)
    {
        if (m.TotalDv <= 0.005) return "no fuel for corrections";
        var split = m.EngineDv > 0 && m.RcsDv > 0 ? $" (engine {m.EngineDv:0} + RCS {m.RcsDv:0.0})" : m.RcsDv > 0 ? " (RCS)" : "";
        return $"Δv {(m.TotalDv < 10 ? m.TotalDv.ToString("0.0") : m.TotalDv.ToString("0"))} m/s{split}";
    }

    // ---------------- Saving ----------------

    internal void Save(RelayGroupRow row, RelayGroup group)
    {
        _repo.Update(group);
        row.Replace(group);
        Status = "";
        // After the binding that called this has finished (a drop-down inside a row being rebuilt mustn't rebuild under itself).
        if (System.Windows.Application.Current?.Dispatcher is { } d) d.BeginInvoke(Rebuild, DispatcherPriority.Background);
        else Rebuild();
    }

    internal void SaveFormation(RelayGroupRow row, RelayFormation formation) => Save(row, row.Group with { Formation = formation });

    private void Decide(RelayGroupRow row, string craftId, string decision)
    {
        var decisions = row.Group.Formation.Decisions.Where(kv => kv.Key != craftId).ToDictionary(kv => kv.Key, kv => kv.Value);
        if (decision != nameof(RelayDecision.Move)) decisions[craftId] = decision;
        SaveFormation(row, row.Group.Formation with { Decisions = decisions });
    }

    // ---------------- Space in background ----------------

    /// <summary>
    /// Reads the game again, plans from where the relays are this moment, and hands the plan to the game: each relay's trip
    /// to its slot under the Traffic Controller, then the lock. Pressing the button is the one approval.
    /// </summary>
    private async Task SpaceAsync(RelayGroupRow row)
    {
        if (_sending) return;
        _sending = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            await ReadGameAsync();
            var fresh = _rows.GetValueOrDefault(row.Group.Id) ?? row;
            if (fresh.Plan is not { IsReady: true } plan || !fresh.CanSpace)
            {
                Status = $"{fresh.Name} wasn't sent: {fresh.SpaceHint}";
                return;
            }
            var lines = RelayPlanner.SpacingLines(plan);
            var reply = await _link.StartSpacingAsync(JobId(fresh.Group), fresh.Name, Body, lines);
            Status = reply;
        }
        catch (RPCException e)
        {
            Status = $"The game didn't take the plan: {e.Message}";
        }
        catch (Exception e)
        {
            Status = $"Couldn't send the plan: {e.Message}";
        }
        finally
        {
            _sending = false;
        }
        await ReadGameAsync();
    }

    private async Task CancelJobAsync(RelayGroupRow row)
    {
        var answer = System.Windows.MessageBox.Show($"Stop spacing {row.Name}? Trips still flying stop where they are, and its relays are no longer locked (they'll drift again).",
            "Relay groups", System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Question);
        if (answer != System.Windows.MessageBoxResult.OK) return;
        try
        {
            Status = await _link.CancelSpacingAsync(JobId(row.Group)) ? $"{row.Name}: spacing stopped." : $"{row.Name} has no job in the game.";
        }
        catch (RPCException e)
        {
            Status = "The game couldn't stop it: " + e.Message;
        }
        await ReadGameAsync();
    }

    // ---------------- Groups ----------------

    private ISet<string> Grouped() => _repo.GetAll().SelectMany(g => g.MemberIds).ToHashSet();

    private void Find()
    {
        StopPicking();
        var bodies = _sync.StockBodies();
        if (!bodies.TryGetValue(Body, out var body)) return;
        var ut = _craft.Count > 0 ? _craft[0].Ut : 0;
        Suggestions = RelayRing.Suggest(_craft, Grouped()).Select(list =>
        {
            var temp = new RelayGroup { Name = "suggested", BodyName = Body, MemberIds = list.Select(c => c.Id).ToList() };
            var reading = RelayRing.Read(temp, _craft, body.Mu, body.EquatorialRadiusM, ut, GameCalendar.Kerbin.SecondsPerDay);
            return new RelaySuggestionRow(list, Summary(reading, Body), Rows(reading));
        }).ToList();
        Status = Suggestions.Count == 0 ? $"No relays round {Body} share an orbit (and aren't in a group already)." : "";
    }

    private void MakeSuggestion(RelaySuggestionRow s)
    {
        var name = NewName();
        TakeFromOtherGroups(s.Craft.Select(c => c.Id), null);
        _repo.Add(new RelayGroup { Name = name, BodyName = Body, MemberIds = s.Craft.Select(c => c.Id).ToList() });
        Suggestions = Suggestions.Where(x => x != s).ToList();
        Status = $"{name} made with {s.Craft.Count} relays.";
        Rebuild();
    }

    private string NewName()
    {
        var names = _repo.GetAll().Select(g => g.Name).ToHashSet();
        var name = $"{Body} relays";
        for (var n = 2; names.Contains(name); n++) name = $"{Body} relays {n}";
        return name;
    }

    /// <summary>A craft is in one group at most: joining one takes it out of any other.</summary>
    private void TakeFromOtherGroups(IEnumerable<string> ids, RelayGroup? except)
    {
        var set = ids.ToHashSet();
        foreach (var g in _repo.GetAll().Where(g => g.Id != except?.Id && g.MemberIds.Any(set.Contains)))
            _repo.Update(g with { MemberIds = g.MemberIds.Where(id => !set.Contains(id)).ToList() });
    }

    private void DeleteGroup(RelayGroupRow row)
    {
        var answer = System.Windows.MessageBox.Show($"Delete {row.Name}? Its craft are untouched" + (row.HasJob ? " (its job in the game keeps running; stop it first to unlock them)." : "."),
            "Relay groups", System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Question);
        if (answer != System.Windows.MessageBoxResult.OK) return;
        _repo.Delete(row.Group.Id);
        Status = $"{row.Name} deleted.";
        Rebuild();
    }

    private void RemoveMember(RelayMemberRow member)
    {
        var group = _repo.GetAll().FirstOrDefault(g => g.MemberIds.Contains(member.Id));
        if (group is null) return;
        _repo.Update(group with { MemberIds = group.MemberIds.Where(id => id != member.Id).ToList() });
        Status = $"{member.Name} taken out of {group.Name}.";
        Rebuild();
    }

    // ---------------- Picking ----------------

    private void StartPicking(RelayGroup? group)
    {
        Suggestions = [];
        _editing = group;
        var all = _repo.GetAll();
        var radius = _sync.StockBodies().GetValueOrDefault(Body)?.EquatorialRadiusM ?? 0;
        Picks = _craft.OrderBy(c => c.Name).Select(c =>
        {
            var other = all.FirstOrDefault(g => g.MemberIds.Contains(c.Id) && g.Id != group?.Id);
            var label = $"{c.Name} · {Km(c.Orbit.SemiMajorAxisM - radius)}" + (c.IsRelay ? "" : " · no relay antenna") + (other is not null ? $" · in {other.Name}" : "");
            return new RelayPickRow(c, label, RefreshPickRules) { IsTicked = group?.MemberIds.Contains(c.Id) == true };
        }).ToList();
        IsPicking = true;
        OnPropertyChanged(nameof(PickTitle));
        OnPropertyChanged(nameof(SavePickText));
        RefreshPickRules();
    }

    /// <summary>A craft outside the ticked craft's plane can't be ticked (spacing never changes a plane), and says why.</summary>
    private void RefreshPickRules()
    {
        var ticked = Picks.Where(p => p.IsTicked).Select(p => p.Craft).ToList();
        foreach (var p in Picks)
        {
            var why = p.IsTicked ? null : RelayRing.WhyNot(p.Craft, ticked);
            p.IsEnabled = why is null;
            p.Why = why is null ? "" : "not in the plane: " + why;
        }
        CommandManager.InvalidateRequerySuggested();
    }

    private void SavePick()
    {
        var ids = Picks.Where(p => p.IsTicked).Select(p => p.Craft.Id).ToList();
        TakeFromOtherGroups(ids, _editing);
        if (_editing is { } g)
        {
            // Members the game doesn't list now (landed, gone) aren't in the pick list: they stay unless removed by hand.
            var listed = Picks.Select(p => p.Craft.Id).ToHashSet();
            var kept = g.MemberIds.Where(id => !listed.Contains(id)).Concat(ids).Distinct().ToList();
            var fresh = _repo.GetAll().FirstOrDefault(x => x.Id == g.Id) ?? g;
            _repo.Update(fresh with { MemberIds = kept });
            Status = $"{g.Name} now has {kept.Count} members.";
        }
        else
        {
            var name = NewName();
            _repo.Add(new RelayGroup { Name = name, BodyName = Body, MemberIds = ids });
            Status = $"{name} made with {ids.Count} craft.";
        }
        StopPicking();
        Rebuild();
    }

    private void StopPicking()
    {
        IsPicking = false;
        _editing = null;
        Picks = [];
    }

    private static string Km(double m) => $"{m / 1000:N0} km";

    private static string Signed(double x, string format) => (x >= 0 ? "+" : "−") + Math.Abs(x).ToString(format);
}

/// <summary>A craft to tick when picking a group's members.</summary>
public sealed class RelayPickRow(RelayCraftInfo craft, string label, Action changed) : ObservableObject
{
    private bool _ticked;
    private bool _enabled = true;
    private string _why = "";

    public RelayCraftInfo Craft { get; } = craft;
    public string Label { get; } = label;

    public bool IsTicked
    {
        get => _ticked;
        set { if (SetProperty(ref _ticked, value)) changed(); }
    }

    public bool IsEnabled { get => _enabled; set => SetProperty(ref _enabled, value); }

    /// <summary>Why it can't be ticked ("not in the plane: …"), or empty.</summary>
    public string Why { get => _why; set { if (SetProperty(ref _why, value)) OnPropertyChanged(nameof(HasWhy)); } }

    public bool HasWhy => Why.Length > 0;
}
