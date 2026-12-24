using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

public enum QuickAction { CircularizeAtApoapsis, CircularizeAtPeriapsis, SetApoapsis, SetPeriapsis, SetInclination, GoTo, MatchPlanes, Rendezvous, Deploy, Deorbit, Land, Aerobrake }

public sealed record QuickActionOption(QuickAction Action, string Name)
{
    public override string ToString() => Name;
}

/// <summary>An entry in the Go to list: a body, or (<see cref="Body"/> null) whatever is targeted in KSP, following the game.</summary>
public sealed class DestinationOption(CelestialBody? body) : ObservableObject
{
    private string _name = body?.Name ?? "KSP's target (none set)";

    public CelestialBody? Body { get; } = body;
    public bool IsTarget => Body is null;
    public string Name { get => _name; set => SetProperty(ref _name, value); }

    public override string ToString() => Name;
}

/// <summary>A craft in the game that can be made KSP's target from the planner (as clicking it in map view does).</summary>
public sealed record TargetCraftOption(string Name, ulong KrpcId, string Text, string? DebrisId = null)
{
    public override string ToString() => Text;
}

/// <summary>
/// A craft in the save to plan for: on its own, or docked in a stack. In flight, the first choice is the craft being
/// flown (<paramref name="Vessel"/> null); any other is planned for from its live orbit, wherever it is.
/// </summary>
public sealed record ShipOption(string Id, string Text, SavedVessel? Vessel)
{
    public override string ToString() => Text;
}

/// <summary>
/// One way of making a trip (<see cref="Option"/>) or a landing (<see cref="Landing"/>), as a row to pick: what it's best
/// at, and when, how long and its Δv.
/// </summary>
public sealed record TripOptionRow(string Label, string Text, TripOption? Option = null, LandingOption? Landing = null, TripToTarget? Meet = null, SweepPick? Sweep = null,
    LaunchOption? Launch = null);

/// <summary>
/// Fly mode's From here pane: "I'm here, now I want to do X". Plans a one-off burn (or a rendezvous) from the live orbit
/// of the craft being flown, then sends it to KSP or keeps it as a flight. No mission or plan needed.
/// </summary>
public sealed partial class FromHereViewModel : ObservableObject
{
    /// <summary>The soonest a burn is planned: time to point the craft. A burn on a circular orbit goes here.</summary>
    public const double LeadS = 120;

    private readonly SaveSync _sync;
    private readonly FlightRepository _flights;
    private readonly PlannerEvents _events;
    private readonly BodyRotation _rotation;
    private readonly GameCalendar _calendar = GameCalendar.Kerbin;
    private QuickActionOption _action;
    private string _altitudeText = "";
    private string _inclinationText = "";
    private string? _status;
    private string? _backgroundStatus;
    private readonly BackgroundTripWatch _tripWatch; // follows a trip handed to the game, so a cancel there shows here
    private string _resultText = "";
    private bool _busy;
    private DestinationOption? _destination;
    private readonly DestinationOption _target = new(null);
    private string? _targetKey; // what KSP's target was when last looked at
    private TripOptionRow? _trip;
    private string? _destinationsFrom = "\0"; // the body the destination list is for ("" outside flight); "\0" until it's built

    // What the shown burns were planned from, for keeping them as a flight.
    private CelestialBody? _plannedBody;
    private OrbitalElements? _plannedFrom;
    private double _plannedUt;
    private RendezvousPlan? _plannedRendezvous;
    // Meeting a craft around another body: that body, and the meeting's target and request (re-planned per way of going).
    private CelestialBody? _plannedRendezvousBody;
    private (RendezvousTarget Target, string Chaser)? _meetFar;
    private FlightCraft? _plannedTarget;
    private CelestialBody? _plannedTo;
    private double _plannedHeight; // a trip's arrival height over _plannedTo
    private double? _plannedInclination; // a trip's arrival inclination there
    private LandingLeg? _plannedLanding;
    private bool _plannedSooner;
    private DeployStep? _plannedDeploy; // a deployment's satellites and carrier, at _plannedHeight

    // Deploy satellites: how many, and whether to share the carrier's apoapsis (a dive orbit) instead of its periapsis.
    private string _satellitesText = "3";
    private bool _preferDive;

    // Go to: aerobrake at the destination, and what the aim said about the arrival periapsis it picked.
    private bool _aerobrakeThere;
    private string? _aerobrakeNote;

    // Land at a spot: the spots on the body the craft is around, and the one picked or typed.
    private LandingTarget? _spot;
    private string _latitudeText = "";
    private string _longitudeText = "";
    private string _twrText = Landing.DefaultTwr.ToString(CultureInfo.CurrentCulture);
    private (string? Body, KspSave? Save, string? Target) _spotsFor = ("\0", null, null);

    public FromHereViewModel(SaveSync sync, FlightRepository flights, PlannerEvents events, BodyRotation rotation, FlightRecorder recorder)
    {
        Aerobrake = new AerobrakeFlyViewModel(sync, recorder, () => Here());
        Aerobrake.Changed += Clear;
        _sync = sync;
        _tripWatch = new BackgroundTripWatch(sync.Link);
        _tripWatch.Changed += s => BackgroundStatus = s;
        _flights = flights;
        _events = events;
        _rotation = rotation;
        _action = Actions[0];
        RefreshDestinations();
        sync.Link.GameUpdated += _ => RefreshLive();
        sync.Link.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(KspLink.IsConnected) or nameof(KspLink.InFlight)) RefreshLive();
        };
        sync.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SaveSync.Save)) RefreshFlyAs();
        };

        PlanCommand = new RelayCommand(Plan, () => !_busy && (Here() is not null || CanLiftOff));
        SaveSpotCommand = new RelayCommand(SaveSpot, () => Profiles is not null && _sync.Save is not null);
        SendCommand = new RelayCommand(() => _ = SendAsync(), () => !_busy && _sync.Link.InFlight && !Picking && Burns.Any(b => b.State != BurnState.Passed && !b.Burn.ByReleasedCraft));
        FlyCommand = new RelayCommand(Fly, () => !_busy && Burns.Count > 0);
        BackgroundCommand = new RelayCommand(() => _ = FlyInBackgroundAsync(),
            () => !_busy && (_sync.Link.InFlight || _sync.Link.IsConnected && _pickedShip is not null)
                  && (LiftPicked || (_plannedRendezvous is not null || _plannedTo is not null && _trip?.Option is not null || LandingPicked)
                      && Burns.Any(b => b.State != BurnState.Passed && !b.Burn.ByReleasedCraft)));
    }

    public IReadOnlyList<QuickActionOption> Actions { get; } =
    [
        new(QuickAction.CircularizeAtApoapsis, "Circularize at apoapsis"),
        new(QuickAction.CircularizeAtPeriapsis, "Circularize at periapsis"),
        new(QuickAction.SetApoapsis, "Change the apoapsis"),
        new(QuickAction.SetPeriapsis, "Change the periapsis"),
        new(QuickAction.SetInclination, "Change the inclination"),
        new(QuickAction.GoTo, "Go to…"),
        new(QuickAction.MatchPlanes, "Match planes with the target"),
        new(QuickAction.Rendezvous, "Rendezvous with the target"),
        new(QuickAction.Deploy, "Deploy satellites"),
        new(QuickAction.Deorbit, "Deorbit"),
        new(QuickAction.Land, "Land at a spot"),
        new(QuickAction.Aerobrake, "Aerobrake"),
    ];

    /// <summary>The Aerobrake action's inputs and its live view of the passes.</summary>
    public AerobrakeFlyViewModel Aerobrake { get; }

    public bool IsAerobrake => _action.Action == QuickAction.Aerobrake;

    public ObservableCollection<FlightBurnRow> Burns { get; } = [];

    public RelayCommand PlanCommand { get; }

    /// <summary>Saves the latitude and longitude typed as the landing spot of the nearest craft landed on the body (a base).</summary>
    public RelayCommand SaveSpotCommand { get; }

    /// <summary>Where landing spots are kept (vessel profiles); unset, none are offered or saved.</summary>
    public VesselProfiles? Profiles { get; set; }

    /// <summary>What saving the spot did, under the inputs.</summary>
    public string? SpotNote
    {
        get => _spotNote;
        private set { if (SetProperty(ref _spotNote, value)) OnPropertyChanged(nameof(HasSpotNote)); }
    }

    public bool HasSpotNote => _spotNote is not null;

    private string? _spotNote;

    /// <summary>A landed craft this close to the spot (m) takes it as its landing spot.</summary>
    private const double SpotOwnerM = 5_000;

    /// <summary>
    /// The typed spot becomes a new landing pad of the nearest craft landed on that body within 5 km (the base it lands at):
    /// kept in its profile as the next letter ("Pad B"), offered first in Spot as "&lt;base&gt; · Pad B", and listed on its report page.
    /// docs/SURFACE-TRAFFIC.md "Landing spots".
    /// </summary>
    private void SaveSpot()
    {
        var culture = CultureInfo.CurrentCulture;
        if (Profiles is null || _sync.Save is not { } save || Here()?.Body is not { } body) return;
        if (!double.TryParse(_latitudeText.Trim().TrimEnd('°'), NumberStyles.Float, culture, out var lat) || Math.Abs(lat) > 90
            || !double.TryParse(_longitudeText.Trim().TrimEnd('°'), NumberStyles.Float, culture, out var lon) || Math.Abs(lon) > 180)
        {
            SpotNote = "Enter a latitude and longitude to save.";
            return;
        }
        var owner = save.Vessels
            .Where(v => v.Situation is "LANDED" or "SPLASHED" && v.Orbit?.BodyName == body.Name && v.Type is not ("Flag" or "Debris" or "DeployedSciencePart") && v.LandingPad is null
                        && double.IsFinite(v.LatitudeDeg) && double.IsFinite(v.LongitudeDeg))
            .Select(v => (v, d: Landing.SurfaceDistance(body.EquatorialRadiusM, lat, lon, v.LatitudeDeg, v.LongitudeDeg)))
            .Where(x => x.d <= SpotOwnerM)
            .OrderBy(x => x.d)
            .Select(x => x.v)
            .FirstOrDefault();
        if (owner is null)
        {
            SpotNote = $"No craft landed on {body.Name} within {SpotOwnerM / 1000:0} km of that spot to keep it.";
            return;
        }
        var pad = Profiles.AddLandingSpot(owner, lat, lon);
        var saved = VesselProfiles.LandingSpotName(owner.Name, pad);
        SpotNote = $"Saved as {saved}. Rename or move it on {owner.Name}'s report page.";
        _spotsFor = ("\0", null, null);
        RefreshSpots();
        if (Spots.FirstOrDefault(s => s.Name == saved) is { } spot && Burns.Count == 0) SelectedSpot = spot;
    }
    public RelayCommand SendCommand { get; }
    public RelayCommand FlyCommand { get; }

    /// <summary>Hands a meeting's burns to the planner's add-on, which flies the craft there on its own (test: background trips).</summary>
    public RelayCommand BackgroundCommand { get; }

    public QuickActionOption SelectedAction
    {
        get => _action;
        set
        {
            if (value is null || !SetProperty(ref _action, value)) return;
            _altitudeText = DefaultAltitude();
            _inclinationText = value.Action == QuickAction.SetInclination ? "90" : "";
            foreach (var name in new[] { nameof(AltitudeText), nameof(NeedsAltitude), nameof(AltitudeLabel), nameof(ActionHint), nameof(NeedsDestination), nameof(NeedsTargetCraft), nameof(NeedsSpot), nameof(NeedsSatellites), nameof(OptionsTitle),
                         nameof(InclinationText), nameof(NeedsInclination), nameof(InclinationLabel), nameof(InclinationHint), nameof(IsAerobrake) })
                OnPropertyChanged(name);
            NotifyGoToInputs();
            if (value.Action == QuickAction.Aerobrake) Aerobrake.Activate();
            if (value.Action != QuickAction.Rendezvous) _pickedDebris = null;
            Clear();
            RefreshTargetCrafts();
        }
    }

    public bool NeedsAltitude => _action.Action is QuickAction.SetApoapsis or QuickAction.SetPeriapsis or QuickAction.Deorbit or QuickAction.Deploy
                                 || _action.Action == QuickAction.GoTo && !GoingToCraft && !AerobrakesThere;

    /// <summary>Go to a body with air: it can be set to aerobrake there instead of burning to capture.</summary>
    public bool CanAerobrakeThere => _action.Action == QuickAction.GoTo && !GoingToCraft && Destination() is { HasAtmosphere: true };

    /// <summary>
    /// Go to: aerobrake at the destination. The arrival periapsis is worked out from the craft's drag for the aim picked
    /// (as the Aerobrake action does for a pass), and the trip is planned to it with no capture burn.
    /// </summary>
    public bool AerobrakeThere
    {
        get => _aerobrakeThere;
        set
        {
            if (!SetProperty(ref _aerobrakeThere, value)) return;
            if (value && Destination() is { } to) Aerobrake.Activate(to);
            NotifyGoToInputs();
            Clear();
        }
    }

    private bool AerobrakesThere => _aerobrakeThere && CanAerobrakeThere;

    /// <summary>The aim and attitude inputs: for the Aerobrake action, and for Go to set to aerobrake there.</summary>
    public bool ShowsAerobrakeInputs => IsAerobrake || AerobrakesThere;

    private void NotifyGoToInputs()
    {
        foreach (var name in new[] { nameof(NeedsAltitude), nameof(CanAerobrakeThere), nameof(ShowsAerobrakeInputs) }) OnPropertyChanged(name);
    }

    /// <summary>Go to is set to KSP's target, and that's a craft: a rendezvous, which needs no height.</summary>
    private bool GoingToCraft => _destination is { IsTarget: true } && CurrentTarget() is not null;

    // ---------------- The ship and target picked from the save: outside flight, or another ship while flying ----------------

    private SavedVessel? _pickedShip, _pickedTarget;

    /// <summary>
    /// Planning for a ship picked from the save rather than the craft being flown: always outside flight (the tracking
    /// station), and in flight once another ship is picked (one at another station, say). In flight the save carries the
    /// game's live orbits, so it plans from where that ship is now.
    /// </summary>
    private bool Picking => !_sync.Link.InFlight || _pickedShip is not null;

    /// <summary>The picked ship as the save has it now (in flight, with its live orbit), not as it was when picked.</summary>
    private SavedVessel? PickedShip => _pickedShip is { } p ? _sync.FindVessel(p.Id) ?? p : null;

    /// <summary>The picked target as the save has it now.</summary>
    private SavedVessel? PickedTarget => _pickedTarget is { } p ? _sync.FindVessel(p.Id) ?? p : null;

    /// <summary>Connected to KSP: the ship to plan for can be picked from the save (in flight, the craft being flown is the first choice).</summary>
    public bool NeedsShipPick => _sync.Link.IsConnected;

    /// <summary>Every craft in space in the save, docked ones included (they're undocked when their trip starts).</summary>
    public IReadOnlyList<ShipOption> ShipChoices { get; private set; } = [];

    /// <summary>In flight, the choice that plans for the craft being flown.</summary>
    private const string FlyingId = "";

    public ShipOption? SelectedShip
    {
        get => _pickedShip is { } p ? ShipChoices.FirstOrDefault(o => o.Id == p.Id) : ShipChoices.FirstOrDefault(o => o.Id == FlyingId);
        set
        {
            if (value?.Vessel == _pickedShip) return;
            PickShip(value?.Vessel);
        }
    }

    /// <summary>Plans for <paramref name="ship"/> from the save; null for the craft being flown.</summary>
    private void PickShip(SavedVessel? ship)
    {
        _pickedShip = ship;
        _pickedDebris = null;
        if (_sync.Link.InFlight && _pickedShip is null) _pickedTarget = null; // back to KSP's own target
        OnPropertyChanged(nameof(SelectedShip));
        OnPropertyChanged(nameof(CraftText));
        OnPropertyChanged(nameof(HasFlyAs));
        Clear();
        Status = null;
        RefreshTargetCrafts();
        RefreshDestinations();
        RefreshLiftOff();
    }

    /// <summary>The spot another pane asked to land at (Science's Land here): first in <see cref="Spots"/> around its body.</summary>
    private (string BodyName, LandingTarget Target)? _askedSpot;

    /// <summary>
    /// Plans landing <paramref name="ship"/> at <paramref name="target"/> on the body it orbits, as picking the ship, Land
    /// at a spot and the spot here would. Returns why it can't, or null once it's being planned.
    /// </summary>
    public string? LandAt(SavedVessel ship, LandingTarget target)
    {
        if (_busy) return "From here is still working out another plan: try again in a moment.";
        PickShip(_sync.Link.InFlight && _sync.ActiveStack?.Id == ship.Id ? null : ship);
        if (Here() is not (var body, var orbit)) return $"{ship.Name} isn't in orbit, so a landing can't be planned from here.";
        if (orbit.Eccentricity >= 1) return $"{ship.Name} is on a path that escapes {body.Name}: capture into orbit first.";
        SelectedAction = Actions.First(a => a.Action == QuickAction.Land);
        _askedSpot = (body.Name, target);
        _spotsFor = ("\0", null, null);
        RefreshSpots();
        SelectedSpot = target;
        Plan();
        return null;
    }

    private void RefreshShipChoices()
    {
        OnPropertyChanged(nameof(NeedsShipPick));
        if (!NeedsShipPick) return;
        var craft = _sync.Craft;
        var names = craft.Where(v => v.DockedInId is null).ToDictionary(v => v.Id, v => v.Name);
        var list = craft.Where(InSpace)
            .OrderBy(v => v.Orbit!.BodyName, StringComparer.Ordinal).ThenBy(v => v.Name, StringComparer.CurrentCulture)
            .Select(v => new ShipOption(v.Id, v.DockedInId is { } stack && names.TryGetValue(stack, out var at)
                ? $"{v.Name} (docked at {at}, round {v.Orbit!.BodyName})" : $"{v.Name} (round {v.Orbit!.BodyName})", v))
            .ToList();
        // Craft on the ground of a body without air: Traffic Control can lift them off (docs/SURFACE-TRAFFIC.md).
        var bodies = _sync.StockBodies();
        list.AddRange(craft.Where(v => v.DockedInId is null && v.Situation is "LANDED" or "PRELAUNCH" && v.Type is not ("Debris" or "Flag" or "SpaceObject" or "EVA" or "DeployedSciencePart")
                                       && v.Orbit?.BodyName is { } b && bodies.GetValueOrDefault(b) is { HasAtmosphere: false })
            .OrderBy(v => v.Orbit!.BodyName, StringComparer.Ordinal).ThenBy(v => v.Name, StringComparer.CurrentCulture)
            .Select(v => new ShipOption(v.Id, $"{v.Name} (landed on {v.Orbit!.BodyName})", v)));
        if (_sync.Link.InFlight) list.Insert(0, new ShipOption(FlyingId, "The craft you're flying", null));
        if (list.Select(o => o.Id).SequenceEqual(ShipChoices.Select(o => o.Id))) return;
        ShipChoices = list;
        if (_pickedShip is { } picked) _pickedShip = list.FirstOrDefault(o => o.Id == picked.Id)?.Vessel;
        OnPropertyChanged(nameof(ShipChoices));
        OnPropertyChanged(nameof(SelectedShip));
    }

    private static bool InSpace(SavedVessel v) =>
        v.Orbit is { IsClosed: true, BodyName: not null } && v.Type is not ("Debris" or "Flag" or "SpaceObject" or "EVA") && v.Situation is not ("LANDED" or "SPLASHED" or "PRELAUNCH");

    /// <summary>The craft being planned for, by name: the one flown in KSP (or picked under Plan for), else the one picked outside flight.</summary>
    private string? ShipName() => !Picking ? _sync.ActiveCraft?.Name ?? _sync.Link.Game?.Active?.Name : _pickedShip?.Name;

    /// <summary>The craft target: KSP's in flight; the one picked from the list outside flight.</summary>
    private (string Name, SavedOrbit? Orbit, FlightCraft? Craft)? CurrentTarget() =>
        PickedDebris is { } debris ? (debris.Name, debris.Orbit, new FlightCraft(debris.Name, debris.Id))
        : !Picking
            ? _sync.Link.Game?.Target is { } t ? (t.Name, t.Orbit, _sync.TargetCraft) : null
            : PickedTarget is { } p ? (p.Name, p.Orbit, new FlightCraft(p.Name, p.Id)) : null;

    public string AltitudeLabel => _action.Action switch
    {
        QuickAction.SetApoapsis => "New apoapsis",
        QuickAction.SetPeriapsis => "New periapsis",
        QuickAction.GoTo => "Orbit there at",
        QuickAction.Deploy => "Satellites at",
        _ => "Periapsis",
    };

    public bool NeedsDestination => _action.Action == QuickAction.GoTo;

    /// <summary>The actions that use KSP's target get a list to set it from, while there are craft to pick.</summary>
    public bool NeedsTargetCraft => _action.Action is QuickAction.GoTo or QuickAction.Rendezvous or QuickAction.MatchPlanes && TargetCrafts.Count > 0;

    /// <summary>Every other craft in space, the ones round the same body first: picking one sets it as KSP's target.</summary>
    public IReadOnlyList<TargetCraftOption> TargetCrafts { get; private set; } = [];

    /// <summary>The craft targeted in KSP now, if it's in the list; picking another sets KSP's target to it (and Go to's "To" to KSP's target).</summary>
    public TargetCraftOption? SelectedTargetCraft
    {
        get => _pickedDebris is { } d ? TargetCrafts.FirstOrDefault(o => o.DebrisId == d.Id)
            : !Picking
            ? _sync.Link.Game?.Vessels?.FirstOrDefault(v => v.IsTarget) is { } t ? TargetCrafts.FirstOrDefault(o => o.KrpcId == t.KrpcId) : null
            : _pickedTarget is { } p ? TargetCrafts.FirstOrDefault(o => o.Name == p.Name) : null;
        set
        {
            if (value is null || value == SelectedTargetCraft) return;
            if (PickDebris(value)) return;
            if (!Picking)
            {
                _ = SetTargetAsync(value);
                return;
            }
            // Planning for a picked ship there's no KSP target to set: the pick is the planner's own.
            _pickedTarget = _sync.Craft.FirstOrDefault(v => v.Name == value.Name && v.DockedInId is null) ?? _sync.Craft.FirstOrDefault(v => v.Name == value.Name);
            RefreshDestinations();
            if (_action.Action == QuickAction.GoTo) SelectedDestination = _target;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CraftText));
        }
    }

    private async Task SetTargetAsync(TargetCraftOption craft)
    {
        try
        {
            await _sync.Link.SetTargetVesselAsync(craft.KrpcId);
            RefreshDestinations();
            if (_action.Action == QuickAction.GoTo) SelectedDestination = _target;
            Status = null;
        }
        catch (Exception ex) when (ex is KRPC.Client.RPCException or ArgumentException or InvalidOperationException)
        {
            Status = $"Couldn't set {craft.Name} as the target: {ex.Message}";
        }
        OnPropertyChanged(nameof(SelectedTargetCraft));
    }

    /// <summary>
    /// Keeps the target list in step with the game: craft in space other than the one being flown (no debris, flags or
    /// asteroids), those round the same body first, then by name.
    /// </summary>
    private void RefreshTargetCrafts()
    {
        var vessels = !Picking ? _sync.Link.Game?.Vessels : null;
        var here = !Picking ? _sync.Link.Game?.Active?.Orbit?.BodyName : PickedShip?.Orbit?.BodyName;
        List<TargetCraftOption> list;
        if (!Picking)
            list = vessels is null ? []
                : vessels.Where(v => !v.IsActive && v.Orbit is { BodyName: not null } && v.Type is not ("Debris" or "Flag" or "SpaceObject" or "EVA")
                                     && v.Situation is "ORBITING" or "ESCAPING" or "SUB_ORBITAL")
                    .OrderBy(v => v.Orbit!.BodyName == here ? 0 : 1).ThenBy(v => v.Name, StringComparer.CurrentCulture)
                    .Select(v => new TargetCraftOption(v.Name, v.KrpcId, $"{v.Name} (round {v.Orbit!.BodyName})"))
                    .ToList();
        else
            // From the save: vessels on their own (not the ship picked, nor the stack it's docked in).
            list = _sync.Craft.Where(v => v.DockedInId is null && InSpace(v) && v.Id != _pickedShip?.Id && v.Id != _pickedShip?.DockedInId)
                .OrderBy(v => v.Orbit!.BodyName == here ? 0 : 1).ThenBy(v => v.Name, StringComparer.CurrentCulture)
                .Select(v => new TargetCraftOption(v.Name, 0, $"{v.Name} (round {v.Orbit!.BodyName})"))
                .ToList();
        // Rendezvous: Nearest debris first, the pieces of debris last.
        var debris = DebrisOptions();
        list.InsertRange(0, debris.Take(1));
        list.AddRange(debris.Skip(1));
        if (!list.SequenceEqual(TargetCrafts))
        {
            TargetCrafts = list;
            OnPropertyChanged(nameof(TargetCrafts));
            OnPropertyChanged(nameof(NeedsTargetCraft));
        }
        OnPropertyChanged(nameof(SelectedTargetCraft));
    }

    /// <summary>Change the inclination needs one; Go to a body can take one for the orbit there (left empty, however it arrives).</summary>
    public bool NeedsInclination => _action.Action == QuickAction.SetInclination || _action.Action == QuickAction.GoTo && !GoingToCraft;

    public string InclinationLabel => _action.Action == QuickAction.GoTo ? "Inclined" : "New inclination";

    public string InclinationHint => _action.Action == QuickAction.GoTo
        ? "To the destination's equator: 90° polar, above 90° retrograde. Leave it empty to arrive however the trip comes in. " +
          "A burn on the way tilts the approach, for far less than turning the orbit once there."
        : "To the equator: 0° equatorial going east, 90° polar, 180° equatorial going west.";

    /// <summary>The inclination for Change the inclination, or the orbit's at the destination (Go to; empty for any).</summary>
    public string InclinationText
    {
        get => _inclinationText;
        set { if (SetProperty(ref _inclinationText, value)) Clear(); }
    }

    public bool NeedsSpot => _action.Action == QuickAction.Land;

    public bool NeedsSatellites => _action.Action == QuickAction.Deploy;

    /// <summary>How many satellites the craft carries, to spread evenly round the orbit.</summary>
    public string SatellitesText
    {
        get => _satellitesText;
        set { if (SetProperty(ref _satellitesText, value)) Clear(); }
    }

    /// <summary>Release from a carrier orbit that dips below the satellites' (a dive orbit), as in the Resonant Orbits tool.</summary>
    public bool PreferDive
    {
        get => _preferDive;
        set { if (SetProperty(ref _preferDive, value)) Clear(); }
    }

    public string OptionsTitle => _action.Action == QuickAction.Land ? "Ways to land" : TripOptions.FirstOrDefault()?.Sweep is not null ? "Debris to sweep" : _meetFar is not null ? "Ways to meet it" : "Ways to go";

    /// <summary>Spots on the body the craft is around: wiki landmarks, then the save's flags, landed craft and KerbNet waypoints.</summary>
    public IReadOnlyList<LandingTarget> Spots { get; private set; } = [];

    /// <summary>The ore survey's best spots on a body (by name), added to <see cref="Spots"/>.</summary>
    public Func<string, IReadOnlyList<LandingTarget>>? SurveySpots { get; set; }

    /// <summary>The landmarks the survey has found on a body (hidden ones left out, docs/SURVEY.md); all of them when unset.</summary>
    public Func<CelestialBody, IReadOnlyList<Landmark>>? VisibleLandmarks { get; set; }

    public LandingTarget? SelectedSpot
    {
        get => _spot;
        set
        {
            if (!SetProperty(ref _spot, value) || value is null) return;
            _latitudeText = value.LatitudeDeg.ToString("0.####", CultureInfo.CurrentCulture);
            _longitudeText = value.LongitudeDeg.ToString("0.####", CultureInfo.CurrentCulture);
            OnPropertyChanged(nameof(LatitudeText));
            OnPropertyChanged(nameof(LongitudeText));
            Clear();
        }
    }

    /// <summary>The spot's latitude (north +); typing a position lands there instead of at the spot picked.</summary>
    public string LatitudeText
    {
        get => _latitudeText;
        set { if (SetProperty(ref _latitudeText, value)) Clear(); }
    }

    public string LongitudeText
    {
        get => _longitudeText;
        set { if (SetProperty(ref _longitudeText, value)) Clear(); }
    }

    /// <summary>The lander's thrust-to-weight ratio at the surface, for the braking burn.</summary>
    public string TwrText
    {
        get => _twrText;
        set
        {
            if (!SetProperty(ref _twrText, value)) return;
            _twrTyped = true;
            Clear();
        }
    }

    /// <summary>The TWR was typed in: it's kept, not filled from the craft.</summary>
    private bool _twrTyped;

    /// <summary>
    /// Fills the lander's TWR from the craft being flown (until one is typed in), as the braking Traffic Control will fly:
    /// it brakes with 75% of what's left of its push after holding itself up (docs/SURFACE-TRAFFIC.md "The descent"), so
    /// the plan's low point comes where that braking starts, not far short of it (TWR 2 for a tanker that has 20 put the
    /// low point kilometres early: it rose again before braking, the test of 2026-12-15).
    /// </summary>
    private void TwrFromCraft(CelestialBody body)
    {
        if (_twrTyped || ActiveReport() is not { FullThrustKn: > 0, WetMassT: > 0 } report) return;
        var g = body.SurfaceGravity;
        var a = report.FullThrustKn / report.WetMassT;
        if (a <= g * 1.05) return;
        var brake = 0.75 * Math.Sqrt(a * a - g * g);
        var twr = Math.Round(Math.Sqrt(brake * brake + g * g) / g, 1);
        _twrText = twr.ToString(CultureInfo.CurrentCulture);
        OnPropertyChanged(nameof(TwrText));
    }

    /// <summary>
    /// Where the craft can go: KSP's target (a body or a craft) first, then from the body it's around, its moons, nearest
    /// first, and the planet if it's a moon.
    /// </summary>
    public IReadOnlyList<DestinationOption> Destinations { get; private set; } = [];

    public DestinationOption? SelectedDestination
    {
        get => _destination;
        set
        {
            if (!SetProperty(ref _destination, value)) return;
            _altitudeText = DefaultAltitude();
            OnPropertyChanged(nameof(AltitudeText));
            OnPropertyChanged(nameof(NeedsInclination));
            if (AerobrakesThere && Destination() is { } to) Aerobrake.Activate(to);
            NotifyGoToInputs();
            Clear();
        }
    }

    /// <summary>The ways of making the trip planned (Go to), when there's more than one to choose from.</summary>
    public ObservableCollection<TripOptionRow> TripOptions { get; } = [];

    public bool HasTripOptions => TripOptions.Count > 1 || TripOptions.FirstOrDefault()?.Sweep is not null; // a lone debris pick still says which piece

    /// <summary>The way of making the trip whose burns are shown.</summary>
    public TripOptionRow? SelectedTrip
    {
        get => _trip;
        set
        {
            if (value is null || !SetProperty(ref _trip, value)) return;
            if (value.Option is { } trip) ShowTrip(trip);
            else if (value.Landing is { } landing) ShowLanding(landing);
            else if (value.Launch is { } launch) ShowLaunch(launch);
            else if (value.Meet is { } meet) ShowMeet(meet);
            else if (value.Sweep is { } sweep) ShowSweep(sweep);
        }
    }

    public string AltitudeText
    {
        get => _altitudeText;
        set { if (SetProperty(ref _altitudeText, value)) Clear(); }
    }

    public string ActionHint => _action.Action switch
    {
        QuickAction.CircularizeAtApoapsis => "One burn at the next apoapsis, however soon. Just past it, falling back into the atmosphere, it's half a minute from now. On an orbit that's already round, two minutes.",
        QuickAction.CircularizeAtPeriapsis => "One burn at the next periapsis, however soon. On an orbit that's already round, it's two minutes from now. " +
                                              "Just arrived at a moon (inside its sphere of influence), this is the capture burn.",
        QuickAction.GoTo => "Anywhere in the system: the burns to leave, any course correction on the way, and the capture into a round orbit at this " +
                            "height there, going the way it spins. A height in the atmosphere brings you down instead; to slow down in the air, tick " +
                            "Aerobrake there and the periapsis is worked out from the craft's drag. Trips through a " +
                            "launch window (another planet, or moon to moon) offer a few windows to choose from; from a moon to another planet, it stops " +
                            "in the planet's orbit on the way. Already on the way? It plans a course correction. KSP's target follows the game: a body " +
                            "goes there, a craft plans a rendezvous with it. Give an inclination for a polar (or any tilted) orbit there: a small burn " +
                            "on the way tilts the approach.",
        QuickAction.SetApoapsis => "Burns at the periapsis, which stays where it is.",
        QuickAction.SetPeriapsis => "Burns at the apoapsis, which stays where it is.",
        QuickAction.SetInclination => "One burn where the orbit crosses the equator (the cheaper crossing, the higher one on an eccentric orbit), keeping its " +
                                      "shape. On an orbit in the equator it's at the apoapsis, or two minutes from now when round. Turning a low orbit a long way " +
                                      "is expensive: heading to another body, set the inclination in Go to instead.",
        QuickAction.MatchPlanes => "Target a craft, or a moon of the body you're orbiting, in KSP first. Burns at the cheaper of the next two plane crossings.",
        QuickAction.Rendezvous => "Target a craft in KSP first. Plans the plane match, phasing and intercept, like the Rendezvous tool. " +
                                  "A craft around another body (a station round the Mun) is met in one plan: the trip there comes in near its plane and height. " +
                                  "Sweeping debris? Pick Nearest debris at the top of the target list (or a piece at the bottom): it's met, grabbed with the klaw, " +
                                  "deorbited and let go, then you climb back.",
        QuickAction.Deploy => "Spreads the satellites evenly round a circular orbit at this height, like the Resonant Orbits tool. If your orbit doesn't reach " +
                              "that height, it climbs (or drops) there first, then enters the carrier orbit and releases one satellite each lap. " +
                              "Each satellite circularizes itself: release it, switch to it and send it its node. Keep it as a flight to follow along.",
        QuickAction.Land => "Pick a spot (or type its latitude and longitude). Tilts your orbit first if it doesn't reach that far north or south, then " +
                            "waits for a pass close to the spot: a deorbit burn half an orbit before, a small burn on the way down to swing the track " +
                            "over it, and a braking burn from 1 km above the ground. On a body with air the landing spot is a rough estimate.",
        QuickAction.Aerobrake => "Slow down in the air instead of with the engines. Plan it for the burn that sets the periapsis for the next pass (or, when " +
                                 "the braking is done, lifts it out of the air). Each pass is followed live below, and the drag it measures is " +
                                 "used for the next.",
        _ => "Burns retrograde at the next apoapsis to drop the periapsis into the atmosphere (or onto the ground).",
    };

    /// <summary>
    /// What the plan is for while flying a docked stack: the whole stack, or one of the craft docked in it (a shuttle at
    /// a station). Only the stack when nothing that counts as a craft is docked.
    /// </summary>
    public IReadOnlyList<FlyAsOption> FlyAsChoices { get; private set; } = [];

    public FlyAsOption? SelectedFlyAs
    {
        get => FlyAsChoices.FirstOrDefault(c => c.Id == _sync.FlyAsId) ?? FlyAsChoices.FirstOrDefault();
        set
        {
            if (value is null || value.Id == _sync.FlyAsId) return;
            _sync.FlyAsId = value.Id;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CraftText));
            Clear();
            Status = null;
        }
    }

    public bool HasFlyAs => FlyAsChoices.Count > 1 && _pickedShip is null;

    private void RefreshFlyAs()
    {
        var stack = _sync.Link.InFlight ? _sync.ActiveStack : null;
        var choices = stack is null ? [] : _sync.DockedIn(stack).Where(p => p.IsCraft(_sync.EffectiveDockedChoice(p.Name))).ToList();
        List<FlyAsOption> options = choices.Count == 0 ? []
            : [new FlyAsOption($"{stack!.Name} (the whole stack)", null), .. choices.Select(p => new FlyAsOption($"{p.Name} (docked)", p.Craft.Id))];
        if (options.Select(o => (o.Name, o.Id)).SequenceEqual(FlyAsChoices.Select(o => (o.Name, o.Id)))) return;
        FlyAsChoices = options;
        OnPropertyChanged(nameof(FlyAsChoices));
        OnPropertyChanged(nameof(HasFlyAs));
        OnPropertyChanged(nameof(SelectedFlyAs));
        OnPropertyChanged(nameof(CraftText));
    }

    /// <summary>What's being flown, where, and what's targeted.</summary>
    public string CraftText
    {
        get
        {
            var link = _sync.Link;
            if (!link.IsConnected) return "Not connected to KSP. Use KSP › Connect to KSP, then fly a craft.";
            if (Picking)
            {
                if (PickedShip is not { } ship) return "Not flying a craft in KSP: pick the ship to plan for below (docked ones are undocked when their trip starts).";
                if (Here() is not (var b, var o)) return $"{ship.Name} isn't in a closed orbit, so there's nothing to plan from.";
                var picked = CurrentTarget()?.Name;
                return $"{ship.Name} ({(link.InFlight ? "not the craft you're flying" : "from the save")}) · {FlightViewModel.OrbitText(o, b)} around {b.Name}" + (picked is null ? " · no target picked" : $" · target {picked}");
            }
            if (link.Game?.Active is not { } active) return "Waiting for the game…";
            var name = _sync.ActiveCraft?.Name ?? active.Name;
            if (name != active.Name) name += $", docked at {active.Name}";
            if (LiftBody() is { } ground)
                return $"{name} · landed on {ground.Name}" + (link.Game.Target?.Name is { } aim ? $" · target {aim}" : " · no target");
            if (Here() is not (var body, var orbit)) return $"{name} isn't in a closed orbit, so there's nothing to plan from yet.";
            var target = link.Game.Target?.Name ?? link.Game.TargetBody;
            return $"{name} · {FlightViewModel.OrbitText(orbit, body)} around {body.Name}" + (target is null ? " · no target" : $" · target {target}");
        }
    }

    public string? Status { get => _status; private set { if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(HasStatus)); } }
    public bool HasStatus => !string.IsNullOrEmpty(Status);

    /// <summary>What happened to "Fly it in the background", shown under its button (Status is far above it on a long plan).</summary>
    public string? BackgroundStatus { get => _backgroundStatus; private set { if (SetProperty(ref _backgroundStatus, value)) OnPropertyChanged(nameof(HasBackgroundStatus)); } }
    public bool HasBackgroundStatus => !string.IsNullOrEmpty(BackgroundStatus);

    /// <summary>Total Δv and the orbit the burns leave you in.</summary>
    public string ResultText { get => _resultText; private set => SetProperty(ref _resultText, value); }

    public bool HasBurns => Burns.Count > 0 || LiftPicked; // a lift-off has no burns of its own, but shows what it does and its button

    // ---------------- Planning ----------------

    /// <summary>The craft being flown: the body it orbits and its orbit now. Null outside flight or off a closed orbit.</summary>
    private (CelestialBody Body, OrbitalElements Orbit)? Here()
    {
        var orbit = !Picking ? _sync.Link.Game?.Active?.Orbit : PickedShip?.Orbit;
        if (orbit is not { IsPath: true }) return null;
        return orbit.BodyName is { } name && _sync.StockBodies().GetValueOrDefault(name) is { } body ? (body, orbit.ToElements()) : null;
    }

    private void Plan()
    {
        Clear();
        // On the ground on a body without air: meeting the target starts with the lift-off (docs/SURFACE-TRAFFIC.md).
        if (_action.Action == QuickAction.Rendezvous && LiftBody() is { } liftBody && _sync.Now is { } liftNow)
        {
            _ = PlanLiftOffMeetAsync(liftBody, liftNow);
            return;
        }
        if (Here() is not (var body, var orbit) || _sync.Now is not { } now) return;
        var after = now + LeadS;
        if (orbit.Eccentricity >= 1 && _action.Action is not (QuickAction.CircularizeAtApoapsis or QuickAction.CircularizeAtPeriapsis or QuickAction.SetApoapsis
                or QuickAction.GoTo or QuickAction.SetInclination or QuickAction.Aerobrake))
        {
            Status = $"You're on a path that escapes {body.Name}: capture first (circularize at periapsis, or change the apoapsis).";
            return;
        }
        // A craft targeted around another body: the trip there and the meeting, planned together (§4.6).
        if ((_action.Action == QuickAction.Rendezvous || _action.Action == QuickAction.GoTo && GoingToCraft) && TargetElsewhere(body) is { } far)
        {
            if (orbit.Eccentricity >= 1)
            {
                Status = $"You're on a path that escapes {body.Name}: capture first, then plan the trip to {far.Target.Name}.";
                return;
            }
            _ = PlanMeetFarAsync(body, orbit, now, after, far.Target, far.There, far.Craft);
            return;
        }
        try
        {
            List<FlightBurn> burns;
            switch (_action.Action)
            {
                case QuickAction.CircularizeAtApoapsis or QuickAction.CircularizeAtPeriapsis:
                    burns = [QuickBurns.Circularize(body, orbit, now, LeadS, _action.Action == QuickAction.CircularizeAtApoapsis)];
                    break;
                case QuickAction.SetApoapsis or QuickAction.SetPeriapsis:
                    if (!TryKm(out var altitude)) return;
                    burns = [QuickBurns.SetApsis(body, orbit, now, LeadS, altitude, _action.Action == QuickAction.SetApoapsis)];
                    break;
                case QuickAction.SetInclination:
                    if (!TryInclination(required: true, out var inclination)) return;
                    burns = [QuickBurns.ChangeInclination(body, orbit, now, LeadS, inclination!.Value)];
                    break;
                case QuickAction.GoTo when GoingToCraft:
                    if (PlanRendezvous(body, orbit, after) is not { } meet) return;
                    burns = meet;
                    break;
                case QuickAction.GoTo:
                    if (Destination() is not { } destination)
                    {
                        Status = _destination is { IsTarget: true } ? "Set a target in KSP first: a moon, a planet or a craft." : "Pick where to go.";
                        return;
                    }
                    if (destination.Id == body.Id)
                    {
                        Status = $"You're already around {destination.Name}. To change your orbit here, circularize or change the apoapsis or periapsis.";
                        return;
                    }
                    if (!TryInclination(required: false, out var tilt)) return;
                    if (AerobrakesThere)
                    {
                        _ = PlanTripAsync(body, destination, orbit, now, after, double.NaN, tilt);
                        return;
                    }
                    if (!TryKm(out var height)) return;
                    _ = PlanTripAsync(body, destination, orbit, now, after, height, tilt);
                    return;
                case QuickAction.Aerobrake:
                    _ = PlanAerobrakeAsync(body, orbit, now);
                    return;
                case QuickAction.Land:
                    TwrFromCraft(body);
                    if (LandingFromInputs() is not { } leg) return;
                    _ = PlanLandingAsync(body, orbit, now, leg);
                    return;
                case QuickAction.Deorbit:
                    if (!TryKm(out var periapsis)) return;
                    var deorbit = Rendezvous.Deorbit(body, orbit, after, periapsis);
                    burns = [new FlightBurn($"Deorbit (periapsis {Km(periapsis)})", deorbit.Ut, deorbit.Burn)];
                    break;
                case QuickAction.Deploy:
                    if (!TryKm(out var deployAt)) return;
                    if (!int.TryParse(_satellitesText.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var count) || count is < 1 or > 64)
                    {
                        Status = "Enter how many satellites to deploy (1 to 64).";
                        return;
                    }
                    ResonantOrbitResult carrier;
                    try
                    {
                        carrier = ResonantOrbitCalculator.Calculate(new ResonantOrbitRequest(body, count, deployAt, _preferDive));
                    }
                    catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException)
                    {
                        Status = ex.Message.Split(" (Parameter")[0];
                        return;
                    }
                    burns = [.. ResonantDeployment.Plan(body, carrier, orbit, count, after).Burns];
                    (_plannedDeploy, _plannedHeight) = (new DeployStep(count, _preferDive), deployAt);
                    break;
                case QuickAction.MatchPlanes:
                    if (TargetOrbit(body) is not (var name, var targetOrbit, _)) return;
                    var (plane, _) = Rendezvous.MatchPlane(body, orbit, targetOrbit, after);
                    burns = [new FlightBurn($"Match planes: {name}", plane.Ut, plane.Burn)];
                    break;
                default:
                    if (PlanRendezvous(body, orbit, after) is not { } rendezvous) return;
                    burns = rendezvous;
                    break;
            }

            (_plannedBody, _plannedFrom, _plannedUt) = (body, orbit, now);
            for (var i = 0; i < burns.Count; i++) Burns.Add(new FlightBurnRow(i + 1, burns[i]));
            // A released satellite's burn isn't the craft's: it neither moves the craft nor uses its fuel.
            var own = burns.Where(b => !b.ByReleasedCraft).ToList();
            var end = own.Aggregate(orbit, (o, b) => Rendezvous.OrbitAfter(b.Ut, b.Burn, o, body.Mu));
            var released = burns.Where(b => b.ByReleasedCraft).ToList();
            ResultText = $"{Format.Speed0(own.Sum(b => b.DeltaV))} in all" +
                         (released.Count > 0 ? $", plus {Format.Speed0(released[0].DeltaV)} for each satellite" : "") +
                         $" · leaves you in {FlightViewModel.OrbitText(end, body)} around {body.Name}";
            OnPropertyChanged(nameof(HasBurns));
            Status = string.Join(" ", new[] { FuelNote(), SweepNote() }.Where(s => s is not null));
            // An apsis burn is never pushed to the next orbit, so it can be close.
            if (burns[0].Ut - now < LeadS)
                Status = (burns[0].Note is { } note ? note + " " : "") +
                         $"The burn is only {Duration(burns[0].Ut - now)} away: send it and point the craft now, starting about half the burn time early.";
            RefreshLive();
        }
        catch (ArgumentException ex)
        {
            Status = ex.Message;
        }
    }

    /// <summary>
    /// Aerobrake: the next step from the orbit now (§9.4), and the burn (or, finishing into a target orbit, the two) for it.
    /// </summary>
    private async Task PlanAerobrakeAsync(CelestialBody body, OrbitalElements orbit, double now)
    {
        _busy = true;
        Status = "Working out the periapsis…";
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var (step, problem) = await Aerobrake.NextStepAsync(body, orbit);
            if (step is null) { Status = problem; return; }
            var pe = Kepler.PeriapsisRadius(orbit) - body.EquatorialRadiusM;
            if (!step.Finish && Math.Abs(pe - step.PeriapsisM) < AerobrakeLive.CloseEnoughM)
            {
                Status = AerobrakeFlyViewModel.NextStepText(step, orbit, body);
                return;
            }
            var burns = new List<FlightBurn> { AerobrakeLive.SetPeriapsis(body, orbit, now, LeadS, step.PeriapsisM) };
            if (step.ApoapsisM is { } ap)
            {
                var after = Rendezvous.OrbitAfter(burns[0].Ut, burns[0].Burn, orbit, body.Mu);
                burns.Add(QuickBurns.SetApsis(body, after, burns[0].Ut, 1, ap, apoapsis: true));
            }
            (_plannedBody, _plannedFrom, _plannedUt) = (body, orbit, now);
            for (var i = 0; i < burns.Count; i++) Burns.Add(new FlightBurnRow(i + 1, burns[i]));
            var end = burns.Aggregate(orbit, (o, b) => Rendezvous.OrbitAfter(b.Ut, b.Burn, o, body.Mu));
            ResultText = $"{Format.Speed0(burns.Sum(b => b.DeltaV))} in all · leaves you in {FlightViewModel.OrbitText(end, body)} around {body.Name}";
            OnPropertyChanged(nameof(HasBurns));
            Status = step.Why + (step.Finish ? "" : $" Hold {Aerobrake.Attitude.Name.Split(" (")[0].ToLowerInvariant()} through the pass, engines off.");
            RefreshLive();
        }
        catch (ArgumentException ex)
        {
            Status = ex.Message;
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>
    /// Plans the ways to <paramref name="to"/> off the UI thread (a launch window search takes a moment), lists them and
    /// shows the first (the cheapest).
    /// </summary>
    private async Task PlanTripAsync(CelestialBody from, CelestialBody to, OrbitalElements orbit, double now, double after, double height, double? inclination)
    {
        _busy = true;
        Status = $"Working out the way to {to.Name}…";
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var bodies = _sync.StockBodies().Values.ToList();
            var dvLeft = ActiveReport() is { DeltaVVacuum: > 0 } report ? report.DeltaVVacuum : (double?)null;
            IReadOnlyList<TripOption> options;
            if (double.IsNaN(height))
            {
                // Aerobraking there (docs/MATH.md §9.5): plan to a first guess in the air, take the path it arrives on, let
                // the aim pick the periapsis for the first pass, and plan again to that.
                var guess = TransferFlights.AerobrakeFraction * to.AtmosphereHeightM;
                options = await Task.Run(() => TripPlanner.Options(from, to, orbit, after, guess, bodies, inclination, deltaVLeft: dvLeft));
                Status = $"Working out the periapsis to aerobrake at {to.Name}…";
                var (step, problem) = await Aerobrake.StepFromAsync(to, AerobrakeOrbit.FromPath(to, options[0].Arrival.Path));
                if (step is null) { Status = problem; return; }
                if (step.Finish)
                {
                    Status = $"No first pass at {to.Name} is safe for this aim from the path the trip comes in on. Try another aim or attitude, " +
                             "or turn aerobraking off and capture with a burn.";
                    return;
                }
                height = step.PeriapsisM;
                if (Math.Abs(options[0].Arrival.PeriapsisAltitudeM - height) > AerobrakeLive.CloseEnoughM)
                    options = await Task.Run(() => TripPlanner.Options(from, to, orbit, after, height, bodies, inclination, deltaVLeft: dvLeft));
                _aerobrakeNote = $"Aerobrakes at {to.Name}: periapsis {Km(height)} for the first pass. {step.Why} " +
                                 $"Hold {Aerobrake.Attitude.Name.Split(" (")[0].ToLowerInvariant()} through it, engines off. Once inside " +
                                 $"{to.Name}'s sphere of influence, switch to Aerobrake to follow the passes and plan the next.";
            }
            else options = await Task.Run(() => TripPlanner.Options(from, to, orbit, after, height, bodies, inclination, deltaVLeft: dvLeft));
            (_plannedBody, _plannedFrom, _plannedUt, _plannedTo, _plannedHeight, _plannedInclination) = (from, orbit, now, to, height, inclination);
            foreach (var option in options) TripOptions.Add(new TripOptionRow(option.Label, OptionText(option, now), option));
            OnPropertyChanged(nameof(HasTripOptions));
            SelectedTrip = TripOptions[0];
        }
        catch (ArgumentException ex)
        {
            Status = ex.Message;
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>"leaves in 46d 2h · 67d 3h there · 1,691 m/s".</summary>
    private string OptionText(TripOption option, double now)
    {
        var leaves = double.IsNaN(option.DepartureUt) ? "on course" : option.DepartureUt - now < 3600 ? "leaves now" : "leaves in " + Duration(option.DepartureUt - now);
        var there = Duration(option.ArrivalUt - (double.IsNaN(option.DepartureUt) ? now : option.DepartureUt));
        return $"{leaves} · {there} there · {Format.Speed0(option.DeltaV)} ({Split(option)})";
    }

    /// <summary>"853 to leave + 262 to capture", with "+ 35 on the way" when there are burns between.</summary>
    private static string Split(TripOption option)
    {
        var parts = new List<string> { $"{option.LeaveDv:N0} {(option.IsCorrection ? "to correct" : "to leave")}" };
        if (option.OnTheWayDv >= 0.5) parts.Add($"{option.OnTheWayDv:N0} on the way");
        parts.Add(option.CaptureDv >= 0.5 ? $"{option.CaptureDv:N0} to capture" : "no capture burn");
        return string.Join(" + ", parts);
    }

    /// <summary>Shows one way of making the planned trip: its burns, where it arrives, and anything to know.</summary>
    private void ShowTrip(TripOption option)
    {
        Burns.Clear();
        var burns = option.Burns;
        for (var i = 0; i < burns.Count; i++) Burns.Add(new FlightBurnRow(i + 1, burns[i]));
        var last = option.Legs[^1];
        var to = last.Hop.To;
        var stops = option.Legs.Take(option.Legs.Count - 1).Select(l => $"{l.Hop.To.Name} ({Km(l.AltitudeM)})").ToList();
        ResultText = $"{Format.Speed0(option.DeltaV)} in all ({Split(option)}) · " + (option.IsCorrection ? "corrected: " : "") +
                     $"arrives {_calendar.FormatDate(option.ArrivalUt)}, {Km(option.Arrival.PeriapsisAltitudeM)} over {to.Name} " +
                     $"({option.Arrival.Path.InclinationDeg:0}° to its equator)" + (last.Plan.Capture is null ? " without a capture burn" : " and captures there") +
                     (stops.Count > 0 ? $" · stops in orbit around {string.Join(", then ", stops)} on the way" : "");
        var notes = option.Warnings.ToList();
        if (_aerobrakeNote is { } aero)
        {
            notes.RemoveAll(n => n.Contains("so there's no capture burn")); // the general note on a periapsis in the air
            notes.Insert(0, aero);
        }
        if (burns.Count == 0) notes.Insert(0, "On course, with nothing to burn.");
        if (FuelNote() is { } fuel) notes.Add(fuel);
        Status = notes.Count > 0 ? string.Join(" ", notes) : null;
        OnPropertyChanged(nameof(HasBurns));
        RefreshLive();
    }

    /// <summary>The spot and lander from the inputs; null, with a status, when they don't read.</summary>
    private LandingLeg? LandingFromInputs()
    {
        var culture = CultureInfo.CurrentCulture;
        if (!double.TryParse(_latitudeText.Trim().TrimEnd('°'), NumberStyles.Float, culture, out var lat) || Math.Abs(lat) > 90
            || !double.TryParse(_longitudeText.Trim().TrimEnd('°'), NumberStyles.Float, culture, out var lon) || Math.Abs(lon) > 180)
        {
            Status = "Pick a spot, or enter its latitude (−90 to 90, north +) and longitude (−180 to 180, east +).";
            return null;
        }
        if (!double.TryParse(_twrText, NumberStyles.Float, culture, out var twr) || twr <= 1)
        {
            Status = "Enter the lander's thrust-to-weight ratio at the surface (more than 1).";
            return null;
        }
        var target = _spot is { } s && Math.Abs(s.LatitudeDeg - lat) < 1e-4 && Math.Abs(s.LongitudeDeg - lon) < 1e-4
            ? s
            : new LandingTarget("Entered spot", "Entered", lat, lon);
        return new LandingLeg(target, twr);
    }

    /// <summary>Plans the ways to land at the spot off the UI thread (it looks at every pass for a turn of the body) and shows the first.</summary>
    private async Task PlanLandingAsync(CelestialBody body, OrbitalElements orbit, double now, LandingLeg leg)
    {
        _busy = true;
        Status = $"Working out the way down to {leg.Target.Name}…";
        CommandManager.InvalidateRequerySuggested();
        try
        {
            if (await _rotation.InitialRotationDegAsync(body) is not { } theta0)
            {
                Status = BodyRotation.Missing(body);
                return;
            }
            var bake = _rotation.Bake(body.Name);
            var options = await Task.Run(() => LandingFlights.Options(body, leg, orbit, now, LeadS, theta0, bake));
            (_plannedBody, _plannedFrom, _plannedUt, _plannedLanding) = (body, orbit, now, leg);
            foreach (var option in options)
                TripOptions.Add(new TripOptionRow(option.Label, $"lands in {Duration(option.LandingUt - now)} · {Format.Speed0(option.DeltaV)} + {Format.Speed0(LandingFlights.FlyingMargin(option))} to fly it", Landing: option));
            OnPropertyChanged(nameof(HasTripOptions));
            SelectedTrip = TripOptions[0];
        }
        catch (ArgumentException ex)
        {
            Status = ex.Message;
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Shows one way of landing: its burns, when and how it comes down, and anything to know.</summary>
    private void ShowLanding(LandingOption option)
    {
        Burns.Clear();
        for (var i = 0; i < option.Burns.Count; i++) Burns.Add(new FlightBurnRow(i + 1, option.Burns[i]));
        _plannedSooner = option.Label != TripOptions[0].Label;
        var site = option.Site;
        var margin = LandingFlights.FlyingMargin(option);
        ResultText = $"{Format.Speed0(option.DeltaV)} + {Format.Speed0(margin)} to fly the braking and touchdown = {Format.Speed0(option.DeltaV + margin)} for Traffic Control" +
                     $" · lands {_calendar.FormatDate(option.LandingUt)} at {site.Target.Name}, " +
                     $"coming in {(option.Northbound ? "northbound" : "southbound")}" +
                     (site.GroundHeightM is { } g ? $" · {(IsPad(site.Target) ? "pad deck" : "ground")} {g:#,0} m{(site.GroundFromBake ? " (from the bake)" : "")}" : "");
        var notes = option.Warnings.ToList();
        if (Landing.PadOccupant(site.Body, _sync.Save, site.Target) is { } on)
            notes.Add($"{on.Name} is on {site.Target.Name} (as of the last save): if it's still there, Traffic Control lands beside the pad.");
        if (FuelNote() is { } fuel) notes.Add(fuel);
        else if (ActiveReport() is { FullThrustKn: > 0 } report && report.DeltaVVacuum < option.DeltaV + margin)
            notes.Add($"{ShipName() ?? "The craft"} has {Format.Speed0(report.DeltaVVacuum)} left: enough for the burns, but Traffic Control won't fly the landing " +
                      $"without {Format.Speed0(option.DeltaV + margin)} (the plan, plus {Format.Speed0(margin)} for steering onto the spot and setting down). Fly it by hand, or fill up first.");
        Status = notes.Count > 0 ? string.Join(" ", notes) : null;
        OnPropertyChanged(nameof(HasBurns));
        RefreshLive();
    }

    /// <summary>
    /// Keeps the spot list in step with the body the craft is around, the save (flags, landed craft, waypoints) and
    /// KSP's target. A landed craft or flag targeted in KSP is picked; else the spot already picked, the save's first
    /// flag, or the first landmark. A plan on show is left alone.
    /// </summary>
    private void RefreshSpots()
    {
        var body = Here()?.Body;
        var target = _sync.Link.Game?.Target?.Name;
        var key = (body?.Name, _sync.Save, target);
        if (key == _spotsFor) return;
        var bodyChanged = key.Item1 != _spotsFor.Body;
        _spotsFor = key;
        // Landing pads first (docs/LANDING-PAD.md), then a base's saved landing spots: where its craft come down
        // (docs/SURFACE-TRAFFIC.md "Landing spots").
        var known = body is null ? [] : Landing.Targets(body, _sync.Save, SurveySpots?.Invoke(body.Name), VisibleLandmarks?.Invoke(body));
        Spots = body is null ? [] : [.. _askedSpot is { } asked && asked.BodyName == body.Name ? [asked.Target] : Array.Empty<LandingTarget>(),
            .. known.Where(IsPad), .. Profiles?.LandingSpots(body.Name) ?? [], .. known.Where(s => !IsPad(s))];
        OnPropertyChanged(nameof(Spots));
        var keep = !bodyChanged && _spot is { } current ? Spots.FirstOrDefault(s => s.Name == current.Name && s.Source == current.Source) : null;
        // A spot asked for by another pane stays picked while it's the one on show, whatever is targeted in KSP.
        if (keep is not null && keep == _askedSpot?.Target) return;
        var pick = (target is null ? null : Spots.FirstOrDefault(s => IsPad(s) && (s.Name == target || s.Name.StartsWith(target + " Pad ", StringComparison.Ordinal))))
                   ?? (target is null ? null : Spots.FirstOrDefault(s => s.Source == "Landing pad" && s.Name.StartsWith(target + " · ", StringComparison.Ordinal)))
                   ?? Spots.FirstOrDefault(s => s.Name == target && s.Source is "Flag" or "Landed craft")
                   ?? keep ?? Spots.FirstOrDefault(IsPad) ?? Spots.FirstOrDefault(s => s.Source == "Landing pad") ?? Spots.FirstOrDefault(s => s.Source == "Flag") ?? Spots.FirstOrDefault();
        if (pick is null || pick == _spot) return;
        if (Burns.Count > 0)
        {
            _spot = pick;
            OnPropertyChanged(nameof(SelectedSpot));
            return;
        }
        SelectedSpot = pick;
    }

    private static bool IsPad(LandingTarget spot) => spot.Source == Landing.PadSource;

    /// <summary>The craft being flown as the save last recorded it (its parts, fuel and engines), if it's in the save.</summary>
    private VesselReport? ActiveReport()
    {
        var shipId = !Picking ? _sync.ActiveCraft?.SaveVesselId : _pickedShip?.Id;
        if (shipId is not { } id || _sync.FindVessel(id) is not { } vessel) return null;
        try { return VesselAnalysis.Analyze(vessel, _sync.Parts.Catalog); }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// Sets each burn's length for the craft being flown (docs/MATH.md §7.1), and says if its fuel doesn't stretch to them
    /// all; null when it does, or the engines aren't known.
    /// </summary>
    private string? FuelNote()
    {
        if (ActiveReport() is not { FullThrustKn: > 0 } report) return null;
        var own = Burns.Where(b => !b.Burn.ByReleasedCraft).ToList(); // a satellite burns its own fuel
        var times = VesselAnalysis.BurnTimes(report, own.Select(b => b.Burn.DeltaV));
        for (var i = 0; i < own.Count; i++)
            own[i].BurnTime = times[i] is { } t ? "burn " + Units.BurnTime(t) : "not enough fuel";
        var need = own.Sum(b => b.Burn.DeltaV);
        var name = ShipName() ?? "The craft";
        return need > report.DeltaVVacuum
            ? $"{name} has {Format.Speed0(report.DeltaVVacuum)} left (as the save last recorded it): {Format.Speed0(need - report.DeltaVVacuum)} short."
            : null;
    }

    /// <summary>A rendezvous with the craft targeted in KSP (as the Rendezvous tool plans it); null, with a status, if there isn't one here.</summary>
    private List<FlightBurn>? PlanRendezvous(CelestialBody body, OrbitalElements orbit, double after)
    {
        if (TargetOrbit(body, craftOnly: true) is not (var targetName, var targetElements, var craft)) return null;
        var target = new RendezvousTarget(targetName, targetElements);
        var chaser = ShipName() ?? "You";
        // Still on its way in (a stretched orbit back from a moon, or escaping): captured into the target's plane straight
        // onto the phasing orbit first, not an intercept with all its Δv in the match at the target (docs/MATH.md §4.7).
        if (ArrivalMeet.Needed(orbit, targetElements))
        {
            var arrival = ArrivalMeet.Plan(body, orbit, chaser, target, after - LeadS, LeadS);
            (_plannedRendezvous, _plannedTarget) = (arrival.Meet, craft);
            return [.. arrival.Burns];
        }
        // Debris: the sweep finish (klaw, deorbit, let go, climb back), and a Nearest debris pick's own phasing.
        var sweep = IsDebris(craft);
        var request = new RendezvousRequest(body, [target], after, 0, new RendezvousTarget(chaser, orbit),
            DeorbitPeriapsisAltitudeM: sweep ? DebrisSweep.DeorbitPeriapsisAltitudeM(body) : null)
        {
            ClimbPeriapsisAltitudeM = sweep ? DebrisSweep.ClimbPeriapsisAltitudeM(body) : null,
        };
        var plan = Rendezvous.Plan(request, sweep && _sweepPhasing is { } phasing ? new RendezvousChoices(Phasing: [phasing]) : null);
        (_plannedRendezvous, _plannedTarget) = (plan, craft);
        _plannedSweepId = sweep ? craft!.SaveVesselId : null;
        return FlightViewModel.RendezvousBurns(plan);
    }

    /// <summary>The craft targeted in KSP when it's in orbit around another body than <paramref name="body"/>; null otherwise.</summary>
    private (RendezvousTarget Target, CelestialBody There, FlightCraft? Craft)? TargetElsewhere(CelestialBody body) =>
        CurrentTarget() is { Orbit: { IsClosed: true, BodyName: { } name } o } vessel && name != body.Name
        && _sync.StockBodies().GetValueOrDefault(name) is { } there
            ? (new RendezvousTarget(vessel.Name, o.ToElements()), there, vessel.Craft)
            : null;

    /// <summary>
    /// Plans meeting <paramref name="target"/> around <paramref name="there"/> from here, off the UI thread: the ways of
    /// making the trip (cheapest, balanced, meets soonest), each with the meeting from where its capture leaves you.
    /// </summary>
    private async Task PlanMeetFarAsync(CelestialBody body, OrbitalElements orbit, double now, double after, RendezvousTarget target,
        CelestialBody there, FlightCraft? craft)
    {
        _busy = true;
        Status = $"Working out the way to {target.Name} around {there.Name}…";
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var bodies = _sync.StockBodies().Values.ToList();
            var chaser = ShipName() ?? "You";
            var trips = await Task.Run(() => Rendezvous.TripsToTarget(new TripStart(body, bodies), new RendezvousTarget(chaser, orbit), there, target, after));
            (_plannedBody, _plannedFrom, _plannedUt) = (body, orbit, now);
            (_plannedRendezvousBody, _plannedTarget, _meetFar) = (there, craft, (target, chaser));
            foreach (var t in trips)
                TripOptions.Add(new TripOptionRow(t.Label, $"leaves in {Duration(Math.Max(0, t.Trip.DepartureUt - now))} · meets in {Duration(t.MeetUt - now)} · " +
                                                           Format.Speed0(t.TotalDv), Meet: t));
            OnPropertyChanged(nameof(HasTripOptions));
            OnPropertyChanged(nameof(OptionsTitle));
            SelectedTrip = TripOptions[0];
        }
        catch (ArgumentException ex)
        {
            Status = ex.Message;
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Shows one way of meeting a craft around another body: the trip's burns, then the meeting's from its capture orbit.</summary>
    private void ShowMeet(TripToTarget way)
    {
        if (_meetFar is not var (target, chaser) || _plannedRendezvousBody is not { } there) return;
        Burns.Clear();
        try
        {
            // The meeting was planned with the trip (its phasing orbit may be part of the capture), so it's used as it is.
            var meet = new RendezvousPlan([], -1, [way.Leg], null);
            _plannedRendezvous = meet;
            var burns = way.Trip.Burns.Concat(FlightViewModel.RendezvousBurns(meet)).ToList();
            for (var i = 0; i < burns.Count; i++) Burns.Add(new FlightBurnRow(i + 1, burns[i]));
            ResultText = $"{Format.Speed0(way.TotalDv)} in all (trip {Format.Speed0(way.Trip.DeltaV)}, meeting {Format.Speed0(way.MeetDv)}) · " +
                         $"meets {target.Name} {_calendar.FormatDate(meet.Legs[0].ArrivalUt)} around {there.Name}";
            var notes = way.Trip.Warnings.ToList();
            notes.Insert(0, $"Comes in as near {target.Name}'s plane as it can and is captured {Km(Rendezvous.MeetingAltitudeM(there, target.Orbit))} up, " +
                            (way.CapturesIntoPhasing
                                ? "just off its height, straight onto the phasing orbit that brings it round, so there's no separate phasing burn."
                                : "just off its height, so meeting it costs little."));
            if (FuelNote() is { } fuel) notes.Add(fuel);
            Status = string.Join(" ", notes);
        }
        catch (ArgumentException ex)
        {
            Status = ex.Message;
        }
        OnPropertyChanged(nameof(HasBurns));
        RefreshLive();
    }

    /// <summary>The body Go to is set to: the one picked, or the body targeted in KSP. Null for a targeted craft, or no target.</summary>
    private CelestialBody? Destination() =>
        _destination is { IsTarget: true }
            ? _sync.Link.Game?.Target is null && _sync.Link.Game?.TargetBody is { } name ? _sync.StockBodies().GetValueOrDefault(name) : null
            : _destination?.Body;

    /// <summary>The KSP target's name and orbit around <paramref name="body"/> (a craft, or, for a plane match, a moon of it).</summary>
    private (string Name, OrbitalElements Orbit, FlightCraft? Craft)? TargetOrbit(CelestialBody body, bool craftOnly = false)
    {
        var game = _sync.Link.Game;
        if (CurrentTarget() is { } vessel)
        {
            if (vessel.Orbit is not { IsClosed: true } o || o.BodyName != body.Name)
            {
                Status = $"{vessel.Name} isn't in orbit around {body.Name}.";
                return null;
            }
            return (vessel.Name, o.ToElements(), vessel.Craft);
        }
        if (!craftOnly && game?.TargetBody is { } name && _sync.StockBodies().GetValueOrDefault(name) is { Orbit: { } moonOrbit } moon)
        {
            if (moon.ParentId == body.Id) return (moon.Name, moonOrbit, null);
            Status = $"{moon.Name} doesn't orbit {body.Name}.";
            return null;
        }
        Status = Picking ? "Pick the target craft." : craftOnly ? "Target a craft in KSP first." : "Target a craft, or a moon of " + body.Name + ", in KSP first.";
        return null;
    }

    private bool TryKm(out double metres)
    {
        metres = 0;
        if (!double.TryParse(_altitudeText.Trim().TrimEnd('k', 'K', 'm', 'M').Trim(), NumberStyles.Float | NumberStyles.AllowThousands,
                CultureInfo.CurrentCulture, out var km))
        {
            Status = $"Enter the {AltitudeLabel.ToLowerInvariant()} in km.";
            return false;
        }
        metres = km * 1000;
        return true;
    }

    /// <summary>
    /// The inclination typed, 0° to 180°. Empty is null, which only Go to (<paramref name="required"/> false) takes; anything
    /// else that doesn't read sets the status and returns false.
    /// </summary>
    private bool TryInclination(bool required, out double? degrees)
    {
        degrees = null;
        var text = _inclinationText.Trim().TrimEnd('°');
        if (text.Length == 0 && !required) return true;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) || value is < 0 or > 180)
        {
            Status = "Enter an inclination from 0° to 180° (90° is polar)" + (required ? "." : ", or leave it empty.");
            return false;
        }
        degrees = value;
        return true;
    }

    /// <summary>The altitude box's starting value: the apsis as it is now, or a periapsis low in the atmosphere.</summary>
    private string DefaultAltitude()
    {
        // A destination's parking height doesn't depend on where the craft is: shown outside flight too.
        if (_action.Action == QuickAction.GoTo)
            return Destination()?.DefaultParkingAltitudeM is { } parking ? Math.Round(parking / 1000).ToString("#,0", CultureInfo.CurrentCulture) : "";
        if (Here() is not (var body, var orbit)) return "";
        var periapsis = Kepler.PeriapsisRadius(orbit) - body.EquatorialRadiusM;
        var metres = _action.Action switch
        {
            // Capturing from a flyby: an apoapsis at the parking height, or above the pass.
            QuickAction.SetApoapsis when orbit.Eccentricity >= 1 => Math.Max(periapsis, body.DefaultParkingAltitudeM),
            QuickAction.SetApoapsis => orbit.SemiMajorAxisM * (1 + orbit.Eccentricity) - body.EquatorialRadiusM,
            QuickAction.SetPeriapsis => orbit.SemiMajorAxisM * (1 - orbit.Eccentricity) - body.EquatorialRadiusM,
            QuickAction.Deorbit => body.AtmosphereHeightM * 0.43, // as the Rendezvous tool's deorbit (docs/MATH.md §2.5)
            // A relay's usual home: the synchronous orbit, if it's inside the sphere of influence; else where the craft reaches.
            QuickAction.Deploy => body.SynchronousAltitudeM is { } sync && sync < body.SoiAltitudeM
                ? sync
                : orbit.SemiMajorAxisM * (1 + orbit.Eccentricity) - body.EquatorialRadiusM,
            _ => double.NaN,
        };
        return double.IsNaN(metres) ? "" : (Math.Round(metres / 1000)).ToString("#,0", CultureInfo.CurrentCulture);
    }

    private void Clear()
    {
        Burns.Clear();
        Status = null;
        _tripWatch.Stop();
        BackgroundStatus = null;
        ResultText = "";
        _plannedRendezvous = null;
        _plannedTarget = null;
        _plannedSweepId = null;
        _plannedTo = null;
        _plannedRendezvousBody = null;
        _meetFar = null;
        _plannedLanding = null;
        _plannedLift = null;
        _plannedDeploy = null;
        _aerobrakeNote = null;
        TripOptions.Clear();
        _trip = null;
        OnPropertyChanged(nameof(SelectedTrip));
        OnPropertyChanged(nameof(HasTripOptions));
        OnPropertyChanged(nameof(HasBurns));
        CommandManager.InvalidateRequerySuggested();
    }

    private void RefreshLive()
    {
        RefreshShipChoices();
        RefreshFlyAs();
        RefreshTargetCrafts();
        OnPropertyChanged(nameof(CraftText));
        RefreshDestinations();
        RefreshSpots();
        RefreshLiftOff();
        if (_altitudeText.Length == 0 && NeedsAltitude && DefaultAltitude() is { Length: > 0 } fill)
        {
            _altitudeText = fill;
            OnPropertyChanged(nameof(AltitudeText));
        }
        var now = _sync.Now;
        foreach (var row in Burns)
        {
            var ut = row.Burn.Ut;
            row.Countdown = now is not { } t ? "" : ut >= t ? "in " + Duration(ut - t) : Duration(t - ut) + " ago";
            row.State = now is { } t2 && ut < t2 ? BurnState.Passed : BurnState.Upcoming;
        }
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>
    /// Keeps the Go to list up to date. KSP's target entry is renamed to what's targeted whenever that changes. When the
    /// craft has moved to another body, the rest is rebuilt: its moons, and the planet when it's around a moon (not the star:
    /// that's an interplanetary trip). Then KSP's target is picked if one is set, else, around a moon, the planet. Leaves the
    /// burns shown alone (arriving shouldn't wipe the plan that got you there).
    /// </summary>
    private void RefreshDestinations()
    {
        var game = _sync.Link.Game;
        var current = CurrentTarget();
        var targetKey = current?.Name is { } craftName ? "craft:" + craftName : !Picking ? game?.TargetBody : null;
        var targetChanged = targetKey != _targetKey;
        if (targetChanged)
        {
            _targetKey = targetKey;
            _target.Name = current is { } t ? (!Picking ? $"KSP's target: {t.Name} (rendezvous)" : $"The target: {t.Name} (rendezvous)")
                : game?.TargetBody is { } b ? $"KSP's target: {b}"
                : "KSP's target (none set)";
            OnPropertyChanged(nameof(NeedsInclination));
            NotifyGoToInputs();
        }

        var here = Here()?.Body;
        var moved = (here?.Name ?? "") != _destinationsFrom;
        if (moved)
        {
            _destinationsFrom = here?.Name ?? "";
            var list = new List<DestinationOption> { _target };
            list.AddRange(Reachable(here).Select(b => new DestinationOption(b)));
            Destinations = list;
            // KSP's target if one is set; else around a moon its planet, else the nearest moon (of the home planet, outside flight).
            var from = here ?? _sync.StockBodies().Values.FirstOrDefault(b => b.IsDefault);
            _destination = targetKey is not null ? _target
                : list.FirstOrDefault(o => o.Body is { } b && from is not null && b.Id == from.ParentId && here is not null)
                  ?? list.FirstOrDefault(o => o.Body is { } b && from is not null && b.ParentId == from.Id)
                  ?? list.ElementAtOrDefault(1) ?? _target;
            OnPropertyChanged(nameof(Destinations));
            OnPropertyChanged(nameof(SelectedDestination));
            OnPropertyChanged(nameof(NeedsInclination));
            NotifyGoToInputs();
        }

        // A new place to go: its parking height, unless burns are showing (their height is the one they were planned for).
        if ((moved || targetChanged && _destination is { IsTarget: true }) && _action.Action == QuickAction.GoTo && Burns.Count == 0)
        {
            _altitudeText = DefaultAltitude();
            OnPropertyChanged(nameof(AltitudeText));
        }
    }

    /// <summary>
    /// Every body a trip can go to from <paramref name="here"/>, nearest first: its moons, its planet (around a moon), then
    /// the rest of the system, each planet followed by its moons. Not the star, and not where the craft already is.
    /// Outside flight (<paramref name="here"/> null), every planet and moon in order, to pick one ahead.
    /// </summary>
    private IReadOnlyList<CelestialBody> Reachable(CelestialBody? here)
    {
        var bodies = _sync.StockBodies().Values.Where(b => b.Orbit is not null && b.ParentId is not null && b.Id != here?.Id).ToList();
        var byId = _sync.StockBodies().Values.ToDictionary(b => b.Id);
        var star = byId.Values.FirstOrDefault(b => b.ParentId is null);
        // A body's planet: itself if it orbits the star, else its parent.
        CelestialBody Planet(CelestialBody b) => b.ParentId == star?.Id || b.ParentId is not { } p || !byId.TryGetValue(p, out var parent) ? b : parent;

        var near = here is null ? [] : bodies.Where(b => b.ParentId == here.Id).OrderBy(b => b.Orbit!.SemiMajorAxisM)
            .Concat(bodies.Where(b => b.Id == here.ParentId)).ToList();
        var rest = bodies.Except(near)
            .OrderBy(b => Planet(b).Orbit!.SemiMajorAxisM).ThenBy(b => Planet(b) == b ? 0 : 1).ThenBy(b => b.Orbit!.SemiMajorAxisM);
        return [.. near, .. rest];
    }

    // ---------------- Sending and keeping ----------------

    private async Task SendAsync()
    {
        // A satellite's own burn goes to it once it's released (from the Flight pane), not to the carrier.
        var burns = Burns.Where(b => b.State != BurnState.Passed && !b.Burn.ByReleasedCraft).Select(b => (b.Burn.Ut, b.Burn.Burn)).ToList();
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var sent = await _sync.Link.SendNodesAsync(burns, replaceExisting: false);
            Status = (sent.Count == 1 ? $"Sent 1 node to {sent.Vessel}." : $"Sent {sent.Count} nodes to {sent.Vessel}.")
                     + (sent.Skipped == 0 ? "" : $" {sent.Skipped} burn time{(sent.Skipped == 1 ? " has" : "s have")} already passed: plan again.")
                     + await TargetInGameAsync();
        }
        catch (Exception ex) when (ex is System.InvalidOperationException or KRPC.Client.RPCException)
        {
            Status = ex.Message;
        }
        catch (Exception)
        {
            Status = "Lost the connection to KSP.";
        }
        finally
        {
            _busy = false;
            RefreshLive();
        }
    }

    /// <summary>
    /// After sending a meeting's burns: makes the craft being met KSP's target, by save id (debris share names), so it's
    /// marked in the game. A few words for the status, or empty when there's nothing to target.
    /// </summary>
    private async Task<string> TargetInGameAsync()
    {
        if (_plannedRendezvous is null || _plannedTarget?.SaveVesselId is not { } id) return "";
        return await _sync.SetTargetAsync(id) is { } name
            ? $" {name} is KSP's target now."
            : $" Couldn't make {_plannedTarget.Name} KSP's target: it may not be loaded in the game.";
    }

    /// <summary>
    /// Lets the game fly the trip on its own: the add-on changes the craft's orbit at each burn's time and burns its fuel,
    /// wherever the player is (another craft, the tracking station). A meeting ends parked beside the target (then docked);
    /// a Go to a body ends in the planned orbit there once the capture burn is made.
    /// </summary>
    private async Task FlyInBackgroundAsync()
    {
        // The craft picked under "Fly as" when it's docked in the stack being flown (the add-on undocks it first), else the vessel itself.
        if (ShipName() is not { } vessel) return;
        if (LiftPicked && SelectedTrip?.Launch is { } lift)
        {
            await LiftOffToMeetAsync(vessel, lift);
            return;
        }
        var landing = LandingPicked ? SelectedTrip?.Landing : null;
        var trip = _plannedRendezvous is null && _plannedTo is not null ? _trip?.Option : null;
        if (_plannedRendezvous is null && trip is null && landing is null) return;
        OrbitalElements? end = null;
        if (trip is not null && (end = trip.FinalOrbit) is null)
        {
            BackgroundStatus = $"This way of going lets {trip.Legs[^1].Hop.To.Name}'s air do the braking at the end: the game can't fly that in the background. Plan an orbit above the air.";
            return;
        }
        var burns = Burns.Where(b => b.State != BurnState.Passed && !b.Burn.ByReleasedCraft).Select(b => (b.Burn.Ut, b.Burn.Burn, b.Burn.Title)).ToList();
        BackgroundStatus = "Starting it in KSP…";
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            if (landing is not null)
                await LandInBackgroundAsync(vessel, landing);
            else if (_plannedRendezvous is { } swept && _plannedSweepId is { } debrisId)
                await FlySweepInBackgroundAsync(vessel, swept, debrisId);
            else if (trip is not null && end is not null)
            {
                var to = trip.Legs[^1].Hop.To;
                var summary = await _sync.Link.StartBackgroundOrbitTripAsync(vessel, to.Name, burns, end, SelectedTrip?.Label ?? "");
                BackgroundStatus = $"The game is flying it: {summary}. Watch from the tracking station; it's in orbit around {to.Name} " +
                         $"after the last burn, {_calendar.FormatDate(burns.Max(b => b.Ut))}.";
                _tripWatch.Watch(vessel);
            }
            else if (_plannedRendezvous is { } plan)
            {
                var leg = plan.Legs[^1];
                var summary = await _sync.Link.StartBackgroundTripAsync(vessel, leg.Target.Name, burns, leg.ArrivalUt, SelectedTrip?.Label ?? "");
                BackgroundStatus = $"The game is flying it: {summary}. Watch from the tracking station; it's parked beside {leg.Target.Name} " +
                         $"{_calendar.FormatDate(leg.ArrivalUt)}.";
                _tripWatch.Watch(vessel);
            }
        }
        catch (KRPC.Client.RPCException ex)
        {
            BackgroundStatus = ex.Message.Contains("PlannerTraffic", StringComparison.Ordinal) || ex.Message.Contains("service", StringComparison.OrdinalIgnoreCase)
                ? "The planner's add-on in KSP is missing or too old: install it from mod/ (see its project file), then restart KSP. " + ex.Message
                : ex.Message;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // kRPC hands the add-on's refusals over as these (a plan that misses, no fuel, a ship not found).
            BackgroundStatus = "Not started: " + AddOnReason(ex.Message);
        }
        catch (Exception)
        {
            BackgroundStatus = "Lost the connection to KSP.";
        }
        finally
        {
            _busy = false;
            RefreshLive();
        }
    }

    /// <summary>
    /// The add-on's own words from a refusal kRPC passed on: it arrives wrapped as " (Parameter '…')" with the server's
    /// stack trace inside, so the wrapping, the trace and the add-on's trailing ": not started." are taken off.
    /// </summary>
    internal static string AddOnReason(string message)
    {
        var text = message;
        var trace = text.IndexOf("Server stack trace", StringComparison.Ordinal);
        if (trace >= 0) text = text[..trace];
        text = text.Trim();
        const string wrap = "(Parameter '";
        if (text.IndexOf(wrap, StringComparison.Ordinal) is var at and >= 0) text = text[(at + wrap.Length)..];
        text = text.TrimEnd('\'', ')', ' ', '\r', '\n');
        if (text.EndsWith(": not started.", StringComparison.Ordinal)) text = text[..^": not started.".Length] + ".";
        return text.Length > 0 ? text : message.Trim();
    }

    /// <summary>Keeps the burns as a flight and opens it in the Flight pane (countdowns, drift, send all).</summary>
    private void Fly()
    {
        if (_plannedBody is not { } body || _plannedFrom is not { } from) return;
        var burns = Burns.Select(b => b.Burn).ToList();
        var craft = Picking && _pickedShip is { } picked ? new FlightCraft(picked.Name, picked.Id) : _sync.ActiveCraft;
        var flight = _plannedLanding is { } landing
            ? new Flight { Name = $"Land at {landing.Target.Name}", Kind = FlightKind.Landing, Landing = landing, LandSooner = _plannedSooner }
            : _plannedRendezvous is { } plan
            ? new Flight
            {
                Name = (plan.Climb is not null ? "Sweep " : "Meet ") + plan.Legs[0].Target.Name,
                DeorbitPeriapsisAltitudeM = plan.Climb is not null ? DebrisSweep.DeorbitPeriapsisAltitudeM(body) : null,
                ClimbPeriapsisAltitudeM = plan.Climb is not null ? DebrisSweep.ClimbPeriapsisAltitudeM(body) : null,
                Kind = FlightKind.Rendezvous,
                Targets = [new FlightTarget(plan.Legs[0].Target.Name, _plannedTarget?.SaveVesselId, plan.Legs[0].Target.Orbit, plan.Legs[0].ArrivalUt)],
            }
            : _plannedDeploy is { } deploy
            ? new Flight
            {
                Name = $"Deploy {deploy.SatelliteCount} satellites around {body.Name}",
                Kind = FlightKind.Resonant,
                SatelliteCount = deploy.SatelliteCount,
                AltitudeM = _plannedHeight,
                PreferDiveOrbit = deploy.PreferDiveOrbit,
            }
            : _plannedTo is { } to
            ? new Flight
            {
                Name = _plannedInclination is { } i ? $"To {to.Name}, {i:0.#}° orbit" : $"To {to.Name}",
                Kind = FlightKind.Burns,
                DestinationName = to.Name,
                AltitudeM = _plannedHeight,
                ArrivalInclinationDeg = _plannedInclination,
                // The way picked, so a re-plan keeps it: its launch window (if it has one) and arrival.
                TransferDepartureUt = _trip?.Option?.Window?.DepartureUt ?? 0,
                TransferFlightTimeS = _trip?.Option?.Window?.FlightTimeS ?? 0,
                PlannedArrivalUt = _trip?.Option?.ArrivalUt,
            }
            : new Flight { Name = burns[0].Title, Kind = FlightKind.Burns };
        flight = flight with
        {
            BodyName = body.Name,
            Craft = craft,
            StartOrbit = from,
            Burns = burns,
            PlannedUt = _plannedUt,
            LeadS = LeadS,
        };
        if (_plannedRendezvousBody is { } there && _plannedRendezvous is not null)
            flight = flight with { BodyName = there.Name, TripFromBody = body.Name };
        _events.RequestOpenFlight(_flights.Add(flight));
        Status = $"Kept as the flight \"{flight.Name}\".";
    }

    private string Duration(double seconds) => seconds < 60 ? $"{seconds:0} s" : _calendar.FormatDuration(seconds);

    private static string Km(double metres) => $"{metres / 1000:#,0.#} km";
}

/// <summary>One choice of what a plan is for while flying a docked stack: the stack (<paramref name="Id"/> null) or a craft docked in it.</summary>
public sealed record FlyAsOption(string Name, string? Id)
{
    public override string ToString() => Name;
}
