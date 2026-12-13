using System.Windows.Media.Imaging;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;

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

        Title = vessel.Name;
        _saveName = saveName;
        KspType = VesselProfiles.KspType(vessel);
        // Docked: say so first; where the stack is still follows (the docked piece shares its orbit).
        var where = $"{VesselsViewModel.Situation(vessel.Situation)} {body}";
        if (dockedAt is not null) where = $"docked at {dockedAt}, {where}";
        Where = Capitalize(where);
        Subtitle = $"{KspType} · {where}";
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
        if (vessel.Orbit is { } o && bodyRadiusM is { } radius && vessel.Situation is "ORBITING" or "SUB_ORBITAL" or "ESCAPING" or "FLYING")
        {
            var pe = o.SemiMajorAxisM * (1 - o.Eccentricity);
            var ap = o.SemiMajorAxisM * (1 + o.Eccentricity);
            status.Add(o.Eccentricity < 1
                ? new("Periapsis × apoapsis", $"{Units.Km(pe - radius)} × {Units.Km(ap - radius)}")
                : new("Periapsis", $"{Units.Km(pe - radius)} (escaping)"));
            status.Add(new("Inclination", Units.Degrees(Math.Round(o.InclinationDeg, 2))));
            if (o.Eccentricity < 1)
            {
                status.Add(new("Eccentricity", $"{o.Eccentricity:0.0000}"));
                HasOrbitSketch = true;
                PeriapsisRadiusM = pe;
                ApoapsisRadiusM = ap;
                BodyRadiusM = radius;
                OrbitBody = body;
            }
        }
        if (!double.IsNaN(vessel.LatitudeDeg) && vessel.Situation is "LANDED" or "SPLASHED" or "PRELAUNCH")
            status.Add(new("Position", Units.LatLon(vessel.LatitudeDeg, vessel.LongitudeDeg)));
        if (vessel.LaunchUt > 0) status.Add(new("Launched", calendar.FormatDate(vessel.LaunchUt)));
        if (vessel.MissionTimeS > 0) status.Add(new("Mission time", calendar.FormatDuration(vessel.MissionTimeS)));
        status.Add(new("Crew", crew.Count == 0 ? "None (uncrewed)" : string.Join(", ", crew)));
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

        Parts = report.Parts.Select(p => new Fact(p.Title, $"× {p.Count}")).ToList();
        PartsTitle = $"Parts ({(stationOnly ?? vessel).Parts.Count})";

        var profile = profiles?.Of(vessel);
        _role = profile?.Role;
        _notes = profile?.Notes;
        RoleChoices = profiles is null ? [] : VesselProfiles.SuggestedRoles.Prepend(KspType).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (profiles?.ImageOf(vessel) is { } image)
        {
            _picture = CustomLocationEditorViewModel.Decode(image);
            _pictureName = profile?.ImageName;
        }
    }

    public SavedVessel Vessel { get; }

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
            if (SetProperty(ref _isSnapshot, value) && Station is not null) Station.IsSnapshot = value;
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
    public IReadOnlyList<Fact> Parts { get; }
    public string PartsTitle { get; }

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
