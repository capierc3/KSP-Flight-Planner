using System.Windows.Media.Imaging;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>One headline figure along the top of a vessel's report.</summary>
public sealed record StatTile(string Label, string Value, string Note = "");

/// <summary>
/// A vessel's report page (docs/VESSELS.md): its picture, role and notes (the player's), headline figures, status and orbit,
/// Δv, fuel, engines, flights and parts. The role, notes and picture are stored as soon as they change.
/// </summary>
public sealed class VesselDetailViewModel : ObservableObject
{
    private readonly VesselProfiles? _profiles;
    private CountsAsOption? _countsAs;
    private string? _role;
    private string? _notes;
    private BitmapSource? _picture;
    private string? _pictureName;
    private bool _isSnapshot;

    /// <param name="bodyRadiusM">Radius of the body it orbits, to show altitudes; null if unknown.</param>
    /// <param name="flights">Its flights in the flight log, newest first.</param>
    /// <param name="dockedAt">The station it's docked at, if it's docked into one; null otherwise.</param>
    /// <param name="profiles">Where its role, notes and picture are kept; null shows none (and nothing can be set).</param>
    /// <param name="saveName">The KSP save, for the report's heading.</param>
    /// <param name="stationOnly">For a station with craft parked: the station alone (core and modules), whose mass, fuel, engines and Δv are shown.</param>
    private readonly string? _saveName;

    public VesselDetailViewModel(SavedVessel vessel, double saveUt, PartCatalog catalog, double? bodyRadiusM,
        IReadOnlyList<FlightLogSummary>? flights = null, string? dockedAt = null, VesselProfiles? profiles = null, string? saveName = null,
        SavedVessel? stationOnly = null)
    {
        FiguresNote = stationOnly is null ? null
            : "The station only: its core and modules. Craft parked here are left out (see Station ports, or their own pages).";
        Vessel = vessel;
        _profiles = profiles;
        Flights = (flights ?? []).Select(l => new FlightLogItem(l))
            .Select(i => new VesselFlightRow(i.Id, i.Rocket == vessel.Name ? i.Outcome : $"{i.Outcome} · as {i.Rocket}", i.LaunchDay, i.Figures, i.Launched))
            .ToList();

        var report = VesselAnalysis.Analyze(stationOnly ?? vessel, catalog);
        var calendar = GameCalendar.Kerbin;
        var body = vessel.Orbit?.BodyName ?? "?";

        var spaceObject = Asteroids.IsSpaceObject(vessel);
        Title = Asteroids.DisplayName(vessel);
        _saveName = saveName;
        KspType = VesselProfiles.KspType(vessel);
        // Docked: say so first; where the stack is still follows (the docked piece shares its orbit).
        var where = $"{VesselsViewModel.Situation(vessel.Situation)} {body}";
        if (dockedAt is not null) where = $"docked at {dockedAt}, {where}";
        Where = Capitalize(where);
        Subtitle = spaceObject
            ? string.Join(" · ", new[]
              {
                  Asteroids.IsComet(vessel) ? "Comet" : "Asteroid",
                  Asteroids.KnowsSize(vessel) && vessel.Discovery is { Size: >= 0 } found ? $"class {Asteroids.ClassLetter(found.Size)}" : null,
                  Asteroids.KnowsOrbit(vessel) ? where : "orbit not known",
              }.OfType<string>())
            : $"{KspType} · {where}";
        HasEngines = report.Engines.Any(e => e.CountedForDeltaV);
        DeltaV = HasEngines ? Units.Dv(report.DeltaVVacuum) : "—";
        DeltaVNote = HasEngines
            ? $"in vacuum, all engines together at Isp {report.EffectiveIspS:0} s"
            : report.Engines.Count > 0 ? "no engine that works in a vacuum" : "no engines";

        var propulsion = new List<Fact>
        {
            new("Mass now (wet)", Units.Tonnes(report.WetMassT)),
            new("Dry mass", Units.Tonnes(report.DryMassT)),
            new("Propellant", Units.Tonnes(report.PropellantMassT)),
        };
        if (HasEngines)
        {
            var limited = report.ThrustKn < report.FullThrustKn - 1e-9;
            propulsion.Add(new("Thrust (vacuum)", limited
                ? $"{report.ThrustKn:0.###} kN with limiters  ({report.FullThrustKn:0.###} kN full)"
                : $"{report.FullThrustKn:0.###} kN"));
            propulsion.Add(new("Acceleration at start", $"{report.Acceleration:0.00} m/s²  ({report.Acceleration / VesselAnalysis.G0:0.000} g)"));
            propulsion.Add(new("Burn time for all of it", limited
                ? $"{Units.Duration(report.BurnTimeS)} with limiters  ({Units.Duration(report.BurnTimeS * report.ThrustKn / report.FullThrustKn)} full)"
                : Units.Duration(report.BurnTimeS)));
        }
        Propulsion = propulsion;

        Resources = report.Resources
            .Select(r => new ResourceRow(r.DisplayName, $"{r.Amount:#,0.##} / {r.MaxAmount:#,0.##}", r.Fraction, $"{r.Fraction:0%}",
                r.MassT > 0 ? Units.Tonnes(r.MassT) : "—"))
            .ToList();
        Engines = report.Engines
            .Select(e => new EngineRow(
                $"{e.Count} × {e.Title}",
                $"{e.MaxThrustKn * e.Count:0.###} kN",
                e.ThrustLimitPercent < 100 ? $"{e.ThrustLimitPercent:0.#} %" : "—",
                e.IspSeaLevelS > 0 ? $"{e.IspVacuumS:0} / {e.IspSeaLevelS:0} s" : $"{e.IspVacuumS:0} s",
                string.Join(" + ", e.Propellants.Select(p => catalog.DisplayName(p.Name))),
                e.CountedForDeltaV))
            .ToList();
        Notes = report.Notes;

        var crew = (stationOnly ?? vessel).Crew.ToList();
        var status = new List<Fact> { new("Situation", Where) };
        if (spaceObject && !Asteroids.KnowsOrbit(vessel)) status[0] = new("Situation", "Not known until it's tracked");
        else if (vessel.Orbit is { } o && bodyRadiusM is { } radius && vessel.Situation is "ORBITING" or "SUB_ORBITAL" or "ESCAPING" or "FLYING")
        {
            var pe = o.SemiMajorAxisM * (1 - o.Eccentricity);
            var ap = o.SemiMajorAxisM * (1 + o.Eccentricity);
            status.Add(spaceObject && o.Eccentricity < 1
                // Round the Sun: from its centre, in Gm, to set against the planets' orbits.
                ? new("Nearest × farthest", $"{pe / 1e9:#,0.000} × {ap / 1e9:#,0.000} Gm from {body}'s centre")
                : o.Eccentricity < 1
                ? new("Periapsis × apoapsis", $"{Units.Km(pe - radius)} × {Units.Km(ap - radius)}")
                : new("Periapsis", $"{Units.Km(pe - radius)} (escaping)"));
            status.Add(new("Inclination", Units.Degrees(Math.Round(o.InclinationDeg, 2))));
            if (o.Eccentricity < 1)
            {
                status.Add(new("Eccentricity", $"{o.Eccentricity:0.0000}"));
                HasOrbitSketch = !spaceObject;
                PeriapsisRadiusM = pe;
                ApoapsisRadiusM = ap;
                BodyRadiusM = radius;
                OrbitBody = body;
            }
        }
        if (!double.IsNaN(vessel.LatitudeDeg) && vessel.Situation is "LANDED" or "SPLASHED" or "PRELAUNCH")
            status.Add(new("Position", Units.LatLon(vessel.LatitudeDeg, vessel.LongitudeDeg)));
        if (spaceObject)
        {
            // Not launched: lct is when KSP spawned it.
            if (vessel.LaunchUt > 0) status.Add(new("First spotted", calendar.FormatDate(vessel.LaunchUt)));
        }
        else
        {
            if (vessel.LaunchUt > 0) status.Add(new("Launched", calendar.FormatDate(vessel.LaunchUt)));
            if (vessel.MissionTimeS > 0) status.Add(new("Mission time", calendar.FormatDuration(vessel.MissionTimeS)));
            status.Add(new("Crew", crew.Count == 0 ? "None (uncrewed)" : string.Join(", ", crew)));
        }
        status.Add(new("Save read at", calendar.FormatDate(saveUt)));
        Status = status;

        Stats =
        [
            new("Δv LEFT", DeltaV, HasEngines ? stationOnly is null ? "vacuum" : "station only" : DeltaVNote),
            new("MASS", Units.Tonnes(report.WetMassT), stationOnly is null ? $"dry {Units.Tonnes(report.DryMassT)}" : $"station only; {Units.Tonnes(VesselAnalysis.Analyze(vessel, catalog).WetMassT)} with craft"),
            new("THRUST", HasEngines ? $"{report.ThrustKn:#,0.#} kN" : "—", HasEngines ? $"{report.Acceleration:0.00} m/s²" : ""),
            new("CREW", crew.Count == 0 ? "—" : crew.Count.ToString(), crew.Count == 0 ? "uncrewed" : crew.Count == 1 ? "kerbal" : "kerbals"),
            new("PARTS", (stationOnly ?? vessel).Parts.Count.ToString("N0"), $"{report.Parts.Count} kinds"),
            new("MET", vessel.MissionTimeS > 0 ? ShortDuration(vessel.MissionTimeS) : "—", "mission time"),
        ];

        Equipment = EquipmentRows(VesselEquipment.Of((stationOnly ?? vessel).Parts, catalog));

        var profile = profiles?.Of(vessel);
        _role = profile?.Role;
        _notes = profile?.Notes;
        _bodyRadiusM = bodyRadiusM;
        IsLanded = !double.IsNaN(vessel.LatitudeDeg) && vessel.Situation is "LANDED" or "SPLASHED" or "PRELAUNCH";
        LocationText = IsLanded ? $"{Units.LatLon(vessel.LatitudeDeg, vessel.LongitudeDeg)} on {body}" : "";
        if (profiles is not null)
            foreach (var pad in profiles.LandingSpotsOf(vessel)) Pads.Add(new LandingPadRow(this, pad));
        if (profiles is not null && stationOnly is null && vessel.Type is not ("Station" or "Base" or "Debris" or "Flag" or "SpaceObject" or "EVA"))
            CargoTanks = CargoTankRow.Of(vessel, catalog, profiles);
        RoleChoices = profiles is null ? [] : VesselProfiles.SuggestedRoles.Prepend(KspType).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (profiles?.ImageOf(vessel) is { } image)
        {
            _picture = CustomLocationEditorViewModel.Decode(image);
            _pictureName = profile?.ImageName;
        }
    }

    public SavedVessel Vessel { get; }

    /// <summary>For an asteroid or comet: its tracking, class and passes by Kerbin (docs/ASTEROIDS.md). Null for anything else.</summary>
    public AsteroidReportViewModel? Asteroid { get; init; }

    /// <summary>Asteroids and comets have no flights of their own: their report leaves the flight list out.</summary>
    public bool ShowsFlights => !Asteroids.IsSpaceObject(Vessel);

    /// <summary>Says the mass, fuel, engines and Δv are the station's alone; null when they're the whole vessel.</summary>
    public string? FiguresNote { get; }

    public bool HasFiguresNote => FiguresNote is not null;

    public string MassTitle => HasFiguresNote ? "Station mass & propulsion" : "Mass & propulsion";
    public string FuelTitle => HasFiguresNote ? "Station fuel & resources" : "Fuel & resources";
    public string EnginesTitle => HasFiguresNote ? "Station engines" : "Engines";
    public string Title { get; }

    /// <summary>
    /// Which report template the page uses (docs/VESSELS.md "Reports"): Station, Relay, Asteroid, Debris, Flag, Kerbal,
    /// Experiment, or Craft for anything else. The view picks the template named "{kind}ReportBody", falling back to Craft.
    /// </summary>
    public string ReportKind => Vessel.Type switch
    {
        "SpaceObject" => "Asteroid",
        "Debris" => "Debris",
        "Flag" => "Flag",
        "EVA" => "Kerbal",
        "DeployedSciencePart" or "DeployedScienceController" or "DeployedGroundPart" => "Experiment",
        _ when Station is not null => "Station",
        _ when string.Equals(Role, "Relay", StringComparison.OrdinalIgnoreCase) => "Relay",
        _ => "Craft",
    };

    /// <summary>"Station report", "Asteroid report"… (a craft's report goes by "Vessel report").</summary>
    public string ReportName => (ReportKind == "Craft" ? "Vessel" : ReportKind) + " report";

    public string Kicker => _saveName is null ? ReportName.ToUpperInvariant() : $"{ReportName.ToUpperInvariant()}  ·  {_saveName.ToUpperInvariant()}";

    /// <summary>The report image's footer.</summary>
    public string Footer => $"KSP FLIGHT PLANNER  ·  {ReportName.ToUpperInvariant()}";
    public string Subtitle { get; }
    public string Where { get; }

    /// <summary>KSP's own type for it ("Probe"): its role until the player picks another.</summary>
    public string KspType { get; }

    public bool CanEditProfile => _profiles is not null;

    /// <summary>The roles offered in the dropdown; any other can be typed.</summary>
    public IReadOnlyList<string> RoleChoices { get; }

    /// <summary>What the player says it's for (shown as KSP's type when blank). Stored when it changes.</summary>
    public string Role
    {
        get => _role ?? KspType;
        set
        {
            var role = string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), KspType, StringComparison.OrdinalIgnoreCase) ? null : value.Trim();
            if (role == _role) return;
            _role = role;
            _profiles?.SetText(Vessel, _role, _notes);
            OnPropertyChanged();
            OnPropertyChanged(nameof(RoleMark));
        }
    }

    /// <summary>The role in capitals for the report's badge, with KSP's type after it if the role is the player's.</summary>
    public string RoleMark => _role is null ? KspType.ToUpperInvariant() : _role.ToUpperInvariant();

    public bool HasOwnRole => _role is not null;

    /// <summary>The player's own notes on it. Stored when they change.</summary>
    public string NotesText
    {
        get => _notes ?? "";
        set
        {
            var notes = string.IsNullOrWhiteSpace(value) ? null : value.TrimEnd();
            if (notes == _notes) return;
            _notes = notes;
            _profiles?.SetText(Vessel, _role, _notes);
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasNotesText));
        }
    }

    public bool HasNotesText => _notes is not null;

    /// <summary>Landed (a base): its location is shown, and it can have landing pads.</summary>
    public bool IsLanded { get; }

    /// <summary>Where it sits: "49.587° N, 147.096° W on Minmus".</summary>
    public string LocationText { get; }

    private readonly double? _bodyRadiusM;

    /// <summary>
    /// Its landing pads: where craft landing at this base set down, offered first in From here's Land at a spot as
    /// "Min Base · Pad A" (docs/SURFACE-TRAFFIC.md "Landing spots"). Stored as each one changes.
    /// </summary>
    public System.Collections.ObjectModel.ObservableCollection<LandingPadRow> Pads { get; } = [];

    public bool HasPads => Pads.Count > 0;

    /// <summary>Its tanks, to tick those whose fuel is cargo (docs/VESSELS.md "Cargo tanks"). Stored as each one changes.</summary>
    public IReadOnlyList<CargoTankRow> CargoTanks { get; } = [];

    public bool HasTanks => CargoTanks.Count > 0;

    /// <summary>The landing pad parts unfolded at this base (docs/LANDING-PAD.md): read from the save, nothing to type.</summary>
    public IReadOnlyList<BuiltPadRow> BuiltPads { get; init; } = [];

    public bool HasBuiltPads => BuiltPads.Count > 0;

    /// <summary>Landing pads can be typed in for it: landed, and not a landing pad itself.</summary>
    public bool CanHavePads => IsLanded && Vessel.LandingPad is null;

    /// <summary>The pads as text, for the report image.</summary>
    public string PadsText => string.Join("\n", Pads.Where(p => p.Spot is not null).Select(p => $"{p.Name}: {Units.LatLon(p.Spot!.LatitudeDeg, p.Spot.LongitudeDeg)}"));

    /// <summary>A new pad, the next letter, starting where the base sits (nudge it off the base: on Minmus 0.03° is about 30 m).</summary>
    public RelayCommand AddPadCommand => _addPad ??= new RelayCommand(() =>
    {
        var pad = new LandingSpot(VesselProfiles.NextPadName(Pads.Select(p => p.Spot ?? new LandingSpot(p.Name, 0, 0))), Vessel.LatitudeDeg, Vessel.LongitudeDeg);
        Pads.Add(new LandingPadRow(this, pad));
        StorePads();
    }, () => _profiles is not null && IsLanded);

    private RelayCommand? _addPad;

    internal void RemovePad(LandingPadRow row)
    {
        Pads.Remove(row);
        StorePads();
    }

    internal void StorePads()
    {
        _profiles?.SetLandingSpots(Vessel, Pads.Where(p => p.Spot is not null).Select(p => p.Spot!).ToList());
        OnPropertyChanged(nameof(HasPads));
        OnPropertyChanged(nameof(PadsText));
    }

    /// <summary>How far a pad is from where the base sits (m), or null.</summary>
    internal double? DistanceFromBase(LandingSpot pad) =>
        _bodyRadiusM is { } r ? Landing.SurfaceDistance(r, pad.LatitudeDeg, pad.LongitudeDeg, Vessel.LatitudeDeg, Vessel.LongitudeDeg) : null;

    /// <summary>The player's picture of it, or null.</summary>
    public BitmapSource? Picture
    {
        get => _picture;
        private set
        {
            if (SetProperty(ref _picture, value)) OnPropertyChanged(nameof(HasPicture));
        }
    }

    public bool HasPicture => _picture is not null;

    public string? PictureName => _pictureName;

    /// <summary>Stores a new picture; false (and nothing stored) if the bytes aren't an image.</summary>
    public bool SetPicture(byte[] data, string name)
    {
        if (_profiles is null || CustomLocationEditorViewModel.Decode(data) is not { } picture) return false;
        _profiles.SetImage(Vessel, data, name);
        _pictureName = name;
        Picture = picture;
        return true;
    }

    public void RemovePicture()
    {
        if (_profiles is null || !HasPicture) return;
        _profiles.SetImage(Vessel, null, null);
        _pictureName = null;
        Picture = null;
    }

    /// <summary>
    /// While the page is drawn into an image: the role and notes show as text, not as fields, and buttons hide. Set by the
    /// view around the capture.
    /// </summary>
    public bool IsSnapshot
    {
        get => _isSnapshot;
        set
        {
            if (!SetProperty(ref _isSnapshot, value)) return;
            if (Station is not null) Station.IsSnapshot = value;
            if (Crew is not null) Crew.IsSnapshot = value;
        }
    }

    /// <summary>The headline figures along the top.</summary>
    public IReadOnlyList<StatTile> Stats { get; }

    /// <summary>An orbit to sketch (closed orbits only): radii from the body's centre.</summary>
    public bool HasOrbitSketch { get; }
    public double PeriapsisRadiusM { get; }
    public double ApoapsisRadiusM { get; }
    public double BodyRadiusM { get; }
    public string OrbitBody { get; } = "";

    /// <summary>The orbited body's colour ("#RRGGBB"), for the sketch; null for the default grey.</summary>
    public string? BodyColor { get; init; }

    /// <summary>For a station or base, or anything with vessels docked to it: its docking map and refuelling. Null otherwise.</summary>
    public StationViewModel? Station { get; init; }

    public bool IsStation => Station is not null;

    /// <summary>Who sits where, and moving them (docs/KERBIN-RESOURCES.md "Moving crew"). Null for anything without seats.</summary>
    public CrewAboardViewModel? Crew { get; init; }

    public bool HasCrewSection => Crew is { HasSeats: true };

    // ---- Balance RCS (the Traffic panel's button, through the add-on) ----

    private string _rcsStatus = "";
    private bool _balancing;
    private RelayCommand? _balanceRcsCommand;

    /// <summary>Asks the game to balance its RCS; returns what happened as a sentence. Null when it has no RCS.</summary>
    public Func<Task<string>>? BalanceRcs { get; init; }

    /// <summary>Whether the game can be asked (connected); the button shows whenever it has RCS.</summary>
    public Func<bool>? CanAskGame { get; init; }

    public bool HasRcs => BalanceRcs is not null;

    public RelayCommand BalanceRcsCommand => _balanceRcsCommand ??= new RelayCommand(async () =>
    {
        if (BalanceRcs is null) return;
        _balancing = true;
        RcsStatus = "Asking the game…";
        try { RcsStatus = await BalanceRcs(); }
        catch (KRPC.Client.RPCException) { RcsStatus = "The add-on in KSP is older than this app: install it again to balance RCS from here."; }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException) { RcsStatus = "Couldn't reach the game: " + ex.Message; }
        finally { _balancing = false; }
    }, () => BalanceRcs is not null && !_balancing && (CanAskGame?.Invoke() ?? false));

    /// <summary>How the last balance went, or what it needs.</summary>
    public string RcsStatus { get => _rcsStatus; private set => SetProperty(ref _rcsStatus, value); }

    // ---- Balance engines (an off-centre load such as a base part between two sky cranes) ----

    private string _engineStatus = "";
    private RelayCommand? _balanceEnginesCommand;

    /// <summary>Asks the game to balance its engines; what happened as a sentence. Null with fewer than two engines.</summary>
    public Func<Task<string>>? BalanceEngines { get; init; }

    public bool CanBalanceEngines => BalanceEngines is not null;

    public RelayCommand BalanceEnginesCommand => _balanceEnginesCommand ??= new RelayCommand(async () =>
    {
        if (BalanceEngines is null) return;
        _balancing = true;
        EngineStatus = "Asking the game…";
        try { EngineStatus = await BalanceEngines(); }
        catch (KRPC.Client.RPCException) { EngineStatus = "The add-on in KSP is older than this app: install it again to balance engines from here."; }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException) { EngineStatus = "Couldn't reach the game: " + ex.Message; }
        finally { _balancing = false; }
    }, () => BalanceEngines is not null && !_balancing && (CanAskGame?.Invoke() ?? false));

    public string EngineStatus { get => _engineStatus; private set => SetProperty(ref _engineStatus, value); }

    /// <summary>What's docked: where this vessel is docked, or what's docked into it. Null when nothing is.</summary>
    public string? DockedNote { get; init; }

    public bool HasDockedNote => DockedNote is not null;

    /// <summary>For a vessel docked into another: what it can count as (empty otherwise).</summary>
    public IReadOnlyList<CountsAsOption> CountsAsChoices { get; init; } = [];

    public bool IsDockedPiece => CountsAsChoices.Count > 0;

    /// <summary>What it counts as now; picking another stores it.</summary>
    public CountsAsOption? CountsAs
    {
        get => _countsAs;
        set
        {
            if (value is null || value == _countsAs) return;
            var first = _countsAs is null;
            _countsAs = value;
            if (!first) SetCountsAs?.Invoke(value.Choice);
        }
    }

    public Action<bool?>? SetCountsAs { get; init; }

    public bool HasEngines { get; }
    public string DeltaV { get; }
    public string DeltaVNote { get; }
    public IReadOnlyList<Fact> Propulsion { get; }

    /// <summary>The mass lines alone (for an asteroid's report, which has no propulsion).</summary>
    public IReadOnlyList<Fact> MassFacts => Propulsion.Where(f => f.Label.Contains("mass", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>The relay group it flies in (its name), for a relay's report; null if it's in none.</summary>
    public string? RelayGroupName { get; init; }
    public bool HasRelayGroup => RelayGroupName is not null;

    /// <summary>The group's state ("· Completed") and why.</summary>
    public string? RelayGroupState { get; init; }
    public string? RelayGroupReason { get; init; }

    public RelayCommand? OpenRelayGroupCommand { get; init; }
    public IReadOnlyList<ResourceRow> Resources { get; }
    public bool HasResources => Resources.Count > 0;
    public IReadOnlyList<EngineRow> Engines { get; }
    public bool HasEngineRows => Engines.Count > 0;
    public IReadOnlyList<string> Notes { get; }
    public bool HasNotes => Notes.Count > 0;
    public IReadOnlyList<Fact> Status { get; }
    /// <summary>
    /// The parts that say what it can do (docs/VESSELS.md "Equipment"): science, antennas, power, crew, docking, mining. The
    /// whole parts list is the design's business (Engineering).
    /// </summary>
    public IReadOnlyList<EquipmentRow> Equipment { get; }
    public bool HasEquipment => Equipment.Count > 0;

    // ---- Signal home (docs/VESSELS.md "Signal home") ----

    public SignalHome? Signal { get; init; }
    public int SignalLevel { get; init; } = 3;
    public bool HasSignal => Signal is not null;

    /// <summary>One line: does it reach home, and if not, does a relay carry it.</summary>
    public string SignalVerdict => Signal switch
    {
        null => "",
        { Span: null } => "Leaving this body: no steady answer until it's in orbit somewhere.",
        { Always: true } s => $"Reaches home all the time: signal {s.WorstStrength:0%} at its farthest.",
        { Sometimes: true } s => "Reaches home only when its orbit brings it close enough." + RelayLine(s.Relay),
        var s => "Out of reach of home on its own." + RelayLine(s.Relay),
    };

    public bool SignalOk => Signal is { Always: true } || Signal?.Relay is { Always: true };

    private static string RelayLine(RelayRoute? relay) => relay switch
    {
        null => " No relay in the save covers it.",
        { Always: true } r => $" Through {r.Relay} it's in touch all the time (weakest link {r.WorstStrength:0%} at its farthest).",
        var r => $" Through {r.Relay} it's in touch part of the time.",
    };

    public IReadOnlyList<Fact> SignalFacts => Signal is not { } s ? [] :
    [
        new("Range home", $"{Units.Scaled(s.RangeM)}  (√ its {Units.Scaled(s.PowerM)} × tracking station level {SignalLevel}, {Units.Scaled(s.StationM)})"),
        new("From home", s.Span is { } d ? $"{Units.Scaled(d.Nearest)} to {Units.Scaled(d.Farthest)}" : "leaving"),
        .. s.Relay is { } r
            ? new Fact[]
            {
                new($"To {r.Relay}", $"{Units.Scaled(r.ToRelay.Nearest)} to {Units.Scaled(r.ToRelay.Farthest)}, range {Units.Scaled(r.ToRelayM)}"),
                new($"{r.Relay} home", $"{Units.Scaled(r.RelayToHome.Nearest)} to {Units.Scaled(r.RelayToHome.Farthest)}, range {Units.Scaled(r.RelayHomeM)}"),
            }
            : [],
    ];

    // ---- Power through the night (docs/VESSELS.md "Power through the night") ----

    public VesselPower? Power { get; init; }
    public bool HasPower => Power is { Core.UsedEcS: > 0 } || Power is { All.UsedEcS: > 0 } || Power?.Transmitter is not null;
    public bool PowerOk => Power is { CoreCoverage: >= 0.999 };

    public string PowerVerdict => Power is not { } p ? "" :
        p.CoreCoverage >= 0.999
            ? !p.HasSecondary ? "Core power all the time."
            : p.AllCoverage >= 0.999 ? "Power all the time, for its core and its lab or mining."
            : $"Core power all the time. Its lab or mining only {p.AllCoverage:0%} of the time: let them wait for daylight."
            : $"Core power only {p.CoreCoverage:0%} of the time: it loses control when the batteries run flat.";

    public IReadOnlyList<Fact> PowerFacts => Power is not { } p ? [] :
    [
        new("Where", p.Situation.NightS > 0
            ? $"{p.Situation.Where}: night up to {Units.Duration(p.Situation.NightS)}, day {Units.Duration(p.Situation.DayS)}"
            : $"{p.Situation.Where}: in sunlight all the time"),
        new("Makes", $"{p.Core.MadeInSunEcS:0.##} EC/s in sunlight · {p.Core.MadeInDarkEcS:0.##} EC/s in the dark"),
        new("Core", $"{p.Core.UsedEcS:0.###} EC/s  (probe cores and pods) · powered {p.CoreCoverage:0%} of the time"),
        .. p.HasSecondary
            ? new Fact[] { new("Secondary", $"+{p.All.UsedEcS - p.Core.UsedEcS:0.###} EC/s  ({Secondary(p)}) · powered {p.AllCoverage:0%} of the time") }
            : [],
        .. p.Transmitter is { } t
            ? new Fact[]
            {
                new("Transmitting", $"{t.EcPerSecond:0.#} EC/s while sending ({t.Title}) · " +
                    (p.SendsOnSunlight ? "the panels keep up in sunlight · " : "more than the panels make · ") +
                    $"full batteries send for {Units.Duration(p.SendingS ?? 0)} in the dark"),
            }
            : [],
        new("Batteries", p.Core.BatteryNeededEc > 0
            ? $"{p.Core.BatteryEc:#,0} EC; the core needs {p.Core.BatteryNeededEc:#,0} EC for the night"
            : $"{p.Core.BatteryEc:#,0} EC"),
    ];

    private static string Secondary(VesselPower p) => string.Join(", ", p.All.Lines
        .Where(l => !l.Makes && l.IsOn && l.Kind is nameof(PowerKind.Lab) or nameof(PowerKind.Converter) or nameof(PowerKind.Drill))
        .Select(l => l.Count == 1 ? l.Title : $"{l.Count} × {l.Title}").Distinct());

    private static IReadOnlyList<EquipmentRow> EquipmentRows(VesselEquipment e)
    {
        static string List(IReadOnlyList<EquipmentItem> items) =>
            string.Join(", ", items.Select(i => i.Count == 1 ? i.Title : $"{i.Count} × {i.Title}"));
        var rows = new List<EquipmentRow>();
        if (e.Science.Count > 0)
            rows.Add(new("Science", List(e.Science), $"{e.Science.Sum(i => i.Count)} part{(e.Science.Sum(i => i.Count) == 1 ? "" : "s")}"));
        if (e.Antennas.Count > 0)
            rows.Add(new("Comms", List(e.Antennas), e.RelayPower > 0
                ? $"relays · {Units.Scaled(e.AntennaPower)} rating{(e.RelayPower < e.AntennaPower ? $" ({Units.Scaled(e.RelayPower)} as a relay)" : "")}"
                : $"no relay · {Units.Scaled(e.AntennaPower)} rating"));
        else if (e.InternalOnly)
            rows.Add(new("Comms", "Only its command part's own antenna", $"{Units.Scaled(e.AntennaPower)} rating"));
        var makes = new List<string>();
        if (e.SolarEcPerSecond > 0) makes.Add($"{e.SolarEcPerSecond:0.##} EC/s solar");
        if (e.GeneratorEcPerSecond > 0) makes.Add($"{e.GeneratorEcPerSecond:0.##} EC/s RTG");
        if (e.FuelCellEcPerSecond > 0) makes.Add($"{e.FuelCellEcPerSecond:0.##} EC/s fuel cells");
        if (e.Power.Count > 0 || e.BatteryEc > 0)
            rows.Add(new("Power", e.Power.Count > 0 ? List(e.Power) : "Batteries only",
                string.Join(" · ", makes.Append($"stores {e.BatteryEc:#,0} EC"))));
        if (e.Command.Count > 0)
            rows.Add(new("Command & crew", List(e.Command), e.Seats > 0 ? $"{e.Seats} seat{(e.Seats == 1 ? "" : "s")}" : "uncrewed"));
        if (e.Docking.Count > 0)
            rows.Add(new("Docking", List(e.Docking), $"{e.Docking.Sum(i => i.Count)} port{(e.Docking.Sum(i => i.Count) == 1 ? "" : "s")}"));
        if (e.Mining.Count > 0)
            rows.Add(new("Mining & ISRU", List(e.Mining), ""));
        return rows;
    }

    public IReadOnlyList<VesselFlightRow> Flights { get; }
    public bool HasFlights => Flights.Count > 0;
    public string FlightsTitle => Flights.Count == 0 ? "Flight log" : $"Flight log ({Flights.Count})";

    /// <summary>Opens a flight in the Flight log and Flight report (set by the Vessels pane).</summary>
    public RelayCommand<VesselFlightRow>? OpenLogCommand { get; init; }

    /// <summary>Writes up a mission this craft is flying (set by the Vessels pane; null for debris and flags).</summary>
    public RelayCommand? MakeMissionCommand { get; init; }
    public bool CanMakeMission => MakeMissionCommand is not null;

    /// <summary>A file name for the report as an image: the vessel's name with anything Windows won't take left out.</summary>
    public string ReportFileName =>
        string.Concat(Title.Split(System.IO.Path.GetInvalidFileNameChars())).Trim() is { Length: > 0 } name ? $"{name} report.png" : "Vessel report.png";

    /// <summary>A mission time in its two largest units ("3y 41d", "12d 4h", "2h 05m").</summary>
    internal static string ShortDuration(double seconds)
    {
        const double minute = 60, hour = 3600;
        double day = GameCalendar.Kerbin.SecondsPerDay, year = GameCalendar.Kerbin.SecondsPerYear;
        if (seconds >= year) return $"{Math.Floor(seconds / year):0}y {Math.Floor(seconds % year / day):0}d";
        if (seconds >= day) return $"{Math.Floor(seconds / day):0}d {Math.Floor(seconds % day / hour):0}h";
        if (seconds >= hour) return $"{Math.Floor(seconds / hour):0}h {Math.Floor(seconds % hour / minute):00}m";
        return $"{Math.Floor(seconds / minute):0}m {Math.Floor(seconds % minute):00}s";
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}

/// <summary>One line of a vessel report's Equipment: what kind, its parts, and the figure that matters (rating, EC/s, seats).</summary>
public sealed record EquipmentRow(string Label, string Parts, string Figure);

/// <summary>A landing pad part unfolded at a base, on the base's report page: its name (opens its own page), where it is, and its state.</summary>
public sealed record BuiltPadRow(string Name, string Location, string Note, RelayCommand OpenCommand);

/// <summary>Tanks of one kind on a ship's report page, ticked when their fuel is cargo.</summary>
public sealed class CargoTankRow : ObservableObject
{
    private static readonly (string Name, string Text)[] Fuels = [("LiquidFuel", "liquid fuel"), ("Oxidizer", "oxidizer"), ("MonoPropellant", "mono")];
    private readonly SavedVessel _vessel;
    private readonly VesselProfiles _profiles;
    private readonly List<string> _parts;

    private CargoTankRow(SavedVessel vessel, VesselProfiles profiles, List<string> parts, string name, string holds) =>
        (_vessel, _profiles, _parts, Name, Holds) = (vessel, profiles, parts, name, holds);

    /// <summary>A row for each kind of tank: parts of one name holding the same fuels.</summary>
    public static IReadOnlyList<CargoTankRow> Of(SavedVessel vessel, PartCatalog catalog, VesselProfiles profiles) =>
        vessel.Parts.Where(p => p.PersistentId.Length > 0 && p.Resources.Any(IsFuel))
            .GroupBy(p => (p.Name, Holds: string.Join(',', p.Resources.Where(IsFuel).Select(r => r.Name).Order(StringComparer.Ordinal))))
            .Select(g => new CargoTankRow(vessel, profiles, g.Select(p => p.PersistentId).ToList(),
                (g.Count() > 1 ? $"{g.Count()} × " : "") + (catalog.Part(g.Key.Name)?.Title ?? g.Key.Name),
                string.Join(" · ", Fuels.Select(f => (f.Text, All: g.SelectMany(p => p.Resources).Where(r => r.Name == f.Name).ToList())).Where(f => f.All.Count > 0)
                    .Select(f => $"{f.All.Sum(r => r.Amount):N0} / {f.All.Sum(r => r.MaxAmount):N0} {f.Text}"))))
            .ToList();

    private static bool IsFuel(PartResource r) => r.MaxAmount > 0 && Fuels.Any(f => f.Name == r.Name);

    public string Name { get; }

    /// <summary>"1,065 / 2,138 liquid fuel · 571 / 2,612 oxidizer".</summary>
    public string Holds { get; }

    public bool IsCargo
    {
        get => _parts.All(_profiles.CargoTanksOf(_vessel).Contains);
        set
        {
            if (value == IsCargo) return;
            var rest = _profiles.CargoTanksOf(_vessel).Where(id => !_parts.Contains(id));
            _profiles.SetCargoTanks(_vessel, (value ? rest.Concat(_parts) : rest).ToList());
            OnPropertyChanged();
        }
    }
}

/// <summary>One landing pad on a base's report page: its name and where it is, stored as soon as they read.</summary>
public sealed class LandingPadRow : ObservableObject
{
    private readonly VesselDetailViewModel _owner;
    private string _name, _latText, _lonText;
    private string? _problem;

    internal LandingPadRow(VesselDetailViewModel owner, LandingSpot spot)
    {
        _owner = owner;
        Spot = spot;
        _name = spot.Name;
        _latText = spot.LatitudeDeg.ToString("0.####", System.Globalization.CultureInfo.CurrentCulture);
        _lonText = spot.LongitudeDeg.ToString("0.####", System.Globalization.CultureInfo.CurrentCulture);
        RemoveCommand = new RelayCommand(() => _owner.RemovePad(this));
    }

    /// <summary>The pad as last stored.</summary>
    public LandingSpot? Spot { get; private set; }

    public string Name { get => _name; set { if (SetProperty(ref _name, value ?? "")) Store(); } }
    public string LatText { get => _latText; set { if (SetProperty(ref _latText, value ?? "")) Store(); } }
    public string LonText { get => _lonText; set { if (SetProperty(ref _lonText, value ?? "")) Store(); } }

    public RelayCommand RemoveCommand { get; }

    /// <summary>How far it is from the base, or why it isn't stored.</summary>
    public string Note => _problem ?? (Spot is { } s && _owner.DistanceFromBase(s) is { } m ? $"{m:#,0} m from the base" : "");

    private void Store()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        if (string.IsNullOrWhiteSpace(_name)
            || !double.TryParse(_latText.Trim().TrimEnd('°'), System.Globalization.NumberStyles.Float, culture, out var lat) || Math.Abs(lat) > 90
            || !double.TryParse(_lonText.Trim().TrimEnd('°'), System.Globalization.NumberStyles.Float, culture, out var lon) || Math.Abs(lon) > 180)
        {
            _problem = "Not saved: a name, a latitude (−90 to 90, north +) and a longitude (−180 to 180, east +)";
            OnPropertyChanged(nameof(Note));
            return;
        }
        _problem = null;
        Spot = new LandingSpot(_name.Trim(), lat, lon);
        _owner.StorePads();
        OnPropertyChanged(nameof(Note));
    }
}
