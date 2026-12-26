using System.Windows;
using KspFlightPlanner.App.Views;

namespace KspFlightPlanner.App;

/// <summary>
/// The four jobs the window is set up for, each with its own arrangement of panes: overseeing the agency, taking craft
/// apart, planning missions, and flying them.
/// </summary>
public enum Workspace { MissionControl, Engineering, MissionPlanning, Flight }

public static class Workspaces
{
    /// <summary>In the order of the buttons and Ctrl+1…4.</summary>
    public static readonly IReadOnlyList<Workspace> All = [Workspace.MissionControl, Workspace.Engineering, Workspace.MissionPlanning, Workspace.Flight];

    public static string Title(this Workspace workspace) => workspace switch
    {
        Workspace.MissionControl => "Mission Control",
        Workspace.Engineering => "Engineering",
        Workspace.MissionPlanning => "Mission Planning",
        _ => "Flight",
    };

    /// <summary>Lower-case name used in file names (layout-missionplanning.v2.xml).</summary>
    public static string FileName(this Workspace workspace) => workspace.ToString().ToLowerInvariant();
}

/// <summary>
/// One dockable piece of the main window. Any pane can be docked anywhere, in any workspace; <paramref name="IsDocument"/>
/// panes start as tabs in the middle (Legs &amp; phases, Transfer Planner…), the rest at the side (Mission, Rocket…).
/// <paramref name="Home"/> is the workspace it's listed under in the Window menu and opens in when another screen asks for it.
/// </summary>
public sealed record PaneInfo(string Id, string Title, bool IsDocument, Workspace Home, Func<MainViewModel, FrameworkElement> Create)
{
    /// <summary>Tool panes open on this side when they aren't in the layout yet.</summary>
    public bool OpensOnRight { get; init; }

    /// <summary>A pane to open as a tab next to, when it's in the layout (otherwise <see cref="OpensOnRight"/> decides).</summary>
    public string? OpensBeside { get; init; }

    /// <summary>Used in every workspace: asked for from anywhere, it opens where you are instead of switching to its home.</summary>
    public bool Shared { get; init; }

    /// <summary>Tooltip in the Window menu.</summary>
    public string? Hint { get; init; }

    /// <summary>A property of the pane's view model its tab title follows ("KRS-01 Report"); null keeps <see cref="Title"/>.</summary>
    public string? TitlePath { get; init; }
}

/// <summary>Every pane the window can show. The ids are stored in the saved window layouts, so don't rename them.</summary>
public static class Panes
{
    // Tool panes
    public const string Mission = "mission";
    public const string Missions = "missions";
    public const string Notes = "notes";
    public const string Locations = "locations";
    public const string Vessels = "vessels";
    public const string Rocket = "rocket";
    public const string Flights = "flights";
    public const string FromHere = "fromhere";
    public const string FlightLog = "flightlog";
    public const string Parts = "parts";
    public const string Part = "part";
    public const string Windows = "windows";
    public const string Designs = "designs";
    public const string Crew = "crew";

    // Documents
    public const string Legs = "legs";
    public const string DvMap = "dvmap";
    public const string Location = "location";
    public const string Vessel = "vessel";
    public const string Transfer = "transfer";
    public const string Rendezvous = "rendezvous";
    public const string Resonant = "resonant";
    public const string Flight = "flight";
    public const string FlightReport = "flightreport";
    public const string FlightCompare = "flightcompare";
    public const string TechTree = "techtree";
    public const string Engineering = "engineering";
    public const string Design = "design";
    public const string Aerobraking = "aerobraking";
    public const string Guide = "guide";
    public const string Survey = "survey";
    public const string Science = "science";
    public const string RelayGroups = "relaygroups";
    public const string Asteroids = "asteroids";
    public const string Overview = "overview";
    public const string MissionReport = "missionreport";
    public const string ProgramReport = "programreport";
    public const string Programs = "programs";
    public const string Astronaut = "astronaut";
    public const string KerbinResources = "kerbinresources";
    public const string Dispatcher = "dispatcher";

    private const Workspace Control = Workspace.MissionControl;
    private const Workspace Build = Workspace.Engineering;
    private const Workspace Plan = Workspace.MissionPlanning;
    private const Workspace Fly = Workspace.Flight;

    public static readonly IReadOnlyList<PaneInfo> All =
    [
        // Mission Control: the fleet, places, the flight record and the agency's standing work.
        new(Overview, "Overview", true, Control, vm => new MissionControlView { DataContext = vm.Control })
            { Hint = "Alerts, operations and what's coming up" },
        new(Programs, "Programs", false, Control, vm => new ProgramListView { DataContext = vm.Control })
            { Hint = "Every program and its missions: double-click for the report" },
        // The ids stay "vessels" and "vessel" for saved layouts: the pane is Tracking, the document its Report tab.
        new(Vessels, "Tracking", false, Control, vm => new VesselListView { DataContext = vm.Vessels })
            { Shared = true, Hint = "Everything in the save (craft, stations, relays, asteroids…): pick one for its report" },
        new(Locations, "Locations", false, Control, vm => new LocationListView { DataContext = vm.Locations }) { Shared = true },
        new(Crew, "Crew", false, Control, vm => new CrewListView { DataContext = vm.Crew })
            { Shared = true, OpensBeside = Vessels, Hint = "Every kerbal: where they sit and their duty. Move them and put them on duty (Kerbin Resources)" },
        new(FlightLog, "Flight log", false, Control, vm => new FlightLogListView { DataContext = vm.FlightLog })
            { Shared = true, OpensOnRight = true, Hint = "Every flight recorded while connected" },
        new(Vessel, "Report", true, Control, vm => new VesselsView { DataContext = vm.Vessels })
            { Shared = true, TitlePath = nameof(ViewModels.VesselsViewModel.ReportTitle), Hint = "The report on what's picked in Tracking (double-click a row to keep one open in its own tab)" },
        new(Location, "Location", true, Control, vm => new LocationsView { DataContext = vm.Locations }) { Shared = true },
        new(KerbinResources, "Kerbin Resources", true, Control, vm => new KerbinResourcesView { DataContext = vm.KerbinResources })
            { Shared = true, Hint = "The manager's window: posts (KSC, stations, bases) by SOI, who's at each, and their shift rotas" },
        new(Dispatcher, "Dispatcher", true, Control, vm => new DispatcherView { DataContext = vm.Dispatcher })
            { Shared = true, Hint = "Automations: routine runs the game does by itself, step by step, with alerts when one is blocked" },
        new(Astronaut, "Astronaut", true, Control, vm => new AstronautView { DataContext = vm.Crew })
            { Shared = true, TitlePath = nameof(ViewModels.CrewViewModel.ReportTitle), Hint = "The file of the kerbal picked in Crew: record, this week, routes and controller experience, flights" },
        new(FlightReport, "Flight report", true, Control, vm => new FlightReportView { DataContext = vm.FlightLog.Report })
            { Shared = true, Hint = "The flight picked in the Flight log" },
        new(FlightCompare, "Compare flights", true, Control, vm => new FlightCompareView { DataContext = vm.FlightLog.Compare })
            { Shared = true, Hint = "One rocket's flights side by side" },
        new(RelayGroups, "Relay groups", true, Control, vm => new RelayGroupsView { DataContext = vm.RelayGroups })
            { Shared = true, Hint = "Relays round a body that should share one orbit, evenly spaced: how far each is off, and its fuel" },
        new(Asteroids, "Asteroids", true, Control, vm => new AsteroidsView { DataContext = vm.Asteroids })
            { Shared = true, Hint = "Every asteroid and comet in the save: capture candidates, passes by a planet or moon, signals running out" },
        new(Survey, "Ore survey", true, Control, vm => new SurveyView { DataContext = vm.Survey })
            { Shared = true, Hint = "A station's engineer maps the ore of the body it orbits" },
        new(Science, "Science", true, Control, vm => new ScienceView { DataContext = vm.Science })
            { Shared = true, Hint = "Where each experiment still pays: science left per biome and situation" },

        // Engineering: designs and parts.
        new(Designs, "Designs", false, Build, vm => new DesignListView { DataContext = vm.Designs })
            { Hint = "Every saved design in the save's VAB and SPH: pick one for its report" },
        new(Design, "Design report", true, Build, vm => new VesselsView { DataContext = vm.Designs })
            { TitlePath = nameof(ViewModels.DesignsViewModel.ReportTitle), Hint = "The design picked in Designs: stage-by-stage Δv, and the ships in the save built from it" },
        new(Rocket, "Rocket", false, Build, vm => new RocketPaneView { DataContext = vm }) { OpensOnRight = true },
        new(Parts, "Parts", false, Build, vm => new PartListView { DataContext = vm.Parts }) { OpensOnRight = true, OpensBeside = Rocket },
        new(Part, "Part", false, Build, vm => new PartDetailView { DataContext = vm.Parts.Detail }) { OpensOnRight = true, OpensBeside = Notes },
        // The craft sheet keeps the old Engineering id, so "Check the ship" and saved links still find it; the engine
        // chart, power budget and CommNet are its tabs now.
        new(Engineering, "Craft sheet", true, Build, vm => new CraftSheetView { DataContext = vm.CraftSheet })
            { Hint = "A design taken apart: propulsion, engine chart, power & heat, comms, and what the open mission needs of it" },
        new(TechTree, "Tech tree", true, Build, vm => new TechTreeView { DataContext = vm.TechTree }),

        // Mission Planning: the mission and its leg planners.
        new(Mission, "Mission", false, Plan, vm => new MissionStopsView { DataContext = vm.Mission }),
        new(Missions, "Saved missions", false, Plan, vm => new MissionListView { DataContext = vm.Mission }),
        new(Notes, "Notes", false, Plan, vm => new MissionNotesView { DataContext = vm.Mission }) { OpensOnRight = true },
        new(Windows, "Transfer windows", false, Plan, vm => new TransferWindowsView { DataContext = vm.Windows })
            { Shared = true, OpensOnRight = true, Hint = "The next launch window to each planet, soonest first" },
        new(Legs, "Legs & phases", true, Plan, vm => new MissionLegsView { DataContext = vm.Mission }),
        new(MissionReport, "Mission report", true, Plan, vm => new MissionReportView { DataContext = vm.Mission })
            { Shared = true, Hint = "The open mission as a report: purpose, objectives, risks, outcome, and where its vessels are now" },
        new(ProgramReport, "Program report", true, Plan, vm => new ProgramReportView { DataContext = vm.Mission.ProgramReport })
            { Shared = true, Hint = "The program picked in Saved missions (or the open mission's) as a report: objectives, milestones, destinations, its missions" },
        new(DvMap, "Δv map", true, Plan, vm => new DvMapView { DataContext = vm.Mission }),
        new(Transfer, "Transfer Planner", true, Plan, vm => new TransferPlannerView { DataContext = vm.Transfer }),
        new(Rendezvous, "Rendezvous", true, Plan, vm => new RendezvousView { DataContext = vm.Rendezvous }),
        new(Resonant, "Resonant Orbits", true, Plan, vm => new ResonantOrbitView { DataContext = vm.Resonant }),
        new(Aerobraking, "Aerobraking", true, Plan, vm => new AerobrakingView { DataContext = vm.Aerobraking })
            { Hint = "What each pass through a planet's air does to your orbit" },
        new(Guide, "Math Guide", true, Plan, _ => new GuideView()) { Shared = true },

        // Flight: flying a plan against the live game.
        new(Flights, "Flights", false, Fly, vm => new FlightListView { DataContext = vm.Flight }),
        new(FromHere, "From here", false, Fly, vm => new FromHereView { DataContext = vm.FromHere }) { OpensOnRight = true },
        new(Flight, "Flight", true, Fly, vm => new FlightView { DataContext = vm.Flight }),
    ];

    public static PaneInfo? Find(string id) => All.FirstOrDefault(p => p.Id == id);
}
