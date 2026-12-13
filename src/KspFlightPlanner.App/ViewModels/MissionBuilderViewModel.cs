using System.Collections.ObjectModel;
using System.Globalization;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

public sealed partial class MissionBuilderViewModel : ObservableObject, IFlagOwner
{
    private readonly DvMapRepository _maps;
    private readonly CustomLocationRepository _locations;
    private readonly PlannerEvents _events;
    private readonly DesignLibrary? _designs;
    private IReadOnlyDictionary<string, CelestialBody> _bodies;

    private static Dictionary<string, CelestialBody> StockBodies(BodyRepository? bodies) =>
        bodies?.GetSystems().FirstOrDefault(s => s.Name == BodyRepository.StockSystemName) is { } stock
            ? bodies.GetBodies(stock.Id).ToDictionary(b => b.Name)
            : [];
    private DeltaVMap? _map;
    private DesignChoice? _selectedDesign;
    private DesignCheckResult? _check;

    private bool _useAerobraking = true;
    private bool _includePlaneChanges;
    private bool _suspend;
    private readonly SaveSync? _sync;
    private readonly SurfaceBakeRepository? _surfaceBakes;
    private readonly FlightRepository? _flights;

    public MissionBuilderViewModel(DvMapRepository maps, CustomLocationRepository locations,
        PlannerEvents events, DesignLibrary? designs = null, BodyRepository? bodies = null,
        MissionRepository? missions = null, SettingsRepository? settings = null, SaveSync? sync = null,
        SurfaceBakeRepository? bakes = null, FlightRepository? flights = null)
    {
        _surfaceBakes = bakes;
        _flights = flights;
        _missions = missions;
        if (missions is not null)
        {
            ProgramReport = new ProgramReportViewModel(missions, () => _map, () => sync?.Now, () => sync?.InstallPath);
            ProgramReport.Saved += ProgramSavedFromReport;
        }
        // Flags, landed craft and waypoints in the save are landing spots: keep the pickers in step with the game.
        _sync = sync;
        // Craft in flight can be checked too: their fuel changes with the save.
        if (sync is not null) sync.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SaveSync.Save)) return;
            RefreshLegs();
            RefreshDesignChoices();
        };
        _settings = settings;
        // Surface gravity and pressure for the lander TWR check (stock system, like the Δv map).
        _bodies = StockBodies(bodies);
        _designs = designs;
        if (designs is not null) designs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DesignLibrary.Entries)) RefreshDesignChoices();
        };
        RefreshDesignChoices();
        _maps = maps;
        _locations = locations;
        _events = events;
        _baseMap = maps.GetMap();
        _map = MapWithPlaces();

        // Custom locations are managed on the Locations pane; keep the stop pickers and map in step with it.
        _events.LocationsChanged += _ => OnLocationsChanged();
        // Another save chosen (the window has offered to save this mission): carry on with that save's missions.
        _events.SaveChanged += OpenLastMission;
        // A new bake gives landing spots ground heights and approach terrain.
        // A new bake gives the bodies the game's values (BakeMerge).
        _events.SurfaceDataChanged += _ =>
        {
            _bodies = StockBodies(bodies);
            RefreshLegs();
        };

        AddStopCommand = new RelayCommand(AddStop, () => _map is not null);
        MoveStopUpCommand = new RelayCommand<StopViewModel>(s => MoveStop(s, -1), s => Stops.IndexOf(s) > 0);
        MoveStopDownCommand = new RelayCommand<StopViewModel>(s => MoveStop(s, +1), s => Stops.IndexOf(s) < Stops.Count - 1);
        RemoveStopCommand = new RelayCommand<StopViewModel>(RemoveStop, _ => Stops.Count > 1);
        ReverseStopsCommand = new RelayCommand(ReverseStops, () => Stops.Count > 1);
        AddPhaseCommand = new RelayCommand(AddPhase);
        RemovePhaseCommand = new RelayCommand<PhaseViewModel>(RemovePhase, _ => Phases.Count > 1);
        ResetPhasesCommand = new RelayCommand(() => RebuildRoute(keepPhaseTuning: false));
        ResetMapEditsCommand = new RelayCommand(ResetMapEdits, () => EditedCount > 0);
        OpenTransferCommand = new RelayCommand<StopViewModel>(OpenTransfer, s => s is not null && s.CanHaveTransfer);
        RemoveTransferCommand = new RelayCommand<StopViewModel>(RemoveTransfer, s => s?.HasTransfer == true);
        OpenDeployCommand = new RelayCommand<StopViewModel>(OpenDeploy, s => s is not null && s.CanDeploy);
        OpenRendezvousCommand = new RelayCommand<StopViewModel>(OpenRendezvous, s => s is not null && s.CanHaveRendezvous);
        RemoveRendezvousCommand = new RelayCommand<StopViewModel>(RemoveRendezvous, s => s?.HasRendezvous == true);
        RemoveDeployCommand = new RelayCommand<StopViewModel>(RemoveDeploy, s => s?.HasDeploy == true);
        AddLandingCommand = new RelayCommand<StopViewModel>(AddLanding, s => s?.OffersLanding == true);
        RemoveLandingCommand = new RelayCommand<StopViewModel>(s => s.Landing = null, s => s?.HasLanding == true);
        FlyLandingCommand = new RelayCommand<StopViewModel>(FlyLanding, s => _flights is not null && s is { HasLanding: true, LandingBodyName: not null });
        NewMissionCommand = new RelayCommand(() =>
        {
            if (!ConfirmDiscard()) return;
            if (!NewMissionFromWizard(_treeProgram?.Id)) NewMission();
        });
        SaveMissionCommand = new RelayCommand(() => SaveMission(), () => _missions is not null && _map is not null);
        SaveMissionAsCommand = new RelayCommand(SaveMissionAs, () => _missions is not null && _map is not null);
        OpenMissionCommand = new RelayCommand<SavedMissionItem>(item => { if (ConfirmDiscard()) OpenMission(item.Mission); },
            item => item is not null && item.Mission.Id != MissionId);
        DeleteMissionCommand = new RelayCommand<SavedMissionItem>(DeleteMission, item => item is not null);
        FlyMissionCommand = new RelayCommand(FlyMission, () => _flights is not null && _map is not null && Stops.Count > 1);
        FlySavedMissionCommand = new RelayCommand<SavedMissionItem>(item => FlySavedMission(item.Mission.Id), item => item is not null && _flights is not null);
        _events.FlyMissionRequested += FlySavedMission;
        _events.MissionProgressed += ShowProgress;
        InitAdding();
        InitVessels();

        if (_map is not null)
        {
            SyncNodes();
            OpenLastMission();
        }
        RefreshSavedMissions();
    }

    /// <summary>The stop picker's entries.</summary>
    public ObservableCollection<StopChoice> Nodes { get; } = [];
    public ObservableCollection<StopViewModel> Stops { get; } = [];
    public ObservableCollection<PhaseViewModel> Phases { get; } = [];
    public ObservableCollection<LegRowViewModel> Legs { get; } = [];

    // ---------------- Custom locations (managed on the Locations pane) ----------------

    /// <summary>Custom locations changed: refresh the map and stop pickers, and move stops off deleted locations.</summary>
    private void OnLocationsChanged()
    {
        MoveStopsOffMissingLocations();
        ReloadMap();
    }

    /// <summary>Stops pointing at a deleted custom location move to the location's parent orbit.</summary>
    private void MoveStopsOffMissingLocations()
    {
        if (_map is null) return;
        var remaining = _locations.GetAll().Select(l => l.Key).ToHashSet();
        _suspend = true;
        foreach (var stop in Stops.Where(s => s.NodeKey.StartsWith("custom.") && !remaining.Contains(s.NodeKey) && !IsPlaceKey(s.NodeKey)))
        {
            var fallback = _map.TryGet(stop.NodeKey, out var node) ? _map.ParentOf(node)?.Key : null;
            stop.NodeKey = fallback ?? "kerbin.lo";
        }
        _suspend = false;
    }

    /// <summary>
    /// Keeps the stop-picker list in step with the map without clearing it (clearing would blank the pickers). A planet's
    /// or moon's orbits are one "Orbit" entry: its low orbit, whose height the stop then sets (see <see cref="ShowOrbit"/>).
    /// </summary>
    private void SyncNodes()
    {
        if (_map is null) return;
        var desired = new List<StopChoice>();
        foreach (var n in _map.Nodes.Where(n => !n.IsCustom))
        {
            if (!FoldsIntoOrbit(n)) desired.Add(new StopChoice(n.Key, n.DisplayName));
            else if (n.Kind == "LowOrbit") desired.Add(new StopChoice(n.Key, $"{n.BodyName} — Orbit"));
            desired.AddRange(_map.ChildrenOf(n).Where(c => c.IsCustom && !FoldsIntoOrbit(c)).Select(c => new StopChoice(c.Key, c.DisplayName)));
        }
        var keys = desired.Select(n => n.Key).ToHashSet();
        foreach (var stale in Nodes.Where(n => !keys.Contains(n.Key)).ToList()) Nodes.Remove(stale);
        for (var i = 0; i < desired.Count; i++)
        {
            if (i < Nodes.Count && Nodes[i].Key == desired[i].Key) { if (Nodes[i] != desired[i]) Nodes[i] = desired[i]; }
            else Nodes.Insert(i, desired[i]);
        }
    }

    /// <summary>Phases for the rocket diagram: last phase on top, launch at the bottom.</summary>
    public IEnumerable<PhaseViewModel> PhasesTopDown => Phases.Reverse().ToList();

    public RelayCommand AddStopCommand { get; }
    public RelayCommand<StopViewModel> MoveStopUpCommand { get; }
    public RelayCommand<StopViewModel> MoveStopDownCommand { get; }
    public RelayCommand<StopViewModel> RemoveStopCommand { get; }
    public RelayCommand ReverseStopsCommand { get; }
    public RelayCommand AddPhaseCommand { get; }
    public RelayCommand<PhaseViewModel> RemovePhaseCommand { get; }
    public RelayCommand ResetPhasesCommand { get; }
    public RelayCommand ResetMapEditsCommand { get; }

    // ---------------- Leg tools ----------------

    /// <summary>The route as the Δv map gives it, before leg tools replace any values.</summary>
    private IReadOnlyList<RouteSegment> _mapSegments = [];

    public RelayCommand<StopViewModel> OpenTransferCommand { get; }
    public RelayCommand<StopViewModel> RemoveTransferCommand { get; }

    public RelayCommand<StopViewModel> OpenDeployCommand { get; }
    public RelayCommand<StopViewModel> RemoveDeployCommand { get; }
    public RelayCommand<StopViewModel> AddLandingCommand { get; }
    public RelayCommand<StopViewModel> RemoveLandingCommand { get; }
    public RelayCommand<StopViewModel> FlyLandingCommand { get; }

    /// <summary>
    /// Hands the stop's landing to Fly mode as a flight. When the craft being flown is already in orbit around the body,
    /// it flies it and the Flight pane plans the burns from its orbit at once; otherwise they're planned once it gets there.
    /// </summary>
    private void FlyLanding(StopViewModel stop)
    {
        if (_flights is null || stop.Landing is not { } leg || stop.LandingBodyName is not { } bodyName) return;
        var craft = _sync?.ActiveCraft;
        var there = craft is not null && _sync!.OrbitOf(craft)?.BodyName == bodyName;
        var flight = new Flight
        {
            Name = $"Land at {leg.Target.Name}",
            Kind = FlightKind.Landing,
            BodyName = bodyName,
            Landing = leg,
            Craft = there ? craft : null,
            Note = there ? null : $"Once your lander is in orbit around {bodyName}, switch to it in KSP and click \"Use the craft I'm flying\": " +
                                  "the burns are planned from its real orbit.",
        };
        _events.RequestOpenFlight(_flights.Add(flight));
    }

    public RelayCommand FlyMissionCommand { get; }
    public RelayCommand<SavedMissionItem> FlySavedMissionCommand { get; }

    /// <summary>Set by the window: tells the user something (why a mission can't be flown).</summary>
    public Action<string>? Alert { get; set; }

    /// <summary>
    /// Hands the open mission to Fly mode as a flight: its stops as steps, each planned from the craft's real orbit when
    /// it gets there and the rest from where the step before leaves it. The craft being flown flies it when it's at the
    /// mission's start (on the pad, or in orbit there); otherwise it's planned from the start until one is picked.
    /// </summary>
    private void FlyMission()
    {
        if (_flights is null || _map is null) return;
        try
        {
            // Flying it again replaces its last flight, keeping the crafts chosen there for vessels not linked to the save.
            var earlier = _missionId is { } mid ? _flights.GetAll().Where(f => f.MissionId == mid).ToList() : [];
            var flight = MissionFlight(_missionId, DisplayName, ToDefinition(), _map, Location, earlier, useActiveCraft: true);
            foreach (var old in earlier) _flights.Delete(old.Id);
            var flightId = _flights.Add(flight);
            // A Draft or Ready mission is in flight from now.
            if (_missionId is { } missionId && _missions?.StartFlying(missionId, _sync?.Now) is not null) ShowProgress(missionId);
            _events.RequestOpenFlight(flightId);
        }
        catch (ArgumentException ex)
        {
            Alert?.Invoke($"Can't fly this mission: {ex.Message}");
        }
    }

    /// <summary>
    /// A mission as a Fly mode flight, unplanned: its stops as steps from the first not done, each vessel flying as the
    /// save craft it's linked to. Crafts chosen and steps set to Traffic Control on its <paramref name="earlier"/> flights
    /// are kept; with <paramref name="useActiveCraft"/> an unlinked first vessel is the craft being flown when that's
    /// where the mission starts. Throws ArgumentException when the mission can't be flown (a stop off the map…).
    /// </summary>
    private Flight MissionFlight(long? missionId, string name, MissionDefinition definition, DeltaVMap map, Func<long, CustomLocation?> location,
        IReadOnlyList<Flight> earlier, bool useActiveCraft)
    {
        var (start, steps) = MissionFlights.Steps(definition, map, _bodies, location);
        // Steps already done (ticked, or flown before) aren't flown again.
        var index = FirstStepToFly(definition, steps);
        var tag = steps.ElementAtOrDefault(index)?.VesselTag ?? definition.AllVessels[0].Tag;
        FlightCraft? Chosen(string tag) => earlier.Select(f => f.VesselTag == tag && f.Craft is not null ? f.Craft : f.Vessels.FirstOrDefault(v => v.Tag == tag)?.Craft)
            .FirstOrDefault(c => c is not null);
        // Steps set to Traffic Control there stay so (the same stop, kind and event).
        var traffic = earlier.SelectMany(f => f.Steps).Where(s => s.ByTraffic).Select(s => (s.StopIndex, s.Kind, s.EventIndex)).ToHashSet();
        steps = steps.Select(s => traffic.Contains((s.StopIndex, s.Kind, s.EventIndex)) && MissionTraffic.TrafficCanFly(s) ? s with { ByTraffic = true } : s).ToList();
        var vessels = definition.AllVessels.Select(v => new FlightVessel(v.Tag, v.Name,
            v.SaveVesselId is { } id ? new FlightCraft(_sync?.FindVessel(id)?.Name ?? v.Name, id) : Chosen(v.Tag))).ToList();
        var craft = vessels.First(v => v.Tag == tag).Craft
                    ?? (useActiveCraft && _sync?.ActiveCraft is { } active && _sync.WhereIs(active) is var (body, _, _) && (body is null || body == start.BodyName) ? active : null);
        return new Flight
        {
            Name = name,
            Kind = FlightKind.Mission,
            BodyName = start.BodyName,
            Craft = craft,
            MissionId = missionId,
            VesselTag = tag,
            Vessels = vessels,
            MissionStart = start,
            Steps = steps,
            StepIndex = index,
        };
    }

    /// <summary>
    /// Missions in flight that no flight follows get one in Fly mode, as Fly this mission would make it (without opening
    /// it). Then any mission flight whose step being flown is one a running Traffic Control trip is flying (the step's
    /// ship, going where the step goes) is marked as Traffic Control's, so Fly mode follows that trip. Returns the
    /// missions changed, by name; nothing is planned here (Fly mode plans a flight when it's opened, and reads a Traffic
    /// Control trip's burns from the add-on).
    /// </summary>
    /// <param name="trips">The add-on's trips under way: the ship's name in the game and where it's going.</param>
    public IReadOnlyList<string> FollowMissionsInFlight(IReadOnlyList<(string Vessel, string Destination)> trips)
    {
        if (_flights is null || _missions is null || _baseMap is null) return [];
        var changed = new List<string>();
        var flights = _flights.GetAll();
        var followed = flights.Where(f => f.MissionId is not null).Select(f => f.MissionId!.Value).ToHashSet();
        foreach (var mission in _missions.GetAll().Where(m => m.Info is { State: MissionState.InFlight, IsRecord: false } && !followed.Contains(m.Id)))
        {
            try
            {
                var places = (mission.Definition.Places ?? []).Where(p => p.IsMissionPlace).ToDictionary(p => p.Id);
                var map = CustomLocations.WithPlaces(_baseMap, places.Values, _bodies);
                var flight = MissionFlight(mission.Id, mission.Name, mission.Definition, map,
                    id => places.TryGetValue(id, out var p) ? p : _locations.Get(id), [], useActiveCraft: false);
                if (flight.StepIndex >= flight.Steps.Count) continue; // every step done: nothing to follow
                _flights.Add(WithTrafficTrip(flight, trips) ?? flight);
                followed.Add(mission.Id);
                changed.Add(mission.Name);
            }
            catch (ArgumentException)
            {
                // Can't be flown as it stands (a stop off the map…): the alert stays, and Fly this mission says why.
            }
        }
        foreach (var flight in flights.Where(f => f is { Kind: FlightKind.Mission, TrafficStep: null }))
            if (WithTrafficTrip(flight, trips) is { } following)
            {
                _flights.Update(following);
                changed.Add(flight.Name);
            }
        if (changed.Count > 0) _events.RaiseFlightsChanged();
        return changed;
    }

    /// <summary>
    /// <paramref name="flight"/> with its step being flown handed to Traffic Control, when one of <paramref name="trips"/>
    /// is that step's ship (linked to the save) going where the step goes; else null.
    /// </summary>
    private Flight? WithTrafficTrip(Flight flight, IReadOnlyList<(string Vessel, string Destination)> trips)
    {
        if (flight.TrafficStep is not null || flight.Steps.ElementAtOrDefault(flight.StepIndex) is not { } step || !MissionTraffic.TrafficCanFly(step)) return null;
        var tag = flight.TagOfStep(flight.StepIndex);
        if ((flight.Vessels.FirstOrDefault(v => v.Tag == tag)?.Craft ?? (tag == flight.VesselTag ? flight.Craft : null)) is not { SaveVesselId: { } shipId } craft) return null;
        var shipName = _sync?.FindVessel(shipId)?.Name ?? craft.Name;
        var targetName = step.Target?.SaveVesselId is { } targetId ? _sync?.FindVessel(targetId)?.Name : null;
        string? NameOfTag(string t) => flight.Vessels.FirstOrDefault(v => v.Tag == t)?.Craft is { } c
            ? c.SaveVesselId is { } id && _sync?.FindVessel(id)?.Name is { Length: > 0 } saved ? saved : c.Name
            : null;
        var trip = trips.FirstOrDefault(t => string.Equals(t.Vessel, shipName, StringComparison.OrdinalIgnoreCase)
                                             && MissionTraffic.TripFliesStep(flight.Steps, flight.StepIndex, tag ?? "", t.Destination, NameOfTag, targetName));
        if (trip.Vessel is null) return null;
        var steps = flight.Steps.ToList();
        steps[flight.StepIndex] = step with { ByTraffic = true };
        return flight.WithStepVessel() with { Steps = steps, TrafficStep = flight.StepIndex, TrafficVessel = trip.Vessel, TrafficVesselId = shipId };
    }

    /// <summary>Flies a saved mission: opens it first (offering to save the one open) unless it's the one open.</summary>
    private void FlySavedMission(long id)
    {
        if (id != _missionId)
        {
            if (_missions?.Get(id) is not { } mission || !ConfirmDiscard()) return;
            OpenMission(mission);
        }
        FlyMission();
    }

    /// <summary>Starts a landing at a spot: the save's first flag if there is one, else the first landmark, else 0°, 0°.</summary>
    private void AddLanding(StopViewModel stop)
    {
        var targets = stop.LandingTargets;
        stop.Landing = new LandingLeg(targets.FirstOrDefault(t => t.Source == "Flag") ?? targets.FirstOrDefault()
                                      ?? new LandingTarget("Entered spot", "Entered", 0, 0));
    }

    /// <summary>A stop's transfer leg should be opened in the Transfer Planner.</summary>
    public event Action<TransferLegLink>? TransferRequested;

    /// <summary>A stop's constellation deployment should be opened in Resonant Orbits.</summary>
    public event Action<DeployLink>? DeployRequested;

    public RelayCommand<StopViewModel> OpenRendezvousCommand { get; }
    public RelayCommand<StopViewModel> RemoveRendezvousCommand { get; }

    /// <summary>A stop's rendezvous leg should be opened on the Rendezvous pane.</summary>
    public event Action<RendezvousLegLink>? RendezvousRequested;

    /// <summary>The Rendezvous link for the leg arriving at <paramref name="owner"/> (a stop), if it still has a rendezvous.</summary>
    public RendezvousLegLink? RendezvousLinkFor(object owner) =>
        owner is StopViewModel { HasRendezvous: true } stop && Stops.Contains(stop) ? RendezvousLink(stop) : null;

    private RendezvousLegLink? RendezvousLink(StopViewModel stop)
    {
        var index = Stops.IndexOf(stop);
        if (_map is null || index < 1 || index > _mapSegments.Count) return null;
        var legs = _mapSegments[index - 1].Legs;
        if (FindRendezvous(legs, Stops[index - 1], stop, PlacedLocations()) is not { } span
            || Location(span.TargetLocationId) is not { } target) return null;
        var title = $"Stop {index} → {index + 1}: {_map[Stops[index - 1].NodeKey].DisplayName} → {_map[stop.NodeKey].DisplayName}";
        return new RendezvousLegLink(stop, title, span, legs[span.Start].From.AltitudeM ?? 80_000, stop.Rendezvous,
            plan => stop.Rendezvous = plan)
        {
            EarliestUt = ArrivalAt(index - 1),
            Target = target,
            Chaser = span.ChaserLocationId is { } chaser ? Location(chaser) : null,
        };
    }

    private RendezvousSpan? FindRendezvous(IReadOnlyList<RouteLeg> legs, StopViewModel from, StopViewModel to, HashSet<long> placed) =>
        LegTools.FindRendezvous(legs, _map![from.NodeKey], _map[to.NodeKey], placed.Contains);

    private HashSet<long> PlacedLocations() =>
        _locations.GetAll().Concat(_places.Values).Where(l => l.IsPlaced).Select(l => l.Id).ToHashSet();

    private void OpenRendezvous(StopViewModel stop)
    {
        if (RendezvousLink(stop) is { } link) RendezvousRequested?.Invoke(link);
    }

    private void RemoveRendezvous(StopViewModel stop)
    {
        stop.Rendezvous = null;
        RouteChanged?.Invoke();
    }

    /// <summary>The stops or the whole mission changed: tools open on a leg should check it's still there.</summary>
    public event Action? RouteChanged;

    /// <summary>The Transfer Planner link for the leg arriving at <paramref name="owner"/> (a stop), if it still has a transfer.</summary>
    public TransferLegLink? TransferLinkFor(object owner) =>
        owner is StopViewModel { HasTransfer: true } stop && Stops.Contains(stop) ? TransferLink(stop) : null;

    private TransferLegLink? TransferLink(StopViewModel stop)
    {
        var index = Stops.IndexOf(stop);
        if (_map is null || index < 1 || index > _mapSegments.Count) return null;
        var segment = _mapSegments[index - 1];
        if (LegTools.FindTransfer(segment.Legs, _bodies) is not { } span) return null;
        var title = $"Stop {index} → {index + 1}: {_map[Stops[index - 1].NodeKey].DisplayName} → {_map[stop.NodeKey].DisplayName}";
        return new TransferLegLink(stop, title, span, stop.Transfer, choice => stop.Transfer = choice) { EarliestUt = ArrivalAt(index - 1) };
    }

    /// <summary>The Resonant Orbits link for the deployment at <paramref name="owner"/> (a stop), if it still has one.</summary>
    public DeployLink? DeployLinkFor(object owner) =>
        owner is StopViewModel { HasDeploy: true } stop && Stops.Contains(stop) ? DeployLink(stop) : null;

    private DeployLink? DeployLink(StopViewModel stop)
    {
        var index = Stops.IndexOf(stop);
        if (_map is null || index < 1 || !CanDeployAt(_map[stop.NodeKey])) return null;
        var node = _map[stop.NodeKey];
        return new DeployLink(stop, $"Stop {index + 1}: {node.DisplayName}", _bodies[node.BodyName], node.AltitudeM!.Value, stop.Deploy,
            choice => stop.Deploy = choice with { PhaseIndex = stop.Deploy?.PhaseIndex });
    }

    /// <summary>A deployment needs a circular orbit to release into (custom locations can be elliptical).</summary>
    private bool CanDeployAt(DvMapNode node) =>
        LegTools.CanDeploy(node, _bodies)
        && (node.CustomLocationId is not { } id || Location(id)?.IsCircular == true);

    private void OpenDeploy(StopViewModel stop)
    {
        if (DeployLink(stop) is { } link) DeployRequested?.Invoke(link);
    }

    private void RemoveDeploy(StopViewModel stop)
    {
        stop.Deploy = null;
        RouteChanged?.Invoke();
    }

    private void OpenTransfer(StopViewModel stop)
    {
        if (TransferLink(stop) is { } link) TransferRequested?.Invoke(link);
    }

    private void RemoveTransfer(StopViewModel stop)
    {
        stop.Transfer = null;
        RouteChanged?.Invoke();
    }

    /// <summary>The deployment at each stop worked out (null where there is none or it doesn't work), by stop index.</summary>
    private DeployResult?[] _deploys = [];

    /// <summary>Each leg with its tools applied (segment i arrives at stop i + 1), and each stop told what its leg offers.</summary>
    private IReadOnlyList<RouteSegment> ApplyTools(IReadOnlyList<RouteSegment> segments)
    {
        _mapSegments = segments;
        Stops[0].SetTools(false, null);
        Stops[0].SetRendezvous(false, false);
        Stops[0].SetLanding(null, null, []);
        Stops[0].SetLaunch(false, null, false);
        Stops[0].SetArrival(false, null);
        var placed = PlacedLocations();
        _deploys = new DeployResult?[Stops.Count];
        for (var i = 0; i < Stops.Count; i++)
        {
            var node = _map![Stops[i].NodeKey];
            var canDeploy = i > 0 && CanDeployAt(node);
            _deploys[i] = canDeploy && Stops[i].Deploy is { } step
                ? LegTools.EvaluateDeploy(node, step, _bodies, continues: i < Stops.Count - 1)
                : null;
            Stops[i].SetDeploy(canDeploy, _deploys[i]);
            ShowOrbit(Stops[i], node);
        }
        _arrivals = new double?[Stops.Count];
        var launches = new List<(int Segment, LaunchPlan Plan)>();
        var applied = segments.Select((segment, index) =>
        {
            var stop = Stops[segment.ToStop];
            var transfer = stop.Transfer is { } choice ? LegTools.EvaluateTransfer(segment.Legs, choice, _bodies) : null;
            stop.SetTools(LegTools.FindTransfer(segment.Legs, _bodies) is not null, transfer);
            var rendezvousSpan = FindRendezvous(segment.Legs, Stops[segment.ToStop - 1], stop, placed);
            var rendezvous = stop.Rendezvous is { } plan && rendezvousSpan is { } span && plan.TargetLocationId == span.TargetLocationId ? plan : null;
            var earliest = ArrivalAt(segment.ToStop - 1);
            stop.SetRendezvous(rendezvousSpan is not null, rendezvous is not null, rendezvous?.StartsBefore(earliest) == true);
            _arrivals[segment.ToStop] = rendezvous?.ArrivalUt ?? transfer?.Window.ArrivalUt;

            var landingBody = LegTools.FindLanding(segment.Legs) >= 0 ? _bodies.GetValueOrDefault(segment.Legs[^1].To.BodyName) : null;
            var landing = stop.Landing is { } spot && landingBody is not null ? LegTools.EvaluateLanding(segment.Legs, spot, _bodies, name => _surfaceBakes?.Get(name)) : null;
            stop.SetLanding(landingBody?.Name, landing, landingBody is null ? [] : Landing.Targets(landingBody, _sync?.Save, SurveySpots?.Invoke(landingBody.Name), VisibleLandmarks?.Invoke(landingBody)));

            var legs = rendezvous is not null ? LegTools.ApplyRendezvous(segment.Legs, rendezvousSpan!, rendezvous, earliest)
                : transfer is not null ? LegTools.ApplyTransfer(segment.Legs, transfer)
                : segment.Legs;
            if (landing is not null) legs = LegTools.ApplyLanding(legs, landing);

            // A rendezvous from KSC picks its own launch into the target's plane.
            var canLaunch = rendezvous is null && LegTools.FindLaunch(segment.Legs, _bodies) >= 0;
            var launch = canLaunch && stop.Launch is { } inclined ? LegTools.EvaluateLaunch(segment.Legs, inclined, _bodies) : null;
            if (launch is not null)
            {
                legs = LegTools.ApplyLaunch(legs, launch);
                launches.Add((index, launch));
            }
            stop.SetLaunch(canLaunch, launch, launch is not null && MeasuresPlaneChanges(segments, index, launch.Body.Name));

            // Into an orbit of another body: the approach is tilted on the way (a rendezvous matches the craft's plane itself).
            var canArrive = !canLaunch && rendezvous is null && rendezvousSpan is null && LegTools.FindArrival(segment.Legs, _bodies) >= 0;
            var arrival = canArrive && stop.Arrival is { } inclinedArrival ? LegTools.EvaluateArrival(segment.Legs, inclinedArrival, _bodies) : null;
            if (arrival is not null) legs = LegTools.ApplyArrival(legs, arrival);
            stop.SetArrival(canArrive, arrival);
            return ReferenceEquals(legs, segment.Legs) ? segment : segment with { Legs = legs };
        }).ToList();
        foreach (var (index, plan) in launches)
            applied = LegTools.MeasurePlaneChanges(applied, index, plan, Location).ToList();
        return applied;
    }

    /// <summary>The mission goes on (from segment <paramref name="index"/>) to a custom orbit around the body before landing or leaving it.</summary>
    private static bool MeasuresPlaneChanges(IReadOnlyList<RouteSegment> segments, int index, string bodyName) =>
        segments.Skip(index).SelectMany(s => s.Legs)
            .TakeWhile(l => l.To.BodyName == bodyName && l.To.Kind != "Surface")
            .Any(l => l.To.IsCustom);

    /// <summary>When each stop is reached, where a leg tool knows it (a transfer's or rendezvous's arrival), by stop index.</summary>
    private double?[] _arrivals = [];

    /// <summary>A new tool on the leg leaving stop <paramref name="index"/> starts no sooner than the mission gets there.</summary>
    private double? ArrivalAt(int index) => index >= 0 && index < _arrivals.Length ? _arrivals[index] : null;

    // ---------------- Map view bindings ----------------

    public DeltaVMap? Map => _map;
    public IReadOnlyCollection<string> RouteEdgeKeys => Legs.SelectMany(l => l.Leg.EdgeKeys).ToHashSet();
    public IReadOnlyList<string> StopKeys => Stops.Select(s => s.NodeKey).ToList();
    public int EditedCount => _map?.Nodes.Count(n => n.IsOverridden) ?? 0;
    public string EditedText => EditedCount switch
    {
        0 => "All values are the published map values.",
        1 => "1 value edited (shown in amber).",
        var n => $"{n} values edited (shown in amber).",
    };

    /// <summary>Clicking a stop on the map adds it after the last stop.</summary>
    public void AddStopFromMap(DvMapNode node)
    {
        Stops.Add(new StopViewModel(new MissionStop(node.Key), StopChanged, RefreshLegs));
        StopChanged();
    }

    /// <summary>Called by the map or the legs list when the user edits a value.</summary>
    public void EditEdge(string nodeKey, double? dv)
    {
        _maps.SetOverride(nodeKey, dv);
        ReloadMap();
    }

    // ---------------- Options ----------------

    /// <summary>Applies to every leg where aerobraking is possible.</summary>
    public bool UseAerobraking
    {
        get => _useAerobraking;
        set
        {
            if (!SetProperty(ref _useAerobraking, value)) return;
            foreach (var leg in Legs) leg.UseAerobrake = value;
            UpdateDirty();
        }
    }

    /// <summary>Adds the map's worst-case plane change Δv to every leg that has one.</summary>
    public bool IncludePlaneChanges
    {
        get => _includePlaneChanges;
        set
        {
            if (!SetProperty(ref _includePlaneChanges, value)) return;
            foreach (var leg in Legs) leg.IncludePlaneChange = value;
            UpdateDirty();
        }
    }

    public string RouteSummary => _map is null ? "" : string.Join(" → ", Stops.Select(s => _map[s.NodeKey].DisplayName));

    // ---------------- Checking a saved design ----------------

    /// <summary>"No design" plus every saved design in the linked save.</summary>
    public ObservableCollection<DesignChoice> DesignChoices { get; } = [];

    /// <summary>The design to check against the mission; refreshed (by file) when KSP saves it again.</summary>
    public DesignChoice? SelectedDesign
    {
        get => _selectedDesign;
        set
        {
            if (!SetProperty(ref _selectedDesign, value)) return;
            // The picker passes through null while the list is refilled; that isn't the user clearing the choice.
            if (value is not null) _designPath = value.IsNone ? null : value.Path;
            Recalculate();
            OnPropertyChanged(nameof(FlownText));
        }
    }

    /// <summary>What the flight log has on a rocket of this name (set by the app), or null when it hasn't flown.</summary>
    public Func<string, string?> FlightHistory { get; set; } = _ => null;

    /// <summary>The ore survey's best spots on a body (by name), offered as landing spots.</summary>
    public Func<string, IReadOnlyList<LandingTarget>>? SurveySpots { get; set; }

    /// <summary>The landmarks the survey has found on a body (hidden ones left out, docs/SURVEY.md); all of them when unset.</summary>
    public Func<CelestialBody, IReadOnlyList<Landmark>>? VisibleLandmarks { get; set; }

    /// <summary>How the picked design has flown so far, from the flight log; null if it hasn't.</summary>
    public string? FlownText => SelectedDesign?.Report?.Name is { } name ? FlightHistory(name) : null;

    /// <summary>The flight log changed: the picked design's history may have too.</summary>
    public void RefreshFlown() => OnPropertyChanged(nameof(FlownText));

    public bool HasDesign => _check is not null;

    /// <summary>Stage blocks for the design column, last stage on top (like the phases).</summary>
    public IReadOnlyList<StageBlock> StageBlocksTopDown { get; private set; } = [];

    public IReadOnlyList<PhaseCheckRow> PhaseChecks { get; private set; } = [];

    /// <summary>
    /// Margins are wiggle room, not a requirement: a design that flies the route but not every margin is still enough,
    /// just with less room for error.
    /// </summary>
    public string DesignVerdict
    {
        get
        {
            if (_check is not { } c) return "";
            var dv = c.Status switch
            {
                Coverage.Comfortable => $"Enough — {Format.Speed0(c.SpareOverMargins)} to spare beyond your margins",
                Coverage.InsideMargin => $"Enough — {Format.Speed0(c.SpareOverRequired)} to spare, inside your {Format.Speed0(c.MarginDeltaV)} of margins",
                _ => $"Not enough — short by {Format.Speed0(c.Phases.Sum(p => p.Shortfall))} before any margin",
            };
            // Δv isn't the whole story: a stage too weak for a body's gravity can't land or lift off there.
            var worst = c.Surfaces.Where(t => t.Rating is TwrRating.TooLow or TwrRating.Low)
                .OrderBy(t => t.Rating == TwrRating.TooLow ? 0 : 1).FirstOrDefault();
            if (worst is null) return dv;
            var where = worst.Event.Kind == SurfaceEventKind.Landing ? $"landing on {worst.Event.BodyName}" : $"lift-off from {worst.Event.BodyName}";
            return worst.Rating == TwrRating.TooLow
                ? $"{dv}\nBut TWR {worst.Twr:0.00} is too low for the {where}."
                : $"{dv}\nTWR {worst.Twr:0.00} is low for the {where}.";
        }
    }

    /// <summary>
    /// Comfortable / InsideMargin / Short for the verdict's colour: the Δv verdict, made amber by a low TWR and red by
    /// one below 1 at any landing or lift-off.
    /// </summary>
    public Coverage? DesignStatus
    {
        get
        {
            if (_check is not { } c) return null;
            var twr = c.Surfaces.Any(t => t.Rating == TwrRating.TooLow) ? Coverage.Short
                : c.Surfaces.Any(t => t.Rating == TwrRating.Low) ? Coverage.InsideMargin
                : Coverage.Comfortable;
            return (Coverage)Math.Max((int)c.Status, (int)twr);
        }
    }

    public string DesignDeltaVText => _check is { } c ? Format.Speed0(c.DesignDeltaV) : "";

    /// <summary>For a craft in flight: the fuel the trip burns (margins included) and what to pump in first.</summary>
    private Refuel? Refuel { get; set; }

    /// <summary>
    /// What a craft in flight needs pumped in before it leaves, in KSP's units (a unit of liquid fuel or oxidizer is
    /// 5 litres), for the whole trip and its margins; or that it already has it. Empty for a saved design.
    /// </summary>
    public string RefuelText
    {
        get
        {
            if (Refuel is not { } r || SelectedDesign?.Vessel is not { } v) return "";
            var trip = FuelText(r.Lines.Select(l => (l.DisplayName, l.Need)));
            if (!r.Fits)
                return $"The trip burns {trip} (margins included), more than {v.Name}'s tanks hold even full: " +
                       FuelText(r.Lines.Select(l => (l.DisplayName, l.Capacity))) + ". (Units as KSP shows them; one is 5 L.)";
            if (!r.NeedsFuel) return $"{v.Name} has the fuel aboard: the trip burns {trip} of it, margins included.";
            return $"Before leaving, pump in {FuelText(r.Lines.Where(l => l.Add > 0.5).Select(l => (l.DisplayName, l.Add)))}. " +
                   $"The trip burns {trip}, margins included. (Units as KSP shows them; one is 5 L.)";
        }
    }

    public bool HasRefuel => RefuelText.Length > 0;

    /// <summary>A craft already in orbit, checked against a mission that starts with a launch: say how to start where it is.</summary>
    public string StartHint =>
        SelectedDesign?.Vessel is { } v && v.IsOrbiting && LegsToCheck.FirstOrDefault()?.Leg.From.Kind == "Surface"
            ? $"{v.Name} is already in orbit, but this mission starts on the ground, so it counts a launch. To plan from where it is, " +
              "make the first stop the place it's at (import it from the Tracking pane: it shows as a place)."
            : "";

    public bool HasStartHint => StartHint.Length > 0;

    /// <summary>"120 Liquid Fuel, 147 Oxidizer".</summary>
    private static string FuelText(IEnumerable<(string Name, double Units)> fuel) =>
        string.Join(", ", fuel.Select(f => $"{f.Units:N0} {f.Name}"));

    /// <summary>Every landing and lift-off on the route with the TWR of the stage firing then.</summary>
    public IReadOnlyList<SurfaceRow> SurfaceChecks { get; private set; } = [];

    public bool HasSurfaceChecks => SurfaceChecks.Count > 0;

    /// <summary>
    /// Landings and lift-offs on the route: legs that touch down on or leave a surface, where they fall in their
    /// phase's Δv. Legs that cost nothing (parachutes, aerobraking) don't need engines, so they're left out.
    /// </summary>
    private List<SurfaceEvent> SurfaceEvents()
    {
        var events = new List<SurfaceEvent>();
        var offset = new double[Phases.Count];
        foreach (var row in LegsToCheck)
        {
            var setting = row.Setting(Phases);
            var phase = Math.Clamp(setting.PhaseIndex, 0, Phases.Count - 1);
            var dv = MissionPlanner.EffectiveDv(row.Leg, setting);
            if (dv > 0.5)
            {
                if (row.Leg.From.Kind == "Surface" && _bodies.TryGetValue(row.Leg.From.BodyName, out var from))
                    events.Add(new SurfaceEvent(SurfaceEventKind.LiftOff, phase, offset[phase], from.Name, from.SurfaceGravity,
                        from.Atmosphere?.SeaLevelPressureAtm ?? 0));
                if (row.Leg.To.Kind == "Surface" && _bodies.TryGetValue(row.Leg.To.BodyName, out var to))
                    events.Add(new SurfaceEvent(SurfaceEventKind.Landing, phase, offset[phase], to.Name, to.SurfaceGravity,
                        to.Atmosphere?.SeaLevelPressureAtm ?? 0));
            }
            offset[phase] += dv;
            if (row.Deploy is { } deploy && Phases.IndexOf(deploy.Phase) is var p and >= 0) offset[p] += deploy.Result.CarrierDv;
        }
        return events;
    }

    public string DesignHint => _designs is null || DesignChoices.Count <= 1
        ? "Link a KSP save (File › Settings) to check one of your saved designs or craft."
        : SelectedDesign?.Vessel is not null
            ? "A craft in flight is checked with what's in its tanks now (as KSP last saved it), all as one stage" +
              (ChecksOnlyWhatsLeft ? ", against the legs it hasn't flown yet (stops ticked done are behind it)." : ".")
            : "Stages fill the phases in order; vacuum Δv (the Δv map already counts atmospheric losses).";

    private void RefreshDesignChoices()
    {
        var keep = _designPath;
        DesignChoices.Clear();
        DesignChoices.Add(new DesignChoice(null, "— No design —"));
        foreach (var d in _designs?.Entries ?? [])
            if (d.Report is { Stages.Count: > 0 }) DesignChoices.Add(new DesignChoice(d, d.Title) { Report = d.Report });
        // Craft in flight with an engine of their own (docked ones too): check one for a trip from where it is.
        if (_sync is { Save: not null } sync && sync.Parts.Catalog is { } catalog)
            foreach (var v in sync.Craft.Where(v => SaveImport.IsUsuallyWanted(v) && v.Type != "Station" && v.Parts.Count > 0))
            {
                VesselReport report;
                try { report = VesselAnalysis.Analyze(v, catalog); }
                catch (Exception) { continue; }
                if (!report.Engines.Any(e => e.CountedForDeltaV)) continue;
                var where = v.DockedInId is { } stackId && sync.FindVessel(stackId) is { } stack ? $"docked at {stack.Name}" : VesselsViewModel.Situation(v.Situation);
                DesignChoices.Add(new DesignChoice(null, $"In flight: {v.Name} ({where}, {Format.Speed0(report.DeltaVVacuum)} left)")
                {
                    Vessel = v,
                    VesselReport = report,
                    Report = FuelPlan.AsDesign(v, report, catalog, sync.HomeSurfaceGravity),
                });
            }
        // Same file again (KSP re-saved it): keep it selected with its new numbers. A mission's design that isn't
        // in the list (save not read yet, file gone for now) stays remembered for when it comes back.
        _designPath = keep;
        _selectedDesign = SelectDesign(keep);
        OnPropertyChanged(nameof(SelectedDesign));
        OnPropertyChanged(nameof(DesignHint));
        if (Phases.Count > 0) Recalculate();
    }

    /// <summary>The leg row's stop is ticked: the leg there has been flown.</summary>
    private bool IsFlown(LegRowViewModel row) => row.ToStop > 0 && row.ToStop < Stops.Count && Stops[row.ToStop].IsDone;

    /// <summary>
    /// The legs the Rocket pane checks: all of them for a design, only those not flown yet for a craft in flight (what's
    /// in its tanks now has to fly what's left, not the launch it made already).
    /// </summary>
    private IReadOnlyList<LegRowViewModel> LegsToCheck =>
        SelectedDesign?.Vessel is not null ? Legs.Where(l => !IsFlown(l)).ToList() : Legs.ToList();

    /// <summary>Some legs are left out of the check: flown already by the craft being checked.</summary>
    public bool ChecksOnlyWhatsLeft => SelectedDesign?.Vessel is not null && Legs.Any(IsFlown);

    private void CheckDesign(double missionTotal)
    {
        var needs = Phases.Select(p => new PhaseNeed(p.Name, p.RequiredDv, p.MarginDv)).ToList();
        if (ChecksOnlyWhatsLeft)
        {
            // Each phase's Δv over the legs still to fly, with its margin.
            var left = LegsToCheck;
            var summaries = MissionPlanner.Summarize(Phases.Select(p => p.ToDefinition()).ToList(), left.Select(l => l.Leg).ToList(),
                left.Select(l => l.Setting(Phases)).ToList(),
                left.Where(l => l.Deploy is not null).Select(l => (Phases.IndexOf(l.Deploy!.Phase), l.Deploy!.Result.CarrierDv)).ToList());
            needs = Phases.Select((p, i) => new PhaseNeed(p.Name, summaries[i].RequiredDv, summaries[i].MarginDv)).ToList();
        }
        _check = SelectedDesign?.Report is { } report ? DesignCheck.Check(needs, report, SurfaceEvents()) : null;

        Refuel = null;
        if (_check is { } c && SelectedDesign?.Report is { } design)
        {
            var catalog = _sync?.Parts.Catalog;
            var fuel = catalog is null ? null : FuelPlan.PerPhase(design, c, catalog);
            var scale = Math.Max(missionTotal, c.DesignDeltaV);
            StageBlocksTopDown = c.Stages.Select(s =>
            {
                var main = s.Phases.OrderByDescending(p => p.DeltaV).Select(p => (int?)p.Phase).FirstOrDefault();
                var label = s.Spare > 0.5 ? $"S{s.Stage} · spare {s.Spare:N0}" : $"Stage {s.Stage}";
                var tip = string.Join("\n", s.Phases.Select(p => $"{Phases[p.Phase].Name}: {Format.Speed0(p.DeltaV)}")
                    .Append(s.Spare > 0.5 ? $"Spare: {Format.Speed0(s.Spare)}" : null).OfType<string>());
                return new StageBlock(label, Format.Speed0(s.DeltaV), main is { } m ? Phases[m].Color : "#90A4AE",
                    RocketDiagram.Height(s.DeltaV, scale), tip);
            }).Reverse().ToList();
            PhaseChecks = c.Phases.Select((p, i) =>
            {
                var stages = $"stage{(p.Stages.Distinct().Count() == 1 ? "" : "s")} {string.Join(", ", p.Stages.Distinct())}";
                var detail = p.Required + p.Margin <= 0 ? "nothing needed"
                    : p.Status switch
                    {
                        Coverage.Comfortable => stages,
                        Coverage.InsideMargin => $"{stages} · uses part of its margin",
                        _ => $"short {Format.Speed0(p.Shortfall)}",
                    };
                if (fuel is not null && fuel[i].Fuel.Count > 0) detail += " · burns " + FuelText(fuel[i].Fuel.Select(f => (f.DisplayName, f.Units)));
                return new PhaseCheckRow(p.Name, Phases[i].Color, Format.Speed0(p.Required + p.Margin), detail, p.Status);
            }).ToList();
            // A craft in flight: what to pump in before leaving, for the whole trip and its margins.
            if (SelectedDesign?.VesselReport is { } vessel && catalog is not null)
                Refuel = FuelPlan.ForTrip(vessel, catalog, c.RequiredDeltaV + c.MarginDeltaV);
        }
        SurfaceChecks = _check?.Surfaces.Select(s =>
        {
            var e = s.Event;
            var title = e.Kind == SurfaceEventKind.Landing ? $"Landing on {e.BodyName}" : $"Lift-off from {e.BodyName}";
            var where = $"{e.SurfaceGravity / VesselAnalysis.G0:0.00} g" + (e.SurfacePressureAtm > 0 ? $", {e.SurfacePressureAtm:0.###} atm" : "");
            var detail = s.Rating switch
            {
                TwrRating.NoStage => $"no stage left · {where}",
                TwrRating.TooLow => $"stage {s.Stage} · {Units.Tonnes(s.MassT)} · {where} · " +
                                    (e.Kind == SurfaceEventKind.Landing ? "can't slow the descent" : "can't lift off"),
                TwrRating.Low => $"stage {s.Stage} · {Units.Tonnes(s.MassT)} · {where} · low, little room to correct",
                _ => $"stage {s.Stage} · {Units.Tonnes(s.MassT)} · {where}",
            };
            return new SurfaceRow(title, detail, s.Stage is null ? "—" : $"{s.Twr:0.00}", s.Rating);
        }).ToList() ?? [];

        if (_check is null)
        {
            StageBlocksTopDown = [];
            PhaseChecks = [];
        }
        foreach (var p in new[] { nameof(HasDesign), nameof(StageBlocksTopDown), nameof(PhaseChecks), nameof(DesignVerdict),
                     nameof(DesignStatus), nameof(DesignDeltaVText), nameof(SurfaceChecks), nameof(HasSurfaceChecks),
                     nameof(RefuelText), nameof(HasRefuel), nameof(StartHint), nameof(HasStartHint), nameof(DesignHint), nameof(ChecksOnlyWhatsLeft) })
            OnPropertyChanged(p);
    }

    public string TotalRequiredText => Format.Speed0(Phases.Sum(p => p.RequiredDv));
    public string TotalMarginText => "+" + Format.Speed0(Phases.Sum(p => p.MarginDv));
    public string TotalText => Format.Speed0(Phases.Sum(p => p.TotalDv));

    // ---------------- Stops ----------------

    private void SetStops(IEnumerable<MissionStop> stops)
    {
        if (_map is null) return;
        _suspend = true;
        Stops.Clear();
        foreach (var s in stops)
            if (_map.TryGet(s.NodeKey, out _)) Stops.Add(new StopViewModel(s, StopChanged, RefreshLegs));
        _suspend = false;
        StopChanged();
    }

    private void StopChanged()
    {
        if (_suspend) return;
        for (var i = 0; i < Stops.Count; i++) Stops[i].SetPosition(i, Stops.Count);
        RebuildRoute(keepPhaseTuning: true);
        RouteChanged?.Invoke();
    }

    private void AddStop()
    {
        // The mission is built in order: the new stop goes at the end, starting at the last stop's location.
        Stops.Add(new StopViewModel(new MissionStop(Stops[^1].NodeKey), StopChanged, RefreshLegs));
        StopChanged();
    }

    private void MoveStop(StopViewModel stop, int delta)
    {
        var from = Stops.IndexOf(stop);
        var to = from + delta;
        if (from < 0 || to < 0 || to >= Stops.Count) return;
        Stops.Move(from, to);
        StopChanged();
    }

    private void RemoveStop(StopViewModel stop)
    {
        if (Stops.Count <= 1) return;
        Stops.Remove(stop);
        StopChanged();
    }

    private void ReverseStops()
    {
        // Each leg is flown the other way now, so the tools of the old legs don't apply.
        var reversed = Stops.Reverse().Select(s => s.ToDefinition() with { Transfer = null, Rendezvous = null }).ToList();
        SetStops(reversed);
    }

    // ---------------- Route & phases ----------------

    /// <summary>The default split last applied; while the phases still equal it, a route change re-splits them.</summary>
    private (IReadOnlyList<PhaseDefinition> Phases, IReadOnlyList<LegSetting> Legs)? _defaultSplit;

    /// <summary>
    /// Recomputes legs from the stops. While the phases are still the default split they follow the new route's
    /// defaults; once the user has changed them (<paramref name="keepPhaseTuning"/>) their phases and leg choices are
    /// kept and only new legs get defaults. Reset to defaults passes false.
    /// </summary>
    private void RebuildRoute(bool keepPhaseTuning)
    {
        if (_suspend || _map is null || Stops.Count == 0) return;
        var stops = Stops.Select(s => _map[s.NodeKey]).ToList();
        var segments = Route(stops);

        var currentPhases = Phases.Select(p => p.ToDefinition()).ToList();
        var currentSettings = Legs.Select(l => l.Setting(Phases)).ToList();
        var untouched = _defaultSplit is { } split
            && split.Phases.SequenceEqual(currentPhases) && split.Legs.SequenceEqual(currentSettings);
        if (keepPhaseTuning && !untouched)
        {
            var (kept, keptSettings) = MissionPlanner.KeepPhases(currentPhases, Legs.Select(l => l.Leg).ToList(), currentSettings,
                segments, stops, UseAerobraking, IncludePlaneChanges);
            _defaultSplit = null;
            Apply(segments, kept, keptSettings);
            return;
        }

        var (phases, settings) = MissionPlanner.DefaultPhases(segments, stops, UseAerobraking);
        settings = settings.Select(s => s with { IncludePlaneChange = IncludePlaneChanges }).ToList();
        _defaultSplit = (phases, settings);
        Apply(segments, phases, settings);
    }

    /// <summary>Reloads map values (after an edit) without touching the user's phase and leg choices.</summary>
    private void ReloadMap()
    {
        _baseMap = _maps.GetMap();
        _map = MapWithPlaces();
        SyncNodes();
        RefreshLegs();
        OnPropertyChanged(nameof(Map));
        OnPropertyChanged(nameof(EditedCount));
        OnPropertyChanged(nameof(EditedText));
    }

    /// <summary>Rebuilds the leg rows from the current stops and map, keeping phases and per-leg choices.</summary>
    private void RefreshLegs()
    {
        if (_suspend || _map is null || Stops.Count == 0) return;
        var phases = Phases.Select(p => p.ToDefinition()).ToList();
        var settings = Legs.Select(l => l.Setting(Phases)).ToList();
        var segments = Route(Stops.Select(s => _map[s.NodeKey]).ToList());
        Apply(segments, phases, settings);
    }

    private void Apply(IReadOnlyList<RouteSegment> segments, IReadOnlyList<PhaseDefinition> phases, IReadOnlyList<LegSetting> settings)
    {
        segments = ApplyTools(segments);
        Phases.Clear();
        for (var i = 0; i < phases.Count; i++) Phases.Add(new PhaseViewModel(phases[i], i, Recalculate));

        Legs.Clear();
        var number = 0;
        foreach (var segment in segments)
        {
            for (var j = 0; j < segment.Legs.Count; j++)
            {
                var stop = Stops[segment.ToStop];
                var header = j == 0
                    ? $"To stop {segment.ToStop + 1}: {_map![stop.NodeKey].DisplayName}" + (string.IsNullOrWhiteSpace(stop.Note) ? "" : $"  —  {stop.Note}")
                    : null;
                var setting = number < settings.Count ? settings[number] : new LegSetting(0, UseAerobraking, IncludePlaneChanges);
                var phase = Phases[Math.Clamp(setting.PhaseIndex, 0, Phases.Count - 1)];
                // Edits rebuild the leg rows, so defer them until the editing TextBox has finished losing focus.
                var row = new LegRowViewModel(segment.Legs[j], number + 1, header, phase, setting, Recalculate,
                    (key, dv) => System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(() => EditEdge(key, dv))) { ToStop = segment.ToStop };
                if (j == segment.Legs.Count - 1 && _deploys[segment.ToStop] is { } deploy && stop.Deploy is { } step)
                {
                    var deployPhase = step.PhaseIndex is { } p ? Phases[Math.Clamp(p, 0, Phases.Count - 1)] : phase;
                    row.Deploy = new DeployRowViewModel(
                        $"Deploy {step.SatelliteCount} satellites at {_map![stop.NodeKey].DisplayName}", deploy, deployPhase,
                        index => { stop.SetDeployPhase(index); Recalculate(); }, Phases);
                }
                Legs.Add(row);
                number++;
            }
        }

        OnPropertyChanged(nameof(RouteSummary));
        RefreshReportHeader();
        OnPropertyChanged(nameof(AddAfterText));
        OnPropertyChanged(nameof(RouteEdgeKeys));
        OnPropertyChanged(nameof(StopKeys));
        Recalculate();
    }

    private void Recalculate()
    {
        var legs = Legs.Select(l => l.Leg).ToList();
        var settings = Legs.Select(l => l.Setting(Phases)).ToList();
        var summaries = MissionPlanner.Summarize(Phases.Select(p => p.ToDefinition()).ToList(), legs, settings, DeploySteps());
        var missionTotal = summaries.Sum(s => s.TotalDv);
        var design = SelectedDesign?.Report;
        var scale = design is null ? missionTotal : Math.Max(missionTotal, design.TotalDeltaVVacuum);
        for (var i = 0; i < Phases.Count; i++) Phases[i].Update(summaries[i], i, Phases.Count, scale, design is not null);
        CheckDesign(missionTotal);
        RefreshVesselDv();

        OnPropertyChanged(nameof(PhasesTopDown));
        OnPropertyChanged(nameof(TotalRequiredText));
        OnPropertyChanged(nameof(TotalMarginText));
        OnPropertyChanged(nameof(TotalText));
        UpdateDirty();
    }

    /// <summary>The carrier burns of each deployment, charged to the phase picked for it.</summary>
    private IEnumerable<(int, double)> DeploySteps() =>
        Legs.Where(l => l.Deploy is not null).Select(l => (Phases.IndexOf(l.Deploy!.Phase), l.Deploy!.Result.CarrierDv)).ToList();

    private void AddPhase()
    {
        Phases.Add(new PhaseViewModel(new PhaseDefinition($"Phase {Phases.Count + 1}"), Phases.Count, Recalculate));
        Recalculate();
    }

    private void RemovePhase(PhaseViewModel phase)
    {
        var index = Phases.IndexOf(phase);
        if (index < 0 || Phases.Count <= 1) return;
        var fallback = Phases[index > 0 ? index - 1 : 1];
        foreach (var leg in Legs.Where(l => l.Phase == phase)) leg.Phase = fallback;
        foreach (var leg in Legs.Where(l => l.Deploy?.Phase == phase)) leg.Deploy!.Phase = fallback;
        Phases.Remove(phase);
        Recalculate();
    }

    private void ResetMapEdits()
    {
        _maps.ClearOverrides();
        ReloadMap();
    }
}
