using System.Collections.ObjectModel;
using System.Text.Json;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A mission on the desk: program, number, name, state, how far it's got and what blocks it.</summary>
public sealed record ControlMissionRow(long Id, string Program, string Number, string Name, string State, string Progress, string? Blocked, long? ProgramId = null)
{
    public bool IsBlocked => Blocked is not null;
    public bool HasProgram => ProgramId is not null;
}

/// <summary>A program in the Programs pane with its missions; <see cref="Id"/> is null for missions in no program.</summary>
public sealed record ControlProgramRow(long? Id, string Name, string Code, IReadOnlyList<ControlMissionRow> Missions)
{
    public string Title => Code.Length > 0 && !Code.Equals(Name, StringComparison.OrdinalIgnoreCase) ? $"{Name}  ·  {Code}" : Name;

    /// <summary>"3 missions · 2 in flight", or "no missions yet".</summary>
    public string Summary
    {
        get
        {
            if (Missions.Count == 0) return "no missions yet";
            var flying = Missions.Count(m => m.State == MissionStateChoice.TextOf(MissionState.InFlight));
            var blocked = Missions.Count(m => m.IsBlocked);
            return $"{Missions.Count} mission{(Missions.Count == 1 ? "" : "s")}" + (flying > 0 ? $" · {flying} in flight" : "") + (blocked > 0 ? $" · {blocked} blocked" : "");
        }
    }
}

/// <summary>Standing work the add-on flies or watches: a background trip, relay keeping, survey or science duty.</summary>
public sealed class OperationRow(string kind, string name, string state, string detail, Func<Task>? stop = null, string stopText = "Stop")
    : ObservableObject
{
    private string _nextIn = "";

    /// <summary>A trip's next burn, as a game time; null when it has none (finished, waiting, other work).</summary>
    public double? NextUt { get; init; }

    /// <summary>Sorts the Next burn column by time, the ones with none last.</summary>
    public double NextSort => NextUt ?? double.MaxValue;

    /// <summary>"Y1, D249 3:51:09" for the next burn.</summary>
    public string NextWhen => NextUt is { } ut ? GameCalendar.Kerbin.FormatDate(ut) : "";

    /// <summary>"T−2d 3h 10m", ticking.</summary>
    public string NextIn { get => _nextIn; private set => SetProperty(ref _nextIn, value); }

    public bool IsFinished => State == "done";

    public void Tick(double now)
    {
        if (NextUt is not { } ut) return;
        var wait = ut - now;
        NextIn = wait <= 0 ? "due" : "T−" + (wait < 60 ? $"{wait:0} s" : GameCalendar.Kerbin.FormatDuration(wait));
    }

    /// <summary>Who to stop: the trip's craft, or the relay job's id (kept so a saved row can be stopped once connected).</summary>
    public string? StopKey { get; init; }
    /// <summary>"Stop", or "Clear" for a finished trip (taking it off the add-on's list).</summary>
    public string StopText { get; } = stopText;
    public string Kind { get; } = kind;
    public string Name { get; } = name;
    public string State { get; } = state;
    public string Detail { get; } = detail;
    public Func<Task>? Stop { get; } = stop;
    public bool CanStop => Stop is not null;
}

/// <summary>A line of Coming up: "Year 2, Day 14  T−3d 2h  Relays · Carrier: Escape"; the countdown ticks.</summary>
public sealed class UpcomingRow(double ut, string when, string kind, string title) : ObservableObject
{
    private string _countdown = "";

    public double Ut { get; } = ut;
    public string When { get; } = when;
    public string Kind { get; } = kind;
    public string Title { get; } = title;
    public string Countdown { get => _countdown; private set => SetProperty(ref _countdown, value); }

    public void Tick(double now)
    {
        var wait = Ut - now;
        Countdown = wait <= 0 ? "now" : "T−" + (wait < 60 ? $"{wait:0} s" : GameCalendar.Kerbin.FormatDuration(wait));
    }
}

/// <summary>An alert in the Overview. <paramref name="Clear"/> clears it where it comes from; null: the planner remembers its words.</summary>
public sealed record ControlAlertRow(string Text, bool CanClear, Action? Clear);

/// <summary>
/// Mission Control's Overview document and Programs pane (docs/UI-OVERHAUL.md phase 5): programs and their missions,
/// operations, what's coming up and alerts. It sends you elsewhere to edit; nothing is changed here but stopping
/// an operation.
/// </summary>
public sealed class MissionControlViewModel : ObservableObject
{
    private readonly MissionRepository _missions;
    private readonly SettingsRepository _settings;
    private readonly SaveSync _sync;
    private readonly KspLink _link;
    private readonly FlightViewModel _flight;
    private readonly TransferWindowsViewModel _windows;
    private string _operationsNote = "";
    private bool _refreshingOps;
    private IReadOnlyList<(string Title, double Ut)> _alarms = [];

    /// <summary>How often the add-on is asked again while connected.</summary>
    private static readonly TimeSpan OperationsEvery = TimeSpan.FromSeconds(15);

    public MissionControlViewModel(MissionRepository missions, SettingsRepository settings, SaveSync sync, KspLink link, FlightViewModel flight,
        TransferWindowsViewModel windows, MissionBuilderViewModel mission)
    {
        _missions = missions;
        _settings = settings;
        _sync = sync;
        _link = link;
        _flight = flight;
        _windows = windows;
        _mission = mission;
        RefreshCommand = new RelayCommand(Refresh);
        ClearAlertCommand = new RelayCommand<ControlAlertRow>(a => Clear([a]));
        ClearAlertsCommand = new RelayCommand(() => Clear(Alerts));
        ShowClearedAlertsCommand = new RelayCommand(() =>
        {
            _settings.SaveSnapshot(ClearedKey, null);
            Refresh();
        });
        RefreshOperationsCommand = new RelayCommand(() => _ = RefreshOperationsAsync(), () => _link.IsConnected && !_refreshingOps);
        StopOperationCommand = new RelayCommand<OperationRow>(o => _ = StopAsync(o!), o => o is { CanStop: true } && _link.IsConnected);
        ClearFinishedCommand = new RelayCommand(() => _ = ClearFinishedAsync(),
            () => _link.IsConnected && !_refreshingOps && Operations.Any(o => o is { Kind: "Trip", State: "done" or "stopped" }));
        OpenMissionCommand = new RelayCommand<ControlMissionRow>(r => { if (r is not null) OpenRequested?.Invoke(r.Id); }, r => r is not null);

        // The list is rebuilt one item at a time, and a new program changes only the tree: refresh once, after either settles.
        mission.SavedMissions.CollectionChanged += (_, _) => RefreshSoon();
        mission.MissionTree.CollectionChanged += (_, _) => RefreshSoon();
        flight.Flights.CollectionChanged += (_, _) => Refresh();
        windows.Rows.CollectionChanged += (_, _) => RefreshUpcoming();
        sync.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SaveSync.Save)) Refresh(); };
        link.PropertyChanged += (_, e) =>
        {
            // Leaving the VAB/SPH: read again straight away rather than at the next 15 s tick.
            if (e.PropertyName == nameof(KspLink.AddOnsRunHere) && _link.IsConnected) { _ = RefreshOperationsAsync(); return; }
            if (e.PropertyName != nameof(KspLink.IsConnected)) return;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            if (_link.IsConnected) _ = RefreshOperationsAsync();
            else LoadSnapshot();
        };
        sync.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SaveSync.SaveName) && !_link.IsConnected) LoadSnapshot(); };
        LoadSnapshot();
        Refresh();

        // Countdowns tick with the game clock; operations and KSP's alarms are read again every 15 s while connected.
        var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        tick.Tick += (_, _) =>
        {
            if (_sync.Now is not { } now) return;
            foreach (var row in Upcoming) row.Tick(now);
            foreach (var row in Operations) row.Tick(now);
        };
        tick.Start();
        var ask = new System.Windows.Threading.DispatcherTimer { Interval = OperationsEvery };
        ask.Tick += (_, _) => { if (_link.IsConnected) _ = RefreshOperationsAsync(); };
        ask.Start();
    }

    /// <summary>Open a mission in Mission Planning (the main window does it).</summary>
    public event Action<long>? OpenRequested;

    /// <summary>A program heading was clicked: show its report (the program's id).</summary>
    public event Action<long>? OpenProgramRequested;

    public void OpenProgram(long programId) => OpenProgramRequested?.Invoke(programId);

    public ObservableCollection<ControlMissionRow> Missions { get; } = [];

    /// <summary>Every program, missions or not, then missions in no program: the Programs pane.</summary>
    public ObservableCollection<ControlProgramRow> Programs { get; } = [];
    public ObservableCollection<OperationRow> Operations { get; } = [];
    public ObservableCollection<UpcomingRow> Upcoming { get; } = [];
    public ObservableCollection<ControlAlertRow> Alerts { get; } = [];

    public bool HasAlerts => Alerts.Count > 0 || ClearedAlerts > 0;
    public bool CanClearAlerts => Alerts.Any(a => a.CanClear);

    /// <summary>How many missions' alerts still hold but were cleared; they can be shown again.</summary>
    public int ClearedAlerts { get; private set; }
    public bool HasClearedAlerts => ClearedAlerts > 0;
    public string ClearedAlertsText => $"Show cleared ({ClearedAlerts})";
    public RelayCommand<ControlAlertRow> ClearAlertCommand { get; }
    public RelayCommand ClearAlertsCommand { get; }
    public RelayCommand ShowClearedAlertsCommand { get; }

    private const string ClearedKey = "alerts.cleared";

    private HashSet<string> LoadCleared()
    {
        try { return _settings.LoadSnapshot(ClearedKey) is { } json ? System.Text.Json.JsonSerializer.Deserialize<HashSet<string>>(json) ?? [] : []; }
        catch (System.Text.Json.JsonException) { return []; }
    }

    private void Clear(IEnumerable<ControlAlertRow> rows)
    {
        var cleared = LoadCleared();
        foreach (var row in rows.Where(r => r.CanClear).ToList())
            if (row.Clear is { } clear) clear();
            else cleared.Add(row.Text);
        _settings.SaveSnapshot(ClearedKey, System.Text.Json.JsonSerializer.Serialize(cleared));
        Refresh();
    }

    /// <summary>Alerts from elsewhere, shown first: automations that need the player (docs/DISPATCHER.md).</summary>
    public Func<IEnumerable<ControlAlertRow>> MoreAlerts { get; set; } = () => [];
    public bool HasNoMissions => Missions.Count == 0;
    public bool HasNoPrograms => Programs.Count == 0;

    /// <summary>"Not connected…", "3 running" or what went wrong reading them.</summary>
    public string OperationsNote => _operationsNote;

    public RelayCommand RefreshCommand { get; }
    public RelayCommand RefreshOperationsCommand { get; }

    /// <summary>Takes every finished and stopped trip off the add-on's list at once (the Traffic panel's Clear button).</summary>
    public RelayCommand ClearFinishedCommand { get; }
    public RelayCommand<OperationRow> StopOperationCommand { get; }
    public RelayCommand<ControlMissionRow> OpenMissionCommand { get; }

    private bool _refreshQueued;

    private void RefreshSoon()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() => { _refreshQueued = false; Refresh(); },
            System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Programs, missions, coming up and alerts from what the app already has (operations need the add-on).</summary>
    public void Refresh()
    {
        var all = _missions.GetAll();
        var programList = _missions.GetPrograms();
        var programs = programList.ToDictionary(p => p.Id, p => p.Name);
        var infos = all.ToDictionary(m => m.Id, m => new MissionNeedInfo(m.Id, m.Info.Number ?? m.Name, m.Info.State));
        var order = new[] { MissionState.InFlight, MissionState.Ready, MissionState.Draft, MissionState.Done, MissionState.Failed };

        Missions.Clear();
        foreach (var m in all.OrderBy(m => m.Info.ProgramId is { } p && programs.ContainsKey(p) ? programs[p] : "\uffff", StringComparer.CurrentCulture)
                     .ThenBy(m => Array.IndexOf(order, m.Info.State)).ThenBy(m => m.Info.Number ?? m.Name, StringComparer.CurrentCulture))
        {
            var steps = m.Definition.Stops.Count - 1;
            var done = m.Definition.Stops.Skip(1).Count(s => s.Done is not null);
            var progress = m.Info.IsRecord ? "record" : steps <= 0 ? "" : $"{done}/{steps} steps";
            var blocked = m.Info.State is MissionState.Done or MissionState.Failed ? null : MissionNeeds.Unmet(m.Info.Needs, infos);
            Missions.Add(new ControlMissionRow(m.Id, m.Info.ProgramId is { } pid && programs.TryGetValue(pid, out var pn) ? pn : "No program",
                m.Info.Number ?? "", m.Name, MissionStateChoice.TextOf(m.Info.State), progress, blocked,
                m.Info.ProgramId is { } programId && programs.ContainsKey(programId) ? programId : null));
        }

        Programs.Clear();
        foreach (var program in programList.OrderBy(p => p.SortOrder).ThenBy(p => p.Name, StringComparer.CurrentCulture))
            Programs.Add(new ControlProgramRow(program.Id, program.Name, program.Code, Missions.Where(m => m.ProgramId == program.Id).ToList()));
        var loose = Missions.Where(m => m.ProgramId is null).ToList();
        if (loose.Count > 0) Programs.Add(new ControlProgramRow(null, "No program", "", loose));

        var save = _sync.Save;

        var inSave = save?.Vessels.Select(v => v.Id).ToHashSet() ?? [];
        // A craft docked in a station, or that has come off one, is there under another id.
        inSave.UnionWith(all.SelectMany(m => m.Definition.AllVessels).Select(v => v.SaveVesselId).OfType<string>().Where(id => _sync.FindVessel(id) is not null));
        var flying = _flight.Flights.Where(f => f.MissionId is not null).Select(f => f.MissionId!.Value).ToHashSet();
        // A mission in flight with no flight: Fly mode is given one (and follows its Traffic Control trip, if any).
        if (all.Any(m => m.Info is { State: MissionState.InFlight, IsRecord: false } && !flying.Contains(m.Id))) FollowSoon();
        var alertMissions = all.Select(m => new AlertMission(m.Info.Number ?? m.Name, m.Info.State,
            m.Definition.AllVessels.Select(v => v.SaveVesselId).OfType<string>().ToList(),
            MissionNeeds.Unmet(m.Info.Needs, infos), flying.Contains(m.Id)));
        Alerts.Clear();
        foreach (var a in MoreAlerts()) Alerts.Add(a);
        var cleared = LoadCleared();
        ClearedAlerts = 0;
        foreach (var text in MissionControlBoard.Alerts(alertMissions, inSave))
            if (cleared.Contains(text)) ClearedAlerts++;
            else Alerts.Add(new ControlAlertRow(text, true, null));

        RefreshUpcoming();
        foreach (var name in new[] { nameof(HasAlerts), nameof(CanClearAlerts), nameof(HasClearedAlerts), nameof(ClearedAlertsText), nameof(HasNoPrograms), nameof(HasNoMissions) }) OnPropertyChanged(name);
    }

    private readonly MissionBuilderViewModel _mission;

    /// <summary>The Programs pane's buttons, which are Mission Planning's own.</summary>
    public RelayCommand NewProgramCommand => _mission.NewProgramCommand;
    public RelayCommand NewMissionCommand => _mission.NewMissionCommand;
    public RelayCommand ImportCommand => _mission.ImportCommand;

    private void RefreshUpcoming()
    {
        _mission.SetAlarms(_alarms);
        var now = _sync.Now ?? 0;
        var calendar = GameCalendar.Kerbin;
        Upcoming.Clear();
        var windows = _windows.Rows.Select(r => (r.Name, r.Upcoming.Window.DepartureUt));
        foreach (var e in MissionControlBoard.Upcoming(now, _flight.Flights, windows, _alarms))
        {
            var row = new UpcomingRow(e.Ut, calendar.FormatDay(e.Ut), e.Kind, e.Title);
            row.Tick(now);
            Upcoming.Add(row);
        }
    }

    /// <summary>Asks the add-on what it's flying and watching: background trips, relay keeping, survey and science duty.</summary>
    public async Task RefreshOperationsAsync()
    {
        if (!_link.IsConnected || _refreshingOps) return;
        if (!_link.AddOnsRunHere)
        {
            // In the VAB or SPH the add-on's controllers aren't loaded and it reports nothing running: keep the last read.
            LoadSnapshot($"In the {_link.SceneText ?? "this scene"}: the add-on reports trips, relay keeping and duty only in flight, the Tracking Station and the Space Center");
            return;
        }
        _refreshingOps = true;
        var rows = new List<OperationRow>();
        var problems = new List<string>();
        try
        {
            await Read("background trips", async () =>
            {
                foreach (var line in await _link.BackgroundTripsAsync())
                {
                    var trip = MissionControlBoard.Trip(line);
                    var done = trip.State == "done";
                    rows.Add(StopRow("Trip", trip.Name, trip.State, trip.Detail, trip.Vessel, done ? "Clear" : "Stop", trip.NextUt));
                }
            });
            await Read("relay keeping", async () =>
            {
                foreach (var job in await _link.SpacingJobsAsync())
                    rows.Add(StopRow("Relay keeping", job.Name, job.State, $"{job.Body} · {job.Members.Count} relays · {job.Controller}", job.Id, "Stop"));
            });
            await Read("survey duty", async () =>
            {
                foreach (var w in await _link.SurveyWorkersAsync())
                    rows.Add(new OperationRow("Survey duty", w.Kerbal, w.AtKsc ? "at KSC" : "on duty", $"{w.PostName} · {w.BodyName} · {w.Crafts.Count} craft watched"));
            });
            await Read("KSP's alarms", async () => _alarms = await _link.AlarmsAsync());
            await Read("science duty", async () =>
            {
                foreach (var s in await _link.ScienceSessionsAsync())
                    rows.Add(new OperationRow("Science duty", s.ElementAtOrDefault(0) ?? "?", s.ElementAtOrDefault(2) ?? "",
                        s.ElementAtOrDefault(1) is { } probe ? "probe " + probe : ""));
            });
        }
        finally
        {
            _refreshingOps = false;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
        // Only a full read replaces the last known values. While KSP is at its main menu, loading or closing, the add-on
        // reports no trips and its other calls fail: saving that would wipe what's kept for planning offline.
        if (problems.Count > 0 && LoadSnapshot($"Couldn't read {string.Join(", ", problems)} just now (KSP at its menu, loading or closing? add-on too old?)"))
            return;
        ShowOperations(rows);
        RefreshUpcoming();
        var finished = rows.Count(r => r.IsFinished);
        SetOperationsNote((rows.Count == 0 ? "Nothing running." : $"{rows.Count - finished} running" + (finished > 0 ? $", {finished} finished." : "."))
                          + (problems.Count > 0 ? " Couldn't read " + string.Join(", ", problems) + " (add-on too old?)." : ""));
        if (problems.Count == 0) SaveSnapshot(rows);
        // The burns Traffic Control flies live in the game: copy them into the flights following its trips.
        await _flight.CopyTrafficBurnsAsync();

        async Task Read(string what, Func<Task> read)
        {
            try { await read(); }
            catch (Exception) { problems.Add(what); }
        }
    }

    // ---------------- Last known values, for planning while not connected ----------------

    private sealed record SavedOperation(string Kind, string Name, string State, string Detail, string? StopKey, string StopText, double? NextUt = null);

    /// <summary>Under way first, soonest next burn on top; finished trips last.</summary>
    private void ShowOperations(IEnumerable<OperationRow> rows)
    {
        Operations.Clear();
        var now = _sync.Now;
        foreach (var r in rows.OrderBy(r => r.IsFinished).ThenBy(r => r.NextSort).ThenBy(r => r.Kind).ThenBy(r => r.Name, StringComparer.CurrentCulture))
        {
            if (now is { } t) r.Tick(t);
            Operations.Add(r);
        }
        FollowSoon();
    }

    private bool _followQueued;

    /// <summary>Once things settle: missions in flight get a flight in Fly mode, and mission steps a Traffic Control trip is flying are followed.</summary>
    private void FollowSoon()
    {
        if (_followQueued) return;
        _followQueued = true;
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
        {
            _followQueued = false;
            var trips = Operations.Where(o => o is { Kind: "Trip", StopKey: not null } && o.State is not ("done" or "stopped"))
                .Select(o => (Vessel: o.StopKey!, Destination: o.Name.Split(" → ", 2) is [_, var to] ? to : ""))
                .Where(t => t.Destination.Length > 0).ToList();
            _mission.FollowMissionsInFlight(trips);
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private sealed record Snapshot(double? Ut, List<SavedOperation> Operations, List<SavedAlarm> Alarms);

    private sealed record SavedAlarm(string Title, double Ut);

    private const string SnapshotName = "mission-control";

    /// <summary>A row that can be stopped through the add-on while connected (a trip by its craft, relay keeping by job id).</summary>
    private OperationRow StopRow(string kind, string name, string state, string detail, string key, string stopText, double? nextUt = null) =>
        new(kind, name, state, detail, () => kind == "Trip" ? _link.CancelTripAsync(key) : _link.CancelSpacingAsync(key), stopText) { StopKey = key, NextUt = nextUt };

    private void SaveSnapshot(IEnumerable<OperationRow> rows)
    {
        var snapshot = new Snapshot(_sync.Now,
            rows.Select(r => new SavedOperation(r.Kind, r.Name, r.State, r.Detail, r.StopKey, r.StopText, r.NextUt)).ToList(),
            _alarms.Select(a => new SavedAlarm(a.Title, a.Ut)).ToList());
        try { _settings.SaveSnapshot(SnapshotName, JsonSerializer.Serialize(snapshot)); }
        catch (Exception) { /* a snapshot that can't be kept just isn't shown next time */ }
    }

    /// <summary>
    /// The operations and alarms last read from the game for this save, shown as such while not connected (or with
    /// <paramref name="why"/> when a read came back short). False when nothing is kept.
    /// </summary>
    private bool LoadSnapshot(string? why = null)
    {
        Snapshot? snapshot = null;
        try { snapshot = _settings.LoadSnapshot(SnapshotName) is { } json ? JsonSerializer.Deserialize<Snapshot>(json) : null; }
        catch (JsonException) { }
        Operations.Clear();
        _alarms = [];
        if (snapshot is null)
        {
            SetOperationsNote(why is null
                ? "Not connected to KSP. Operations (background trips, relay keeping, survey and science duty) are read from the add-on once you connect, and the last read is kept for when you're not."
                : why + ". Nothing kept from an earlier read.");
            RefreshUpcoming();
            return false;
        }
        // Stop buttons work again once connected (CanStop stays, the call needs the link).
        ShowOperations(snapshot.Operations.Select(o => o.StopKey is { } key
            ? StopRow(o.Kind, o.Name, o.State, o.Detail, key, o.StopText, o.NextUt)
            : new OperationRow(o.Kind, o.Name, o.State, o.Detail) { NextUt = o.NextUt }));
        _alarms = snapshot.Alarms.Select(a => (a.Title, a.Ut)).ToList();
        var when = snapshot.Ut is { } ut ? GameCalendar.Kerbin.FormatDate(ut) : "an earlier session";
        SetOperationsNote(why is null ? $"Not connected to KSP: as last read, {when}. Connect to see them now." : $"{why}. Showing the last full read, {when}.");
        RefreshUpcoming();
        return true;
    }

    private async Task ClearFinishedAsync()
    {
        int cleared;
        try { cleared = await _link.ClearFinishedTripsAsync(); }
        catch (Exception ex) { SetOperationsNote($"Couldn't clear the finished trips: {ex.Message}"); return; }
        await RefreshOperationsAsync();
        SetOperationsNote($"Cleared {cleared} finished or stopped trip{(cleared == 1 ? "" : "s")}. " + OperationsNote);
    }

    private async Task StopAsync(OperationRow row)
    {
        if (row.Stop is null) return;
        try { await row.Stop(); }
        catch (Exception ex) { SetOperationsNote($"Couldn't stop {row.Name}: {ex.Message}"); return; }
        await RefreshOperationsAsync();
    }

    private void SetOperationsNote(string text)
    {
        _operationsNote = text;
        OnPropertyChanged(nameof(OperationsNote));
    }
}
