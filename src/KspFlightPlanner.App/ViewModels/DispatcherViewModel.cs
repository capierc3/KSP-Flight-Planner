using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using KRPC.Client;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Dispatch;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>An automation in the list: its name and how it's going.</summary>
public sealed class AutomationRow(Automation automation) : ObservableObject
{
    private string _state = "";
    private bool _isBlocked;
    private bool _isRunning;

    public Automation Automation { get; } = automation;
    public long Id => Automation.Id;
    public string Name => Automation.Name;
    public string State { get => _state; set => SetProperty(ref _state, value); }
    public bool IsBlocked { get => _isBlocked; set => SetProperty(ref _isBlocked, value); }
    public bool IsRunning { get => _isRunning; set => SetProperty(ref _isRunning, value); }
}

/// <summary>A step of the picked automation: what it does, and how it's going when it's the one under way.</summary>
public sealed class AutomationStepRow(int index, string text, string detail, bool isUnder) : ObservableObject
{
    private bool _isCurrent;
    private string _state = "";
    private string _level = "";
    private string _time = "";
    private string _timeNote = "";
    private string _check = "";

    public int Index { get; } = index;
    public string Number => (Index + 1).ToString(CultureInfo.CurrentCulture);
    public string Text { get; } = text;
    public string Detail { get; } = detail;

    /// <summary>It hangs on the If above it: shown indented under it.</summary>
    public bool IsUnder { get; } = isUnder;
    public bool IsCurrent { get => _isCurrent; set => SetProperty(ref _isCurrent, value); }
    public string State { get => _state; set => SetProperty(ref _state, value); }

    /// <summary>"2h 14m left · done Year 1, Day 275, 6:40", or how long it should take once it's its turn; "" when it can't be said.</summary>
    public string Time { get => _time; set => SetProperty(ref _time, value); }

    /// <summary>What the check said of it; "" till it's asked.</summary>
    public string Check { get => _check; set => SetProperty(ref _check, value); }

    /// <summary>What the time goes by.</summary>
    public string TimeNote { get => _timeNote; set => SetProperty(ref _timeNote, value); }

    /// <summary>"Blocked", "You", "Working" or "": the state's colour.</summary>
    public string Level { get => _level; set => SetProperty(ref _level, value); }
}

/// <summary>An automation's alert that needs the player, for the Overview. A question waits for an answer, so it can't be cleared.</summary>
public sealed record UrgentAlert(long AutomationId, string Key, string Text)
{
    public bool CanClear => Key is not ("ask" or "approval");
}

/// <summary>An alert of the picked automation. <paramref name="Button"/> is what answers it, "" for nothing here.</summary>
public sealed record AutomationAlertRow(string Level, string Text, string Fix, string Since, string Button, string ButtonText, bool CanRefuse, string Key)
{
    public bool CanClear => Key is not ("ask" or "approval");
    public bool HasButton => Button.Length > 0;
}

/// <summary>A craft, base or station to pick: its id in the game (persistent id) and what's shown.</summary>
public sealed record DispatchChoice(string Id, string Name, string Body, string Label)
{
    /// <summary>A station or base, rather than a ship.</summary>
    public bool IsPlace { get; init; }

    /// <summary>One pad of a base, by its number; "" for any free one.</summary>
    public string Pad { get; init; } = "";
    public bool HasKlaw { get; init; }

    public override string ToString() => Label;
}

/// <summary>
/// The Dispatcher (docs/DISPATCHER.md): the save's automations, how each is going in the game, its steps and alerts, and the
/// editor that builds one from Jobs. The add-on runs them; this pane edits them, presses their buttons and shows them.
/// </summary>
public sealed class DispatcherViewModel : ObservableObject
{
    private readonly AutomationRepository _automations;
    private readonly JobRepository _jobs;
    private readonly SaveSync _sync;
    private readonly KspLink _link;
    private readonly DispatchWatch _watch;
    private readonly JobSync _jobSync;
    private readonly AutomationChecker _checker;
    private AutomationRow? _selected;
    private string? _note;
    private bool _isEditing;
    private long _editId;

    public DispatcherViewModel(AutomationRepository automations, JobRepository jobs, SaveSync sync, KspLink link, DispatchWatch watch, JobSync jobSync, AutomationChecker checker)
    {
        (_automations, _jobs, _sync, _link, _watch, _jobSync, _checker) = (automations, jobs, sync, link, watch, jobSync, checker);
        NewCommand = new RelayCommand(() => Edit(null), () => _sync.HasSave && !IsEditing);
        EditCommand = new RelayCommand(() => Edit(_selected?.Automation), () => _selected is not null && !IsEditing);
        ClearAlertCommand = new RelayCommand<AutomationAlertRow>(a => _ = PressAsync("clear:" + a.Key));
        ClearAlertsCommand = new RelayCommand(() => _ = PressAsync("clear"));
        CopyCommand = new RelayCommand(() => Edit(_selected?.Automation, copy: true), () => _selected is not null && !IsEditing);
        CheckCommand = new RelayCommand(() => _ = CheckSelectedAsync(), () => _selected is not null);
        CheckEditCommand = new RelayCommand(() => _ = CheckEditAsync(), () => EditSteps.Count > 0);
        AddStepCommand = new RelayCommand<DispatchJob>(AddStep);
        UpCommand = new RelayCommand<StepEdit>(s => MoveStep(s, -1), s => s.Index > 0);
        DownCommand = new RelayCommand<StepEdit>(s => MoveStep(s, 1), s => s.Index < EditSteps.Count - 1);
        RemoveStepCommand = new RelayCommand<StepEdit>(RemoveStep);
        DeleteCommand = new RelayCommand(Delete, () => _selected is not null && !IsEditing);
        SaveCommand = new RelayCommand(SaveEdit);
        CancelCommand = new RelayCommand(() => IsEditing = false);
        PressCommand = new RelayCommand<string>(b => _ = b == "run" ? RunAsync() : PressAsync(b), CanPress);
        HereCommand = new RelayCommand<AutomationStepRow>(s => _ = PressAsync("here", s.Index), _ => StatusOf(_selected) is not null);
        watch.Changed += ShowStatus;
        string? shown = null;
        sync.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(SaveSync.Save) or nameof(SaveSync.SaveName)) || shown == sync.SaveName) return;
            shown = sync.SaveName;
            IsEditing = false;
            Reload();
        };
        Reload();
    }

    public ObservableCollection<AutomationRow> Automations { get; } = [];
    public ObservableCollection<AutomationStepRow> Steps { get; } = [];
    public ObservableCollection<AutomationAlertRow> Alerts { get; } = [];

    public RelayCommand NewCommand { get; }
    public RelayCommand EditCommand { get; }
    public RelayCommand CopyCommand { get; }
    public RelayCommand CheckCommand { get; }
    public RelayCommand CheckEditCommand { get; }
    public RelayCommand<DispatchJob> AddStepCommand { get; }
    public RelayCommand<StepEdit> UpCommand { get; }
    public RelayCommand<StepEdit> DownCommand { get; }
    public RelayCommand<StepEdit> RemoveStepCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand CancelCommand { get; }

    /// <summary>The add-on's buttons, by name: run, pause, stopafter, find, carryon, go, approve, refuse.</summary>
    public RelayCommand<string> PressCommand { get; }
    public RelayCommand<AutomationStepRow> HereCommand { get; }

    /// <summary>Lines for Mission Control's Overview: every automation's alert that needs the player.</summary>
    public IReadOnlyList<UrgentAlert> Urgent { get; private set; } = [];

    /// <summary>Raised when <see cref="Urgent"/> has changed.</summary>
    public event Action? UrgentChanged;

    public AutomationRow? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            Note = null;
            CheckText = "";
            ShowSteps();
            ShowStatus();
            OnPropertyChanged(nameof(HasSelected));
        }
    }

    public bool HasSelected => _selected is not null && !IsEditing;
    public bool HasNone => Automations.Count == 0 && !IsEditing;
    public bool HasAlerts => Alerts.Count > 0;
    public bool HasMoreToClear => Alerts.Count(a => a.CanClear) > 1;

    /// <summary>Hides an alert, or every one of the picked automation, till it goes away and comes back.</summary>
    public RelayCommand<AutomationAlertRow> ClearAlertCommand { get; }
    public RelayCommand ClearAlertsCommand { get; }

    /// <summary>Clears an automation's alert from elsewhere (the Overview).</summary>
    public void ClearAlert(UrgentAlert a) => _ = PressAsync("clear:" + a.Key, automation: a.AutomationId);

    /// <summary>What a button came to, or went wrong.</summary>
    public string? Note { get => _note; private set { if (SetProperty(ref _note, value)) OnPropertyChanged(nameof(HasNote)); } }
    public bool HasNote => !string.IsNullOrEmpty(_note);

    /// <summary>"Trips done 3 · fly STOT-01 to Min Station", or why the game can't say.</summary>
    public string Headline { get; private set; } = "";
    public string RunText { get; private set; } = "";
    public string StopAfterText { get; private set; } = "Pause after this step";

    private RunStatus? StatusOf(AutomationRow? row) => row is null ? null : _watch.Status?.FirstOrDefault(s => s.AutomationId == row.Id);

    private bool CanPress(string button) => StatusOf(_selected) is { } s && button switch
    {
        "run" => !s.Running,
        "pause" or "stopafter" or "carryon" => s.Running,
        _ => true,
    };

    private void Reload(long? select = null)
    {
        var keep = select ?? _selected?.Id;
        Automations.Clear();
        foreach (var a in _automations.GetAll()) Automations.Add(new AutomationRow(a));
        Selected = Automations.FirstOrDefault(a => a.Id == keep) ?? Automations.FirstOrDefault();
        OnPropertyChanged(nameof(HasNone));
        ShowStatus();
    }

    private void ShowSteps()
    {
        Steps.Clear();
        if (_selected is null) return;
        var jobs = _jobs.GetJobs().ToDictionary(j => j.Id);
        foreach (var (s, i) in _selected.Automation.Steps.Select((s, i) => (s, i)))
        {
            var job = jobs.GetValueOrDefault(s.JobId);
            var toPlace = s.Settings.GetValueOrDefault(StepSettings.To) == StepSettings.ToPlace;
            var pad = s.Settings.GetValueOrDefault(StepSettings.Pad) ?? "";
            var pick = FuelPick.Of(s);
            var moves = pick.FuelsText + (pick.Tanks == FuelPick.Cargo ? ", its cargo tanks" : pick.Tanks == FuelPick.Engine ? ", its engine tanks" : "");
            var (text, detail) = job?.Action switch
            {
                JobActions.Refuel when toPlace => ($"Refuel {s.PlaceName} from {s.CraftName}", (pick.IsAll ? "" : moves + "; ") + (pick.Tanks == FuelPick.Cargo ? "all of it" : $"{s.CraftName} keeps {Value(s, StepSettings.KeepDv)} m/s and {Value(s, StepSettings.KeepMono)} monopropellant") + (s.Settings.GetValueOrDefault(StepSettings.IfFull) == StepSettings.GoOn ? "; carries on if the station is full" : "")),
                JobActions.Refuel => ($"Refuel {s.CraftName} from {s.PlaceName}", (pick.IsAll ? "" : moves + "; ") + $"till full{(pick.Mono && pick.Tanks != FuelPick.Cargo ? $", with at least {Value(s, StepSettings.NeedMono)} monopropellant" : "")}; a base's drills and converters are watched"),
                JobActions.Rendezvous => ($"{s.CraftName}: rendezvous with {s.PlaceName} and dock", "cheapest window, flown by Traffic Control"),
                JobActions.Land => ($"{s.CraftName}: land at {s.PlaceName}{(pad.Length > 0 ? " Pad " + pad : "")}", pad.Length > 0 ? "cheapest way down" : "on any free pad, cheapest way down"),
                JobActions.CleanUp => ($"{s.CraftName}: clean up the best next debris", "Δv weighed against waiting; grabbed, its fuel taken, deorbited"),
                _ => ($"{job?.Name ?? s.JobId}: {s.CraftName}, {s.PlaceName}", ""),
            };
            if (StepIf.Of(s).Text is { Length: > 0 } when) text = when + ": " + text;
            if (s.Settings.GetValueOrDefault(StepSettings.Alert) is { Length: > 0 } own) detail += $" · alert: \u201c{own}\u201d";
            Steps.Add(new AutomationStepRow(i, text, detail, StepIf.Of(s).When is StepIf.Same or StepIf.Else));
        }
    }

    private static string Value(AutomationStep s, string key) => s.Settings.GetValueOrDefault(key) ?? "0";

    private static string StateText(RunStatus s) => s.State switch
    {
        RunStep.Paused => "Paused",
        RunStep.NeedsPlan => "Planning the trip",
        RunStep.NeedsYou => "Needs your OK",
        RunStep.Blocked => "Blocked",
        _ => "Working",
    };

    private void ShowStatus()
    {
        foreach (var row in Automations)
        {
            var s = StatusOf(row);
            row.State = s is null ? "" : StateText(s) + (s.Running && s.Step < row.Automation.Steps.Count ? $" · step {s.Step + 1}" : "");
            row.IsBlocked = s is { Running: true, State: RunStep.Blocked or RunStep.NeedsYou };
            row.IsRunning = s is { Running: true };
        }
        var status = StatusOf(_selected);
        foreach (var step in Steps)
        {
            step.IsCurrent = status?.Step == step.Index;
            step.State = !step.IsCurrent ? "" : status!.State is RunStep.Working or RunStep.NeedsYou && status.Text.Length > 0 ? status.Text : StateText(status);
            step.Level = !step.IsCurrent ? "" : status!.State switch { RunStep.Blocked => "Blocked", RunStep.NeedsYou => "You", RunStep.Paused => "", _ => "Working" };
            var time = status?.Times.GetValueOrDefault(step.Index);
            step.Time = time?.TakesS is not { } takes ? "" : (step.IsCurrent ? $"{About(takes)} left" : $"takes {About(takes)}")
                                                            + (time.EndUt is { } end ? $" · done {GameCalendar.Kerbin.FormatDate(end)}" : "");
            step.TimeNote = time?.Note ?? "";
        }
        var alerts = (status?.Alerts ?? []).Select(a => new AutomationAlertRow(a.Level, a.Text, a.Fix, "since " + GameCalendar.Kerbin.FormatDate(a.SinceUt),
            a.Key switch { "ask" => "go", "approval" => "approve", _ when a.Level == "Blocked" => "carryon", _ => "" },
            a.Key switch { "ask" => "Fly it in the background", "approval" => "Fly it uncontrolled", _ => "Carry on" }, a.Key == "approval", a.Key)).ToList();
        if (!alerts.SequenceEqual(Alerts))
        {
            Alerts.Clear();
            foreach (var a in alerts) Alerts.Add(a);
            OnPropertyChanged(nameof(HasAlerts));
            OnPropertyChanged(nameof(HasMoreToClear));
        }
        Headline = _watch.Trouble is { } trouble ? trouble + " Automations run in the game, and this shows how they're going while connected."
            : _selected is null ? ""
            : status is null ? "Sending it to the game…"
            : $"{(status.Trips == 1 ? "1 trip" : $"{status.Trips} trips")} done{(status.PausesAfterStep ? " · pauses after this step" : "")}{RoundOver(status)}";
        RunText = status is null ? "" : StateText(status);
        StopAfterText = status is { PausesAfterStep: true } ? "Don't pause after this step" : "Pause after this step";
        foreach (var name in new[] { nameof(Headline), nameof(RunText), nameof(StopAfterText) }) OnPropertyChanged(name);
        CommandManager.InvalidateRequerySuggested();

        var urgent = Automations.SelectMany(a => (StatusOf(a)?.Alerts ?? []).Where(x => x.Level != "Note").Select(x => new UrgentAlert(a.Id, x.Key, $"{a.Name}: {x.Text}"))).ToList();
        if (urgent.SequenceEqual(Urgent)) return;
        Urgent = urgent;
        UrgentChanged?.Invoke();
    }

    private static string About(double seconds) => seconds < 60 ? "under a minute" : "about " + GameCalendar.Kerbin.FormatDuration(seconds);

    /// <summary>" · this round done about Year 1, Day 276, 2:10", when its last step's time is known.</summary>
    private static string RoundOver(RunStatus s) =>
        s.Times.Count > 0 && s.Times.GetValueOrDefault(s.Times.Keys.Max())?.EndUt is { } end ? $" · this round done about {GameCalendar.Kerbin.FormatDate(end)}" : "";

    private async Task PressAsync(string button, int step = 0, long? automation = null)
    {
        if ((automation ?? _selected?.Id) is not { } id) return;
        try
        {
            var why = await _link.PressAutomationAsync(id, button, step);
            Note = why.Length > 0 ? why : null;
            _watch.Soon();
        }
        catch (RPCException ex)
        {
            Note = FromHereViewModel.AddOnReason(ex.Message);
        }
        catch (Exception)
        {
            Note = "Lost the connection to KSP.";
        }
    }

    private void Delete()
    {
        if (_selected is not { } row) return;
        var answer = System.Windows.MessageBox.Show($"Delete {row.Name}? A trip already under way is flown to its end.", "Dispatcher", System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question);
        if (answer != System.Windows.MessageBoxResult.Yes) return;
        _automations.Delete(row.Id);
        _jobSync.Soon();
        Reload();
    }

    // ---------------- The editor (docs/DISPATCHER.md "Building one") ----------------

    public bool IsEditing
    {
        get => _isEditing;
        private set
        {
            if (!SetProperty(ref _isEditing, value)) return;
            OnPropertyChanged(nameof(HasSelected));
            OnPropertyChanged(nameof(HasNone));
        }
    }

    private string _editName = "";
    private string? _editProblem;
    private string _editCheck = "";
    private bool _loading;
    private int _checking;

    public string EditTitle { get; private set; } = "";
    public string EditName
    {
        get => _editName;
        set
        {
            if (!SetProperty(ref _editName, value)) return;
            foreach (var s in EditSteps) s.NameChanged();
        }
    }
    public bool AskBeforeTrips { get; set; }
    public bool Repeats { get; set; } = true;

    public ObservableCollection<StepEdit> EditSteps { get; } = [];
    public bool HasNoSteps => EditSteps.Count == 0;

    /// <summary>The Jobs an automation can do: every row of the jobs table whose action it knows, the player's own among them.</summary>
    public IReadOnlyList<DispatchJob> JobChoices { get; private set; } = [];

    /// <summary>Ships, orbiting targets, pads, and both sides a Refuel can have.</summary>
    public ObservableCollection<DispatchChoice> ShipChoices { get; } = [];
    public ObservableCollection<DispatchChoice> OrbitChoices { get; } = [];
    public ObservableCollection<DispatchChoice> PadChoices { get; } = [];
    public ObservableCollection<DispatchChoice> FuelChoices { get; } = [];

    public string? EditProblem { get => _editProblem; private set => SetProperty(ref _editProblem, value); }

    /// <summary>What the check came to: "This works. Tightest: 137 m/s to spare on step 4."</summary>
    public string EditCheck { get => _editCheck; private set => SetProperty(ref _editCheck, value); }

    private void Edit(Automation? automation, bool copy = false)
    {
        _loading = true;
        EditSteps.Clear();
        LoadChoices();
        _editId = copy ? 0 : automation?.Id ?? 0;
        EditTitle = automation is null ? "New automation" : copy ? $"Copy of {automation.Name}" : $"Edit: {automation.Name}";
        EditName = automation is null ? "" : copy ? automation.Name + " copy" : automation.Name;
        (AskBeforeTrips, Repeats) = (automation?.AskBeforeTrips ?? false, automation?.Repeats ?? true);
        foreach (var s in automation?.Steps ?? [])
        {
            var step = new StepEdit(this, JobChoices.FirstOrDefault(j => j.Id == s.JobId));
            step.Load(s, (id, name) => Kept(id, name, "", ShipChoices, FuelChoices),
                (id, name, pad) => step.IsRefuel ? Kept(id, name, "", FuelChoices) : step.IsLand ? Kept(id, name, pad, PadChoices) : Kept(id, name, "", OrbitChoices));
            EditSteps.Add(step);
        }
        _loading = false;
        Renumber();
        EditProblem = null;
        EditCheck = "";
        IsEditing = true;
        foreach (var name in new[] { nameof(EditTitle), nameof(AskBeforeTrips), nameof(Repeats), nameof(JobChoices) }) OnPropertyChanged(name);
        if (automation is not null) StepChanged();
    }

    /// <summary>The one saved, added to the lists when the save doesn't have it any more.</summary>
    private static DispatchChoice? Kept(string id, string name, string pad, params ObservableCollection<DispatchChoice>[] lists)
    {
        if (id.Length == 0) return null;
        if (lists[0].FirstOrDefault(c => c.Id == id && c.Pad == pad) is { } there) return there;
        var gone = new DispatchChoice(id, name, "", $"{name}{(pad.Length > 0 ? " Pad " + pad : "")} (not in the save)") { Pad = pad, IsPlace = lists.Length == 1 };
        foreach (var l in lists) l.Add(gone);
        return gone;
    }

    /// <summary>Adds a Job at the end, set up as it most likely is from the step before it.</summary>
    private void AddStep(DispatchJob job)
    {
        var step = new StepEdit(this, job);
        var before = EditSteps.LastOrDefault();
        var last = before?.ToStep();
        var ship = ShipChoices.FirstOrDefault(c => c.Id == last?.CraftId);
        if (step.IsCleanUp) ship ??= ShipChoices.FirstOrDefault(c => c.HasKlaw);
        // A tanker's fuel run is the likeliest thing to begin: a base, and the ship on its pad.
        var pump = FuelChoices.FirstOrDefault(c => c.IsPlace && (last is null ? PadChoices.Any(p => p.Id == c.Id) : c.Id == last.PlaceId));
        ship ??= ShipChoices.FirstOrDefault(c => !step.IsRefuel || pump is null || c.Body == pump.Body) ?? ShipChoices.FirstOrDefault();
        DispatchChoice? Near(IEnumerable<DispatchChoice> list) => list.FirstOrDefault(c => c.Body == ship?.Body) ?? list.FirstOrDefault();
        if (step.IsRefuel)
        {
            // Come up from a base to a station, it hands over; otherwise it fills up.
            var handsOver = before is { IsRendezvous: true } && EditSteps.Any(s => s.FillsShip);
            step.Guess(ship, null, null, handsOver ? ship : pump, handsOver ? pump : ship);
        }
        else step.Guess(ship, Near(OrbitChoices.Where(c => c.Id != last?.PlaceId)), PadChoices.FirstOrDefault(p => EditSteps.Any(s => s.From?.Id == p.Id)) ?? Near(PadChoices), pump, ship);
        EditSteps.Add(step);
        Renumber();
        StepChanged();
    }

    private void MoveStep(StepEdit step, int by)
    {
        var at = EditSteps.IndexOf(step);
        if (at < 0 || at + by < 0 || at + by >= EditSteps.Count) return;
        EditSteps.Move(at, at + by);
        Renumber();
        StepChanged();
    }

    private void RemoveStep(StepEdit step)
    {
        EditSteps.Remove(step);
        Renumber();
        StepChanged();
    }

    private void Renumber()
    {
        for (var i = 0; i < EditSteps.Count; i++) EditSteps[i].Index = i;
        OnPropertyChanged(nameof(HasNoSteps));
    }

    private Automation Edited() => new(_editId, EditName.Trim(), Repeats, AskBeforeTrips, EditSteps.Select(s => s.ToStep()).ToList());

    /// <summary>Something in a step changed: what's missing is shown at once, and the base plan is out of date.</summary>
    internal void StepChanged()
    {
        if (_loading) return;
        _checking++;
        EditCheck = "";
        var lines = EditSteps.Count == 0 ? [] : _checker.Settings(Edited());
        foreach (var s in EditSteps)
            s.Say(s.BadNumber is { } bad ? new CheckLine(s.Index, CheckLevel.Problem, bad) : lines.Where(l => l.Step == s.Index).MaxBy(l => l.Level));
    }

    /// <summary>The base plan of what's being edited: each step's trip and fuel beside it.</summary>
    private async Task CheckEditAsync()
    {
        if (EditSteps.Any(s => s.BadNumber is not null)) return;
        var mine = ++_checking;
        EditCheck = "Planning each trip…";
        var result = await CheckAsync(Edited());
        if (mine != _checking) return;
        foreach (var s in EditSteps) s.Say(result?.Lines.FirstOrDefault(l => l.Step == s.Index));
        EditCheck = result?.Summary ?? "The check couldn't be made.";
    }

    private async Task<CheckResult?> CheckAsync(Automation a)
    {
        try { return await _checker.RunAsync(a); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    private void LoadChoices()
    {
        JobChoices = _jobs.GetJobs().Where(j => JobActions.InAutomations(j.Action)).ToList();
        foreach (var l in new[] { ShipChoices, OrbitChoices, PadChoices, FuelChoices }) l.Clear();
        if (_sync.Save is not { } save) return;
        var bodies = _sync.StockBodies();
        static bool Down(SavedVessel v) => v.Situation is "LANDED" or "SPLASHED";
        string Body(SavedVessel v) => v.Orbit?.BodyName ?? "";
        // A base's pads, and the craft on them: those come first.
        var bases = new List<SavedVessel>();
        var onPads = new HashSet<string>();
        foreach (var home in save.Vessels.Where(v => Down(v) && v.Type == "Base" && v.LandingPad is null).OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (!bodies.TryGetValue(Body(home), out var body) || Landing.PadsOf(body, save, home) is not { Count: > 0 } pads) continue;
            bases.Add(home);
            PadChoices.Add(new DispatchChoice(home.PersistentId, home.Name, Body(home), $"{home.Name}, any free pad") { IsPlace = true });
            foreach (var pad in pads)
            {
                var number = pad.LandingPad!.Number.ToString(CultureInfo.InvariantCulture);
                PadChoices.Add(new DispatchChoice(home.PersistentId, home.Name, Body(home), $"{home.Name} Pad {number}") { IsPlace = true, Pad = number });
                if (Landing.OnPad(body, save, pad) is { } on) onPads.Add(on.Id);
            }
        }
        foreach (var v in _sync.Craft
                     .Where(v => v.LandingPad is null && v.Parts.Count > 0 && v.Type is not ("Station" or "Base" or "Flag" or "EVA" or "Debris" or "SpaceObject" or "DeployedScienceController" or "DeployedSciencePart" or "Relay")
                                 && v.Parts.Any(p => p.Engines.Count > 0))
                     .OrderByDescending(v => onPads.Contains(v.Id)).ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase))
            ShipChoices.Add(new DispatchChoice(v.Parts[Math.Clamp(v.RootIndex, 0, v.Parts.Count - 1)].PersistentId, v.Name, Body(v),
                $"{v.Name} ({(onPads.Contains(v.Id) ? "on a pad" : v.DockedInId is { } stack ? "docked at " + (save.FindVessel(stack)?.Name ?? "a station") : Down(v) ? "landed" : "in space")}, {Body(v)})")
                { HasKlaw = AutomationChecker.HasKlaw(v) });
        var orbiting = save.Vessels.Where(v => v.IsOrbiting && v.Type is not ("Flag" or "EVA" or "Debris" or "SpaceObject")).ToList();
        foreach (var v in orbiting.OrderByDescending(v => v.Type == "Station").ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase))
            OrbitChoices.Add(new DispatchChoice(v.PersistentId, v.Name, Body(v), $"{v.Name} ({Body(v)})") { IsPlace = true });
        foreach (var v in bases.Concat(orbiting.Where(v => v.Type == "Station").OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)))
            FuelChoices.Add(new DispatchChoice(v.PersistentId, v.Name, Body(v), $"{v.Name} ({Body(v)})") { IsPlace = true });
        foreach (var c in ShipChoices) FuelChoices.Add(c);
    }

    private void SaveEdit()
    {
        EditProblem = string.IsNullOrWhiteSpace(EditName) ? "Give it a name." : EditSteps.Count == 0 ? "Add a Job first."
            : EditSteps.FirstOrDefault(s => s.BadNumber is not null) is { } bad ? $"Step {bad.Number}: {bad.BadNumber}" : null;
        if (EditProblem is not null) return;
        long id;
        try { id = _automations.Save(Edited()); }
        catch (InvalidOperationException ex)
        {
            EditProblem = ex.Message;
            return;
        }
        IsEditing = false;
        _jobSync.Soon();
        _watch.Soon();
        Reload(id);
        _ = CheckSelectedAsync();
    }

    // ---------------- The check of a saved one ----------------

    private string _checkText = "";

    /// <summary>What the check of the picked automation came to; "" till it's asked.</summary>
    public string CheckText { get => _checkText; private set { if (SetProperty(ref _checkText, value)) OnPropertyChanged(nameof(HasCheck)); } }
    public bool HasCheck => _checkText.Length > 0;

    private async Task<CheckResult?> CheckSelectedAsync()
    {
        if (_selected is not { } row) return null;
        CheckText = "Checking it works: planning each trip…";
        var result = await CheckAsync(row.Automation);
        if (_selected != row) return result;
        CheckText = result?.Summary ?? "The check couldn't be made.";
        foreach (var s in Steps) s.Check = result?.Lines.FirstOrDefault(l => l.Step == s.Index)?.Text ?? "";
        return result;
    }

    /// <summary>Runs it, once the check finds nothing that can't work.</summary>
    private async Task RunAsync()
    {
        Note = null;
        var row = _selected;
        var result = await CheckSelectedAsync();
        if (row is null || _selected != row) return;
        if (result is { CantRun: true }) return; // the check's line says why
        await PressAsync("run");
    }
}
