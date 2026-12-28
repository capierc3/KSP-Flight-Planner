using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.App.ViewModels;
using KspFlightPlanner.Data;
using Microsoft.Win32;

namespace KspFlightPlanner.App;

public sealed class MainViewModel : ObservableObject
{
    private Workspace _workspace = Workspace.MissionPlanning;
    private string? _activeDocument;

    public MainViewModel(MissionBuilderViewModel mission, LocationsViewModel locations, VesselsViewModel vessels, TransferPlannerViewModel transfer,
        RendezvousViewModel rendezvous, ResonantOrbitViewModel resonant, FlightViewModel flight, FromHereViewModel fromHere, SaveSync sync, KspLink link, PlannerEvents events)
    {
        Sync = sync;
        Link = link;
        Mission = mission;
        Locations = locations;
        Vessels = vessels;
        Transfer = transfer;
        Rendezvous = rendezvous;
        Resonant = resonant;
        Flight = flight;
        FromHere = fromHere;
        Events = events;
        Clock = new MissionClockViewModel(sync, flight);
        events.OpenFlightRequested += _ => RequestPane(Panes.Flight);

        WireLegTool(Transfer, Panes.Transfer, h => mission.TransferRequested += h, h => mission.AddTransferRequested += h);
        WireLegTool(Rendezvous, Panes.Rendezvous, h => mission.RendezvousRequested += h, h => mission.AddRendezvousRequested += h);
        WireLegTool(Resonant, Panes.Resonant, h => mission.DeployRequested += h, h => mission.AddDeployRequested += h);
    }

    /// <summary>
    /// A mission leg's tool opens in its planner, locked to that leg. Adding a leg: the planner starts where the mission
    /// is, with its inputs on its left; once added, it shows the new leg.
    /// </summary>
    private void WireLegTool<TLink>(LegToolViewModel<TLink> tool, string pane, Action<Action<TLink>> onEditRequested,
        Action<Action> onAddRequested) where TLink : LegLink
    {
        tool.AttachMission(Mission);
        onEditRequested(link =>
        {
            tool.EditLeg(link);
            RequestPane(pane);
        });
        onAddRequested(() =>
        {
            tool.StartAdding();
            RequestPane(pane);
        });
    }

    public MissionBuilderViewModel Mission { get; }
    public LocationsViewModel Locations { get; }
    public VesselsViewModel Vessels { get; }
    public TransferPlannerViewModel Transfer { get; }
    public RendezvousViewModel Rendezvous { get; }
    public ResonantOrbitViewModel Resonant { get; }

    /// <summary>Flying the plans handed over from planning, against the live game.</summary>
    public FlightViewModel Flight { get; }

    /// <summary>The R&amp;D tech tree with the save's research and the player's plan.</summary>
    public required TechTreeViewModel TechTree { get; init; }

    /// <summary>Every part, with what the save can build.</summary>
    public required PartsViewModel Parts { get; init; }

    /// <summary>A saved design taken apart; what's picked in it shows in the Rocket pane.</summary>
    public required EngineeringViewModel Engineering { get; init; }

    /// <summary>Which engine makes the best stage for a payload and Δv.</summary>
    public required EngineChartViewModel EngineChart { get; init; }

    /// <summary>How far a craft's antennas reach, and from where it can talk home.</summary>
    public required CommNetViewModel CommNet { get; init; }

    /// <summary>Whether a craft's batteries last the night where it's going.</summary>
    public required PowerBudgetViewModel PowerBudget { get; init; }

    /// <summary>The next launch window to each planet, counting down on the game clock.</summary>
    public required TransferWindowsViewModel Windows { get; init; }

    /// <summary>Stations with an engineer surveying the ore of the body they orbit.</summary>
    public required SurveyViewModel Survey { get; init; }
    public required RelayGroupsViewModel RelayGroups { get; init; }
    public required AsteroidsViewModel Asteroids { get; init; }

    /// <summary>The Crew pane and Astronaut report: Kerbin Resources' roster and kerbal files.</summary>
    public required CrewViewModel Crew { get; init; }

    /// <summary>The Kerbin Resources window: posts by SOI and their shift rotas.</summary>
    public required KerbinResourcesViewModel KerbinResources { get; init; }

    /// <summary>The Dispatcher: automations, their steps and alerts.</summary>
    public required DispatcherViewModel Dispatcher { get; init; }
    public required DesignsViewModel Designs { get; init; }
    public required ScienceViewModel Science { get; init; }

    /// <summary>What each pass through a planet's air does to an orbit.</summary>
    public required AerobrakingViewModel Aerobraking { get; init; }

    /// <summary>Mission Control's Overview: missions, fleet, operations, coming up and alerts.</summary>
    public required MissionControlViewModel Control
    {
        get => _control;
        init
        {
            _control = value;
            value.OpenRequested += id =>
            {
                // Opens the mission's report, the page that says what it is and where it stands.
                if (Mission.OpenMissionById(id)) RequestPane(Panes.MissionReport);
            };
            value.OpenProgramRequested += id =>
            {
                if (Mission.ShowProgramReport(id)) RequestPane(Panes.ProgramReport);
            };
        }
    }

    private readonly MissionControlViewModel _control = null!;

    /// <summary>Engineering's craft sheet: the design's tabs under what the open mission needs.</summary>
    public CraftSheetViewModel CraftSheet
    {
        get
        {
            if (_craftSheet is not null) return _craftSheet;
            _craftSheet = new CraftSheetViewModel(Engineering, EngineChart, PowerBudget, CommNet, Mission);
            _craftSheet.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CraftSheetViewModel.Tab)) OnPropertyChanged(nameof(ShowsEngineeringDetail)); };
            return _craftSheet;
        }
    }

    private CraftSheetViewModel? _craftSheet;

    /// <summary>Every flight recorded while connected, and the recorder.</summary>
    public required FlightLogViewModel FlightLog { get; init; }

    /// <summary>The document in front in the current workspace (a <see cref="Panes"/> id).</summary>
    public string? ActiveDocument
    {
        get => _activeDocument;
        private set { if (SetProperty(ref _activeDocument, value)) OnPropertyChanged(nameof(ShowsEngineeringDetail)); }
    }

    /// <summary>The Rocket pane shows what's picked in the craft sheet's Propulsion tab while that tab is in front.</summary>
    public bool ShowsEngineeringDetail => ActiveDocument == Panes.Engineering && CraftSheet.Tab == 0;

    /// <summary>One-off burns planned from where the craft is now.</summary>
    public FromHereViewModel FromHere { get; }
    public SaveSync Sync { get; }

    /// <summary>Live connection to the running game (kRPC).</summary>
    public KspLink Link { get; }

    public PlannerEvents Events { get; }

    /// <summary>Game time, the next event and the vessel being flown, for the strip under the menu.</summary>
    public MissionClockViewModel Clock { get; }

    /// <summary>Makes the view model for a KSP › Bake Surface Data window.</summary>
    public Func<SurfaceBakeViewModel>? NewSurfaceBake { get; init; }

    /// <summary>The workspace on screen; each has its own window layout.</summary>
    public Workspace Workspace
    {
        get => _workspace;
        set
        {
            if (!SetProperty(ref _workspace, value)) return;
            foreach (var name in new[] { nameof(IsMissionControl), nameof(IsEngineering), nameof(IsMissionPlanning), nameof(IsFlight) })
                OnPropertyChanged(name);
        }
    }

    // For the workspace buttons (two-way) and the Window menu ticks.
    public bool IsMissionControl { get => Workspace == Workspace.MissionControl; set { if (value) Workspace = Workspace.MissionControl; } }
    public bool IsEngineering { get => Workspace == Workspace.Engineering; set { if (value) Workspace = Workspace.Engineering; } }
    public bool IsMissionPlanning { get => Workspace == Workspace.MissionPlanning; set { if (value) Workspace = Workspace.MissionPlanning; } }
    public bool IsFlight { get => Workspace == Workspace.Flight; set { if (value) Workspace = Workspace.Flight; } }

    /// <summary>A document took focus (or is in front after loading the layout or switching workspace).</summary>
    public void DocumentFocused(string id)
    {
        ActiveDocument = id;
        // Missions may have linked ships to a design since: its report reads them again.
        if (id == Panes.Design) Designs.RefreshDetail();
    }

    /// <summary>A screen asked for a pane to be brought into view (the window switches workspace if it has to).</summary>
    /// <remarks>The second argument: also move keyboard focus to it (false just brings it into view).</remarks>
    public event Action<string, bool>? PaneRequested;

    public void RequestPane(string id, bool activate = true) => PaneRequested?.Invoke(id, activate);
}

/// <summary>Menu and keyboard commands for the main window.</summary>
public static class MainCommands
{
    public static readonly RoutedUICommand ImportVessels = new("Import Vessels from Save…", nameof(ImportVessels), typeof(MainCommands),
        [new KeyGesture(Key.I, ModifierKeys.Control)]);
    public static readonly RoutedUICommand CleanUpImports = new("Clean Up Old Imports…", nameof(CleanUpImports), typeof(MainCommands));
    public static readonly RoutedUICommand ReloadSave = new("Reload Save", nameof(ReloadSave), typeof(MainCommands), [new KeyGesture(Key.F5)]);
    public static readonly RoutedUICommand ReadPartData = new("Read Part Data Again", nameof(ReadPartData), typeof(MainCommands));
    public static readonly RoutedUICommand OpenDataFolder = new("Open Data Folder", nameof(OpenDataFolder), typeof(MainCommands));
    public static readonly RoutedUICommand ConnectKsp = new("Connect to KSP", nameof(ConnectKsp), typeof(MainCommands));
    public static readonly RoutedUICommand BakeSurface = new("Bake Surface Data…", nameof(BakeSurface), typeof(MainCommands));
    public static readonly RoutedUICommand Settings = new("Settings…", nameof(Settings), typeof(MainCommands),
        [new KeyGesture(Key.OemComma, ModifierKeys.Control, "Ctrl+,")]);

    /// <summary>Bring a pane into view; the parameter is its id from <see cref="Panes"/>.</summary>
    public static readonly RoutedUICommand ShowPane = new("Show Pane", nameof(ShowPane), typeof(MainCommands));

    /// <summary>Open a pane in the workspace on screen, whatever its home (the Window menu); the parameter is its id.</summary>
    public static readonly RoutedUICommand ShowPaneHere = new("Show Pane Here", nameof(ShowPaneHere), typeof(MainCommands));

    /// <summary>Switch workspace; the parameter is the <see cref="Workspace"/> name.</summary>
    public static readonly RoutedUICommand SetWorkspace = new("Set Workspace", nameof(SetWorkspace), typeof(MainCommands));
    public static readonly RoutedUICommand GoTo = new("Go to…", nameof(GoTo), typeof(MainCommands), [new KeyGesture(Key.K, ModifierKeys.Control)]);
    public static readonly RoutedUICommand ResetLayout = new("Reset This Workspace", nameof(ResetLayout), typeof(MainCommands));
    public static readonly RoutedUICommand SaveLayoutAs = new("Save Layout As…", nameof(SaveLayoutAs), typeof(MainCommands));
    public static readonly RoutedUICommand About = new("About", nameof(About), typeof(MainCommands));
}

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly Dictionary<Workspace, DockWorkspace> _workspaces = [];
    private readonly string _workspaceFile;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;

        var folder = Path.GetDirectoryName(PlannerDatabase.DefaultPath())!;
        _workspaceFile = Path.Combine(folder, "workspace.txt");
        viewModel.Workspace = LastWorkspace();
        foreach (var (workspace, dock) in Docks())
        {
            var space = new DockWorkspace(dock, workspace, viewModel, folder);
            // Only the workspace on screen says which document is in front (the Rocket pane follows it).
            space.ActiveDocumentChanged += id => { if (_viewModel.Workspace == workspace) _viewModel.DocumentFocused(id); };
            _workspaces[workspace] = space;
        }
        ApplyDockTheme();
        foreach (var space in _workspaces.Values) space.Load();
        BuildPaneMenus();
        Loaded += (_, _) => WorkspaceChanged();

        viewModel.PaneRequested += (id, activate) => ShowPane(id, activate);
        // A report kept open in a tab of its own (double-click in Tracking), in the workspace on screen.
        viewModel.Vessels.OpenReportRequested += (doc, inPlace) => Current.ShowReport(doc, viewModel.Vessels.CloseReport, inPlace);
        viewModel.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.Workspace)) WorkspaceChanged(); };
        SystemEvents.UserPreferenceChanged += UserPreferenceChanged;
        viewModel.Mission.AskToSave = message => MessageBox.Show(this, message, "KSP Flight Planner",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        {
            MessageBoxResult.Yes => true,
            MessageBoxResult.No => false,
            _ => null,
        };
        viewModel.Mission.ShowMissionWizard = wizard =>
        {
            if (new MissionWizardWindow(wizard) { Owner = this }.ShowDialog() != true) return false;
            ShowPane(Panes.Mission); // the new mission, open in Mission Planning
            return true;
        };
        viewModel.Mission.ShowProgramWizard = wizard =>
        {
            if (new ProgramWizardWindow(wizard) { Owner = this }.ShowDialog() != true) return false;
            ShowPane(Panes.Missions); // the new program, picked in Saved missions (which switches to Mission Planning)
            return true;
        };
        viewModel.Mission.ShowExport = choice => new ExportMissionWindow(choice) { Owner = this }.ShowDialog() == true;
        viewModel.Mission.ShowImport = choice =>
        {
            if (new ImportWizardWindow(choice) { Owner = this }.ShowDialog() != true) return false;
            ShowPane(Panes.Missions); // the imported missions, in Saved missions
            return true;
        };
        viewModel.Mission.PickImportFile = () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import missions",
                Filter = $"Mission files (*{KspFlightPlanner.Data.MissionPackage.Extension};*.json)|*{KspFlightPlanner.Data.MissionPackage.Extension};*.json|All files (*.*)|*.*",
            };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        };
        viewModel.Mission.ShowProblem = (title, message) => MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        viewModel.Mission.Confirm = message => MessageBox.Show(this, message, "KSP Flight Planner",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        viewModel.Mission.PickVessels = rows =>
        {
            var picker = new LinkVesselsWindow(rows) { Owner = this };
            return picker.ShowDialog() == true ? picker.Chosen : null;
        };
        viewModel.Mission.Alert = message => MessageBox.Show(this, message, "KSP Flight Planner", MessageBoxButton.OK, MessageBoxImage.Information);
        viewModel.FlightLog.Confirm = message => MessageBox.Show(this, message, "KSP Flight Planner",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        viewModel.Sync.OtherSaveFound += () => Dispatcher.BeginInvoke(AskToSwitchSave);
        Closing += (_, e) =>
        {
            viewModel.Mission.ProgramReport?.SaveNow(); // a program's last edit, if still waiting
            if (!viewModel.Mission.ConfirmDiscard())
            {
                e.Cancel = true;
                return;
            }
            foreach (var space in _workspaces.Values) space.Save();
            try { File.WriteAllText(_workspaceFile, _viewModel.Workspace.ToString()); }
            catch (IOException) { }
        };
        Closed += (_, _) =>
        {
            SystemEvents.UserPreferenceChanged -= UserPreferenceChanged;
            viewModel.FlightLog.Recorder.Dispose(); // stores the flight being recorded
            viewModel.Sync.Dispose();
            viewModel.Link.Dispose();
        };
    }

    private IEnumerable<(Workspace, AvalonDock.DockingManager)> Docks() =>
    [
        (Workspace.MissionControl, ControlDock),
        (Workspace.Engineering, EngineeringDock),
        (Workspace.MissionPlanning, PlanningDock),
        (Workspace.Flight, FlightDock),
    ];

    private DockWorkspace Current => _workspaces[_viewModel.Workspace];

    // The app opens in the workspace it was closed in.
    private Workspace LastWorkspace()
    {
        try
        {
            if (File.Exists(_workspaceFile) && Enum.TryParse<Workspace>(File.ReadAllText(_workspaceFile).Trim(), out var last)) return last;
        }
        catch (IOException) { }
        return Workspace.MissionPlanning;
    }

    // Each workspace's floating windows show only with it; its front document becomes the one that counts.
    private void WorkspaceChanged()
    {
        foreach (var space in _workspaces.Values) space.SetFloatingVisible(space.Workspace == _viewModel.Workspace);
        Current.ReportActiveDocument();
    }

    /// <summary>
    /// Shows a pane where you are when it's open here, used everywhere (<see cref="PaneInfo.Shared"/>) or at home here;
    /// otherwise switches to its home workspace first. <paramref name="here"/> always opens it in this workspace.
    /// </summary>
    private void ShowPane(string id, bool activate = true, bool here = false)
    {
        if (Panes.Find(id) is not { } info) return;
        if (!here && !info.Shared && info.Home != _viewModel.Workspace && !Current.IsOpen(id)) _viewModel.Workspace = info.Home;
        Current.Show(id, activate);
    }

    // Window menu: one submenu of panes per workspace (listed under their home), opened in the workspace on screen.
    private void BuildPaneMenus()
    {
        var at = WindowMenu.Items.IndexOf(PaneMenusStart) + 1;
        foreach (var workspace in Workspaces.All)
        {
            var sub = new MenuItem { Header = workspace.Title() + " panes" };
            foreach (var pane in Panes.All.Where(p => p.Home == workspace).OrderBy(p => p.IsDocument).ThenBy(p => p.Title, StringComparer.CurrentCulture))
            {
                sub.Items.Add(new MenuItem
                {
                    Header = pane.Title.Replace("_", "__"),
                    Command = MainCommands.ShowPaneHere,
                    CommandParameter = pane.Id,
                    ToolTip = pane.Hint,
                });
            }
            WindowMenu.Items.Insert(at++, sub);
        }
    }

    // Window › Layouts: the saved layouts of the workspace on screen, to apply or delete.
    private void LayoutsMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != LayoutsMenu) return;
        while (LayoutsMenu.Items.Count > 2) LayoutsMenu.Items.RemoveAt(2); // keeps "Save layout as…" and its separator
        var names = Current.NamedLayouts();
        if (names.Count == 0)
        {
            LayoutsMenu.Items.Add(new MenuItem { Header = $"No saved layouts for {_viewModel.Workspace.Title()}", IsEnabled = false });
            return;
        }
        foreach (var name in names)
        {
            var item = new MenuItem { Header = name.Replace("_", "__"), ToolTip = $"Put the panes of {_viewModel.Workspace.Title()} as they were saved" };
            item.Click += (_, _) =>
            {
                if (!Current.Apply(name))
                    MessageBox.Show(this, $"The layout \"{name}\" couldn't be read.", "KSP Flight Planner", MessageBoxButton.OK, MessageBoxImage.Warning);
            };
            LayoutsMenu.Items.Add(item);
        }
        LayoutsMenu.Items.Add(new Separator());
        var delete = new MenuItem { Header = "_Delete" };
        foreach (var name in names)
        {
            var item = new MenuItem { Header = name.Replace("_", "__") };
            item.Click += (_, _) =>
            {
                if (MessageBox.Show(this, $"Delete the saved layout \"{name}\"?", "KSP Flight Planner", MessageBoxButton.YesNo, MessageBoxImage.Question) ==
                    MessageBoxResult.Yes) Current.Delete(name);
            };
            delete.Items.Add(item);
        }
        LayoutsMenu.Items.Add(delete);
    }

    private void SaveLayoutAs_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var name = AskLayoutName();
        if (string.IsNullOrWhiteSpace(name) || DockWorkspace.SafeName(name).Length == 0) return;
        if (Current.NamedLayouts().Contains(DockWorkspace.SafeName(name), StringComparer.OrdinalIgnoreCase) &&
            MessageBox.Show(this, $"Replace the saved layout \"{name}\"?", "KSP Flight Planner", MessageBoxButton.YesNo, MessageBoxImage.Question) !=
            MessageBoxResult.Yes) return;
        try
        {
            Current.SaveAs(name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"The layout couldn't be saved: {ex.Message}", "KSP Flight Planner", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // A small name prompt (WPF has none of its own).
    private string? AskLayoutName()
    {
        var box = new TextBox { MinWidth = 280, Margin = new Thickness(0, 6, 0, 12) };
        var ok = new Button { Content = "Save", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } };
        var panel = new StackPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                new TextBlock { Text = $"Name for this {_viewModel.Workspace.Title()} layout (floating windows and their screens are kept):", TextWrapping = TextWrapping.Wrap, MaxWidth = 320 },
                box,
                buttons,
            },
        };
        var dialog = new Window
        {
            Title = "Save layout as",
            Content = panel,
            Owner = this,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => box.Focus();
        return dialog.ShowDialog() == true ? box.Text.Trim() : null;
    }

    private void ApplyDockTheme()
    {
        foreach (var (_, dock) in Docks()) DockTheme.Apply(dock);
    }

    // Windows switched light/dark or the accent colour: Fluent follows by itself, the docking frame needs recolouring.
    private void UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            Dispatcher.BeginInvoke(ApplyDockTheme, DispatcherPriority.ApplicationIdle);
    }

    // CanExecute is first queried during InitializeComponent, before _viewModel is set.
    private void HasSave_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _viewModel?.Sync.HasSave == true;

    private void HasSaveChosen_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _viewModel?.Sync.PersistentPath is not null;

    private void Settings_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var settings = new SettingsViewModel(_viewModel.Sync.Settings, _viewModel.Sync.Parts);
        if (new SettingsWindow(settings) { Owner = this }.ShowDialog() != true) return;
        // The open mission belongs to the current save: offer to save it before another save's missions replace it.
        if (settings.Result.KspSaveName != _viewModel.Sync.SaveName && !_viewModel.Mission.ConfirmDiscard()) return;
        _viewModel.Sync.Apply(settings.Result);
    }

    private bool _askingSave;

    /// <summary>
    /// The game is playing another save than the planner's: warn, and offer to switch to it. "No" carries on as it is
    /// (nothing recorded) without asking again for this save; the status bar keeps the warning and can ask again.
    /// </summary>
    private void AskToSwitchSave()
    {
        var sync = _viewModel.Sync;
        if (_askingSave || !sync.PlayingOtherSave) return;
        _askingSave = true;
        try
        {
            var mine = sync.SaveName;
            const string Paused = "Until they match, the planner won't record flights or lay the live game over {0}'s vessels, " +
                                  "so nothing from KSP ends up in {0}'s plans or flight log.";
            if (sync.PlayingSave is { } other)
            {
                var answer = MessageBox.Show(this,
                    $"KSP is playing the save \"{other}\", but the planner is set to \"{mine}\".\n\n{string.Format(Paused, mine)}\n\n" +
                    $"Switch the planner to {other}?",
                    "KSP is playing another save", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                // Switching brings in the other save's missions: offer to save the open one first.
                if (answer == MessageBoxResult.Yes && sync.PlayingSave == other && _viewModel.Mission.ConfirmDiscard())
                    sync.Apply(sync.Settings with { KspSaveName = other });
                else sync.DismissOtherSave();
            }
            else
            {
                MessageBox.Show(this,
                    $"KSP doesn't seem to be playing \"{mine}\": its game mode or vessels don't match that save.\n\n" +
                    $"{string.Format(Paused, mine)}\n\nPick the save KSP is playing in File › Settings.",
                    "KSP is playing another save", MessageBoxButton.OK, MessageBoxImage.Warning);
                sync.DismissOtherSave();
            }
        }
        finally
        {
            _askingSave = false;
        }
    }

    private void OtherSave_Click(object sender, RoutedEventArgs e) => AskToSwitchSave();

    private async void ConnectKsp_Executed(object sender, ExecutedRoutedEventArgs e) => await _viewModel.Link.ToggleAsync();

    private SurfaceBakeWindow? _bakeWindow;

    /// <summary>KSP › Bake Surface Data: one window at a time, left open beside the planner.</summary>
    private void BakeSurface_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_bakeWindow is { IsLoaded: true })
        {
            _bakeWindow.Activate();
            return;
        }
        if (_viewModel.NewSurfaceBake is not { } create) return;
        _bakeWindow = new SurfaceBakeWindow(create()) { Owner = this };
        _bakeWindow.Closed += (_, _) => _bakeWindow = null;
        _bakeWindow.Show();
    }

    private async void Reload_Executed(object sender, ExecutedRoutedEventArgs e) => await _viewModel.Sync.ReloadAsync();

    private async void Import_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        await _viewModel.Sync.ReloadAsync(); // pick up anything KSP saved since the last read
        if (!_viewModel.Sync.HasSave) return;
        var import = new ImportVesselsViewModel(_viewModel.Sync);
        var window = new ImportVesselsWindow(import) { Owner = this };
        if (window.ShowDialog() == true && import.ImportedIds.Count > 0)
        {
            _viewModel.Locations.SelectLocation(import.ImportedIds[0]);
            ShowPane(Panes.Location);
        }
        if (window.WantsCleanUp) CleanUpImports();
    }

    private async void CleanUpImports_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        await _viewModel.Sync.ReloadAsync();
        CleanUpImports();
    }

    private void CleanUpImports()
    {
        if (_viewModel.Sync.HasSave) new CleanUpImportsWindow(_viewModel.Mission.OldImports()) { Owner = this }.ShowDialog();
    }

    private async void ReadPartData_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_viewModel.Sync.Settings.KspInstallPath is { } install) await _viewModel.Sync.Parts.ReadAsync(install);
    }

    private void OpenDataFolder_Executed(object sender, ExecutedRoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo { FileName = Path.GetDirectoryName(PlannerDatabase.DefaultPath())!, UseShellExecute = true });

    // A list picking an item only brings its detail forward; keyboard focus stays in the list.
    private void ShowPane_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Parameter is string id)
            ShowPane(id, activate: e.OriginalSource is not (Views.LocationListView or Views.VesselListView or Views.FlightListView or Views.PartListView));
    }

    private void ShowPaneHere_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Parameter is string id) ShowPane(id, here: true);
    }

    private void SetWorkspace_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Enum.TryParse<Workspace>(e.Parameter?.ToString(), out var workspace)) _viewModel.Workspace = workspace;
    }

    private void ResetLayout_Executed(object sender, ExecutedRoutedEventArgs e) => Current.Reset();

    /// <summary>Ctrl+K: open any tool, mission, program, vessel, location or workspace by name.</summary>
    private void GoTo_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var palette = new Views.PaletteWindow(PaletteItems()) { Owner = this };
        palette.Left = Left + (ActualWidth - palette.Width) / 2;
        palette.Top = Top + 90;
        palette.Show();
    }

    private List<Views.PaletteItem> PaletteItems()
    {
        var vm = _viewModel;
        var items = new List<Views.PaletteItem>();
        foreach (var w in Workspaces.All) items.Add(new(w.Title(), "Workspace", () => vm.Workspace = w));
        foreach (var pane in Panes.All.OrderBy(p => p.Title, StringComparer.CurrentCulture))
            items.Add(new(pane.Title, (pane.IsDocument ? "Document · " : "Pane · ") + pane.Home.Title(), () => ShowPane(pane.Id)));
        foreach (var m in vm.Mission.SavedMissions)
        {
            var item = m;
            items.Add(new(m.Title, "Mission · " + Views.PaletteText.State(m.Mission.Info.State), () =>
            {
                if (vm.Mission.OpenMissionCommand.CanExecute(item)) vm.Mission.OpenMissionCommand.Execute(item);
                ShowPane(Panes.Mission);
            }));
        }
        foreach (var p in vm.Mission.MissionTree.Where(p => p.Program is not null))
        {
            var node = p;
            items.Add(new(p.Title, "Program", () =>
            {
                vm.Mission.TreeSelected(node);
                ShowPane(Panes.Missions);
            }));
        }
        foreach (var v in Views.PaletteText.Walk(vm.Vessels.Tree, i => i.Children).Where(i => i.Key is not null))
        {
            var item = v;
            items.Add(new(v.Title, v.Vessel is not null ? "Vessel · " + v.Vessel.Type : "Design", () =>
            {
                vm.Vessels.Select(item);
                item.IsSelected = true;
                ShowPane(Panes.Vessel);
            }));
        }
        foreach (var l in Views.PaletteText.Walk(vm.Locations.Tree, i => i.Children).Where(i => i.Body is not null || i.Location is not null))
        {
            var item = l;
            items.Add(new(l.Title, l.IsCustom ? "Location" : "Body", () =>
            {
                vm.Locations.Select(item);
                item.IsSelected = true;
                ShowPane(Panes.Location);
            }));
        }
        return items;
    }

    private void About_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        MessageBox.Show(this, $"KSP Flight Planner {BuildInfo.Version}{(BuildInfo.Branch is "" ? "" : $" ({BuildInfo.Branch})")}\nBrick Road Software\n\nMission planning for Kerbal Space Program. " +
                              "Every formula is explained in the Math Guide (F1).",
            "About KSP Flight Planner", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Exit_Executed(object sender, ExecutedRoutedEventArgs e) => Close();
}
