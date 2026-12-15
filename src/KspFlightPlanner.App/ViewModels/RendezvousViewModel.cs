using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>Something in orbit that can be met, or start the trip: a vessel in the linked save or a placed custom location.</summary>
public sealed record CraftChoice(string Key, string Name, string Detail, CelestialBody Body, OrbitalElements Orbit, SavedVessel? Vessel)
{
    public string Title => $"{Name}  ·  {Detail}";
    public override string ToString() => Title;
}

/// <summary>A launch opportunity as a row in the list.</summary>
public sealed record LaunchRow(string When, string Detail);

/// <summary>A phasing choice for a leg's picker.</summary>
public sealed record PhasingRow(PhasingChoice? Choice, string Title)
{
    public override string ToString() => Title;
}

/// <summary>One burn (or the lift-off): what to do by feel, and the exact node values.</summary>
public sealed record StepRow(string Number, string Title, string When, string Countdown, string DeltaV, string Feel, IReadOnlyList<Fact> Exact);

/// <summary>One leg of the route: the burns, the phasing picker and the rule-of-thumb summary.</summary>
public sealed class LegRow : ObservableObject
{
    private readonly Action<int, PhasingChoice?> _phasingChanged;
    private PhasingRow? _selectedPhasing;

    public LegRow(int index, string title, string guide, IReadOnlyList<PhasingRow> phasingRows, PhasingRow? selected, IReadOnlyList<StepRow> steps,
        string arrival, string total, Action<int, PhasingChoice?> phasingChanged)
    {
        Index = index;
        Title = title;
        Guide = guide;
        PhasingRows = phasingRows;
        _selectedPhasing = selected;
        Steps = steps;
        Arrival = arrival;
        Total = total;
        _phasingChanged = phasingChanged;
    }

    public int Index { get; }
    public string Title { get; }
    public string Guide { get; }
    public IReadOnlyList<PhasingRow> PhasingRows { get; }
    public bool HasPhasingChoice => PhasingRows.Count > 1;
    public IReadOnlyList<StepRow> Steps { get; }

    /// <summary>The flight plan's number of this leg's first burn.</summary>
    public int FirstStep => Steps.Count > 0 && int.TryParse(Steps[0].Number, out var n) ? n : 1;
    public string Arrival { get; }
    public string Total { get; }

    public PhasingRow? SelectedPhasing
    {
        get => _selectedPhasing;
        set
        {
            if (value is null || !SetProperty(ref _selectedPhasing, value)) return;
            _phasingChanged(Index, value.Choice);
        }
    }

    public override string ToString() => Title;
}

/// <summary>
/// A mission leg the Rendezvous pane is planning: where it starts (a KSC launch or a craft) and the craft it meets come
/// from the leg, and every plan made is saved back into the mission through <see cref="Save"/>.
/// </summary>
/// <param name="Owner">The mission stop the leg arrives at, to find the link again when the route changes.</param>
/// <param name="ParkingAltitudeM">The low orbit a launch climbs to (the map's, so the leg's launch step matches).</param>
public sealed record RendezvousLegLink(object Owner, string Title, RendezvousSpan Span, double ParkingAltitudeM, RendezvousLeg? Choice,
    Action<RendezvousLeg> Save) : LegLink(Owner, Title)
{
    /// <summary>When the mission reaches the start of the leg, if known: a new plan starts then.</summary>
    public double? EarliestUt { get; init; }

    /// <summary>The craft met (a custom location or one of the mission's own places).</summary>
    public required CustomLocation Target { get; init; }

    /// <summary>The craft the leg leaves from, when it starts at one.</summary>
    public CustomLocation? Chaser { get; init; }
}

/// <summary>
/// A place to launch from: the KSC, or a landed craft, flag or waypoint on any body (a lander on the Mun lifting off to
/// meet Mun Station). <paramref name="Key"/> stays the same while the save does.
/// </summary>
public sealed record LaunchSpot(string Key, string Name, string Source, CelestialBody Body, double LatitudeDeg, double LongitudeDeg)
{
    public string Text => Source.Length == 0 ? $"{Body.Name} — {Name}" : $"{Body.Name} — {Name} ({Source.ToLowerInvariant()})";
    public override string ToString() => Text;
}

/// <summary>
/// The Rendezvous pane: meet one or more craft in orbit (relays to repair, debris to deorbit), starting from a launch at
/// KSC or from a craft already in orbit. Burns are shown as exact maneuver-node values or as instructions to fly by feel.
/// </summary>
public sealed partial class RendezvousViewModel : LegToolViewModel<RendezvousLegLink>
{
    private readonly SaveSync _sync;
    private readonly CustomLocationRepository _locations;
    private readonly DesignLibrary? _designs;
    private readonly FlightRepository? _flights;
    private readonly DvMapRepository? _maps;
    private readonly PlannerEvents _events;
    private readonly GameCalendar _calendar = GameCalendar.Kerbin;
    private readonly SurfaceBakeRepository? _surfaceBakes;

    private readonly BodyRotation? _rotation;
    private readonly Dictionary<string, double> _rotationDeg = []; // asked of the live game, by body
    private LaunchSpot? _selectedSpot;

    /// <summary>
    /// Where the launch lifts off, with its body's rotation at UT 0: from the surface bake, else asked of the live game,
    /// else (Kerbin only) the stock 90°. Null when that rotation isn't known yet.
    /// </summary>
    private LaunchSite? Site
    {
        get
        {
            var spot = SelectedSpot;
            if (spot is null) return null;
            double? theta = _surfaceBakes?.Get(spot.Body.Name) is { } bake ? bake.InitialRotationDeg
                : _rotationDeg.TryGetValue(spot.Body.Name, out var asked) ? asked
                : spot.Body.Name == LaunchSite.Ksc.BodyName ? LaunchSite.Ksc.BodyInitialRotationDeg
                : null;
            return theta is { } t ? new LaunchSite(spot.Name, spot.Body.Name, spot.LatitudeDeg, spot.LongitudeDeg, t) : null;
        }
    }

    /// <summary>The body the launch is from (Kerbin until another spot is picked).</summary>
    private string LaunchBody => SelectedSpot?.Body.Name ?? LaunchSite.Ksc.BodyName;

    private bool _startFromLaunch = true;
    private CraftChoice? _selectedChaser;
    private CraftChoice? _targetToAdd;
    private string _parkingAltitudeText = "80";
    private string _ascentMinutesText = "6";
    private string _downrangeText = "30";
    private bool _followSaveTime = true;
    private int _leadMinutes = 5;
    private int _startYear = 1;
    private int _startDay = 1;
    private string _startTimeText = "0:00";
    private int _stayMinutes = 60;
    private bool _deorbit;
    private string _deorbitAltitudeText = "30";
    private string? _deorbitBody = "Kerbin";
    private bool _showExact;
    private DesignChoice? _selectedDesign;

    private int? _launchChoice;
    private int? _tripChoice; // which way of making the trip to the targets' body (null: the cheapest in all)
    private string? _tripProblem; // why the trip couldn't be planned exactly, when the Δv map's estimate stands in
    private readonly List<PhasingChoice?> _phasing = [];
    private readonly List<InterceptPoint?> _intercepts = [];

    private RendezvousRequest? _request;
    private RendezvousPlan? _plan;
    private RendezvousApproach? _approach;
    private DeltaVMap? _map;
    private int _version;
    private int _busyCount;
    private string? _errorText;
    private bool _suspend;
    private int _plotLeg;
    private bool _showDiagram = true;
    private bool _startFromMission;
    private RendezvousStart? _missionStart;

    /// <summary>Crafts that aren't in the save or on the Locations pane: the mission's own places and parking orbits.</summary>
    private readonly List<CraftChoice> _extraCrafts = [];

    /// <summary>The custom location (or mission place) behind a craft in the list, by craft key.</summary>
    private readonly Dictionary<string, CustomLocation> _craftLocations = [];

    public RendezvousViewModel(SaveSync sync, CustomLocationRepository locations, PlannerEvents events, DesignLibrary? designs = null,
        FlightRepository? flights = null, DvMapRepository? maps = null, SurfaceBakeRepository? bakes = null, BodyRotation? rotation = null)
    {
        _surfaceBakes = bakes;
        _rotation = rotation;
        _sync = sync;
        _maps = maps;
        _locations = locations;
        _designs = designs;
        _flights = flights;
        _events = events;
        sync.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SaveSync.Save))
            {
                RebuildSpots();
                RebuildCrafts();
            }
        };
        sync.Parts.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PartData.Catalog)) RefreshCapacity();
        };
        sync.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SaveSync.Live)) LiveChanged();
        };
        sync.Link.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(KspLink.IsConnected) or nameof(KspLink.InFlight)) LiveChanged();
        };
        events.LocationsChanged += _ =>
        {
            _map = null;
            RebuildCrafts();
        };
        RebuildSpots();
        if (designs is not null) designs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DesignLibrary.Entries)) RefreshDesignChoices();
        };

        AddTargetCommand = new RelayCommand(AddTarget, () => TargetToAdd is not null);
        RemoveTargetCommand = new RelayCommand<CraftChoice>(t => { Targets.Remove(t); TargetsChanged(); });
        MoveTargetUpCommand = new RelayCommand<CraftChoice>(MoveUp, t => Targets.IndexOf(t) > 0);
        UseSaveTimeCommand = new RelayCommand(() => FollowSaveTime = true, () => _sync.HasSave);
        ResetInterceptCommand = new RelayCommand(ResetIntercept, () => PlotLegPlan?.IsCustomIntercept == true);
        UseActiveVesselCommand = new RelayCommand(UseActiveVessel, () => CraftFor(ActiveKey) is not null);
        AddGameTargetCommand = new RelayCommand(AddGameTarget, () => AvailableTargets.Any(c => c.Key == TargetKey));
        FlyCommand = new RelayCommand(Fly, () => _plan is not null && _flights is not null);
        InitSweep();

        RefreshDesignChoices();
        RebuildCrafts();
    }

    // ---------------- Leg mode ----------------

    /// <summary>The start, targets and what happens afterwards can be changed: not while they come from a mission leg.</summary>
    public bool IsRouteEditable => Leg is null;

    /// <summary>
    /// Plans a mission leg: start and target from the leg, and the start time and picks it was saved with (or the game's
    /// time and the planner's picks). The start time is fixed rather than following the game, so the plan stays put; every
    /// plan made afterwards is saved into the mission.
    /// </summary>
    public override void EditLeg(RendezvousLegLink link)
    {
        var span = link.Span;
        var earliest = link.EarliestUt is { } arrival ? RoundUp(arrival, 60) : (double?)null; // kept to the minute
        // A plan starting before then (the leg before was planned again since) is made again from then, picks and all.
        var choice = link.Choice is { } c && c.TargetLocationId == span.TargetLocationId && !c.StartsBefore(earliest) ? c : null;
        Leg = null; // don't save anything while it's being set up
        _suspend = true;
        _startFromMission = false;
        _missionStart = null;
        _startFromLaunch = span.IsLaunch;
        if (link.Chaser is { } chaser) _selectedChaser = CraftForLocation(chaser);
        else if (span.FromParking) _selectedChaser = ParkingCraft(span.BodyName, link.ParkingAltitudeM);
        Targets.Clear();
        Targets.Add(CraftForLocation(link.Target));
        _deorbit = false;
        _parkingAltitudeText = Km(link.ParkingAltitudeM);
        _followSaveTime = false;
        SetStartFields(choice?.StartUt ?? earliest
            ?? (_sync.Save is { } save ? save.Ut + _leadMinutes * 60 : _calendar.ToUniversalTime(StartYear, StartDay)));
        _launchChoice = choice?.LaunchIndex;
        _phasing.Clear();
        _phasing.Add(choice?.Phasing);
        _intercepts.Clear();
        _intercepts.Add(choice?.Intercept);
        _suspend = false;

        Leg = link;
        foreach (var name in new[] { nameof(Deorbit), nameof(ParkingAltitudeText), nameof(FollowSaveTime), nameof(ManualStart) })
            OnPropertyChanged(name);
        NotifyLegChanged();
        RefreshAvailableTargets();
        Recalculate();
    }

    protected override IEnumerable<string> LegProperties => base.LegProperties.Append(nameof(IsRouteEditable)).Union(StartProperties);

    protected override RendezvousLegLink? FindLink(MissionBuilderViewModel mission, object owner) => mission.RendezvousLinkFor(owner);

    protected override bool LegMoved(RendezvousLegLink shown, RendezvousLegLink current) => current.Span != shown.Span;

    private static readonly string[] StartProperties =
    [
        nameof(StartFromLaunch), nameof(StartFromCraft), nameof(PickLaunch), nameof(PickCraft), nameof(PickMission), nameof(SelectedChaser),
        nameof(IsStartEditable), nameof(MissionStartText), nameof(CapacityHint), nameof(CanAddToMission), nameof(ShowsAddToMission),
        nameof(AddToMissionText), nameof(DeorbitLabel),
    ];

    /// <summary>
    /// A custom location (or mission place) in the craft list: the save's vessel while it's linked to this save, else
    /// the location's own entry, added to the list if it isn't there (a mission's place isn't on the Locations pane).
    /// </summary>
    private CraftChoice CraftForLocation(CustomLocation location)
    {
        var vesselKey = location.IsLinked && location.KspSave == _sync.SaveName ? $"vessel:{location.KspVesselId}" : null;
        if (Crafts.FirstOrDefault(c => c.Key == vesselKey || c.Key == $"location:{location.Id}") is { } listed) return listed;
        var bodies = _sync.StockBodies();
        var body = bodies[location.BodyName];
        var home = bodies.Values.FirstOrDefault(b => b.IsDefault);
        var star = home?.ParentId is { } sid ? bodies.Values.FirstOrDefault(b => b.Id == sid) : null;
        var orbit = CustomLocationOrbits.ToElements(location, body, home, star);
        var craft = new CraftChoice($"location:{location.Id}", location.Name,
            $"{(location.IsMissionPlace ? "in this mission" : "custom location")}, {body.Name} {OrbitText(orbit, body)}", body, orbit, null);
        _craftLocations[craft.Key] = location;
        return AddExtraCraft(craft);
    }

    /// <summary>
    /// The low orbit a mission arrives in, as a craft to start from. Where on the orbit isn't known, so it starts at
    /// longitude 0; the phasing orbit absorbs the difference (it changes when you meet more than the Δv).
    /// </summary>
    private CraftChoice ParkingCraft(string bodyName, double altitudeM)
    {
        var body = _sync.StockBodies()[bodyName];
        return AddExtraCraft(new CraftChoice($"parking:{bodyName}:{altitudeM:0}", $"{bodyName} parking orbit",
            $"{Km(altitudeM)} km, where the mission gets to", body, ParkingOrbit(body, altitudeM), null));
    }

    /// <summary>A circular equatorial orbit at <paramref name="altitudeM"/>, starting at longitude 0.</summary>
    private static OrbitalElements ParkingOrbit(CelestialBody body, double altitudeM) =>
        new(body.EquatorialRadiusM + altitudeM, 0, 0, 0, 0, 0);

    private CraftChoice AddExtraCraft(CraftChoice craft)
    {
        if (Crafts.FirstOrDefault(c => c.Key == craft.Key) is { } listed) return listed;
        _extraCrafts.RemoveAll(c => c.Key == craft.Key);
        _extraCrafts.Add(craft);
        Crafts.Add(craft);
        return craft;
    }

    /// <summary>Saves the plan into the mission leg being planned (the first leg of the plan is the mission leg).</summary>
    private void SaveLeg(RendezvousRequest request, RendezvousPlan plan)
    {
        if (Leg is not { } link || plan.Legs.Count == 0) return;
        var leg = plan.Legs[0];
        link.Save(new RendezvousLeg(link.Span.TargetLocationId, request.EarliestUt, leg.ArrivalUt, leg.TotalDv, _launchChoice,
            _phasing.Count > 0 ? _phasing[0] : null, _intercepts.Count > 0 ? _intercepts[0] : null));
    }

    // ---------------- Inputs ----------------

    /// <summary>Every craft and placed location in orbit, from the linked save and the Locations pane.</summary>
    public ObservableCollection<CraftChoice> Crafts { get; } = [];

    /// <summary>Crafts that can be added as the next target: same body as the start, not already on the route.</summary>
    public ObservableCollection<CraftChoice> AvailableTargets { get; } = [];

    public ObservableCollection<CraftChoice> Targets { get; } = [];

    public RelayCommand AddTargetCommand { get; }
    public RelayCommand<CraftChoice> RemoveTargetCommand { get; }
    public RelayCommand<CraftChoice> MoveTargetUpCommand { get; }
    public RelayCommand UseSaveTimeCommand { get; }
    public RelayCommand ResetInterceptCommand { get; }
    public RelayCommand UseActiveVesselCommand { get; }
    public RelayCommand AddGameTargetCommand { get; }
    public RelayCommand FlyCommand { get; }

    /// <summary>The plan starts with a launch from KSC (picked, or where the mission is).</summary>
    public bool StartFromLaunch => _startFromLaunch;

    /// <summary>The plan starts from a craft in orbit (picked, or where the mission is).</summary>
    public bool StartFromCraft => !_startFromLaunch;

    // The three start choices, as radio buttons.
    public bool PickLaunch
    {
        get => !_startFromMission && _startFromLaunch;
        set { if (value) SetStart(mission: false, launch: true); }
    }

    public bool PickCraft
    {
        get => !_startFromMission && !_startFromLaunch;
        set { if (value) SetStart(mission: false, launch: false); }
    }

    /// <summary>Start where the mission is (its last stop): the plan can then be added to the mission.</summary>
    public bool PickMission
    {
        get => _startFromMission;
        set { if (value) SetStart(mission: true, launch: _startFromLaunch); }
    }

    /// <summary>A launch or a craft is picked by hand; where the mission is decides them otherwise.</summary>
    public bool IsStartEditable => Leg is null && !_startFromMission;

    /// <summary>"After stop 2: Kerbin — Low orbit: from Kerbin's 80 km orbit, where the mission gets to".</summary>
    public string MissionStartText => _missionStart?.Text
        ?? (Mission is null ? "" : Targets.Count == 0 ? $"After {Mission.AddAfterText}. Add a craft to meet to see how the mission gets to it."
            : $"After {Mission.AddAfterText}: the mission can't get to {Targets[0].Body.Name}'s orbit.");

    private void SetStart(bool mission, bool launch)
    {
        _startFromMission = mission && Mission is not null;
        _startFromLaunch = launch;
        if (_startFromMission) ResolveMissionStart();
        else _missionStart = null;
        foreach (var name in StartProperties) OnPropertyChanged(name);
        StartChanged();
    }

    /// <summary>Plans a leg to add to the mission: starts where the mission is (its last stop), with no targets yet.</summary>
    public override void StartAdding()
    {
        StopEditingLeg();
        _suspend = true;
        Targets.Clear();
        _deorbit = false;
        _suspend = false;
        OnPropertyChanged(nameof(Deorbit));
        SetStart(mission: true, launch: _startFromLaunch);
    }

    /// <summary>The mission's start for the targets' body: sets the launch or craft and the parking orbit to match.</summary>
    private void ResolveMissionStart()
    {
        _missionStart = Mission is not null && Targets.FirstOrDefault()?.Body.Name is { } body ? Mission.RendezvousStartFor(body) : null;
        if (_missionStart is not { } start) return;
        _startFromLaunch = start.Kind == RendezvousStartKind.Launch;
        _parkingAltitudeText = Km(start.ParkingAltitudeM);
        _selectedChaser = start.Kind switch
        {
            RendezvousStartKind.Craft => CraftForLocation(start.Chaser!),
            RendezvousStartKind.Parking => ParkingCraft(start.BodyName, start.ParkingAltitudeM),
            _ => _selectedChaser,
        };
        if (start.EarliestUt is { } arrival)
        {
            _followSaveTime = false;
            SetStartFields(RoundUp(arrival, 60)); // kept to the minute
            OnPropertyChanged(nameof(FollowSaveTime));
            OnPropertyChanged(nameof(ManualStart));
        }
        OnPropertyChanged(nameof(ParkingAltitudeText));
    }

    /// <summary>Planning from where the mission is: start again from where it now gets to.</summary>
    protected override void OnRouteChanged()
    {
        if (!_startFromMission || Leg is not null) return;
        ResolveMissionStart();
        foreach (var name in StartProperties) OnPropertyChanged(name);
        RefreshAvailableTargets();
        InputsChanged();
    }

    // ---------------- Adding to the mission ----------------

    /// <summary>The Add to mission card shows while planning from where the mission is.</summary>
    public override bool ShowsAddToMission => _startFromMission && Leg is null;

    public override bool CanAddToMission =>
        ShowsAddToMission && _missionStart is not null && Targets.Count > 0 && _plan is { } plan && plan.Legs.Count == Targets.Count;

    public override string AddToMissionText => Targets.Count switch
    {
        0 => "Add the crafts to meet, then add the plan to the mission.",
        1 => $"Adds a stop at {Targets[0].Name}, flown as this rendezvous.",
        var n => $"Adds {n} stops ({string.Join(", ", Targets.Select(t => t.Name))}), each flown as its leg of this plan.",
    };

    protected override StopViewModel? AddLegToMission()
    {
        if (_request is not { } request || _plan is not { } plan) return null;
        var bodies = _sync.StockBodies();
        var legs = Targets.Select((target, i) =>
        {
            var leg = plan.Legs[i];
            var picks = i == 0
                ? new RendezvousLeg(0, request.EarliestUt, leg.ArrivalUt, leg.TotalDv, _launchChoice, At(_phasing, 0), At(_intercepts, 0))
                : new RendezvousLeg(0, leg.StartUt, leg.ArrivalUt, leg.TotalDv, null, At(_phasing, i), At(_intercepts, i));
            return new RendezvousStopToAdd(LocationFor(target, bodies), picks);
        }).ToList();
        return Mission!.AddRendezvousStops(legs);
    }

    private static T? At<T>(List<T> list, int index) => index < list.Count ? list[index] : default;

    /// <summary>
    /// The craft as a place the mission can stop at: its location on the Locations pane if it has one, else a new place
    /// for the mission from its orbit (linked to the save's vessel, so it's the same craft next time).
    /// </summary>
    private CustomLocation LocationFor(CraftChoice craft, IReadOnlyDictionary<string, CelestialBody> bodies)
    {
        if (_craftLocations.TryGetValue(craft.Key, out var known)) return known;
        if (craft.Vessel is { } vessel && _sync.SaveName is { } save)
        {
            if (_locations.GetAll().FirstOrDefault(l => l.KspSave == save && l.KspVesselId == vessel.Id) is { } linked) return linked;
            if (SaveImport.Convert(vessel, save, bodies).Location is { } imported) return imported with { Description = null };
        }
        return CustomLocationOrbits.FromElements(0, craft.Name, craft.Body, craft.Orbit);
    }

    public CraftChoice? SelectedChaser
    {
        get => _selectedChaser;
        set
        {
            if (!SetProperty(ref _selectedChaser, value)) return;
            StartChanged();
        }
    }

    public CraftChoice? TargetToAdd
    {
        get => _targetToAdd;
        set => SetProperty(ref _targetToAdd, value);
    }

    /// <summary>Where a launch can lift off: the KSC, then landed craft, flags and KerbNet waypoints on every body.</summary>
    public ObservableCollection<LaunchSpot> LaunchSpots { get; } = [];

    public LaunchSpot? SelectedSpot
    {
        get => _selectedSpot ?? LaunchSpots.FirstOrDefault();
        set
        {
            if (value is null || value == SelectedSpot) return;
            var bodyChanged = value.Body.Name != LaunchBody;
            _selectedSpot = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LaunchTitle));
            if (bodyChanged)
            {
                // A climb from another body: its own parking orbit and a climb to match (a starting point to tune).
                var ascent = AscentProfile.Typical(value.Body);
                _parkingAltitudeText = Km(ascent.ParkingAltitudeM);
                _ascentMinutesText = $"{ascent.AscentTimeS / 60:0.#}";
                _downrangeText = $"{ascent.DownrangeDeg:0}";
                foreach (var name in new[] { nameof(ParkingAltitudeText), nameof(AscentMinutesText), nameof(DownrangeText) }) OnPropertyChanged(name);
                _ = AskRotationAsync(value.Body);
            }
            StartChanged();
        }
    }

    /// <summary>"Launch from Kerbal Space Center", "Launch from Mun Lander".</summary>
    public string LaunchTitle => $"Launch from {SelectedSpot?.Name ?? LaunchSite.Ksc.Name}";

    /// <summary>Asks the live game (or the bake) for a body's rotation, then plans again with it.</summary>
    private async Task AskRotationAsync(CelestialBody body)
    {
        if (_rotation is null || _surfaceBakes?.Get(body.Name) is not null || _rotationDeg.ContainsKey(body.Name)) return;
        if (await _rotation.InitialRotationDegAsync(body) is not { } deg) return;
        _rotationDeg[body.Name] = deg;
        if (StartFromLaunch && LaunchBody == body.Name) InputsChanged();
    }

    /// <summary>The KSC first, then every landed craft, flag and waypoint in the save; keeps the pick when it's still there.</summary>
    private void RebuildSpots()
    {
        var bodies = _sync.StockBodies();
        var keep = _selectedSpot?.Key;
        var list = new List<LaunchSpot>();
        if (bodies.TryGetValue(LaunchSite.Ksc.BodyName, out var kerbin))
            list.Add(new LaunchSpot("ksc", LaunchSite.Ksc.Name, "", kerbin, LaunchSite.Ksc.LatitudeDeg, LaunchSite.Ksc.LongitudeDeg));
        foreach (var body in bodies.Values.Where(b => b.ParentId is not null && b.RotationPeriodS != 0)
                     .OrderBy(b => Array.IndexOf(SavedOrbit.StockBodyOrder, b.Name) is var i and >= 0 ? i : int.MaxValue))
        {
            // Landed craft that can fly (not debris, surface experiments or kerbals on EVA), then flags and waypoints.
            foreach (var v in (_sync.Save?.Vessels ?? []).Where(v => v.Situation is "LANDED" or "SPLASHED" && v.Orbit?.BodyName == body.Name
                             && SaveImport.IsUsuallyWanted(v) && v.Type is not ("Flag" or "EVA")
                             && double.IsFinite(v.LatitudeDeg) && double.IsFinite(v.LongitudeDeg)).OrderBy(v => v.Name))
                list.Add(new LaunchSpot($"vessel:{v.Id}", v.Name, "Landed craft", body, v.LatitudeDeg, v.LongitudeDeg));
            foreach (var t in Landing.Targets(body, _sync.Save).Where(t => t.Source is "Flag" or "KerbNet waypoint")
                         .OrderBy(t => t.Source == "Flag" ? 0 : 1).ThenBy(t => t.Name))
                list.Add(new LaunchSpot($"{body.Name}|{t.Source}|{t.Name}|{t.LatitudeDeg:0.####}|{t.LongitudeDeg:0.####}", t.Name, t.Source, body,
                    t.LatitudeDeg, t.LongitudeDeg));
        }
        if (list.Select(l => l.Key).SequenceEqual(LaunchSpots.Select(l => l.Key))) return;
        var suspend = _suspend;
        _suspend = true;
        LaunchSpots.Clear();
        foreach (var spot in list) LaunchSpots.Add(spot);
        _selectedSpot = list.FirstOrDefault(l => l.Key == keep) ?? (keep is null ? null : _selectedSpot);
        _suspend = suspend;
        OnPropertyChanged(nameof(SelectedSpot));
        OnPropertyChanged(nameof(LaunchTitle));
    }

    public string ParkingAltitudeText
    {
        get => _parkingAltitudeText;
        set { if (SetProperty(ref _parkingAltitudeText, value)) InputsChanged(); }
    }

    public string AscentMinutesText
    {
        get => _ascentMinutesText;
        set { if (SetProperty(ref _ascentMinutesText, value)) InputsChanged(); }
    }

    public string DownrangeText
    {
        get => _downrangeText;
        set { if (SetProperty(ref _downrangeText, value)) InputsChanged(); }
    }

    /// <summary>Plan from the game's time: the live game while connected, else the save (updates whenever KSP saves).</summary>
    public bool FollowSaveTime
    {
        get => _followSaveTime && _sync.HasSave;
        set
        {
            if (value && !_sync.HasSave) return;
            if (!value && _sync.Save is { } save) SetStartFields(save.Ut + _leadMinutes * 60);
            _followSaveTime = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ManualStart));
            InputsChanged();
        }
    }

    public bool ManualStart => !FollowSaveTime;

    /// <summary>Minutes after the save's time before the first burn (time to switch to the craft and set up the node).</summary>
    public int LeadMinutes
    {
        get => _leadMinutes;
        set { if (SetProperty(ref _leadMinutes, Math.Max(0, value))) InputsChanged(); }
    }

    public int StartYear
    {
        get => _startYear;
        set { if (SetProperty(ref _startYear, Math.Max(1, value))) InputsChanged(); }
    }

    public int StartDay
    {
        get => _startDay;
        set { if (SetProperty(ref _startDay, Math.Clamp(value, 1, _calendar.DaysPerYear))) InputsChanged(); }
    }

    /// <summary>Time of day, "h:mm" or "h:mm:ss".</summary>
    public string StartTimeText
    {
        get => _startTimeText;
        set { if (SetProperty(ref _startTimeText, value)) InputsChanged(); }
    }

    public string SaveTimeText => _sync.Save is not { } save ? "No save linked — enter a date."
        : _sync.IsLive ? $"Game time: {_calendar.FormatDate(save.Ut)} · live from KSP" : $"Save time: {_calendar.FormatDate(save.Ut)}";

    // ---------------- Live game ----------------

    /// <summary>The live link is up, so the game-related buttons are shown.</summary>
    public bool IsLinked => _sync.Link.IsConnected;

    /// <summary>What the player is doing in KSP: the craft flown and the target.</summary>
    public string GameText
    {
        get
        {
            var link = _sync.Link;
            if (!link.IsConnected) return "";
            if (!link.InFlight || link.Game?.Vessels is not { } vessels) return "In KSP: not flying a craft. Switch to one to use it here.";
            var active = vessels.FirstOrDefault(v => v.IsActive)?.Name ?? "nothing";
            var target = vessels.FirstOrDefault(v => v.IsTarget)?.Name ?? link.Game.TargetBody;
            return $"In KSP: flying {active}" + (target is null ? " · no target set" : $" · target {target}");
        }
    }

    /// <summary>The craft list's key for the vessel being flown in KSP (null when not flying one).</summary>
    private string? ActiveKey => KeyFor(_sync.ActiveCraft);

    /// <summary>The craft list's key for the vessel targeted in KSP.</summary>
    private string? TargetKey => KeyFor(_sync.TargetCraft);

    /// <summary>A craft's key in the list: its save vessel's, or by name for one not in the save yet.</summary>
    private static string? KeyFor(FlightCraft? craft) =>
        craft is null ? null : craft.SaveVesselId is { } id ? $"vessel:{id}" : $"live:{craft.Name}";

    private CraftChoice? CraftFor(string? key) => key is null ? null : Crafts.FirstOrDefault(c => c.Key == key);

    private void LiveChanged()
    {
        foreach (var name in new[] { nameof(IsLinked), nameof(GameText), nameof(SaveTimeText), nameof(CanFlyInBackground) }) OnPropertyChanged(name);
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Plan from the craft being flown in KSP.</summary>
    private void UseActiveVessel()
    {
        // On the ground: launch from where it stands.
        if (_sync.ActiveCraft is { } active && _sync.WhereIs(active) is (_, _, true)
            && LaunchSpots.FirstOrDefault(s => s.Source == "Landed craft" && s.Name == active.Name) is { } spot)
        {
            SelectedSpot = spot;
            SetStart(mission: false, launch: true);
            return;
        }
        if (CraftFor(ActiveKey) is not { } craft) return;
        _suspend = true;
        _selectedChaser = craft;
        _suspend = false;
        SetStart(mission: false, launch: false); // re-plans
    }

    /// <summary>Adds the craft targeted in KSP as the next target.</summary>
    private void AddGameTarget()
    {
        if (AvailableTargets.FirstOrDefault(c => c.Key == TargetKey) is not { } craft) return;
        Targets.Add(craft);
        TargetsChanged();
    }

    /// <summary>Hands the plan to the Flight pane, where its burns are sent to the game and re-planned as it's flown.</summary>
    private void Fly()
    {
        if (_request is not { } request || _plan is not { } plan) return;
        FlightCraft? craft = null;
        if (!StartFromLaunch && SelectedChaser is { } chaser)
            craft = new FlightCraft(chaser.Name, chaser.Vessel?.Id);
        var approach = _approach is { } a
            ? new FlightApproach(a.FromBody, a.ParkingAltitudeM,
                a.Steps.Select(s => new FlightApproachStep($"{s.From.DisplayName} → {s.To.DisplayName}", s.DeltaV)).ToList())
            : null;
        var flight = new Flight
        {
            Name = request.ClimbPeriapsisAltitudeM is not null ? $"Sweep {Targets[^1].Name}" : $"Meet {string.Join(", ", Targets.Select(t => t.Name))}",
            Kind = FlightKind.Rendezvous,
            BodyName = request.Body.Name,
            Craft = craft,
            Approach = approach,
            TripFromBody = plan.Trip is not null ? request.From?.Body.Name : null,
            StartOrbit = plan.Launch?.ParkingOrbit ?? request.Chaser?.Orbit,
            Burns = FlightViewModel.RendezvousBurns(plan),
            PlannedUt = request.EarliestUt,
            LeadS = LeadMinutes * 60,
            Note = plan.Launch is { } launch
                ? $"Starts with a launch at {_calendar.FormatDate(launch.LiftoffUt)}, heading {launch.HeadingDeg:0}°. Once in orbit, use the craft you're " +
                  "flying to re-plan from its real orbit."
                : plan.Trip is not null && request.From is { } tripFrom
                    ? $"Starts with the trip from {tripFrom.Body.Name} (the first burns). Once you're on your way, Re-plan from here corrects it from your real path."
                : approach is not null
                    ? $"Starts around {approach.FromBody}: fly to {request.Body.Name}'s {Km(approach.ParkingAltitudeM)} km orbit first (the steps below). " +
                      "The burns are planned from anywhere on that orbit, so once you're there, Re-plan from here."
                    : null,
            Targets = plan.Legs.Select((leg, i) => new FlightTarget(leg.Target.Name, Targets[i].Vessel?.Id, leg.Target.Orbit, leg.ArrivalUt)).ToList(),
            StayS = StayMinutes * 60,
            DeorbitPeriapsisAltitudeM = request.DeorbitPeriapsisAltitudeM,
            ClimbPeriapsisAltitudeM = request.ClimbPeriapsisAltitudeM,
        };
        _events.RequestOpenFlight(_flights!.Add(flight));
    }

    /// <summary>Time spent at each target (repairs, refuelling) before heading to the next.</summary>
    public int StayMinutes
    {
        get => _stayMinutes;
        set { if (SetProperty(ref _stayMinutes, Math.Max(0, value))) InputsChanged(); }
    }

    public bool Deorbit
    {
        get => _deorbit;
        set { if (SetProperty(ref _deorbit, value)) InputsChanged(); }
    }

    public string DeorbitAltitudeText
    {
        get => _deorbitAltitudeText;
        set { if (SetProperty(ref _deorbitAltitudeText, value)) InputsChanged(); }
    }

    /// <summary>The plan's deorbit section heading: the sweep's when sweeping.</summary>
    public string DeorbitTitle => _plan?.Climb is not null ? "Sweep" : "Deorbit";

    public string DeorbitLabel => Targets.Count > 0 ? $"Deorbit {Targets[^1].Name} at the end (docked)" : "Deorbit the last target at the end (docked)";

    /// <summary>Exact maneuver-node values (true) or instructions to fly by feel (false).</summary>
    public bool ShowExact
    {
        get => _showExact;
        set
        {
            if (!SetProperty(ref _showExact, value)) return;
            OnPropertyChanged(nameof(ShowFeel));
        }
    }

    public bool ShowFeel
    {
        get => !_showExact;
        set => ShowExact = !value;
    }

    // ---------------- State ----------------

    public bool IsBusy => _busyCount > 0;

    public string? ErrorText
    {
        get => _errorText;
        private set => SetProperty(ref _errorText, value);
    }

    public bool HasPlan => _plan is not null;
    public bool HasNoPlan => _plan is null;

    public string EmptyText => Targets.Count == 0
        ? Crafts.Count == 0
            ? "Nothing in orbit to meet yet. Link your KSP save (File › Settings) or place a custom location in the Locations pane."
            : "Add a target (left) to plan meeting it."
        : "";

    // ---------------- Outputs ----------------

    /// <summary>From a craft around another body: the Δv map's steps to the targets' body, flown before the rendezvous.</summary>
    public ObservableCollection<StepRow> ApproachSteps { get; } = [];
    public bool HasApproach => ApproachSteps.Count > 0;

    public string ApproachTitle => _approach is { } a && _request is { } r ? $"Get to {r.Body.Name}'s {Km(a.ParkingAltitudeM)} km orbit" : "";

    public string ApproachText
    {
        get
        {
            if (_approach is not { } a || _request is not { } r) return "";
            var why = _tripProblem is { } problem ? $"The trip couldn't be planned from your orbit ({problem.TrimEnd('.')}), so this is the Δv map's estimate. " : "";
            var from = why + $"Fly the Δv map's steps from {a.FromBody}'s {Km(a.FromAltitudeM)} km low orbit (yours may differ) to {r.Body.Name}'s " +
                       $"{Km(a.ParkingAltitudeM)} km orbit: {Format.Speed0(a.DeltaV)}" +
                       (a.PlaneChangeDv > 0 ? $", plus up to {Format.Speed0(a.PlaneChangeDv)} for plane changes" : "") + ". ";
            var when = a.TripTimeS is { } trip
                ? $"That takes about {_calendar.FormatDuration(trip)}, so the rendezvous below starts {_calendar.FormatDate(r.EarliestUt)}. "
                : $"It waits for a launch window: pick one on the Transfer Planner, and set the start time to when you get to {r.Body.Name}. ";
            return from + when + "Where you'll be on that orbit isn't known yet: once you're there, click \"Use the craft I'm flying\" again " +
                   "(or Re-plan in the Flight pane) to plan the rendezvous from your real orbit.";
        }
    }

    // From a craft around another body: the trip there, planned from its real orbit (§4.6).

    /// <summary>The ways of making the trip to the targets' body (cheapest, balanced, meets soonest).</summary>
    public ObservableCollection<LaunchRow> TripRows { get; } = [];

    /// <summary>The trip's burns, flown before the meeting.</summary>
    public ObservableCollection<StepRow> TripSteps { get; } = [];

    public bool HasTrip => TripSteps.Count > 0;
    public bool HasTripChoice => TripRows.Count > 1;

    public string TripTitle => _request?.From is { } from && _request is { } r ? $"Fly from {from.Body.Name} to {r.Body.Name}" : "";

    public string TripText => _request is { From: not null } r && _plan?.Trip is not null && r.Chaser is { } chaser
        ? $"Planned from {chaser.Name}'s orbit now. The trip comes in as near {r.Targets[0].Name}'s plane as it can, and is captured " +
          $"{Km(Rendezvous.MeetingAltitudeM(r.Body, r.Targets[0].Orbit))} km up, close to its height, so meeting it below costs little. " +
          "Once you're on your way, Re-plan in the Flight pane corrects the course from your real path."
        : "";

    /// <summary>The way of making the trip that's flown; picking another row re-plans from it.</summary>
    public int TripIndex
    {
        get => _plan?.TripIndex ?? -1;
        set
        {
            if (_suspend || value < 0 || value == _plan?.TripIndex) return;
            _tripChoice = value;
            _phasing.Clear();
            _intercepts.Clear();
            Recalculate();
        }
    }

    public ObservableCollection<LaunchRow> LaunchRows { get; } = [];
    public bool HasLaunch => LaunchRows.Count > 0;

    /// <summary>The launch flown; picking another row re-plans from it.</summary>
    public int LaunchIndex
    {
        get => _plan?.LaunchIndex ?? -1;
        set
        {
            if (_suspend || value < 0 || value == _plan?.LaunchIndex) return;
            _launchChoice = value;
            _phasing.Clear();
            _intercepts.Clear();
            Recalculate();
        }
    }

    public StepRow? LaunchStep { get; private set; }

    public ObservableCollection<LegRow> Legs { get; } = [];

    public StepRow? DeorbitStep { get; private set; }
    public bool HasDeorbit => DeorbitStep is not null;

    public ObservableCollection<BudgetLine> BudgetLines { get; } = [];
    public string BudgetTotalText => BudgetLines.Count > 0 ? Format.Speed0(MissionBudget.Total(BudgetLines)) : "—";

    // Capacity: a saved design (launch) or the chosen vessel's remaining Δv.

    public ObservableCollection<DesignChoice> DesignChoices { get; } = [];

    public DesignChoice? SelectedDesign
    {
        get => _selectedDesign;
        set { if (SetProperty(ref _selectedDesign, value)) RefreshCapacity(); }
    }

    public string? CapacityVerdict { get; private set; }
    public Coverage? CapacityStatus { get; private set; }
    public bool HasCapacity => CapacityVerdict is not null;
    public IReadOnlyList<Fact> CapacityLines { get; private set; } = [];

    public string CapacityHint => StartFromLaunch
        ? _designs is null || DesignChoices.Count <= 1 ? "Link a KSP save (File › Settings) to check one of your saved designs." : "Vacuum Δv of each stage, poured into launch, then each leg."
        : SelectedChaser?.Vessel is null ? "Pick a vessel from your save to compare with what's left in its tanks." : "What's left in its tanks, as in Tracking.";

    // Porkchop for one leg.

    public ObservableCollection<LegRow> PlotLegs { get; } = [];

    public LegRow? SelectedPlotLeg
    {
        get => PlotLegs.FirstOrDefault(l => l.Index == _plotLeg);
        set
        {
            if (value is null || value.Index == _plotLeg) return;
            _plotLeg = value.Index;
            RefreshPlot();
        }
    }

    private LegPlan? PlotLegPlan => _plan is { } p && _plotLeg < p.Legs.Count ? p.Legs[_plotLeg] : null;

    /// <summary>The leg picked in the right-hand panel, for the orbit diagram.</summary>
    public LegPlan? SelectedLegPlan => PlotLegPlan;
    public CelestialBody? DiagramBody => _request?.Body;
    public int DiagramFirstStep => SelectedPlotLeg?.FirstStep ?? 1;

    /// <summary>The right-hand panel shows the orbit diagram (true) or the porkchop plot (false).</summary>
    public bool ShowDiagram
    {
        get => _showDiagram;
        set
        {
            if (!SetProperty(ref _showDiagram, value)) return;
            OnPropertyChanged(nameof(ShowPorkchop));
        }
    }

    public bool ShowPorkchop
    {
        get => !_showDiagram;
        set => ShowDiagram = !value;
    }

    public PorkchopPlot? CurrentPlot => PlotLegPlan?.Porkchop;
    public IPorkchopPoint? CurrentPlotSelection => PlotLegPlan?.Intercept;
    public bool HasPlot => CurrentPlot is not null;
    public bool IsCustomIntercept => PlotLegPlan?.IsCustomIntercept == true;

    public string PlotNote => PlotLegs.Count == 0 ? "Each leg's orbits and transfer show here once there is a plan." : "";

    public string PorkchopStartLabel => CurrentPlot is { } p ? _calendar.FormatDate(p.DepartureStartUt) : "";
    public string PorkchopEndLabel => CurrentPlot is { } p ? _calendar.FormatDate(p.DepartureEndUt) : "";
    public string PorkchopMinFlightLabel => CurrentPlot is { } p ? Minutes(p.FlightTimeMinS) : "";
    public string PorkchopMaxFlightLabel => CurrentPlot is { } p ? Minutes(p.FlightTimeMaxS) : "";
    public string PorkchopScaleLabel => CurrentPlot is { } p && p.TotalDv.Any(double.IsFinite)
        ? $"{Format.Speed0(p.TotalDv.Where(double.IsFinite).Min())} → 3×" : "";

    /// <summary>The user clicked the porkchop plot of the leg shown.</summary>
    public void SelectPoint(double departureUt, double flightTimeS)
    {
        if (_plan is null || PlotLegPlan is null) return;
        Ensure(_intercepts, _plotLeg + 1);
        _intercepts[_plotLeg] = new InterceptPoint(departureUt, flightTimeS);
        for (var i = _plotLeg + 1; i < _intercepts.Count; i++) _intercepts[i] = null; // later legs start later now
        Recalculate();
    }

    // ---------------- Crafts and targets ----------------

    private void RebuildCrafts()
    {
        var bodies = _sync.StockBodies();
        var home = bodies.Values.FirstOrDefault(b => b.IsDefault);
        var star = home?.ParentId is { } sid ? bodies.Values.FirstOrDefault(b => b.Id == sid) : null;
        var list = new List<CraftChoice>();
        var inSave = new HashSet<string>();

        if (_sync.Save is not null)
        {
            // Craft docked in a stack (a shuttle at a station) are listed after it, as craft of their own.
            foreach (var v in _sync.Craft)
            {
                if (!v.IsOrbiting || v.Orbit is not { } o || o.BodyName is not { } name || !bodies.TryGetValue(name, out var body)) continue;
                if (!double.IsFinite(o.SemiMajorAxisM) || o.SemiMajorAxisM <= 0 || o.Eccentricity is < 0 or >= 1) continue;
                var orbit = o.ToElements();
                inSave.Add(v.Id);
                var docked = v.DockedInId is { } stackId && _sync.FindVessel(stackId) is { } stack ? $" · docked at {stack.Name}" : "";
                list.Add(new CraftChoice($"vessel:{v.Id}", v.Name, $"{SaveImport.TypeText(v.Type)}, {body.Name} {OrbitText(orbit, body)}{docked}", body, orbit, v));
            }
        }

        // Launched or undocked since KSP last saved: only the live game knows them (no parts, so no Δv check).
        foreach (var v in _sync.Live?.Unmatched ?? [])
        {
            if (!v.IsOrbiting || v.Orbit is not { } o || o.BodyName is not { } name || !bodies.TryGetValue(name, out var body)) continue;
            if (!double.IsFinite(o.SemiMajorAxisM) || o.SemiMajorAxisM <= 0 || o.Eccentricity is < 0 or >= 1) continue;
            if (list.Any(c => c.Key == $"live:{v.Name}")) continue;
            var orbit = o.ToElements();
            list.Add(new CraftChoice($"live:{v.Name}", v.Name, $"{SaveImport.TypeText(v.Type)}, {body.Name} {OrbitText(orbit, body)} · not saved yet",
                body, orbit, null));
        }

        foreach (var location in _locations.GetAll())
        {
            if (!location.IsPlaced || (location.IsLinked && location.KspSave == _sync.SaveName && inSave.Contains(location.KspVesselId!))) continue;
            if (!bodies.TryGetValue(location.BodyName, out var body) || body.ParentId is null) continue; // around a planet or moon only
            try
            {
                var orbit = CustomLocationOrbits.ToElements(location, body, home, star);
                list.Add(new CraftChoice($"location:{location.Id}", location.Name, $"custom location, {body.Name} {OrbitText(orbit, body)}", body, orbit, null));
                _craftLocations[$"location:{location.Id}"] = location;
            }
            catch (ArgumentException)
            {
                // Position inputs invalid; fix it on the Locations pane.
            }
        }

        var ordered = list.OrderBy(c => c.Body.IsDefault ? 0 : 1).ThenBy(c => c.Body.Name)
            .ThenBy(c => TypeOrder(c.Vessel?.Type)).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Concat(_extraCrafts.Where(e => list.All(c => c.Key != e.Key))).ToList();

        _suspend = true;
        var chaserKey = _selectedChaser?.Key;
        var targetKeys = Targets.Select(t => t.Key).ToList();
        Crafts.Clear();
        foreach (var c in ordered) Crafts.Add(c);
        _selectedChaser = Crafts.FirstOrDefault(c => c.Key == chaserKey)
            ?? Crafts.FirstOrDefault(c => c.Vessel is { Type: "Ship" or "Station" or "Probe" } && c.Body.IsDefault) ?? Crafts.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedChaser));
        Targets.Clear();
        foreach (var key in targetKeys)
            if (Crafts.FirstOrDefault(c => c.Key == key) is { } t) Targets.Add(t);
        _suspend = false;

        OnPropertyChanged(nameof(FollowSaveTime));
        OnPropertyChanged(nameof(ManualStart));
        OnPropertyChanged(nameof(SaveTimeText));
        RefreshAvailableTargets();
        OnPropertyChanged(nameof(CapacityHint));
        Recalculate();
    }

    /// <summary>Relays first (the usual reason to visit), then stations, probes, ships…, debris last.</summary>
    private static int TypeOrder(string? type) => type switch
    {
        "Relay" => 0, "Station" => 1, "Probe" => 2, "Ship" => 3, "Base" or "Lander" or "Rover" or "Plane" => 4, null => 5,
        "Debris" => 7, "SpaceObject" => 8, _ => 6,
    };

    /// <summary>
    /// The body the route happens at: Kerbin for a launch. From a craft, the first target's (a craft around another body
    /// gets there by the Δv map's steps first), or the craft's own until there is a target. From where the mission is,
    /// the first target's (the mission flies there first); null until there is one.
    /// </summary>
    private string? RouteBody => _startFromMission ? Targets.FirstOrDefault()?.Body.Name
        : StartFromLaunch ? LaunchBody : Targets.FirstOrDefault()?.Body.Name ?? SelectedChaser?.Body.Name;

    /// <summary>The Δv map's way from a craft around <paramref name="from"/> to a rendezvous around <paramref name="to"/>.</summary>
    private RendezvousApproach? Approach(string from, string to) =>
        _sync.StockBodies() is var bodies && bodies.GetValueOrDefault(to)?.ParentId is not null && (_map ??= _maps?.GetMap()) is { } map
            ? LegTools.FindApproach(map, from, to, bodies)
            : null;

    private void RefreshAvailableTargets()
    {
        var keep = TargetToAdd?.Key;
        AvailableTargets.Clear();
        foreach (var c in Crafts)
        {
            if (Targets.Contains(c) || c.Key.StartsWith("parking:")) continue;
            var fits = _startFromMission && RouteBody is null
                ? Mission?.RendezvousStartFor(c.Body.Name) is { } start && start.Chaser?.Name != c.Name
                : StartFromCraft && !_startFromMission && Leg is null && Targets.Count == 0 && SelectedChaser is { } chaser
                    // The first target can be around another body the map gets the craft to.
                    ? c.Key != chaser.Key && (c.Body.Name == chaser.Body.Name || Approach(chaser.Body.Name, c.Body.Name) is not null)
                    : c.Body.Name == RouteBody && (StartFromLaunch || c.Key != SelectedChaser?.Key);
            if (fits) AvailableTargets.Add(c);
        }
        TargetToAdd = AvailableTargets.FirstOrDefault(c => c.Key == keep) ?? AvailableTargets.FirstOrDefault();
    }

    private void AddTarget()
    {
        if (TargetToAdd is not { } t) return;
        Targets.Add(t);
        TargetsChanged();
    }

    private void MoveUp(CraftChoice target)
    {
        var i = Targets.IndexOf(target);
        if (i <= 0) return;
        Targets.Move(i, i - 1);
        TargetsChanged();
    }

    private void StartChanged()
    {
        if (_suspend) return;
        _map = null; // edits on the Δv map show up with the next start
        if (SweepRows.Count > 0)
        {
            SweepRows.Clear();
            SweepStatus = "";
            OnPropertyChanged(nameof(HasSweepRows));
        }
        // Targets must orbit the same body as the start (or, from a craft, as the first target).
        foreach (var t in Targets.Where(t => t.Body.Name != RouteBody || (!StartFromLaunch && t.Key == SelectedChaser?.Key)).ToList()) Targets.Remove(t);
        OnPropertyChanged(nameof(CapacityHint));
        TargetsChanged();
    }

    private void TargetsChanged()
    {
        if (_startFromMission && Leg is null)
        {
            ResolveMissionStart();
            foreach (var name in StartProperties) OnPropertyChanged(name);
        }
        RefreshAvailableTargets();
        SweepTargetsChanged();
        OnPropertyChanged(nameof(DeorbitLabel));
        OnPropertyChanged(nameof(AddToMissionText));
        // A new body: suggest a periapsis deep enough in its atmosphere (30 km on Kerbin), or the ground if it has none.
        if (Targets.FirstOrDefault()?.Body is { } body && body.Name != _deorbitBody)
        {
            _deorbitBody = body.Name;
            _deorbitAltitudeText = Km(Math.Round(body.AtmosphereHeightM * 0.43 / 1000) * 1000);
            OnPropertyChanged(nameof(DeorbitAltitudeText));
        }
        InputsChanged();
    }

    // ---------------- Planning ----------------

    /// <summary>Anything that changes the route forgets the user's picks (launch, phasing, porkchop points).</summary>
    private void InputsChanged()
    {
        if (_suspend) return;
        _launchChoice = null;
        _tripChoice = null;
        _phasing.Clear();
        _intercepts.Clear();
        TakeSweepPhasing();
        Recalculate();
    }

    private void PhasingChanged(int leg, PhasingChoice? choice)
    {
        Ensure(_phasing, leg + 1);
        _phasing[leg] = choice ?? PhasingChoice.None;
        Ensure(_intercepts, leg + 1);
        for (var i = leg; i < _intercepts.Count; i++) _intercepts[i] = null;
        for (var i = leg + 1; i < _phasing.Count; i++) _phasing[i] = null;
        Recalculate();
    }

    private void ResetIntercept()
    {
        if (_plotLeg >= _intercepts.Count) return;
        for (var i = _plotLeg; i < _intercepts.Count; i++) _intercepts[i] = null;
        Recalculate();
    }

    private async void Recalculate()
    {
        if (_suspend) return;
        var version = ++_version;
        ErrorText = null;
        OnPropertyChanged(nameof(EmptyText));

        var request = BuildRequest(out var approach, out var fallback, out var error);
        if (request is null)
        {
            ErrorText = error;
            SetPlan(null, null, null);
            return;
        }

        var choices = new RendezvousChoices(_launchChoice, _phasing.ToList(), _intercepts.ToList()) { Trip = _tripChoice };
        SetBusy(+1);
        try
        {
            string? problem = null;
            var (planned, plan) = await Task.Run(() =>
            {
                try { return (request, Rendezvous.Plan(request, choices)); }
                catch (ArgumentException ex) when (fallback is not null)
                {
                    // The trip there couldn't be planned exactly: the Δv map's estimate of the way there stands in.
                    problem = ex.Message;
                    return (fallback, Rendezvous.Plan(fallback, choices with { Trip = null }));
                }
            });
            if (version != _version) return;
            _tripProblem = problem;
            if (problem is null) approach = null;
            SetPlan(planned, plan, approach);
            SaveLeg(planned, plan);
        }
        catch (ArgumentException ex)
        {
            if (version != _version) return;
            ErrorText = ex.Message;
            SetPlan(null, null, null);
        }
        finally
        {
            SetBusy(-1);
        }
    }

    /// <param name="approach">From a craft around another body: the Δv map's way to the targets' body, flown first.</param>
    /// <param name="fallback">From a craft around another body: the request with the Δv map's way there instead, used when the
    /// trip can't be planned from the craft's orbit.</param>
    private RendezvousRequest? BuildRequest(out RendezvousApproach? approach, out RendezvousRequest? fallback, out string? error)
    {
        var request = BuildRouteRequest(out approach, out fallback, out error);
        // Sweeping: let go after the deorbit and climb back.
        if (request is not null && SweepHeights(request.Body) is var (_, climb))
        {
            request = request with { ClimbPeriapsisAltitudeM = climb };
            if (fallback is not null) fallback = fallback with { ClimbPeriapsisAltitudeM = climb };
        }
        return request;
    }

    private RendezvousRequest? BuildRouteRequest(out RendezvousApproach? approach, out RendezvousRequest? fallback, out string? error)
    {
        approach = null;
        fallback = null;
        error = null;
        if (Targets.Count == 0) return null;
        var bodies = _sync.StockBodies();
        if (RouteBody is not { } bodyName || !bodies.TryGetValue(bodyName, out var body)) { error = "Pick where to start from."; return null; }
        if (_startFromMission && Leg is null && _missionStart is null) { error = MissionStartText; return null; }

        double start;
        if (FollowSaveTime) start = _sync.Save!.Ut + LeadMinutes * 60;
        else if (TryClock(StartTimeText, out var hours)) start = _calendar.ToUniversalTime(StartYear, StartDay, hours);
        else { error = "Enter the start time as h:mm or h:mm:ss."; return null; }

        var targets = Targets.Select(t => new RendezvousTarget(t.Name, t.Orbit)).ToList();
        double? deorbit = null;
        if (SweepHeights(body) is var (sweepDeorbit, _)) deorbit = sweepDeorbit;
        else if (Deorbit)
        {
            if (!TryNumber(DeorbitAltitudeText, out var km)) { error = "Enter the deorbit periapsis in km."; return null; }
            deorbit = km * 1000;
        }

        if (!StartFromLaunch)
        {
            if (SelectedChaser is not { } chaser) { error = "Pick the craft that will fly to the targets."; return null; }
            var from = new RendezvousTarget(chaser.Name, chaser.Orbit);
            if (chaser.Body.Name != body.Name)
            {
                // Around another body: the trip there is planned from the craft's real orbit, into the first target's plane
                // (§4.6). Should that fail, the map's steps reach the targets' body's low orbit and the rendezvous starts
                // there when they're flown (kept to the minute), from anywhere on that orbit.
                approach = Approach(chaser.Body.Name, body.Name);
                if (approach is not null)
                {
                    var parking = new RendezvousTarget($"{body.Name} parking orbit", ParkingOrbit(body, approach.ParkingAltitudeM));
                    var then = approach.TripTimeS is { } trip ? Math.Ceiling((start + trip) / 60) * 60 : start;
                    fallback = new RendezvousRequest(body, targets, then, StayMinutes * 60, parking, DeorbitPeriapsisAltitudeM: deorbit);
                }
                return new RendezvousRequest(body, targets, start, StayMinutes * 60, from, DeorbitPeriapsisAltitudeM: deorbit)
                {
                    From = new TripStart(chaser.Body, bodies.Values.ToList()),
                };
            }
            return new RendezvousRequest(body, targets, start, StayMinutes * 60, from, DeorbitPeriapsisAltitudeM: deorbit);
        }

        if (!TryNumber(ParkingAltitudeText, out var parkingKm) || parkingKm <= 0) { error = "Enter the parking orbit altitude in km."; return null; }
        if (!TryNumber(AscentMinutesText, out var ascentMin) || ascentMin < 0) { error = "Enter how many minutes the climb to orbit takes."; return null; }
        if (!TryNumber(DownrangeText, out var downrange)) { error = "Enter how far around the planet you reach orbit, in degrees."; return null; }
        if (Site is not { } site)
        {
            _ = AskRotationAsync(body);
            error = $"Launching from {body.Name} needs its rotation: connect to KSP (or bake {body.Name} with KSP › Bake Surface Data) and it plans at once.";
            return null;
        }
        return new RendezvousRequest(body, targets, start, StayMinutes * 60, Site: site,
            Ascent: new AscentProfile(parkingKm * 1000, ascentMin * 60, downrange), DeorbitPeriapsisAltitudeM: deorbit);
    }

    private void SetPlan(RendezvousRequest? request, RendezvousPlan? plan, RendezvousApproach? approach)
    {
        _request = request;
        _plan = plan;
        _approach = plan is null ? null : approach;
        OnPropertyChanged(nameof(CanLiftOffHere));
        _suspend = true;

        LaunchRows.Clear();
        LaunchStep = null;
        TripRows.Clear();
        TripSteps.Clear();
        ApproachSteps.Clear();
        Legs.Clear();
        PlotLegs.Clear();
        DeorbitStep = null;
        ClimbStep = null;

        LeadNote = "";
        if (request is not null && plan is not null)
        {
            // "in …" counts from the game's time when the plan follows it, else from the start entered.
            var now = FollowSaveTime && _sync.Now is { } game ? game : request.EarliestUt;
            if (FollowSaveTime && _approach is null && _sync.Now is { } live) LeadNote = SkippedCrossingNote(request, plan, live, "your", canLower: true) ?? "";
            var number = 1;
            foreach (var step in _approach?.Steps ?? []) ApproachSteps.Add(ApproachStepFor(step, number++));
            foreach (var option in plan.TripOptions) TripRows.Add(TripRowFor(option, now));
            foreach (var burn in plan.Trip?.Burns ?? []) TripSteps.Add(TripStepFor(burn, now, number++));
            if (plan.Launch is { } launch)
            {
                foreach (var option in plan.LaunchOptions) LaunchRows.Add(LaunchRowFor(option, now));
                LaunchStep = LaunchStepFor(request, launch, now, number++);
            }
            for (var i = 0; i < plan.Legs.Count; i++)
            {
                var leg = LegRowFor(plan.Legs[i], i, now, ref number);
                Legs.Add(leg);
                PlotLegs.Add(leg);
            }
            if (plan.Deorbit is { } d) DeorbitStep = StepFor(d, request.Body, request.Targets[^1].Name, now, number++);
            if (plan.Climb is { } c) ClimbStep = StepFor(c, request.Body, request.Targets[^1].Name, now, number);
        }
        if (PlotLegs.All(l => l.Index != _plotLeg)) _plotLeg = PlotLegs.FirstOrDefault()?.Index ?? 0;

        _suspend = false;
        foreach (var name in PlanProperties) OnPropertyChanged(name);
        RefreshBudget();
        RefreshPlot();
        RefreshSweepNote();
        OnPropertyChanged(nameof(CanFlyInBackground));
        OnPropertyChanged(nameof(FlyInBackgroundText));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>
    /// Says so when the first plane change waits for a later crossing only because the next one comes before the lead
    /// time is up; null otherwise. <paramref name="whose"/> names the lead ("your", "the flight's"); <paramref name="canLower"/>
    /// adds how to catch the first crossing.
    /// </summary>
    internal static string? SkippedCrossingNote(RendezvousRequest request, RendezvousPlan plan, double now, string whose, bool canLower)
    {
        if (request.Chaser is null || plan.Legs.Count == 0) return null;
        var leg = plan.Legs[0];
        var lead = request.EarliestUt - now;
        if (lead <= 0 || leg.Maneuvers.Count == 0 || leg.Maneuvers[0].Kind != ManeuverKind.PlaneChange) return null;
        if (Rendezvous.NextPlaneCrossingUt(request.Body, leg.StartOrbit, leg.Target.Orbit, now) is not { } next
            || next >= request.EarliestUt || leg.Maneuvers[0].Ut - next < 60) return null;
        var later = leg.Maneuvers[0].Ut - next;
        return $"Your orbit crosses {leg.Target.Name}'s plane in {Clock(next - now)}, inside {whose} {Clock(lead)} lead, so the plan matches " +
               $"planes at the crossing after that ({Clock(later)} later)." + (canLower ? " Lower the lead to catch the first one." : "");
    }

    /// <summary>A short span as "4m 36s" (or "1h 05m").</summary>
    private static string Clock(double seconds) => seconds >= 3600
        ? $"{(int)(seconds / 3600)}h {(int)(seconds % 3600 / 60):00}m"
        : $"{(int)(seconds / 60)}m {(int)(seconds % 60):00}s";

    /// <summary>Why the plan starts later than it could (see <see cref="SkippedCrossingNote"/>), or empty.</summary>
    public string LeadNote { get; private set; } = "";

    public bool HasLeadNote => LeadNote.Length > 0;

    private static readonly string[] PlanProperties =
    [
        nameof(LeadNote), nameof(HasLeadNote),
        nameof(HasPlan), nameof(HasNoPlan), nameof(EmptyText), nameof(HasTrip), nameof(HasTripChoice), nameof(TripTitle), nameof(TripText), nameof(TripIndex), nameof(HasApproach), nameof(ApproachTitle), nameof(ApproachText), nameof(HasLaunch), nameof(LaunchIndex), nameof(LaunchStep), nameof(DeorbitStep), nameof(HasDeorbit),
        nameof(ClimbStep), nameof(HasClimb), nameof(DeorbitTitle),
        nameof(CanAddToMission),
    ];

    private void RefreshPlot()
    {
        foreach (var name in new[]
                 {
                     nameof(SelectedPlotLeg), nameof(SelectedLegPlan), nameof(DiagramBody), nameof(DiagramFirstStep), nameof(CurrentPlot), nameof(CurrentPlotSelection), nameof(HasPlot), nameof(IsCustomIntercept), nameof(PlotNote),
                     nameof(PorkchopStartLabel), nameof(PorkchopEndLabel), nameof(PorkchopMinFlightLabel), nameof(PorkchopMaxFlightLabel),
                     nameof(PorkchopScaleLabel),
                 })
            OnPropertyChanged(name);
    }

    // ---------------- Formatting the plan ----------------

    private LaunchRow TripRowFor(TripToTarget t, double now) =>
        new($"{(t.Label.Length > 0 ? t.Label : "The way there")}  ·  {Format.Speed0(t.TotalDv)}",
            $"leaves {Wait(t.Trip.DepartureUt - now)} · meets {_request?.Targets[0].Name ?? "the target"} {_calendar.FormatDate(t.MeetUt)} · " +
            $"trip {Format.Speed0(t.Trip.DeltaV)} + meeting {Format.Speed0(t.MeetDv)}");

    private StepRow TripStepFor(FlightBurn b, double now, int number)
    {
        var exact = new List<Fact>
        {
            new("When", _calendar.FormatDate(b.Ut)),
            new("UT", Ut(b.Ut)),
            new("Prograde", $"{b.Burn.Prograde:0.0} m/s"),
            new("Normal", $"{b.Burn.Normal:0.0} m/s"),
            new("Radial", $"{b.Burn.Radial:0.0} m/s"),
        };
        return new StepRow($"{number}", b.Title, _calendar.FormatDate(b.Ut), Wait(b.Ut - now), Format.Speed0(b.DeltaV), b.Note ?? "", exact);
    }

    private LaunchRow LaunchRowFor(LaunchOption o, double now)
    {
        var kind = o.Kind switch
        {
            LaunchKind.AscendingPass => "into its plane (pad passing under it northbound)",
            LaunchKind.DescendingPass => "into its plane (pad passing under it southbound)",
            _ => "due east, plane fixed in orbit",
        };
        return new LaunchRow($"{_calendar.FormatDate(o.LiftoffUt)}  ·  heading {o.HeadingDeg:0.0}°",
            $"{Wait(o.LiftoffUt - now)} · {kind}");
    }

    private StepRow LaunchStepFor(RendezvousRequest request, LaunchOption o, double now, int number)
    {
        var ascent = request.Ascent!;
        var alt = Km(ascent.ParkingAltitudeM);
        var feel = $"Lift off at {_calendar.FormatDate(o.LiftoffUt)} and pitch over toward heading {o.HeadingDeg:0}° " +
                   (o.Kind == LaunchKind.DueEast ? "(due east)" : $"so you climb straight into {request.Targets[0].Name}'s plane") +
                   $". Circularize at {alt} km, about {ascent.AscentTimeS / 60:0.#} minutes after lift-off.";
        var exact = new List<Fact>
        {
            new("Lift-off", _calendar.FormatDate(o.LiftoffUt)),
            new("UT", Ut(o.LiftoffUt)),
            new("Heading", $"{o.HeadingDeg:0.0}°"),
            new("Parking orbit", $"{alt} km circular, inclination {o.ParkingOrbit.InclinationDeg:0.##}°"),
            new("In orbit by", _calendar.FormatDate(o.InsertionUt)),
        };
        return new StepRow($"{number}", $"Launch from {request.Site!.Name}", _calendar.FormatDate(o.LiftoffUt), Wait(o.LiftoffUt - now),
            request.Body.SurfaceToLowOrbitDv is { } dv ? $"≈ {Format.Speed0(dv)}" : "", feel, exact);
    }

    private static StepRow ApproachStepFor(RouteLeg step, int number)
    {
        var feel = (step.To.Kind == "LowOrbit" ? $"Get into {step.To.BodyName}'s low orbit." : $"On to {step.To.DisplayName}.") +
                   (step.PlaneChangeDv > 0 ? $" Add up to {Format.Speed0(step.PlaneChangeDv)} if you need to change planes." : "") +
                   (step.CanAerobrake ? " Aerobraking can replace this burn." : "");
        var exact = new List<Fact> { new("Map Δv", Format.Speed0(step.DeltaV)) };
        if (step.PlaneChangeDv > 0) exact.Add(new("Plane change", $"up to {Format.Speed0(step.PlaneChangeDv)}"));
        if (step.FlightTime is { } time) exact.Add(new("Flight time", time));
        if (step.CanAerobrake) exact.Add(new("Aerobrake", "possible"));
        return new StepRow($"{number}", $"{step.From.DisplayName} → {step.To.DisplayName}", "Δv map step",
            step.FlightTime is { } t ? $"about {t}" : "", Format.Speed0(step.DeltaV), feel, exact);
    }

    private LegRow LegRowFor(LegPlan leg, int index, double now, ref int number)
    {
        var body = _request!.Body;
        var g = leg.Guide;
        var guide = g.SameOrbit
            ? $"Same orbit as {leg.Target.Name}: it's {g.CurrentLeadDeg:0}° ahead. Drop lower to catch up (or go higher to let it come round) for a " +
              "whole number of laps, then hop across."
            : $"Rule of thumb: burn when {leg.Target.Name} is {g.RequiredLeadDeg:0.0}° ahead of you (now {g.CurrentLeadDeg:0}°). " +
              $"Transfer takes {Minutes(g.TransferTimeS)}; windows come every {(double.IsFinite(g.SynodicPeriodS) ? Minutes(g.SynodicPeriodS) : "—")}" +
              $" (your orbit {Minutes(g.ChaserPeriodS)}, its orbit {Minutes(g.TargetPeriodS)}).";

        var rows = new List<PhasingRow>();
        if (double.IsFinite(g.WaitS)) rows.Add(new PhasingRow(PhasingChoice.None, $"Wait in your orbit · window {Wait(g.WaitS)}"));
        foreach (var o in leg.PhasingOptions)
        {
            var orbit = o.Higher ? $"Ap {Km(o.ApoapsisAltitudeM)} km" : $"Pe {Km(o.PeriapsisAltitudeM)} km";
            rows.Add(new PhasingRow(o.Choice,
                $"{(o.Higher ? "Higher" : "Lower")} for {o.Orbits} lap{(o.Orbits == 1 ? "" : "s")} ({orbit}) · +{Format.Speed0(o.ExtraDv)} · window {Wait(o.DepartureUt - leg.StartUt)}"));
        }
        var selected = leg.Phasing is { } p ? rows.FirstOrDefault(r => r.Choice == p.Choice) : rows.FirstOrDefault(r => r.Choice == PhasingChoice.None);

        var steps = new List<StepRow>();
        foreach (var m in leg.Maneuvers) steps.Add(StepFor(m, body, leg.Target.Name, now, number++));
        return new LegRow(index, $"Leg {index + 1}: meet {leg.Target.Name}", guide, rows, selected, steps,
            $"Alongside {leg.Target.Name} at {_calendar.FormatDate(leg.ArrivalUt)} ({Wait(leg.ArrivalUt - _request.EarliestUt)} from the start)",
            Format.Speed0(leg.TotalDv), PhasingChanged);
    }

    private StepRow StepFor(Maneuver m, CelestialBody body, string target, double now, int number)
    {
        var b = m.Burn;
        var after = $"Pe {Km(m.PeriapsisAltitudeM)} km · Ap {Km(m.ApoapsisAltitudeM)} km";
        var (title, feel) = m.Kind switch
        {
            ManeuverKind.PlaneChange when m.Phasing is { } p => ("Match planes and phase",
                $"Best as a node. At the {(m.AtAscendingNode ? "AN" : "DN")} marker, one burn of {Format.Speed0(m.DeltaV)} " +
                $"({Signed(b.Normal)} normal, {Signed(b.Prograde)} prograde) tilts you into {target}'s plane and onto a phasing orbit " +
                (p.Higher ? $"with its far side at {Km(m.ApoapsisAltitudeM)} km" : $"with its far side at {Km(m.PeriapsisAltitudeM)} km") +
                $". Fly {p.Orbits} full lap{(p.Orbits == 1 ? "" : "s")} ({Minutes(p.Orbits * p.PeriodS)}) — " +
                (p.Higher ? "the target catches up with you." : "you catch up with the target.")),
            ManeuverKind.PlaneChange => ("Match planes",
                $"Set {target} as target. At the {(m.AtAscendingNode ? "AN" : "DN")} marker, burn {(b.Normal >= 0 ? "normal" : "anti-normal")} " +
                $"{Format.Speed0(m.DeltaV)} until the relative inclination reads 0.0° (now {m.RelativeInclinationDeg:0.00}°)."),
            ManeuverKind.Phasing => (m.Phasing!.Higher ? "Phasing orbit (higher)" : "Phasing orbit (lower)",
                $"Burn {(b.Prograde >= 0 ? "prograde" : "retrograde")} {Format.Speed0(m.DeltaV)} to " +
                (m.Phasing.Higher ? $"raise the far side to {Km(m.ApoapsisAltitudeM)} km" : $"drop the far side to {Km(m.PeriapsisAltitudeM)} km") +
                $". Fly {m.Phasing.Orbits} full lap{(m.Phasing.Orbits == 1 ? "" : "s")} ({Minutes(m.Phasing.Orbits * m.Phasing.PeriodS)}) — " +
                (m.Phasing.Higher ? "the target catches up with you." : "you catch up with the target.")),
            ManeuverKind.Transfer => ("Transfer burn",
                $"When {target} is {m.TargetAheadDeg:0.0}° ahead of you, burn {(b.Prograde >= 0 ? "prograde" : "retrograde")} {Format.Speed0(m.DeltaV)} " +
                (b.Prograde >= 0 ? $"until your apoapsis reaches {Km(m.ApoapsisAltitudeM)} km" : $"until your periapsis drops to {Km(m.PeriapsisAltitudeM)} km") +
                $". Look for the close-approach markers: you meet in {Minutes(m.FlightTimeS)}." +
                (Math.Abs(b.Normal) + Math.Abs(b.Radial) > 2 ? $" (Also {Signed(b.Normal)} normal, {Signed(b.Radial)} radial — easier as a node.)" : "")),
            ManeuverKind.MatchVelocity => ("Match velocity",
                $"Near the close approach, switch the navball to Target, point at target-retrograde and burn {Format.Speed0(m.DeltaV)} " +
                "until the relative speed is near zero. Start a little early: the burn takes time." +
                (m.MissDistanceM > 100 ? $" You'll be about {Distance(m.MissDistanceM)} away — close in with the approach rules below." : "")),
            ManeuverKind.Deorbit when _plan?.Climb is not null => ($"Deorbit {target}",
                $"Klaw on {target} (near the middle of its open tank end) and its fuel taken: burn retrograde {Format.Speed0(m.DeltaV)} to drop the " +
                $"periapsis to {Km(m.PeriapsisAltitudeM)} km. Use its own engine if it has one with fuel left, else yours; keep the thrust low so " +
                "the klaw holds steady."),
            ManeuverKind.ClimbBack => ("Let go and climb back",
                $"Release the klaw, drift clear and burn straight away (every minute you wait costs more): {Format.Speed0(m.DeltaV)} along the horizon, " +
                $"to raise your periapsis to {Km(m.PeriapsisAltitudeM)} km. " +
                $"{target} comes down in the air on its own."),
            ManeuverKind.Deorbit => ("Deorbit",
                $"With {target} docked, burn retrograde {Format.Speed0(m.DeltaV)} (at apoapsis, if the orbit isn't circular) to drop the periapsis to " +
                $"{Km(m.PeriapsisAltitudeM)} km. " +
                (body.HasAtmosphere && m.PeriapsisAltitudeM < body.AtmosphereHeightM ? $"{body.Name}'s atmosphere does the rest." : "It will hit the ground.")),
            _ => (m.Kind.ToString(), ""),
        };
        var exact = new List<Fact>
        {
            new("Node at", _calendar.FormatDate(m.Ut)),
            new("UT", Ut(m.Ut)),
            new("Prograde", Signed(b.Prograde)),
            new("Normal", Signed(b.Normal)),
            new("Radial", Signed(b.Radial)),
            new("Orbit after", m.Kind == ManeuverKind.MatchVelocity ? $"{target}'s orbit" : after),
        };
        if (m.Kind == ManeuverKind.MatchVelocity && m.MissDistanceM > 1) exact.Add(new("Distance at meeting", Distance(m.MissDistanceM)));
        return new StepRow($"{number}", title, _calendar.FormatDate(m.Ut), Wait(m.Ut - now), Format.Speed0(m.DeltaV), feel, exact);
    }

    // ---------------- Budget and capacity ----------------

    private void RefreshBudget()
    {
        BudgetLines.Clear();
        if (_request is { } request && _plan is { } plan)
        {
            if (_approach is { } approach)
            {
                BudgetLines.Add(new BudgetLine($"Get to {request.Body.Name}'s {Km(approach.ParkingAltitudeM)} km orbit", null, IsHeader: true));
                foreach (var step in approach.Steps)
                    BudgetLines.Add(new BudgetLine($"{step.From.DisplayName} → {step.To.DisplayName}", step.DeltaV,
                        step.PlaneChangeDv > 0 ? $"Δv map; up to {Format.Speed0(step.PlaneChangeDv)} more for a plane change" : "Δv map"));
            }
            if (plan.Trip is { } tripPlan && request.From is { } tripFrom)
            {
                BudgetLines.Add(new BudgetLine($"Fly from {tripFrom.Body.Name} to {request.Body.Name}", null, IsHeader: true));
                foreach (var b in tripPlan.Burns) BudgetLines.Add(new BudgetLine(b.Title, b.DeltaV));
            }
            if (plan.Launch is not null)
                BudgetLines.Add(new BudgetLine($"Launch: {request.Body.Name} surface → {Km(request.Ascent!.ParkingAltitudeM)} km orbit",
                    request.Body.SurfaceToLowOrbitDv, "Estimate; depends on your ascent"));
            foreach (var leg in plan.Legs)
            {
                BudgetLines.Add(new BudgetLine($"Meet {leg.Target.Name}", null, IsHeader: true));
                foreach (var m in leg.Maneuvers) BudgetLines.Add(new BudgetLine(KindTitle(m), m.DeltaV));
            }
            if (plan.Deorbit is { } d)
                BudgetLines.Add(new BudgetLine($"Deorbit {request.Targets[^1].Name}", d.DeltaV,
                    plan.Climb is null ? "Docked: the heavier stack burns more fuel for the same Δv" : "Klaw on: its own engine if it has fuel, else yours pushing both"));
            if (plan.Climb is { } c)
                BudgetLines.Add(new BudgetLine("Let go and climb back", c.DeltaV, $"Periapsis back to {Km(c.PeriapsisAltitudeM)} km"));
        }
        OnPropertyChanged(nameof(BudgetTotalText));
        RefreshCapacity();
    }

    private static string KindTitle(Maneuver m) => m.Kind switch
    {
        ManeuverKind.PlaneChange when m.Phasing is not null => "Match planes and phase",
        ManeuverKind.PlaneChange => "Match planes",
        ManeuverKind.Phasing => "Phasing orbit",
        ManeuverKind.Transfer => "Transfer burn",
        ManeuverKind.MatchVelocity => "Match velocity",
        _ => m.Kind.ToString(),
    };

    private void RefreshDesignChoices()
    {
        var keep = _selectedDesign?.Path;
        DesignChoices.Clear();
        DesignChoices.Add(new DesignChoice(null, "— No design —"));
        foreach (var d in _designs?.Entries ?? [])
            if (d.Report is { Stages.Count: > 0 }) DesignChoices.Add(new DesignChoice(d, d.Title));
        _selectedDesign = DesignChoices.FirstOrDefault(c => c.Path == keep) ?? DesignChoices[0];
        OnPropertyChanged(nameof(SelectedDesign));
        OnPropertyChanged(nameof(CapacityHint));
        RefreshCapacity();
    }

    /// <summary>
    /// Launch: the saved design checked against launch + each leg (+ deorbit), as in the mission's design check, with
    /// 10% margin on the orbital phases for flying by hand. From orbit: the chosen vessel's remaining Δv against the route.
    /// </summary>
    private void RefreshCapacity()
    {
        CapacityVerdict = null;
        CapacityStatus = null;
        CapacityLines = [];
        if (_request is { } request && _plan is { } plan)
        {
            if (plan.Launch is not null && SelectedDesign?.Design?.Report is { } design)
            {
                var phases = new List<PhaseNeed> { new("Launch", request.Body.SurfaceToLowOrbitDv ?? 0) };
                phases.AddRange(plan.Legs.Select(l => new PhaseNeed($"Meet {l.Target.Name}", l.TotalDv, 0.1 * l.TotalDv)));
                if (plan.Deorbit is { } d) phases.Add(new PhaseNeed("Deorbit", d.DeltaV, 0.1 * d.DeltaV));
                var liftOff = new SurfaceEvent(SurfaceEventKind.LiftOff, 0, 0, request.Body.Name, request.Body.SurfaceGravity,
                    request.Body.Atmosphere?.SeaLevelPressureAtm ?? 0);
                var check = DesignCheck.Check(phases, design, [liftOff]);
                CapacityStatus = check.Status;
                CapacityVerdict = check.Status switch
                {
                    Coverage.Comfortable => $"{design.Name}: enough — {Format.Speed0(check.SpareOverMargins)} to spare beyond 10% margins",
                    Coverage.InsideMargin => $"{design.Name}: enough — {Format.Speed0(check.SpareOverRequired)} to spare, inside the margins",
                    _ => $"{design.Name}: not enough — short by {Format.Speed0(check.Phases.Sum(p => p.Shortfall))}",
                };
                if (check.Surfaces.FirstOrDefault() is { Rating: TwrRating.TooLow or TwrRating.NoStage } twr)
                {
                    CapacityVerdict += $"\nLaunch TWR {twr.Twr:0.00} is too low to lift off.";
                    CapacityStatus = Coverage.Short;
                }
                CapacityLines = check.Phases.Select(p => new Fact(p.Name,
                    $"{Format.Speed0(p.Required)} · " + (p.Status == Coverage.Short ? $"short {Format.Speed0(p.Shortfall)}"
                        : $"stage{(p.Stages.Distinct().Count() == 1 ? "" : "s")} {string.Join(", ", p.Stages.Distinct())}"))).ToList();
            }
            else if (plan.Launch is null && SelectedChaser?.Vessel is { } vessel)
            {
                var report = VesselAnalysis.Analyze(vessel, _sync.Parts.Catalog);
                var need = plan.OrbitalDv + (_approach?.DeltaV ?? 0);
                var have = report.DeltaVVacuum;
                CapacityStatus = have >= need * 1.1 ? Coverage.Comfortable : have >= need ? Coverage.InsideMargin : Coverage.Short;
                CapacityVerdict = have >= need
                    ? $"{vessel.Name} has {Format.Speed0(have)}: enough, {Format.Speed0(have - need)} to spare"
                    : $"{vessel.Name} has {Format.Speed0(have)}: short by {Format.Speed0(need - have)}";
                if (plan.Climb is not null) CapacityVerdict += "\nSweeping: the fuel it takes through the klaw, and the debris's own engine, change this (see the sweep below the plan).";
                else if (plan.Deorbit is not null) CapacityVerdict += "\nThe deorbit is flown with the target docked, so it needs more fuel than this suggests.";
                if (report.UnknownParts.Count > 0) CapacityVerdict += $"\n{report.UnknownParts.Count} part(s) not in the part data; Δv may be off.";
            }
        }
        foreach (var name in new[] { nameof(CapacityVerdict), nameof(CapacityStatus), nameof(HasCapacity), nameof(CapacityLines), nameof(CapacityHint) })
            OnPropertyChanged(name);
    }

    // ---------------- Helpers ----------------

    private void SetBusy(int delta)
    {
        _busyCount += delta;
        OnPropertyChanged(nameof(IsBusy));
    }

    private void SetStartFields(double ut)
    {
        var year = (int)Math.Floor(ut / _calendar.SecondsPerYear);
        var rem = ut - year * _calendar.SecondsPerYear;
        var day = (int)Math.Floor(rem / _calendar.SecondsPerDay);
        rem -= day * _calendar.SecondsPerDay;
        _startYear = year + 1;
        _startDay = day + 1;
        _startTimeText = $"{(int)(rem / 3600)}:{(int)(rem % 3600 / 60):00}";
        OnPropertyChanged(nameof(StartYear));
        OnPropertyChanged(nameof(StartDay));
        OnPropertyChanged(nameof(StartTimeText));
    }

    private static void Ensure<T>(List<T?> list, int count)
    {
        while (list.Count < count) list.Add(default);
    }

    private static string OrbitText(OrbitalElements orbit, CelestialBody body)
    {
        var pe = orbit.SemiMajorAxisM * (1 - orbit.Eccentricity) - body.EquatorialRadiusM;
        var ap = orbit.SemiMajorAxisM * (1 + orbit.Eccentricity) - body.EquatorialRadiusM;
        var size = Math.Abs(ap - pe) < 2_000 ? $"{Km(pe)} km" : $"{Km(pe)} × {Km(ap)} km";
        return orbit.InclinationDeg >= 0.5 ? $"{size}, {orbit.InclinationDeg:0}°" : size;
    }

    private string Wait(double seconds) => seconds < 60 ? "now" : "in " + _calendar.FormatDuration(seconds);

    private static string Minutes(double seconds) =>
        seconds < 3600 ? $"{seconds / 60:0} min" : $"{(int)(seconds / 3600)}h {(int)(seconds % 3600 / 60):00}m";

    private static string Km(double metres) => (metres / 1000).ToString(Math.Abs(metres) < 10_000 ? "#,0.#" : "#,0", CultureInfo.CurrentCulture);

    private static string Distance(double metres) => metres < 1000 ? $"{metres:0} m" : $"{metres / 1000:#,0.#} km";

    private static string Signed(double metresPerSecond) =>
        (metresPerSecond >= 0.05 ? "+" : metresPerSecond <= -0.05 ? "−" : "") + Math.Abs(metresPerSecond).ToString("0.0", CultureInfo.CurrentCulture) + " m/s";

    private static string Ut(double ut) => ut.ToString("#,0", CultureInfo.CurrentCulture) + " s";

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim().TrimEnd('k', 'K', 'm', 'M', '°', 's').Trim(), NumberStyles.Float | NumberStyles.AllowThousands,
            CultureInfo.CurrentCulture, out value);

    private static bool TryClock(string text, out double hours)
    {
        hours = 0;
        var parts = text.Trim().Split(':');
        if (parts.Length is < 1 or > 3) return false;
        var values = new double[3];
        for (var i = 0; i < parts.Length; i++)
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.CurrentCulture, out values[i]) || values[i] < 0) return false;
        hours = values[0] + values[1] / 60 + values[2] / 3600;
        return hours < 6;
    }
}
