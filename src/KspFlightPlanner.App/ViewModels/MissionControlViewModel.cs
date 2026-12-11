using System.Collections.ObjectModel;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A mission on the desk: program, number, name, state, how far it's got and what blocks it.</summary>
public sealed record ControlMissionRow(long Id, string Program, string Number, string Name, string State, string Progress, string? Blocked)
{
    public bool IsBlocked => Blocked is not null;
}

/// <summary>Standing work the add-on flies or watches: a background trip, relay keeping, survey or science duty.</summary>
public sealed class OperationRow(string kind, string name, string state, string detail, Func<Task>? stop = null)
{
    public string Kind { get; } = kind;
    public string Name { get; } = name;
    public string State { get; } = state;
    public string Detail { get; } = detail;
    public Func<Task>? Stop { get; } = stop;
    public bool CanStop => Stop is not null;
}

/// <summary>A line of Coming up: "Year 2, Day 14  T−3d 2h  Burn  Relays · Carrier: Escape".</summary>
public sealed record UpcomingRow(string When, string Countdown, string Kind, string Title);

/// <summary>
/// Mission Control's Overview document (docs/UI-OVERHAUL.md phase 5): missions by program, the fleet by body,
/// operations, what's coming up and alerts. It sends you elsewhere to edit; nothing is changed here but stopping
/// an operation.
/// </summary>
public sealed class MissionControlViewModel : ObservableObject
{
    private readonly MissionRepository _missions;
    private readonly SaveSync _sync;
    private readonly KspLink _link;
    private readonly FlightViewModel _flight;
    private readonly TransferWindowsViewModel _windows;
    private string _operationsNote = "";
    private bool _refreshingOps;

    public MissionControlViewModel(MissionRepository missions, SaveSync sync, KspLink link, FlightViewModel flight,
        TransferWindowsViewModel windows, MissionBuilderViewModel mission)
    {
        _missions = missions;
        _sync = sync;
        _link = link;
        _flight = flight;
        _windows = windows;
        RefreshCommand = new RelayCommand(Refresh);
        RefreshOperationsCommand = new RelayCommand(() => _ = RefreshOperationsAsync(), () => _link.IsConnected && !_refreshingOps);
        StopOperationCommand = new RelayCommand<OperationRow>(o => _ = StopAsync(o!), o => o is { CanStop: true });
        OpenMissionCommand = new RelayCommand<ControlMissionRow>(r => { if (r is not null) OpenRequested?.Invoke(r.Id); }, r => r is not null);

        mission.SavedMissions.CollectionChanged += (_, _) => Refresh();
        flight.Flights.CollectionChanged += (_, _) => Refresh();
        windows.Rows.CollectionChanged += (_, _) => RefreshUpcoming();
        sync.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SaveSync.Save)) Refresh(); };
        link.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(KspLink.IsConnected)) return;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            if (_link.IsConnected) _ = RefreshOperationsAsync();
            else SetOperationsNote("Not connected to KSP: operations are read from the add-on.");
        };
        _operationsNote = "Not connected to KSP: operations are read from the add-on.";
        Refresh();
    }

    /// <summary>Open a mission in Mission Planning (the main window does it).</summary>
    public event Action<long>? OpenRequested;

    public ObservableCollection<ControlMissionRow> Missions { get; } = [];
    public ObservableCollection<FleetGroup> Fleet { get; } = [];
    public ObservableCollection<OperationRow> Operations { get; } = [];
    public ObservableCollection<UpcomingRow> Upcoming { get; } = [];
    public ObservableCollection<string> Alerts { get; } = [];

    public bool HasAlerts => Alerts.Count > 0;
    public bool HasNoFleet => Fleet.Count == 0;
    public string FleetNote => _sync.Save is null ? "No KSP save linked: File › Settings to choose one." : "No craft in the save yet.";

    /// <summary>"Not connected…", "3 running" or what went wrong reading them.</summary>
    public string OperationsNote => _operationsNote;

    public RelayCommand RefreshCommand { get; }
    public RelayCommand RefreshOperationsCommand { get; }
    public RelayCommand<OperationRow> StopOperationCommand { get; }
    public RelayCommand<ControlMissionRow> OpenMissionCommand { get; }

    /// <summary>Missions, fleet, coming up and alerts from what the app already has (operations need the add-on).</summary>
    public void Refresh()
    {
        var all = _missions.GetAll();
        var programs = _missions.GetPrograms().ToDictionary(p => p.Id, p => p.Name);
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
                m.Info.Number ?? "", m.Name, MissionStateChoice.TextOf(m.Info.State), progress, blocked));
        }

        var save = _sync.Save;
        var missionOf = _missions.LinkedVessels();
        Fleet.Clear();
        foreach (var group in MissionControlBoard.Fleet(save?.Vessels ?? [], missionOf)) Fleet.Add(group);

        var inSave = save?.Vessels.Select(v => v.Id).ToHashSet() ?? [];
        var flying = _flight.Flights.Where(f => f.MissionId is not null).Select(f => f.MissionId!.Value).ToHashSet();
        var alertMissions = all.Select(m => new AlertMission(m.Info.Number ?? m.Name, m.Info.State,
            m.Definition.AllVessels.Select(v => v.SaveVesselId).OfType<string>().ToList(),
            MissionNeeds.Unmet(m.Info.Needs, infos), flying.Contains(m.Id)));
        Alerts.Clear();
        foreach (var a in MissionControlBoard.Alerts(alertMissions, inSave)) Alerts.Add(a);

        RefreshUpcoming();
        foreach (var name in new[] { nameof(HasAlerts), nameof(HasNoFleet), nameof(FleetNote) }) OnPropertyChanged(name);
    }

    private void RefreshUpcoming()
    {
        var now = _sync.Now ?? 0;
        var calendar = GameCalendar.Kerbin;
        Upcoming.Clear();
        var windows = _windows.Rows.Select(r => (r.Name, r.Upcoming.Window.DepartureUt));
        foreach (var e in MissionControlBoard.Upcoming(now, _flight.Flights, windows))
        {
            var wait = e.Ut - now;
            Upcoming.Add(new UpcomingRow(calendar.FormatDay(e.Ut), wait <= 0 ? "now" : "T−" + (wait < 60 ? $"{wait:0} s" : calendar.FormatDuration(wait)),
                e.Kind, e.Title));
        }
    }

    /// <summary>Asks the add-on what it's flying and watching: background trips, relay keeping, survey and science duty.</summary>
    public async Task RefreshOperationsAsync()
    {
        if (!_link.IsConnected || _refreshingOps) return;
        _refreshingOps = true;
        var rows = new List<OperationRow>();
        var problems = new List<string>();
        try
        {
            await Read("background trips", async () =>
            {
                foreach (var line in await _link.BackgroundTripsAsync())
                {
                    var split = line.Split(": ", 2);
                    rows.Add(new OperationRow("Trip", split[0], "flying", split.Length > 1 ? split[1] : ""));
                }
            });
            await Read("relay keeping", async () =>
            {
                foreach (var job in await _link.SpacingJobsAsync())
                    rows.Add(new OperationRow("Relay keeping", job.Name, job.State, $"{job.Body} · {job.Members.Count} relays · {job.Controller}",
                        () => _link.CancelSpacingAsync(job.Id)));
            });
            await Read("survey duty", async () =>
            {
                foreach (var w in await _link.SurveyWorkersAsync())
                    rows.Add(new OperationRow("Survey duty", w.Kerbal, w.AtKsc ? "at KSC" : "on duty", $"{w.PostName} · {w.BodyName} · {w.Crafts.Count} craft watched"));
            });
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
        Operations.Clear();
        foreach (var r in rows) Operations.Add(r);
        SetOperationsNote((rows.Count == 0 ? "Nothing running." : $"{rows.Count} running.")
                          + (problems.Count > 0 ? " Couldn't read " + string.Join(", ", problems) + " (add-on too old?)." : ""));

        async Task Read(string what, Func<Task> read)
        {
            try { await read(); }
            catch (Exception) { problems.Add(what); }
        }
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
