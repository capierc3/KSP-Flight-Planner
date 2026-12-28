using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.App.ViewModels;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App;

public partial class App : Application
{
    /// <summary>
    /// A fault in the window's own code (a click handler, a binding) is written to crash.log beside the database and shown,
    /// and the app carries on: losing the window over one bad click costs more than the half-done action it was on.
    /// </summary>
    private void OnUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        var log = Path.Combine(Path.GetDirectoryName(PlannerDatabase.DefaultPath())!, "crash.log");
        try { File.AppendAllText(log, $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss}  v{typeof(App).Assembly.GetName().Version}\n{e.Exception}\n\n"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        e.Handled = true;
        MessageBox.Show($"Something went wrong: {e.Exception.Message}\n\nThe planner kept running; what you were doing may not have finished. Details are in\n{log}",
            "KSP Flight Planner", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OnStartup(object sender, StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;
        FieldFocus.Hook();
        SelectAllOnFocus();
        HideClearButtons();
        try
        {
            var database = new PlannerDatabase(PlannerDatabase.DefaultPath());
            database.Initialize();

            var bodies = new BodyRepository(database);
            var maps = new DvMapRepository(database);
            var locations = new CustomLocationRepository(database);
            var events = new PlannerEvents();
            var settings = new SettingsRepository(database);
            var link = new KspLink(() => settings.Load());
            var sync = new SaveSync(database, settings, bodies, locations, new PartData(new PartCatalogRepository(database)), events, link);
            var designs = new DesignLibrary(sync);
            var availability = new PartAvailability(sync, new TechPlanRepository(database), events);
            var flights = new FlightRepository(database);
            var bakes = new SurfaceBakeRepository(database);
            var rotation = new BodyRotation(bakes, link);
            var stockBodies = bodies.GetSystems().FirstOrDefault(s => s.Name == BodyRepository.StockSystemName) is { } stock
                ? bodies.GetBodies(stock.Id).ToDictionary(b => b.Name)
                : [];
            var missions = new MissionRepository(database);
            var survey = new SurveyTracker(sync, new SurveyRepository(database), link, events);
            // Background trips the game finds off course are planned again from where the ship is (kept alive by the link's event).
            _ = new RouteWatch(sync, link);
            // The game's copy of the Jobs and who they need (docs/DISPATCHER.md).
            var automations = new AutomationRepository(database);
            var jobSync = new JobSync(new JobRepository(database), automations, new VesselProfileRepository(database), sync, link);
            // Running automations: how they're going, and the trips they ask for.
            var dispatch = new DispatchWatch(sync, link, rotation);
            var mission = new MissionBuilderViewModel(maps, locations, events, designs, bodies, missions, settings, sync, bakes, flights);
            var engineering = new EngineeringViewModel(designs, sync, availability, mission);
            var flight = new FlightViewModel(flights, sync, events, rotation, missions);
            var logs = new FlightLogRepository(database);
            // The Rocket pane says how the picked design has flown: the flight log keeps rockets by their name at launch.
            mission.FlightHistory = name =>
            {
                var flown = logs.GetAll().Where(l => l.VesselName == name).Select(l => logs.Get(l.Id)?.WithoutRailsSamples()).OfType<Core.Ksp.FlightLog>().ToList();
                if (flown.Count == 0) return null;
                var bodies = sync.StockBodies();
                var toOrbit = flown.Select(l => Core.Ksp.FlightAnalysis.Analyze(l, b => bodies.GetValueOrDefault(b)).Ascent)
                    .Where(a => a is { ReachedOrbit: true }).Select(a => a!.DeltaVSpent).ToList();
                return $"Flown {(flown.Count == 1 ? "once" : $"{flown.Count} times")}" +
                       (toOrbit.Count > 0 ? $" · Δv to orbit {toOrbit.Average():N0} m/s on average, best {toOrbit.Min():N0}" : "");
            };
            var recorder = new FlightRecorder(link, sync, new FlightLogRepository(database))
            {
                // A new log is linked to the planner flight being flown with that vessel.
                FlightFor = name => flight.SelectedFlight is { Craft.Name: var craft } f && craft == name ? f.Id : null,
            };
            recorder.LogsChanged += mission.RefreshFlown;
            // A vessel's page lists its flights: found by launch time, so they follow it through renames (or tagged by hand).
            var profiles = new VesselProfiles(new VesselProfileRepository(database), sync);
            // A docked vessel's role (Station Module or another) says whether it's part of the station or a craft.
            sync.RoleChoice = profiles.CraftByRole;
            // One store for relay groups: a group named in the fleet list shows in the Relay groups pane, and back.
            var relayGroups = new RelayGroupRepository(database);
            var vessels = new VesselsViewModel(sync, profiles, relayGroups)
            {
                FlightsOf = v => sync.Save is { } save ? Core.Ksp.FlightLogs.LogsOf(v, save, logs.GetAll()).ToList() : [],
                Link = link,
                CrewDuty = new Services.CrewDutyMemory(settings),
            };
            recorder.LogsChanged += vessels.RefreshDetail;
            // A mission's linked craft shows its flight logs too.
            mission.FlightsOf = vessels.FlightsOf;
            recorder.LogsChanged += mission.RefreshCraftInfo;
            var windows = new TransferWindowsViewModel(bodies, sync);
            var crew = new CrewViewModel(sync, new Services.CrewRosterMemory(settings), new KerbalProfileRepository(database));
            var viewModel = new MainViewModel(
                mission,
                new LocationsViewModel(bodies, maps, locations, events, bakes),
                vessels,
                new TransferPlannerViewModel(bodies, locations, events, sync, flights),
                new RendezvousViewModel(sync, locations, events, designs, flights, maps, bakes, rotation),
                new ResonantOrbitViewModel(bodies, new ConstellationRepository(database), sync, flights, events),
                flight,
                new FromHereViewModel(sync, flights, events, rotation, recorder),
                sync,
                link,
                events)
            {
                TechTree = new TechTreeViewModel(availability),
                Parts = new PartsViewModel(availability),
                Engineering = engineering,
                EngineChart = new EngineChartViewModel(sync, availability),
                CommNet = new CommNetViewModel(sync, availability, engineering),
                PowerBudget = new PowerBudgetViewModel(sync, availability, engineering),
                FlightLog = new FlightLogViewModel(new FlightLogRepository(database), recorder, sync, events,
                    new FlightReportViewModel(new FlightLogRepository(database), sync),
                    new FlightCompareViewModel(new FlightLogRepository(database), sync)),
                Windows = windows,
                Control = new MissionControlViewModel(missions, settings, sync, link, flight, windows, mission),
                Survey = new SurveyViewModel(survey, sync, link),
                Designs = new DesignsViewModel(sync, designs, profiles, missions),
                RelayGroups = new RelayGroupsViewModel(relayGroups, new ConstellationRepository(database), sync, link),
                Asteroids = new AsteroidsViewModel(sync, designs, () => mission.LaunchToLowOrbitDv),
                Crew = crew,
                KerbinResources = new KerbinResourcesViewModel(sync, crew),
                Dispatcher = new DispatcherViewModel(automations, new JobRepository(database), sync, link, dispatch, jobSync, new AutomationChecker(sync, rotation, new JobRepository(database), new VesselProfileRepository(database))),
                Science = new ScienceViewModel(new ScienceRepository(database), sync, link, events, rotation.Bake) { Map = () => mission.Map },
                Aerobraking = new AerobrakingViewModel(bodies, sync),
                NewSurfaceBake = () => new SurfaceBakeViewModel(link, bakes, events, stockBodies),
            };
            // A blocked automation shows in the Overview's alerts too.
            viewModel.Control.MoreAlerts = () => viewModel.Dispatcher.Urgent.Select(a => new ControlAlertRow(a.Text, a.CanClear, () => viewModel.Dispatcher.ClearAlert(a)));
            viewModel.Dispatcher.UrgentChanged += viewModel.Control.Refresh;
            // A mission's ship found again under its new id: its "no longer in the save" goes.
            sync.ShipsFollowed += moved => { if (moved) viewModel.Control.Refresh(); };
            // An analysed biome's best spots are spots to land at ("Ore survey").
            mission.SurveySpots = survey.Spots;
            viewModel.FromHere.SurveySpots = survey.Spots;
            viewModel.FromHere.Profiles = profiles;
            // Landmarks are found by the survey: hidden until a narrow-band covers them, anomalies unknown until visited.
            Func<Core.Models.CelestialBody, IReadOnlyList<Core.Models.Landmark>> visible = b => survey.Landmarks(b).Where(l => l.Shown).Select(l => l.ToLandmark()).ToList();
            mission.VisibleLandmarks = visible;
            viewModel.FromHere.VisibleLandmarks = visible;
            viewModel.Locations.VisibleLandmarks = visible;
            // The tech tree follows the picked part, so an open tree shows where it comes from. Only a different part
            // moves it: the Part pane also refreshes when the plan changes, and that mustn't undo a pick in the tree.
            string? shownPart = null;
            viewModel.Parts.Detail.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(PartDetailViewModel.Item) || viewModel.Parts.Detail.Item?.Part is not { } part) return;
                if (part.Name == shownPart) return;
                shownPart = part.Name;
                if (part.TechRequired is { } node) viewModel.TechTree.SelectNode(node);
            };
            void OpenNode(string id)
            {
                viewModel.TechTree.SelectNode(id);
                viewModel.RequestPane(Panes.TechTree);
            }
            viewModel.Parts.Detail.OpenNodeRequested += OpenNode;
            // Picking in the Engineering document brings the Rocket pane (a stage) or the Part pane (a part) into view,
            // leaving keyboard focus in the document's list.
            viewModel.Engineering.StagePicked += () => viewModel.RequestPane(Panes.Rocket, activate: false);
            void ShowPart(PartItem item)
            {
                viewModel.Parts.Detail.Item = item;
                viewModel.RequestPane(Panes.Part, activate: false);
            }
            viewModel.Engineering.PartPicked += ShowPart;
            // The Flight log and the Vessels pane lead to each other, like the tracking station: a flight's vessel as it
            // is now, and a vessel's flights.
            viewModel.FlightLog.ShowVesselRequested += id =>
            {
                if (!vessels.SelectVessel(id)) return;
                viewModel.RequestPane(Panes.Vessels, activate: false);
                viewModel.RequestPane(Panes.Vessel);
            };
            vessels.MakeMissionRequested += id => mission.NewMissionForCraft(id);
            // The Crew pane: a kerbal's file in the Astronaut report.
            viewModel.Crew.OpenReportRequested += () => viewModel.RequestPane(Panes.Astronaut);
            // Kerbin Resources: a kerbal's row opens their file.
            viewModel.KerbinResources.OpenKerbalRequested += name =>
            {
                if (!crew.SelectKerbal(name)) return;
                viewModel.RequestPane(Panes.Astronaut);
            };
            // Science's Land here: the landing planned in From here, or a mission to the spot for a ship that isn't there.
            viewModel.Science.LandRequested = (ship, spot) =>
            {
                if (viewModel.FromHere.LandAt(ship, spot) is { } problem) return problem;
                viewModel.RequestPane(Panes.FromHere);
                return null;
            };
            viewModel.Science.MissionRequested = (name, definition, report) =>
            {
                if (!mission.NewMissionFrom(name, definition, report)) return;
                viewModel.RequestPane(Panes.Mission);
                viewModel.RequestPane(Panes.Legs);
            };
            // The Asteroids pane: a row's report in Tracking; a draft mission or a program for the picked ones.
            viewModel.Asteroids.OpenReportRequested += id =>
            {
                if (!vessels.SelectVessel(id)) return;
                viewModel.RequestPane(Panes.Vessels, activate: false);
                viewModel.RequestPane(Panes.Vessel);
            };
            viewModel.Asteroids.PlanMissionRequested += planned =>
            {
                if (mission.NewMissionFrom(planned.Name, planned.Definition, planned.Report, planned.ExtraDv)) viewModel.RequestPane(Panes.MissionReport);
            };
            viewModel.Asteroids.MakeProgramRequested += (name, overview, report, planned) =>
            {
                if (mission.NewProgramWith(name, overview, report, planned.Select(p => (p.Name, p.Definition, p.Report, p.ExtraDv)).ToList()) is { } programId)
                    viewModel.Control.OpenProgram(programId);
            };
            // A design report's ship opens in Tracking (it opens where you are: Tracking and its Report tab are shared).
            viewModel.Designs.OpenShipRequested += id =>
            {
                if (!vessels.SelectVessel(id)) return;
                viewModel.RequestPane(Panes.Vessels, activate: false);
                viewModel.RequestPane(Panes.Vessel);
            };
            if (mission.ProgramReport is { } programReport)
                programReport.OpenMissionRequested += id =>
                {
                    if (mission.OpenMissionById(id)) viewModel.RequestPane(Panes.MissionReport);
                };
            mission.OpenLogRequested += id =>
            {
                viewModel.FlightLog.SelectLog(id);
                viewModel.RequestPane(Panes.FlightLog, activate: false);
                viewModel.RequestPane(Panes.FlightReport);
            };
            // A relay group's page opens the Relay groups pane at its body, for spacing it.
            vessels.OpenRelayGroupsRequested += body =>
            {
                if (viewModel.RelayGroups.Bodies.Contains(body)) viewModel.RelayGroups.Body = body;
                viewModel.RequestPane(Panes.RelayGroups);
            };
            vessels.OpenLogRequested += id =>
            {
                viewModel.FlightLog.SelectLog(id);
                viewModel.RequestPane(Panes.FlightLog, activate: false);
                viewModel.RequestPane(Panes.FlightReport);
            };
            viewModel.EngineChart.PartPicked += ShowPart;
            // A row on the Transfer windows list opens that trip in the Transfer Planner, from the game's date.
            viewModel.Windows.PlanRequested += (origin, destination, ut) =>
            {
                viewModel.Transfer.PlanTrip(origin.Id, destination.Id, ut);
                viewModel.RequestPane(Panes.Transfer);
            };
            new MainWindow(viewModel).Show();
            if (sync.Settings.KrpcConnectOnStartup) _ = link.ConnectAsync();
        }
        catch (Exception ex)
        {
            // The whole exception goes to a file next to the database: a one-line message rarely says where it failed.
            var log = Path.Combine(Path.GetDirectoryName(PlannerDatabase.DefaultPath())!, "startup-error.log");
            try { File.AppendAllText(log, $"{DateTime.Now:O}\n{ex}\n\n"); }
            catch (IOException) { log = ""; }
            MessageBox.Show($"KSP Flight Planner failed to start:\n\n{ex.Message}" + (log.Length > 0 ? $"\n\nDetails: {log}" : ""),
                "Startup error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>
    /// Clicking or tabbing into any text box selects its contents, so typing replaces the value
    /// (most inputs here are numbers you overwrite, e.g. a Δv of 580 → 700). Multi-line text (notes) is left alone:
    /// there a click should put the caret where you clicked.
    /// </summary>
    private static void SelectAllOnFocus()
    {
        EventManager.RegisterClassHandler(typeof(TextBox), UIElement.GotKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler((s, _) =>
            {
                if (s is TextBox { AcceptsReturn: false } box) box.SelectAll();
            }));

        // A mouse click would otherwise place the caret and clear the selection: focus first, swallow the click.
        EventManager.RegisterClassHandler(typeof(TextBox), UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler((s, e) =>
            {
                var box = (TextBox)s;
                if (box.IsKeyboardFocusWithin || box.AcceptsReturn) return;
                box.Focus();
                e.Handled = true;
            }));
    }

    /// <summary>
    /// Fluent text boxes show a ✕ to clear them while focused. It covers short number boxes (the inclination's "180"),
    /// and select-all on focus already lets you type over or delete the value, so it's hidden everywhere.
    /// </summary>
    private static void HideClearButtons() =>
        EventManager.RegisterClassHandler(typeof(TextBox), UIElement.GotKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler((s, _) =>
            {
                // The theme's visual states show it on focus (animations beat a local Visibility), so give it no room instead.
                foreach (var clear in Descendants((TextBox)s).OfType<Button>().Where(b => b.Name == "DeleteButton"))
                {
                    clear.MinWidth = clear.Width = clear.MaxWidth = 0; // the button style's MinWidth would win over MaxWidth
                    clear.Margin = new Thickness(0);
                    clear.Focusable = false;
                }
            }));

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var below in Descendants(child)) yield return below;
        }
    }
}
