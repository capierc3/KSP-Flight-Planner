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
public sealed class AutomationStepRow(int index, string text, string detail) : ObservableObject
{
    private bool _isCurrent;
    private string _state = "";
    private string _level = "";
    private string _time = "";
    private string _timeNote = "";

    public int Index { get; } = index;
    public string Number => (Index + 1).ToString(CultureInfo.CurrentCulture);
    public string Text { get; } = text;
    public string Detail { get; } = detail;
    public bool IsCurrent { get => _isCurrent; set => SetProperty(ref _isCurrent, value); }
    public string State { get => _state; set => SetProperty(ref _state, value); }

    /// <summary>"2h 14m left · done Year 1, Day 275, 6:40", or how long it should take once it's its turn; "" when it can't be said.</summary>
    public string Time { get => _time; set => SetProperty(ref _time, value); }

    /// <summary>What the time goes by.</summary>
    public string TimeNote { get => _timeNote; set => SetProperty(ref _timeNote, value); }

    /// <summary>"Blocked", "You", "Working" or "": the state's colour.</summary>
    public string Level { get => _level; set => SetProperty(ref _level, value); }
}

/// <summary>An alert of the picked automation. <paramref name="Button"/> is what answers it, "" for nothing here.</summary>
public sealed record AutomationAlertRow(string Level, string Text, string Fix, string Since, string Button, string ButtonText, bool CanRefuse)
{
    public bool HasButton => Button.Length > 0;
}

/// <summary>A craft, base or station to pick: its id in the game (persistent id) and what's shown.</summary>
public sealed record DispatchChoice(string Id, string Name, string Body, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// The Dispatcher (docs/DISPATCHER.md): the save's automations, how each is going in the game, its steps and alerts, and a
/// ready-made fuel run to set up. The add-on runs them; this pane edits them, presses their buttons and shows them.
/// </summary>
public sealed class DispatcherViewModel : ObservableObject
{
    private readonly AutomationRepository _automations;
    private readonly JobRepository _jobs;
    private readonly SaveSync _sync;
    private readonly KspLink _link;
    private readonly DispatchWatch _watch;
    private readonly JobSync _jobSync;
    private AutomationRow? _selected;
    private string? _note;
    private bool _isEditing;
    private long _editId;

    public DispatcherViewModel(AutomationRepository automations, JobRepository jobs, SaveSync sync, KspLink link, DispatchWatch watch, JobSync jobSync)
    {
        (_automations, _jobs, _sync, _link, _watch, _jobSync) = (automations, jobs, sync, link, watch, jobSync);
        NewCommand = new RelayCommand(() => Edit(null), () => _sync.HasSave);
        EditCommand = new RelayCommand(() => Edit(_selected?.Automation), () => _selected is not null && FuelRunOf(_selected.Automation) is not null);
        DeleteCommand = new RelayCommand(Delete, () => _selected is not null);
        SaveCommand = new RelayCommand(SaveEdit);
        CancelCommand = new RelayCommand(() => IsEditing = false);
        PressCommand = new RelayCommand<string>(b => _ = PressAsync(b), CanPress);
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
    public RelayCommand DeleteCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand CancelCommand { get; }

    /// <summary>The add-on's buttons, by name: run, pause, stopafter, find, carryon, go, approve, refuse.</summary>
    public RelayCommand<string> PressCommand { get; }
    public RelayCommand<AutomationStepRow> HereCommand { get; }

    /// <summary>Lines for Mission Control's Overview: every automation's alert that needs the player.</summary>
    public IReadOnlyList<string> Urgent { get; private set; } = [];

    /// <summary>Raised when <see cref="Urgent"/> has changed.</summary>
    public event Action? UrgentChanged;

    public AutomationRow? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            Note = null;
            ShowSteps();
            ShowStatus();
            OnPropertyChanged(nameof(HasSelected));
        }
    }

    public bool HasSelected => _selected is not null && !IsEditing;
    public bool HasNone => Automations.Count == 0 && !IsEditing;
    public bool HasAlerts => Alerts.Count > 0;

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
            var (text, detail) = (jobs.GetValueOrDefault(s.JobId)?.Action ?? s.JobId) switch
            {
                "fill" => ($"Fill {s.CraftName} at {s.PlaceName}", $"till full, with at least {Value(s, StepSettings.NeedMono)} monopropellant; {s.PlaceName}'s drills and converters are watched"),
                "dock" => ($"Fly {s.CraftName} to {s.PlaceName} and dock", "cheapest window, flown by Traffic Control"),
                "unload" => ($"Unload {s.CraftName} at {s.PlaceName}", $"keeps {Value(s, StepSettings.KeepDv)} m/s and {Value(s, StepSettings.KeepMono)} monopropellant"),
                "land" => ($"Land {s.CraftName} at {s.PlaceName}", "on a free landing pad, cheapest way down"),
                _ => ($"{jobs.GetValueOrDefault(s.JobId)?.Name ?? s.JobId}: {s.CraftName}, {s.PlaceName}", ""),
            };
            Steps.Add(new AutomationStepRow(i, text, detail));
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
            a.Key switch { "ask" => "Fly it in the background", "approval" => "Fly it uncontrolled", _ => "Carry on" }, a.Key == "approval")).ToList();
        if (!alerts.SequenceEqual(Alerts))
        {
            Alerts.Clear();
            foreach (var a in alerts) Alerts.Add(a);
            OnPropertyChanged(nameof(HasAlerts));
        }
        Headline = _watch.Trouble is { } trouble ? trouble + " Automations run in the game, and this shows how they're going while connected."
            : _selected is null ? ""
            : status is null ? "Sending it to the game…"
            : $"{(status.Trips == 1 ? "1 trip" : $"{status.Trips} trips")} done{(status.PausesAfterStep ? " · pauses after this step" : "")}{RoundOver(status)}";
        RunText = status is null ? "" : StateText(status);
        StopAfterText = status is { PausesAfterStep: true } ? "Don't pause after this step" : "Pause after this step";
        foreach (var name in new[] { nameof(Headline), nameof(RunText), nameof(StopAfterText) }) OnPropertyChanged(name);
        CommandManager.InvalidateRequerySuggested();

        var urgent = Automations.SelectMany(a => (StatusOf(a)?.Alerts ?? []).Where(x => x.Level != "Note").Select(x => $"{a.Name}: {x.Text}")).ToList();
        if (urgent.SequenceEqual(Urgent)) return;
        Urgent = urgent;
        UrgentChanged?.Invoke();
    }

    private static string About(double seconds) => seconds < 60 ? "under a minute" : "about " + GameCalendar.Kerbin.FormatDuration(seconds);

    /// <summary>" · this round done about Year 1, Day 276, 2:10", when its last step's time is known.</summary>
    private static string RoundOver(RunStatus s) =>
        s.Times.Count > 0 && s.Times.GetValueOrDefault(s.Times.Keys.Max())?.EndUt is { } end ? $" · this round done about {GameCalendar.Kerbin.FormatDate(end)}" : "";

    private async Task PressAsync(string button, int step = 0)
    {
        if (_selected is not { } row) return;
        try
        {
            var why = await _link.PressAutomationAsync(row.Id, button, step);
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

    // ---------------- The fuel run's settings ----------------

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

    public string EditTitle { get; private set; } = "";
    public string EditName { get; set; } = "";
    public IReadOnlyList<DispatchChoice> CraftChoices { get; private set; } = [];
    public IReadOnlyList<DispatchChoice> BaseChoices { get; private set; } = [];
    public IReadOnlyList<DispatchChoice> StationChoices { get; private set; } = [];
    public DispatchChoice? EditCraft { get; set; }
    public DispatchChoice? EditBase { get; set; }
    public DispatchChoice? EditStation { get; set; }
    public string KeepDvText { get; set; } = "";
    public string KeepMonoText { get; set; } = "";
    public bool AskBeforeTrips { get; set; }

    private string? _editProblem;
    public string? EditProblem { get => _editProblem; private set => SetProperty(ref _editProblem, value); }

    /// <summary>The four steps of an automation made here; null for one of another shape.</summary>
    private static (AutomationStep Fill, AutomationStep Dock, AutomationStep Unload)? FuelRunOf(Automation a) =>
        a.Steps.Select(s => s.JobId).SequenceEqual([BuiltInJobs.Fill, BuiltInJobs.Dock, BuiltInJobs.Unload, BuiltInJobs.Land]) ? (a.Steps[0], a.Steps[1], a.Steps[2]) : null;

    private void Edit(Automation? automation)
    {
        LoadChoices();
        _editId = automation?.Id ?? 0;
        EditTitle = automation is null ? "New fuel run" : $"Settings: {automation.Name}";
        if (automation is not null && FuelRunOf(automation) is var (fill, dock, unload))
        {
            EditName = automation.Name;
            EditCraft = Choice(CraftChoices, fill.CraftId, fill.CraftName, l => CraftChoices = l);
            EditBase = Choice(BaseChoices, fill.PlaceId, fill.PlaceName, l => BaseChoices = l);
            EditStation = Choice(StationChoices, dock.PlaceId, dock.PlaceName, l => StationChoices = l);
            KeepDvText = Shown(unload, StepSettings.KeepDv);
            KeepMonoText = Shown(unload, StepSettings.KeepMono);
            AskBeforeTrips = automation.AskBeforeTrips;
        }
        else
        {
            EditBase = BaseChoices.FirstOrDefault();
            EditCraft = CraftChoices.FirstOrDefault(c => EditBase is null || c.Body == EditBase.Body);
            EditStation = StationChoices.FirstOrDefault(s => EditBase is null || s.Body == EditBase.Body);
            EditName = EditBase is { } b ? $"{b.Name} fuel run" : "Fuel run";
            (KeepDvText, KeepMonoText, AskBeforeTrips) = ("400", "70", false);
        }
        EditProblem = null;
        IsEditing = true;
        foreach (var name in new[] { nameof(EditTitle), nameof(EditName), nameof(CraftChoices), nameof(BaseChoices), nameof(StationChoices), nameof(EditCraft), nameof(EditBase),
                     nameof(EditStation), nameof(KeepDvText), nameof(KeepMonoText), nameof(AskBeforeTrips) }) OnPropertyChanged(name);
    }

    private static string Shown(AutomationStep step, string key) =>
        double.TryParse(Value(step, key), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x.ToString(CultureInfo.CurrentCulture) : "";

    /// <summary>The one saved, added to the list when the save doesn't have it any more.</summary>
    private static DispatchChoice Choice(IReadOnlyList<DispatchChoice> list, string id, string name, Action<IReadOnlyList<DispatchChoice>> set)
    {
        if (list.FirstOrDefault(c => c.Id == id) is { } there) return there;
        var gone = new DispatchChoice(id, name, "", $"{name} (not in the save)");
        set([.. list, gone]);
        return gone;
    }

    private void LoadChoices()
    {
        if (_sync.Save is not { } save) return;
        var bodies = _sync.StockBodies();
        static bool Down(SavedVessel v) => v.Situation is "LANDED" or "SPLASHED";
        // A base's pads, and the craft on them: those come first.
        var bases = new HashSet<string>();
        var onPads = new HashSet<string>();
        foreach (var pad in save.Vessels.Where(v => v.LandingPad is not null && v.Orbit is not null))
        {
            if (pad.Orbit?.BodyName is not { } round || !bodies.TryGetValue(round, out var body) || Landing.PadBase(body, save, pad) is not { } home) continue;
            bases.Add(home.Id);
            var p = pad.LandingPad!;
            if (Landing.PadOccupant(body, save, new LandingTarget(pad.Name, Landing.PadSource, p.LatitudeDeg, p.LongitudeDeg, p.DeckHeightM)) is { } on) onPads.Add(on.Id);
        }
        string Body(SavedVessel v) => v.Orbit?.BodyName ?? "";
        CraftChoices = _sync.Craft
            .Where(v => v.LandingPad is null && v.Parts.Count > 0 && v.Type is not ("Station" or "Base" or "Flag" or "EVA" or "Debris" or "SpaceObject" or "DeployedScienceController" or "DeployedSciencePart" or "Relay")
                        && v.Parts.Any(p => p.Engines.Count > 0))
            .OrderByDescending(v => onPads.Contains(v.Id)).ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => new DispatchChoice(v.Parts[Math.Clamp(v.RootIndex, 0, v.Parts.Count - 1)].PersistentId, v.Name, Body(v),
                $"{v.Name} ({(onPads.Contains(v.Id) ? "on a pad" : v.DockedInId is { } stack ? "docked at " + (save.FindVessel(stack)?.Name ?? "a station") : Down(v) ? "landed" : "in space")}, {Body(v)})"))
            .ToList();
        BaseChoices = save.Vessels.Where(v => Down(v) && bases.Contains(v.Id)).OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => new DispatchChoice(v.PersistentId, v.Name, Body(v), $"{v.Name} ({Body(v)})")).ToList();
        StationChoices = save.Vessels.Where(v => v.Type == "Station" && v.IsOrbiting).OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => new DispatchChoice(v.PersistentId, v.Name, Body(v), $"{v.Name} ({Body(v)})")).ToList();
    }

    private void SaveEdit()
    {
        EditProblem = Problem(out var dv, out var mono);
        if (EditProblem is not null) return;
        var a = AutomationTemplates.FuelRun(EditName.Trim(), EditCraft!.Id, EditCraft.Name, EditBase!.Id, EditBase.Name, EditStation!.Id, EditStation.Name, dv, mono, AskBeforeTrips);
        var id = _automations.Save(a with { Id = _editId });
        IsEditing = false;
        _jobSync.Soon();
        _watch.Soon();
        Reload(id);
    }

    private string? Problem(out double dv, out double mono)
    {
        mono = 0;
        if (!double.TryParse(KeepDvText.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out dv) || dv < 0) return "Enter the Δv it keeps, in m/s.";
        if (!double.TryParse(KeepMonoText.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out mono) || mono < 0) return "Enter the monopropellant it keeps, in units.";
        if (string.IsNullOrWhiteSpace(EditName)) return "Give it a name.";
        if (EditCraft is null) return "Pick the craft that hauls the fuel.";
        if (EditBase is null) return "Pick the base: it needs an unfolded landing pad within 200 m.";
        if (EditStation is null) return "Pick the station the fuel goes to.";
        if (EditBase.Body != EditStation.Body && EditBase.Body.Length > 0 && EditStation.Body.Length > 0)
            return $"{EditStation.Name} is round {EditStation.Body} and {EditBase.Name} is on {EditBase.Body}: the fuel run flies between a base and a station round the same body for now.";
        return EditCraft.Id.Length == 0 ? $"{EditCraft.Name} has no part id in the save: quicksave in KSP, then try again." : null;
    }
}
