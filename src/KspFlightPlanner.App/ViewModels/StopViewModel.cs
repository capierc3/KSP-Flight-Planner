using System.Collections.ObjectModel;
using System.Globalization;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A stop in the route (like a Google Maps waypoint). Identified by map node key.</summary>
public sealed class StopViewModel : ObservableObject
{
    private readonly Action _changed;
    private readonly Action _legsChanged;
    private string _nodeKey;
    private string _note;
    private TransferLeg? _transfer;
    private DeployStep? _deploy;
    private RendezvousLeg? _rendezvous;
    private LandingLeg? _landing;
    private LaunchLeg? _launch;
    private ArrivalLeg? _arrival;

    /// <param name="changed">The stop moved somewhere else: the route changes.</param>
    /// <param name="legsChanged">The note or a leg tool changed: same route, new leg values.</param>
    public StopViewModel(MissionStop stop, Action changed, Action legsChanged)
    {
        _nodeKey = stop.NodeKey;
        _note = stop.Note ?? "";
        _transfer = stop.Transfer;
        _deploy = stop.Deploy;
        _rendezvous = stop.Rendezvous;
        _landing = stop.Landing;
        _launch = stop.Launch;
        _arrival = stop.Arrival;
        _flownBy = stop.FlownBy;
        _done = stop.Done;
        foreach (var e in stop.Events ?? []) Events.Add(new StopEventViewModel(e, this));
        _changed = changed;
        _legsChanged = legsChanged;
    }

    public string NodeKey
    {
        get => _nodeKey;
        set
        {
            if (value is null || !SetProperty(ref _nodeKey, value)) return;
            _pickerKey = null;
            _changed();
        }
    }

    private string? _pickerKey;

    /// <summary>
    /// The stop picker's entry: the stop itself, or its body's "Orbit" entry for any of that body's orbits (picking it
    /// again keeps the height chosen; picking it from elsewhere starts at the low orbit).
    /// </summary>
    public string PickerKey
    {
        get => _pickerKey ?? _nodeKey;
        set { if (value is not null && value != PickerKey) NodeKey = value; }
    }

    internal void SetPickerKey(string key)
    {
        _pickerKey = key;
        OnPropertyChanged(nameof(PickerKey));
    }

    /// <summary>Free text such as "Dock at station, pick up Bob". Doesn't affect the route.</summary>
    public string Note
    {
        get => _note;
        set { if (SetProperty(ref _note, value)) _legsChanged(); }
    }

    // ---------------- Tools of the leg arriving here ----------------

    /// <summary>The launch window the leg arriving here is flown in (a transfer leg); null for a Δv-map leg.</summary>
    public TransferLeg? Transfer
    {
        get => _transfer;
        set { if (SetProperty(ref _transfer, value)) _legsChanged(); }
    }

    /// <summary>The leg arriving here crosses between planets, so a launch window can be chosen for it.</summary>
    public bool CanHaveTransfer { get; private set; }
    public bool HasTransfer => _transfer is not null;
    public bool OffersTransfer => CanHaveTransfer && _transfer is null;

    /// <summary>"Depart Year 1, Day 231, arrive Year 2, Day 75 / Ejection 1,055 m/s, capture 652 m/s", or why the saved window isn't used.</summary>
    public string TransferText { get; private set; } = "";

    /// <summary>The rendezvous the leg arriving here is flown as, as planned on the Rendezvous pane; null for a Δv-map leg.</summary>
    public RendezvousLeg? Rendezvous
    {
        get => _rendezvous;
        set { if (SetProperty(ref _rendezvous, value)) _legsChanged(); }
    }

    /// <summary>The stop is a placed craft, reached by launching from KSC or from another placed craft around the same body.</summary>
    public bool CanHaveRendezvous { get; private set; }
    public bool HasRendezvous => _rendezvous is not null;
    public bool OffersRendezvous => CanHaveRendezvous && _rendezvous is null;

    /// <summary>"Arrive Year 1, Day 3, 2:41:07 / Orbital burns 187 m/s", or why the plan isn't used.</summary>
    public string RendezvousText { get; private set; } = "";

    /// <param name="startsTooEarly">The plan starts before the mission gets here (the leg before changed since).</param>
    internal void SetRendezvous(bool canHaveRendezvous, bool used, bool startsTooEarly = false)
    {
        CanHaveRendezvous = canHaveRendezvous;
        RendezvousText = _rendezvous is not { } r ? ""
            : used ? $"Start {GameCalendar.Kerbin.FormatDate(r.StartUt)}, meet {GameCalendar.Kerbin.FormatDate(r.ArrivalUt)}\n" +
                     $"Orbital burns {Format.Speed0(r.OrbitalDv)} (as planned)" +
                     (startsTooEarly ? "\nPlanned to start before the mission gets here: open the leg to plan it again." : "")
            : "The leg here no longer meets this craft, so the plan isn't used.";
        foreach (var name in new[] { nameof(CanHaveRendezvous), nameof(HasRendezvous), nameof(OffersRendezvous), nameof(RendezvousText) })
            OnPropertyChanged(name);
    }

    /// <summary>A satellite constellation released at this stop; null if none.</summary>
    public DeployStep? Deploy
    {
        get => _deploy;
        set { if (SetProperty(ref _deploy, value)) _legsChanged(); }
    }

    /// <summary>Picks the phase flying the deployment without rebuilding the legs (the caller recalculates).</summary>
    internal void SetDeployPhase(int phaseIndex)
    {
        if (_deploy is not null) _deploy = _deploy with { PhaseIndex = phaseIndex };
    }

    /// <summary>The stop is a circular orbit, so a constellation can be released here.</summary>
    public bool CanDeploy { get; private set; }
    public bool HasDeploy => _deploy is not null;

    /// <summary>"3 satellites · carrier 108 m/s · each satellite 108 m/s", or why the deployment isn't used.</summary>
    public string DeployText { get; private set; } = "";

    internal void SetDeploy(bool canDeploy, DeployResult? deploy)
    {
        CanDeploy = canDeploy;
        DeployText = _deploy is null ? ""
            : deploy is not null ? $"{_deploy.SatelliteCount} satellites, {(deploy.Orbit.IsDiveOrbit ? "dive" : "resonant")} carrier orbit\n" +
                                   $"Carrier {Format.Speed0(deploy.CarrierDv)} · each satellite {Format.Speed0(deploy.SatelliteDv)}"
            : canDeploy ? "This orbit doesn't work for the deployment: open it to change it."
            : "The stop is no longer a circular orbit, so the deployment isn't used.";
        foreach (var name in new[] { nameof(CanDeploy), nameof(HasDeploy), nameof(DeployText) })
            OnPropertyChanged(name);
    }

    // ---------------- Landing at a chosen spot (surface stops) ----------------

    /// <summary>Where on the surface the leg arriving here lands (§2.6); null for the map's "anywhere" landing.</summary>
    public LandingLeg? Landing
    {
        get => _landing;
        set
        {
            if (!SetProperty(ref _landing, value)) return;
            foreach (var name in new[] { nameof(HasLanding), nameof(OffersLanding), nameof(SelectedTarget),
                         nameof(LatitudeText), nameof(LongitudeText), nameof(GroundHeightText), nameof(LanderTwrText) })
                OnPropertyChanged(name);
            _legsChanged();
        }
    }

    /// <summary>The leg arriving here comes down from an orbit to the surface, so it can land at a chosen spot.</summary>
    public bool CanLand { get; private set; }
    public bool HasLanding => _landing is not null;
    public bool OffersLanding => CanLand && _landing is null;

    /// <summary>Spots on this stop's body: wiki landmarks, and the save's flags, landed craft and KerbNet waypoints.</summary>
    public IReadOnlyList<LandingTarget> LandingTargets { get; private set; } = [];

    /// <summary>The picked spot, when it is one of <see cref="LandingTargets"/> (an entered spot shows none).</summary>
    public LandingTarget? SelectedTarget
    {
        get => _landing?.Target is { } t && LandingTargets.Contains(t) ? t : null;
        set { if (value is not null && _landing is { } l && value != l.Target) Landing = l with { Target = value }; }
    }

    public string LatitudeText
    {
        get => _landing is { } l ? l.Target.LatitudeDeg.ToString("0.####", CultureInfo.CurrentCulture) : "";
        set => EnterSpot(value, null, null);
    }

    public string LongitudeText
    {
        get => _landing is { } l ? l.Target.LongitudeDeg.ToString("0.####", CultureInfo.CurrentCulture) : "";
        set => EnterSpot(null, value, null);
    }

    /// <summary>The ground's height above the datum in metres; blank when unknown.</summary>
    public string GroundHeightText
    {
        get => _landing?.Target.GroundHeightM is { } h ? h.ToString("#,0", CultureInfo.CurrentCulture) : "";
        set => EnterSpot(null, null, value);
    }

    public string LanderTwrText
    {
        get => _landing is { } l ? l.LanderTwr.ToString("0.##", CultureInfo.CurrentCulture) : "";
        set
        {
            if (_landing is { } l && double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out var twr) && twr > 1)
                Landing = l with { LanderTwr = twr };
            else OnPropertyChanged(nameof(LanderTwrText));
        }
    }

    /// <summary>Typing a position or height makes the spot an entered one (latitude −90…90, longitude −180…180).</summary>
    private void EnterSpot(string? latitude, string? longitude, string? height)
    {
        if (_landing is not { Target: var t } l) return;
        static bool Parse(string? text, out double value) =>
            double.TryParse((text ?? "").Trim().TrimEnd('°', 'm').Trim(), NumberStyles.Float | NumberStyles.AllowThousands,
                CultureInfo.CurrentCulture, out value);
        var lat = t.LatitudeDeg;
        var lon = t.LongitudeDeg;
        var ground = t.GroundHeightM;
        var ok = latitude is null || Parse(latitude, out lat) && lat is >= -90 and <= 90;
        ok &= longitude is null || Parse(longitude, out lon) && lon is >= -180 and <= 180;
        if (height is not null)
        {
            if (string.IsNullOrWhiteSpace(height)) ground = null;
            else if (Parse(height, out var h)) ground = h;
            else ok = false;
        }
        var entered = new LandingTarget(t.Source == "Entered" ? t.Name : $"{t.Name} (edited)", "Entered", lat, lon, ground);
        if (ok && entered with { Name = t.Name, Source = t.Source } != t) Landing = l with { Target = entered };
        else foreach (var name in new[] { nameof(LatitudeText), nameof(LongitudeText), nameof(GroundHeightText) }) OnPropertyChanged(name);
    }

    /// <summary>"Deorbit 17 m/s + braking 606 m/s …", or why the landing isn't used.</summary>
    public string LandingText { get; private set; } = "";

    /// <summary>The body the leg arriving here lands on; null when it doesn't come down from an orbit.</summary>
    public string? LandingBodyName { get; private set; }

    internal void SetLanding(string? bodyName, LandingPlan? plan, IReadOnlyList<LandingTarget> targets)
    {
        LandingBodyName = bodyName;
        CanLand = bodyName is not null;
        if (!targets.SequenceEqual(LandingTargets))
        {
            LandingTargets = targets;
            OnPropertyChanged(nameof(LandingTargets));
            OnPropertyChanged(nameof(SelectedTarget));
        }
        LandingText = _landing is null ? ""
            : plan is null ? "This stop is no longer reached by coming down from an orbit, so the landing spot isn't used."
            : LandingSummary(plan);
        foreach (var name in new[] { nameof(CanLand), nameof(HasLanding), nameof(OffersLanding), nameof(LandingText) })
            OnPropertyChanged(name);
    }

    private static string LandingSummary(LandingPlan p)
    {
        var lines = new List<string>
        {
            $"{Units.LatLon(p.Target.LatitudeDeg, p.Target.LongitudeDeg)} · from the {p.OrbitAltitudeM / 1000:0.#} km orbit" +
            (p.GroundHeightM is { } ground ? $" · ground {ground:#,0} m{(p.GroundFromBake ? " (surface bake)" : "")}" : ""),
            p.IsRoughEstimate
                ? $"Rough estimate: deorbit {Format.Speed0(p.DeorbitDv)}, braking up to {Format.Speed0(p.BrakingDv)} without air (map value kept)"
                : $"Deorbit {Format.Speed0(p.DeorbitDv)} + braking {Format.Speed0(p.BrakingDv)} = {Format.Speed0(p.TotalDv)}",
            $"Orbit inclined at least {p.MinInclinationDeg:0.#}° (plan {p.InclinationDeg:0.#}°; from an equatorial orbit +{Format.Speed0(p.PlaneChangeDv)})",
            $"Deorbit half an orbit before the spot, aiming {p.DriftM / 1000:0.#} km east of it ({p.DriftDeg:0.##}° of turning in {Units.BurnTime(p.DescentTimeS)})",
            $"Start braking {p.BrakingDistanceM / 1000:0.#} km before it at {p.PeriapsisAltitudeM / 1000:0.#} km; burn {Units.BurnTime(p.BrakingTimeS)}",
            $"Ground track moves {p.TrackShiftPerOrbitDeg:0.##}° west each orbit",
        };
        if (p.ApproachPeakM is { } approach)
            lines.Add($"Highest terrain under the braking burn: {approach:#,0} m on the {(p.NorthboundPass == true ? "northbound" : "southbound")} pass (the lower one)");
        lines.AddRange(p.Warnings);
        return string.Join("\n", lines);
    }

    // ---------------- An inclined orbit: launched into, or arrived in from another body ----------------

    /// <summary>The inclination the launch arriving here flies into (§2.7); null for the map's due-east (equatorial) launch.</summary>
    public LaunchLeg? Launch
    {
        get => _launch;
        set
        {
            if (SetProperty(ref _launch, value)) InclinationChanged();
            else ShowInclination();
        }
    }

    /// <summary>The inclination the leg arriving here from another body comes in at (§3.9); null for however it arrives.</summary>
    public ArrivalLeg? Arrival
    {
        get => _arrival;
        set
        {
            if (SetProperty(ref _arrival, value)) InclinationChanged();
            else ShowInclination();
        }
    }

    private void InclinationChanged()
    {
        ShowInclination();
        _legsChanged();
    }

    private void ShowInclination()
    {
        _customInclination = false;
        foreach (var name in new[] { nameof(InclinationText), nameof(SelectedInclinationPreset), nameof(InclinationNote), nameof(ShowsInclinationNote) })
            OnPropertyChanged(name);
    }

    /// <summary>The leg arriving here launches from a launch site into an orbit, so its inclination can be picked.</summary>
    public bool CanLaunch { get; private set; }

    /// <summary>The leg arriving here comes from another body into an orbit of this one, so its inclination can be picked.</summary>
    public bool CanArrive { get; private set; }

    /// <summary>The stop's orbit has an inclination to pick: launched into, or arrived in.</summary>
    public bool ShowsInclination => CanLaunch || CanArrive;

    /// <summary>The inclination picked: the launch's, or else the arrival's; 0 for none.</summary>
    private double Inclination => CanLaunch ? _launch?.InclinationDeg ?? 0 : _arrival?.InclinationDeg ?? 0;

    private void SetInclination(double degrees)
    {
        if (CanLaunch) Launch = degrees == 0 ? null : new LaunchLeg(degrees);
        else Arrival = degrees == 0 ? null : new ArrivalLeg(degrees);
    }

    /// <summary>The orbit's inclination in degrees, 0–180 (0° equatorial, 90° polar, 180° retrograde equatorial).</summary>
    public string InclinationText
    {
        get => Inclination.ToString("0.###", CultureInfo.CurrentCulture);
        set
        {
            if (double.TryParse((value ?? "").Trim().TrimEnd('°').Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var i)
                && i is >= 0 and <= 180)
                SetInclination(i);
            else OnPropertyChanged(nameof(InclinationText));
        }
    }

    /// <summary>Quick picks for the inclination; "Custom" is any other value typed in the box.</summary>
    public IReadOnlyList<ValuePreset> InclinationPresets { get; } =
    [
        new("Equatorial", 0), new("Polar", 90), new("Retrograde", 180), ValuePreset.Custom,
    ];

    private bool _customInclination;

    /// <summary>The preset matching the inclination, else "Custom".</summary>
    public ValuePreset SelectedInclinationPreset
    {
        get => _customInclination ? ValuePreset.Custom
            : InclinationPresets.FirstOrDefault(p => p.Value == Inclination) ?? ValuePreset.Custom;
        set
        {
            if (value is null) return;
            if (value.Value is { } i) SetInclination(i);
            else
            {
                _customInclination = true;
                OnPropertyChanged(nameof(SelectedInclinationPreset));
            }
        }
    }

    /// <summary>"Fly heading 355.6° (north) or 184.4° (south) … / +182 m/s over a launch due east"; empty for due east.</summary>
    public string LaunchText { get; private set; } = "";

    /// <summary>"Arrive inclined 90°: +37 m/s for a burn on the way …"; empty for however it arrives.</summary>
    public string ArrivalText { get; private set; } = "";

    /// <summary>What the inclination picked costs, under the box.</summary>
    public string InclinationNote => CanLaunch ? LaunchText : CanArrive ? ArrivalText : "";
    public bool ShowsInclinationNote => InclinationNote.Length > 0;

    /// <param name="measuresPlaneChanges">The mission goes on to custom orbits around the body, whose plane changes are measured from this one.</param>
    internal void SetLaunch(bool canLaunch, LaunchPlan? plan, bool measuresPlaneChanges)
    {
        CanLaunch = canLaunch;
        LaunchText = plan is null ? "" : LaunchSummary(plan, measuresPlaneChanges);
        foreach (var name in new[] { nameof(CanLaunch), nameof(ShowsInclination), nameof(InclinationText), nameof(SelectedInclinationPreset),
                     nameof(LaunchText), nameof(InclinationNote), nameof(ShowsInclinationNote) })
            OnPropertyChanged(name);
    }

    internal void SetArrival(bool canArrive, ArrivalPlan? plan)
    {
        CanArrive = canArrive;
        ArrivalText = plan is null ? "" : ArrivalSummary(plan);
        foreach (var name in new[] { nameof(CanArrive), nameof(ShowsInclination), nameof(InclinationText), nameof(SelectedInclinationPreset),
                     nameof(ArrivalText), nameof(InclinationNote), nameof(ShowsInclinationNote) })
            OnPropertyChanged(name);
    }

    private static string ArrivalSummary(ArrivalPlan p) => p.AimDv is not { } dv
        ? $"Couldn't work out the burn to arrive at {p.Body.Name} inclined {p.InclinationDeg:0.#}°: the map's value is kept"
        : $"+{Format.Speed0(dv)} on the way to arrive at {p.Body.Name} inclined {p.InclinationDeg:0.#}°" + (p.IsEstimate ? " (an estimate)" : "") +
          "\nA small burn on the way moves where you pass the body, tilting the approach: far cheaper than turning the orbit once there";

    private static string LaunchSummary(LaunchPlan p, bool measuresPlaneChanges)
    {
        var lines = new List<string>
        {
            $"Fly heading {p.HeadingText} from the {p.SiteName}",
            $"+{Format.Speed0(p.LaunchDv)} over a launch due east, into the {p.OrbitAltitudeM / 1000:0.#} km low orbit",
        };
        if (!p.IsReachable)
            lines.Add($"From {Math.Abs(p.SiteLatitudeDeg):0.###}° latitude a launch reaches {p.FlownInclinationDeg:0.###}° at best: " +
                      $"+{Format.Speed0(p.TrimDv)} plane change in orbit for the rest");
        if (measuresPlaneChanges)
            lines.Add($"Plane changes to orbits around {p.Body.Name} after this are measured from {p.InclinationDeg:0.#}°");
        return string.Join("\n", lines);
    }

    internal void SetTools(bool canHaveTransfer, TransferLegResult? transfer)
    {
        CanHaveTransfer = canHaveTransfer;
        TransferText = _transfer is null ? ""
            : transfer is { Window: var w } ? $"Depart {GameCalendar.Kerbin.FormatDay(w.DepartureUt)}, arrive {GameCalendar.Kerbin.FormatDay(w.ArrivalUt)}\n" +
                                             $"Ejection {Format.Speed0(w.EjectionDv)}" + (transfer.Span.Captures ? $", capture {Format.Speed0(w.CaptureDv)}" : "")
            : canHaveTransfer ? "No transfer solution for the saved window: open it to pick another."
            : "The leg here no longer crosses between planets, so the saved window isn't used.";
        foreach (var name in new[] { nameof(CanHaveTransfer), nameof(HasTransfer), nameof(OffersTransfer), nameof(TransferText) })
            OnPropertyChanged(name);
    }

    // ---------------- Orbit altitude ----------------

    private Func<double, string?>? _setAltitude;
    private string _altitudeKmText = "";
    private string _altitudeError = "";

    /// <summary>The stop is a circular orbit of a body, so its height can be picked (low, synchronous or any altitude).</summary>
    public bool IsOrbit { get; private set; }

    /// <summary>The orbit's altitude in km. Typing a new one moves the stop to that orbit (a place kept with the mission).</summary>
    public string AltitudeKmText
    {
        get => _altitudeKmText;
        set
        {
            if (!SetProperty(ref _altitudeKmText, value)) return;
            _customAltitude = false;
            OnPropertyChanged(nameof(SelectedAltitudePreset));
            if (_setAltitude is null) return;
            AltitudeError = double.TryParse(value, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var km) && km > 0
                ? _setAltitude(km * 1000) ?? ""
                : "Enter the orbit's altitude in km.";
        }
    }

    /// <summary>Why the typed altitude can't be flown (inside the atmosphere, outside the SOI); empty when it's fine.</summary>
    public string AltitudeError
    {
        get => _altitudeError;
        private set { if (SetProperty(ref _altitudeError, value)) OnPropertyChanged(nameof(HasAltitudeError)); }
    }

    public bool HasAltitudeError => AltitudeError.Length > 0;

    /// <summary>Quick picks for the altitude: "Low" (the Δv map's low orbit), "Keostationary" where the body has one, and "Custom".</summary>
    public IReadOnlyList<ValuePreset> AltitudePresets { get; private set; } = [];

    private bool _customAltitude;

    /// <summary>The preset matching the altitude, else "Custom".</summary>
    public ValuePreset SelectedAltitudePreset
    {
        get => _customAltitude ? ValuePreset.Custom
            : AltitudePresets.FirstOrDefault(p => p.Value is { } m && Km(m) == _altitudeKmText) ?? ValuePreset.Custom;
        set
        {
            if (value is null) return;
            if (value.Value is { } m) AltitudeKmText = Km(m);
            else _customAltitude = true;
            OnPropertyChanged(nameof(SelectedAltitudePreset));
        }
    }

    /// <param name="altitudeM">The orbit's altitude, or null when the stop isn't a circular orbit.</param>
    /// <param name="setAltitude">Moves the stop to an orbit at that altitude; returns why it can't, or null.</param>
    internal void SetOrbit(double? altitudeM, double lowM, double? synchronousM, string synchronousName, Func<double, string?> setAltitude)
    {
        IsOrbit = altitudeM is not null;
        _setAltitude = null; // showing the altitude isn't the user typing one
        if (altitudeM is { } a) AltitudeKmText = Km(a);
        _setAltitude = setAltitude;
        AltitudeError = "";
        var presets = new List<ValuePreset> { new("Low", lowM) };
        if (synchronousM is { } s) presets.Add(new(synchronousName, s));
        presets.Add(ValuePreset.Custom);
        if (!presets.SequenceEqual(AltitudePresets))
        {
            AltitudePresets = presets;
            OnPropertyChanged(nameof(AltitudePresets));
        }
        foreach (var name in new[] { nameof(IsOrbit), nameof(SelectedAltitudePreset) })
            OnPropertyChanged(name);
    }

    internal void ClearOrbit()
    {
        _setAltitude = null;
        IsOrbit = false;
        OnPropertyChanged(nameof(IsOrbit));
    }

    private static string Km(double metres) => (metres / 1000).ToString("#,0.###", CultureInfo.CurrentCulture);

    public int Number { get; private set; }
    public string Role { get; private set; } = "";

    /// <summary>The route's last stop: no connector runs on from it in the Stops pane.</summary>
    public bool IsLast { get; private set; }

    internal void SetPosition(int index, int count)
    {
        Number = index + 1;
        Role = index == 0 ? "Start" : index == count - 1 ? "End" : "Stop";
        IsLast = index == count - 1;
        OnPropertyChanged(nameof(Number));
        OnPropertyChanged(nameof(Role));
        OnPropertyChanged(nameof(IsLast));
        OnPropertyChanged(nameof(IsStep));
    }

    public MissionStop ToDefinition() => new(NodeKey, string.IsNullOrWhiteSpace(Note) ? null : Note.Trim(), _transfer, _deploy, _rendezvous, _landing, _launch,
        _arrival)
    { FlownBy = _flownBy, Done = _done, Events = Events.Count == 0 ? null : Events.Select(e => e.ToDefinition()).ToList() };

    // ---------------- Who flies it, and whether it's done (docs/UI-OVERHAUL.md phase 2) ----------------

    private string? _flownBy;
    private StepDone? _done;
    private MissionBuilderViewModel? _owner;
    private IReadOnlyList<string> _vesselTags = [MissionDefinition.FirstTag];

    /// <summary>The mission this stop is in (set when it's added to the route).</summary>
    internal void Attach(MissionBuilderViewModel owner, IReadOnlyList<string> tags)
    {
        _owner = owner;
        SetVesselTags(tags);
    }

    internal void SetVesselTags(IReadOnlyList<string> tags)
    {
        _vesselTags = tags;
        OnPropertyChanged(nameof(VesselTags));
        OnPropertyChanged(nameof(FlownBy));
        foreach (var e in Events) e.TagsChanged();
    }

    // ---------------- What happens here: releases, dockings, tasks (docs/UI-OVERHAUL.md phase 4) ----------------

    /// <summary>Releases, dockings and tasks at this stop, in order.</summary>
    public System.Collections.ObjectModel.ObservableCollection<StopEventViewModel> Events { get; } = [];

    public bool HasEvents => Events.Count > 0;

    private string? _flyerNote;

    /// <summary>"Relay B rides on Carrier here: Carrier flies this step." when the vessel picked doesn't fly it.</summary>
    public string? FlyerNote
    {
        get => _flyerNote;
        internal set { if (SetProperty(ref _flyerNote, value)) OnPropertyChanged(nameof(HasFlyerNote)); }
    }

    public bool HasFlyerNote => !string.IsNullOrEmpty(_flyerNote);

    /// <summary>Adds a release, docking or task here: the other vessel picked as the first that isn't this one.</summary>
    internal void AddEvent(StopEventKind kind)
    {
        var vessel = kind == StopEventKind.Task ? FlownBy : _vesselTags.Skip(1).FirstOrDefault() ?? FlownBy;
        var other = kind == StopEventKind.Task ? null : _vesselTags.FirstOrDefault(t => t != vessel);
        Events.Add(new StopEventViewModel(new StopEvent(kind, vessel, other), this));
        OnPropertyChanged(nameof(HasEvents));
        EventsChanged();
    }

    internal void RemoveEvent(StopEventViewModel e)
    {
        if (!Events.Remove(e)) return;
        OnPropertyChanged(nameof(HasEvents));
        EventsChanged();
    }

    /// <summary>An event changed: who flies what may change with it.</summary>
    internal void EventsChanged() => _owner?.StepsMarked();

    internal StepDone MarkNow() => _owner?.MarkNow() ?? new StepDone(DoneHow.Marked);

    public IReadOnlyList<string> VesselTags => _vesselTags;

    /// <summary>The vessel that flies the leg into this stop (the first one unless picked).</summary>
    public string FlownBy
    {
        get => _flownBy is { } tag && _vesselTags.Contains(tag) ? tag : _vesselTags.FirstOrDefault() ?? MissionDefinition.FirstTag;
        set
        {
            if (value is null || value == FlownBy) return;
            _flownBy = value == _vesselTags.FirstOrDefault() ? null : value;
            OnPropertyChanged();
            _owner?.StepsMarked();
        }
    }

    public StepDone? Done
    {
        get => _done;
        internal set
        {
            if (!SetProperty(ref _done, value)) return;
            OnPropertyChanged(nameof(IsDone));
            OnPropertyChanged(nameof(DoneText));
            _owner?.StepsMarked();
        }
    }

    /// <summary>The Done box: ticking marks it done by you, now.</summary>
    public bool IsDone
    {
        get => _done is not null;
        set { if (value != IsDone) Done = value ? _owner?.MarkNow() ?? new StepDone(DoneHow.Marked) : null; }
    }

    /// <summary>"flown" (through the planner) or "marked by you", and when.</summary>
    public string DoneText => _done is not { } done ? ""
        : (done.How == DoneHow.Flown ? "flown" : "marked by you") + (done.Ut is { } ut ? ", " + GameCalendar.Kerbin.FormatDay(ut) : "");

    /// <summary>The start isn't a step: it has no Done box or vessel.</summary>
    public bool IsStep => Number > 1;
}
