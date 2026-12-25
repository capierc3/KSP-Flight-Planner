using System.Globalization;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core.Ksp;

/// <summary>A vessel's orbit exactly as KSP stores it (ORBIT node). Angles in degrees except the mean anomaly.</summary>
public sealed record SavedOrbit(
    double SemiMajorAxisM,
    double Eccentricity,
    double InclinationDeg,
    double LanDeg,
    double ArgumentOfPeriapsisDeg,
    double MeanAnomalyRad,
    double EpochUt,
    int ReferenceBodyIndex,
    string? BodyIdent)
{
    /// <summary>
    /// The body's name: from IDENT ("Squad/Kerbin" → "Kerbin"; KSP calls Kerbol "Sun"), or from the stock body
    /// index when the save has no IDENT.
    /// </summary>
    public string? BodyName
    {
        get
        {
            var name = BodyIdent is { Length: > 0 } ident ? ident[(ident.LastIndexOf('/') + 1)..]
                : ReferenceBodyIndex >= 0 && ReferenceBodyIndex < StockBodyOrder.Length ? StockBodyOrder[ReferenceBodyIndex] : null;
            return name == "Sun" ? "Kerbol" : name;
        }
    }

    /// <summary>The same orbit as the planner's elements (epoch = EPH).</summary>
    public OrbitalElements ToElements() =>
        new(SemiMajorAxisM, Eccentricity, InclinationDeg, LanDeg, ArgumentOfPeriapsisDeg, MeanAnomalyRad, EpochUt);

    /// <summary>A closed orbit the planner can fly from or to (escaping and NaN orbits aren't).</summary>
    public bool IsClosed => double.IsFinite(SemiMajorAxisM) && SemiMajorAxisM > 0 && Eccentricity is >= 0 and < 1;

    /// <summary>A path the planner can follow: a closed orbit, or a hyperbola (escaping, or passing a moon).</summary>
    public bool IsPath => IsClosed || double.IsFinite(SemiMajorAxisM) && SemiMajorAxisM < 0 && Eccentricity > 1 && double.IsFinite(Eccentricity);

    /// <summary>KSP's flightGlobalsIndex for the stock system (the REF value).</summary>
    public static readonly string[] StockBodyOrder =
        ["Kerbol", "Kerbin", "Mun", "Minmus", "Moho", "Eve", "Duna", "Ike", "Jool", "Laythe", "Vall", "Bop", "Tylo", "Gilly", "Pol", "Dres", "Eeloo"];
}

/// <summary>One VESSEL from a save: a ship, station, probe, debris, asteroid, flag…</summary>
/// <param name="Id">KSP's vessel GUID (pid); stays the same for the vessel's whole life.</param>
/// <param name="Type">Ship, Station, Probe, Lander, Relay, Debris, SpaceObject, Flag…</param>
/// <param name="Situation">ORBITING, LANDED, SPLASHED, PRELAUNCH, FLYING, SUB_ORBITAL, ESCAPING, DOCKED.</param>
public sealed record SavedVessel(string Id, string Name, string Type, string Situation, SavedOrbit? Orbit)
{
    public bool IsOrbiting => Situation == "ORBITING";

    /// <summary>KSP's persistent id for the vessel (persistentId), what the game's add-on and relay groups know it by.</summary>
    public string PersistentId { get; init; } = "";

    /// <summary>An asteroid's or comet's DISCOVERY node: what the player knows of it and until when (docs/ASTEROIDS.md); null for craft.</summary>
    public SavedDiscovery? Discovery { get; init; }

    /// <summary>KSP has loaded it at least once (its part carries ModuleAsteroid): its part mass is real, not the 150 t placeholder.</summary>
    public bool AsteroidLoaded { get; init; }

    /// <summary>A loaded asteroid's ore, as a share of its mass (ModuleAsteroidResource abundance); null until loaded.</summary>
    public double? OreAbundance { get; init; }

    /// <summary>Every part as it is now: what's left in its tanks, engine settings, who is aboard.</summary>
    public IReadOnlyList<SavedPart> Parts { get; init; } = [];

    /// <summary>Game time of launch (lct).</summary>
    public double LaunchUt { get; init; }

    /// <summary>Mission elapsed time in seconds (met).</summary>
    public double MissionTimeS { get; init; }

    /// <summary>Where a landed or splashed vessel stands (lat, lon in degrees; alt = height above the datum). NaN in flight.</summary>
    public double LatitudeDeg { get; init; } = double.NaN;
    public double LongitudeDeg { get; init; } = double.NaN;
    public double AltitudeM { get; init; } = double.NaN;

    public IEnumerable<string> Crew => Parts.SelectMany(p => p.Crew);

    /// <summary>The landing pad it is, unfolded; null for any other craft.</summary>
    public SavedLandingPad? LandingPad => Parts.Select(p => p.LandingPad).FirstOrDefault(p => p is not null);

    /// <summary>
    /// The names of the vessels docked together into this one, as its docking ports remember them: each port keeps the name
    /// of the vessel it came with, and KSP gives that name back on undocking. Includes this vessel's own name from before
    /// it docked. Empty when nothing is docked.
    /// </summary>
    public IReadOnlySet<string> DockedNames { get; init; } = new HashSet<string>();

    /// <summary>Which of <see cref="Parts"/> is the root (VESSEL root); the others hang from it by <see cref="SavedPart.ParentIndex"/>.</summary>
    public int RootIndex { get; init; }

    /// <summary>
    /// For a craft split off a docked stack (<see cref="DockedCraft"/>): the save id of the stack it's docked in. Null for a
    /// vessel as the save has it.
    /// </summary>
    public string? DockedInId { get; init; }

    /// <summary>Science data aboard that hasn't been recovered or sent home (ScienceData nodes in its parts' modules).</summary>
    public IReadOnlyList<CarriedScience> CarriedScience { get; init; } = [];
}

/// <summary>
/// A vessel as its docking port remembers it from before it docked (DOCKEDVESSEL): KSP gives the name and type back on
/// undocking. <paramref name="RootUid"/> is that vessel's root part.
/// </summary>
public sealed record DockedVesselInfo(string Name, string Type, string RootUid);

/// <summary>A docking port on a part: its state ("Ready", "Docked (docker)", "Docked (dockee)"…), the port it's docked to, and the vessel it came with.</summary>
public sealed record SavedDockingPort(string State, string DockedToUid, DockedVesselInfo? CameWith)
{
    public bool IsDocked => State.StartsWith("Docked", StringComparison.Ordinal) && DockedToUid is { Length: > 0 } and not "0";
}

/// <summary>
/// A linked end of a KAS hose on a part: the part at the other end and, on the end with the reel, the vessels it joined
/// (persistedSrcVesselInfo its own side's, persistedTgtVesselInfo the other's).
/// </summary>
public sealed record SavedHose(string LinkedToUid, DockedVesselInfo? OwnVessel, DockedVesselInfo? OtherVessel);

/// <summary>
/// An unfolded landing pad (docs/LANDING-PAD.md): its number, the middle of its deck, and the deck's top above the datum.
/// </summary>
public sealed record SavedLandingPad(int Number, double LatitudeDeg, double LongitudeDeg, double DeckHeightM)
{
    /// <summary>The deck's radius, and its thickness (the add-on's PadGround): the part's own height is the deck's middle.</summary>
    public const double RadiusM = 8, ThicknessM = 0.3;

    /// <summary>The persistent id of the base it's joined to, as the pad stored it; "" for none.</summary>
    public string BaseId { get; init; } = "";
}

/// <summary>A part of a vessel in the save. <see cref="Name"/> matches <see cref="KspPart.Name"/> in the part catalog.</summary>
/// <param name="MassT">The part's dry mass in tonnes, as the save records it.</param>
public sealed record SavedPart(string Name, double MassT, IReadOnlyList<PartResource> Resources, IReadOnlyList<SavedEngineState> Engines,
    IReadOnlyList<string> Crew)
{
    /// <summary>Multi-mode engines (e.g. RAPIER): whether the first mode is running; null for other parts.</summary>
    public bool? RunningPrimaryMode { get; init; }

    /// <summary>KSP's id for the part (uid), unique in the save.</summary>
    public string Uid { get; init; } = "";

    /// <summary>The part it's attached to (an index into the vessel's parts); the root's is its own index.</summary>
    public int ParentIndex { get; init; }

    /// <summary>A command part: a crew pod or probe core (ModuleCommand).</summary>
    public bool IsCommand { get; init; }

    /// <summary>The part's docking ports (usually none, or one).</summary>
    public IReadOnlyList<SavedDockingPort> DockingPorts { get; init; } = [];

    /// <summary>The part's linked KAS hose ends (usually none).</summary>
    public IReadOnlyList<SavedHose> Hoses { get; init; } = [];

    /// <summary>The part is a landing pad, unfolded (the add-on's ModuleFoldingLandingPad); null for anything else.</summary>
    public SavedLandingPad? LandingPad { get; init; }

    /// <summary>
    /// For a docking port: which route craft the planner's add-on lets dock there (ModuleTrafficPort access: Any,
    /// CrewSupplies, Tankers, Closed); null without the add-on's module.
    /// </summary>
    public string? TrafficAccess { get; init; }

    /// <summary>The port's name in the game (ModuleTrafficPort portName, set by the planner); "" when it has none.</summary>
    public string TrafficPortName { get; init; } = "";

    /// <summary>The names of the part's modules (ModuleCommand, ModuleOrbitalSurveyor…), in the save's order.</summary>
    public IReadOnlyList<string> ModuleNames { get; init; } = [];
    /// <summary>Where the part sits in the vessel, from its root part (position, m), in the vessel's own axes.</summary>
    public System.Numerics.Vector3 Position { get; init; }

    /// <summary>KSP's persistent id for the part (persistentId), what the game's add-on finds a part by.</summary>
    public string PersistentId { get; init; } = "";

    /// <summary>The part's rotation in the vessel (rotation): x, y, z, w.</summary>
    public System.Numerics.Quaternion Rotation { get; init; } = System.Numerics.Quaternion.Identity;

    /// <summary>Stack nodes with a part on them (attN): the node's name and the other part's <see cref="Uid"/>.</summary>
    public IReadOnlyList<PartLink> StackLinks { get; init; } = [];
}

/// <summary>An engine module's settings in the save, in the same order as the part's engines in the catalog.</summary>
/// <param name="ThrustPercent">The thrust limiter (0–100).</param>
public sealed record SavedEngineState(double ThrustPercent, bool IsIgnited, bool IsShutdown, bool IsFlameout);

/// <summary>What the planner reads from a save file (persistent.sfs).</summary>
/// <param name="Ut">Game time when the file was written, in seconds since Year 1, Day 1.</param>
public sealed record KspSave(string Title, string Mode, double Ut, IReadOnlyList<SavedVessel> Vessels)
{
    /// <summary>
    /// The relay spacing jobs Traffic Control keeps in the save (the planner's add-on, TrafficScenario SPACING_JOB): as
    /// current as KSP's last save. docs/RELAY-KEEPING.md "Flying it and locking".
    /// </summary>
    public IReadOnlyList<RelaySpacingJob> SpacingJobs { get; init; } = [];

    /// <summary>
    /// The ticks in the game's Refueler that differ from the type rule, by docked vessel's name: true for a craft of its own
    /// (unticked there), false for a station tank (RefuelerScenario's STATIONMARK nodes).
    /// </summary>
    public IReadOnlyDictionary<string, bool> RefuelerCraft { get; init; } = new Dictionary<string, bool>();

    /// <summary>Waypoints the player placed (KerbNet or the map), from the ScenarioCustomWaypoints scenario.</summary>
    public IReadOnlyList<SavedWaypoint> Waypoints { get; init; } = [];

    /// <summary>What's been researched; null in sandbox, where every part can be used.</summary>
    public SavedResearch? Research { get; init; }

    /// <summary>The game's CommNet settings (difficulty options); stock defaults when the save doesn't say.</summary>
    public SavedCommNet CommNet { get; init; } = SavedCommNet.Default;

    /// <summary>Every kerbal's trait (Pilot, Engineer, Scientist, Tourist…) by name, from the ROSTER.</summary>
    public IReadOnlyDictionary<string, string> CrewTraits { get; init; } = new Dictionary<string, string>();

    /// <summary>The roster's kerbals (crew and tourists, the dead and missing too; applicants left out), from the ROSTER.</summary>
    public IReadOnlyList<SavedKerbal> Roster { get; init; } = [];

    /// <summary>Bodies whose orbital survey is done (the ore overlay is on), by name. ResourceScenario › PLANET_SCAN_DATA.</summary>
    public IReadOnlySet<string> ScannedBodies { get; init; } = new HashSet<string>();

    /// <summary>Biomes analysed from the ground, as (body, biome) with the biome as KSP stores it. ResourceScenario › BIOME_LOCK_DATA.</summary>
    public IReadOnlySet<(string Body, string Biome)> AnalysedBiomes { get; init; } = new HashSet<(string, string)>();

    /// <summary>The kerbal is an engineer.</summary>
    /// <summary>R&amp;D's science subjects by id: what each has earned of its cap (empty in sandbox).</summary>
    public IReadOnlyDictionary<string, SavedScienceSubject> ScienceSubjects { get; init; } = new Dictionary<string, SavedScienceSubject>();

    /// <summary>Survey Engineers on duty and the craft each can watch, as the add-on last saved them (RolesScenario › WORKER).</summary>
    public IReadOnlyList<SurveyWorker> SurveyWorkers { get; init; } = [];

    /// <summary>Finished bodies' survey reports, written or being written (RolesScenario › REPORT).</summary>
    public IReadOnlyList<SurveyReportJob> SurveyReportJobs { get; init; } = [];

    /// <summary>Anomalies a craft has visited (RolesScenario › VISIT).</summary>
    public IReadOnlyList<AnomalyVisit> AnomalyVisits { get; init; } = [];

    /// <summary>The crew roles' survey rules from the difficulty settings (PARAMETERS › RolesSettings).</summary>
    public RolesRules Roles { get; init; } = RolesRules.Default;

    public bool IsEngineer(string kerbal) => CrewTraits.TryGetValue(kerbal, out var trait) && trait == "Engineer";
}

/// <summary>
/// A kerbal on the save's roster: KSP's trait, type (Crew, Tourist), state (Available, Assigned, Dead, Missing), whether a
/// founding member, gender, courage and stupidity (0–1, NaN when missing) and badass.
/// </summary>
public sealed record SavedKerbal(string Name, string Trait, string Type, string State, bool Veteran, string Gender, double Courage, double Stupidity, bool Badass);

/// <summary>
/// CommNet as the save has it: the tracking station's level and the difficulty modifiers on antenna range and on the
/// tracking station's power (docs/ROCKETS-AND-MISSIONS.md, “Antenna range and signal (CommNet planner)”).
/// </summary>
/// <param name="TrackingStationLevel">1 to 3. Career saves record it; sandbox and science saves have every building upgraded.</param>
public sealed record SavedCommNet(bool Enabled, int TrackingStationLevel, double RangeModifier, double DsnModifier)
{
    public static readonly SavedCommNet Default = new(true, 3, 1, 1);
}

/// <summary>A custom waypoint: a named spot on a body (degrees, north and east positive).</summary>
/// <summary>
/// An asteroid's or comet's DISCOVERY node. <paramref name="State"/> is KSP's DiscoveryLevels flags: 1 presence, 4 name,
/// 8 orbit (state vectors), 16 appearance (its size); 29 = all four (tracked), −1 owned. Its signal lasts
/// <paramref name="LifetimeS"/> from <paramref name="LastObservedUt"/>, out of <paramref name="ReferenceLifetimeS"/> at full
/// strength. <paramref name="Size"/>: 0–8, class A–I.
/// </summary>
public sealed record SavedDiscovery(int State, double LastObservedUt, double LifetimeS, double ReferenceLifetimeS, int Size);

public sealed record SavedWaypoint(string Name, string BodyName, double LatitudeDeg, double LongitudeDeg);

/// <summary>A save folder under the KSP install (saves/&lt;name&gt;/persistent.sfs).</summary>
public sealed record KspSaveFolder(string Name, string Title, string PersistentPath, DateTime LastWriteTime)
{
    public override string ToString() => Title == Name ? Name : $"{Name} — {Title}";
}

public static class KspSaveReader
{
    public const string PersistentFileName = "persistent.sfs";

    /// <summary>Built-in folders under saves/ that aren't the player's games.</summary>
    private static readonly string[] NotGames = ["scenarios", "training"];

    /// <summary>The KSP folder is right if it has a saves folder; returns why not, or null.</summary>
    public static string? CheckInstallFolder(string? installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath)) return "Choose the folder Kerbal Space Program is installed in.";
        if (!Directory.Exists(installPath)) return "That folder doesn't exist.";
        if (!Directory.Exists(Path.Combine(installPath, "saves")))
            return "No \"saves\" folder here — choose the folder that contains KSP_x64.exe.";
        return null;
    }

    /// <summary>The player's saves (folders with a persistent.sfs), most recently played first.</summary>
    public static IReadOnlyList<KspSaveFolder> FindSaves(string installPath)
    {
        var savesDir = Path.Combine(installPath, "saves");
        if (!Directory.Exists(savesDir)) return [];
        var list = new List<KspSaveFolder>();
        foreach (var dir in Directory.EnumerateDirectories(savesDir))
        {
            var name = Path.GetFileName(dir);
            var file = Path.Combine(dir, PersistentFileName);
            if (NotGames.Contains(name, StringComparer.OrdinalIgnoreCase) || !File.Exists(file)) continue;
            list.Add(new KspSaveFolder(name, ReadTitle(file) ?? name, file, File.GetLastWriteTime(file)));
        }
        return list.OrderByDescending(s => s.LastWriteTime).ToList();
    }

    public static string PersistentPath(string installPath, string saveName) =>
        Path.Combine(installPath, "saves", saveName, PersistentFileName);

    /// <summary>
    /// Reads a save, sharing the file with KSP (which may be writing it). Retries briefly while it's locked;
    /// throws IOException if it stays locked.
    /// </summary>
    public static KspSave Read(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return Parse(reader.ReadToEnd());
            }
            catch (IOException) when (attempt < 5 && File.Exists(path))
            {
                Thread.Sleep(300);
            }
        }
    }

    private static IReadOnlyDictionary<string, bool> ReadRefuelerCraft(ConfigNode game)
    {
        var marks = new Dictionary<string, bool>();
        foreach (var mark in game.GetNodes("SCENARIO").Where(n => n.GetValue("name") == "RefuelerScenario").SelectMany(n => n.GetNodes("STATIONMARK")))
            if (mark.GetValue("vessel") is { Length: > 0 } name && bool.TryParse(mark.GetValue("station"), out var station)) marks[name] = !station;
        return marks;
    }

    private static IReadOnlyList<RelaySpacingJob> ReadSpacingJobs(ConfigNode game) =>
        game.GetNodes("SCENARIO").Where(n => n.GetValue("name") == "TrafficScenario").SelectMany(n => n.GetNodes("SPACING_JOB"))
            .Select(j =>
            {
                var members = j.GetNodes("MEMBER").Select(m => new RelaySpacingMember(m.GetValue("vesselId") ?? "", m.GetValue("name") ?? "",
                    m.GetValue("state") ?? "", m.GetValue("note") ?? "")).ToList();
                return new RelaySpacingJob(j.GetValue("id") ?? "", j.GetValue("name") ?? "", j.GetValue("body") ?? "", j.GetValue("controller") ?? "",
                    RelaySpacingJob.StateOf(members), Number(j.GetValue("startedUt")), members);
            })
            .Where(j => j.Id.Length > 0).ToList();

    public static KspSave Parse(string text)
    {
        var game = ConfigNode.Parse(text).GetNode("GAME") ?? throw new FormatException("Not a KSP save: no GAME section.");
        var flight = game.GetNode("FLIGHTSTATE");
        var title = game.GetValue("Title") ?? "";
        var vessels = flight?.GetNodes("VESSEL").Select(ReadVessel).ToList() ?? [];
        var waypoints = game.GetNodes("SCENARIO").Where(n => n.GetValue("name") == "ScenarioCustomWaypoints")
            .SelectMany(n => n.GetNodes("WAYPOINT"))
            .Select(w => new SavedWaypoint(w.GetValue("name") ?? "Waypoint", w.GetValue("celestialName") ?? "",
                Number(w.GetValue("latitude")), Number(w.GetValue("longitude"))))
            .Where(w => w.BodyName.Length > 0 && double.IsFinite(w.LatitudeDeg) && double.IsFinite(w.LongitudeDeg))
            .ToList();
        var mode = game.GetValue("Mode") ?? "";
        var rdNode = mode == "SANDBOX" ? null : game.GetNodes("SCENARIO").FirstOrDefault(n => n.GetValue("name") == "ResearchAndDevelopment");
        var research = rdNode is null ? null : ReadResearch(rdNode);
        var resources = game.GetNodes("SCENARIO").FirstOrDefault(n => n.GetValue("name") == "ResourceScenario")?.GetNode("RESOURCE_SETTINGS");
        string? BodyById(string? id) => int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)
            && i >= 0 && i < SavedOrbit.StockBodyOrder.Length ? SavedOrbit.StockBodyOrder[i] : null;
        var roles = RolesReader.FromSave(game.GetNodes("SCENARIO").FirstOrDefault(n => n.GetValue("name") == "RolesScenario"));
        return new KspSave(title, mode, Number(flight?.GetValue("UT")), vessels)
        {
            Waypoints = waypoints, Research = research, CommNet = ReadCommNet(game),
            SpacingJobs = ReadSpacingJobs(game),
            RefuelerCraft = ReadRefuelerCraft(game),
            SurveyWorkers = roles.Workers, SurveyReportJobs = roles.Reports, AnomalyVisits = roles.Visits,
            Roles = RolesReader.Rules(game.GetNode("PARAMETERS")?.GetNode("RolesSettings")),
            ScienceSubjects = (rdNode?.GetNodes("Science") ?? [])
                .Select(n => new SavedScienceSubject(n.GetValue("id") ?? "", Number(n.GetValue("sci")), Number(n.GetValue("cap")), Number(n.GetValue("sbv"))))
                .Where(x => x.Id.Length > 0 && double.IsFinite(x.Cap))
                .Select(x => double.IsFinite(x.Science) ? x : x with { Science = 0 })
                .GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First()),
            CrewTraits = (game.GetNode("ROSTER")?.GetNodes("KERBAL") ?? [])
                .Select(k => (Name: k.GetValue("name"), Trait: k.GetValue("trait")))
                .Where(k => k is { Name.Length: > 0, Trait: not null })
                .GroupBy(k => k.Name!).ToDictionary(g => g.Key, g => g.First().Trait!),
            Roster = (game.GetNode("ROSTER")?.GetNodes("KERBAL") ?? [])
                .Select(k => new SavedKerbal(k.GetValue("name") ?? "", k.GetValue("trait") ?? "", k.GetValue("type") ?? "Crew", k.GetValue("state") ?? "Available",
                    k.GetValue("veteran") == "True", k.GetValue("gender") ?? "", Number(k.GetValue("brave")), Number(k.GetValue("dumb")), k.GetValue("badS") == "True"))
                .Where(k => k.Name.Length > 0 && k.Type is "Crew" or "Tourist")
                .GroupBy(k => k.Name).Select(g => g.First()).ToList(),
            ScannedBodies = (resources?.GetNodes("PLANET_SCAN_DATA") ?? [])
                .Select(n => BodyById(n.GetValue("PlanetId"))).OfType<string>().ToHashSet(),
            AnalysedBiomes = (resources?.GetNodes("BIOME_LOCK_DATA") ?? [])
                .Select(n => (Body: BodyById(n.GetValue("PlanetId")), Biome: n.GetValue("BiomeName")))
                .Where(b => b.Body is not null && b.Biome is { Length: > 0 })
                .Select(b => (b.Body!, b.Biome!)).ToHashSet(),
        };
    }

    private static SavedCommNet ReadCommNet(ConfigNode game)
    {
        var parameters = game.GetNode("PARAMETERS");
        var settings = parameters?.GetNode("CommNetParams");
        // The facility's level is stored from 0 to 1 (level 1, 2, 3 → 0, 0.5, 1); only career saves have it.
        var station = game.GetNodes("SCENARIO").FirstOrDefault(n => n.GetValue("name") == "ScenarioUpgradeableFacilities")
            ?.GetNode("SpaceCenter/TrackingStation")?.GetValue("lvl");
        var level = station is null ? 3 : Math.Clamp((int)Math.Round(Number(station) * 2) + 1, 1, 3);
        return new SavedCommNet(
            !string.Equals(parameters?.GetNode("DIFFICULTY")?.GetValue("EnableCommNet"), "False", StringComparison.OrdinalIgnoreCase),
            level,
            settings?.GetValue("rangeModifier") is { } range ? Number(range) : 1,
            settings?.GetValue("DSNModifier") is { } dsn ? Number(dsn) : 1);
    }

    /// <summary>Researched tech nodes (state Available) and the parts each lists as usable.</summary>
    private static SavedResearch ReadResearch(ConfigNode rd)
    {
        var researched = rd.GetNodes("Tech").Where(t => t.GetValue("state") == "Available").ToList();
        return new SavedResearch(Number(rd.GetValue("sci")),
            researched.Select(t => t.GetValue("id")).OfType<string>().ToHashSet(),
            researched.SelectMany(t => t.Values.Where(v => v.Key == "part").Select(v => PartCatalog.NormalizeName(v.Value))).ToHashSet());
    }

    private static SavedVessel ReadVessel(ConfigNode v)
    {
        var o = v.GetNode("ORBIT");
        var orbit = o is null ? null : new SavedOrbit(
            Number(o.GetValue("SMA")), Number(o.GetValue("ECC")), Number(o.GetValue("INC")), Number(o.GetValue("LAN")),
            Number(o.GetValue("LPE")), Number(o.GetValue("MNA")), Number(o.GetValue("EPH")),
            int.TryParse(o.GetValue("REF"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ? index : -1,
            o.GetValue("IDENT"));
        var parts = WithStackLinks(v.GetNodes("PART").ToList());
        return new SavedVessel(v.GetValue("pid") ?? v.GetValue("persistentId") ?? "", v.GetValue("name") ?? "(unnamed)",
            v.GetValue("type") ?? "", v.GetValue("sit") ?? "", orbit)
        {
            PersistentId = v.GetValue("persistentId") ?? "",
            Discovery = v.GetNode("DISCOVERY") is { } d
                ? new SavedDiscovery(
                    int.TryParse(d.GetValue("state"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var state) ? state : 0,
                    Number(d.GetValue("lastObservedTime")), Number(d.GetValue("lifetime")), Number(d.GetValue("refTime")),
                    int.TryParse(d.GetValue("size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) ? size : -1)
                : null,
            AsteroidLoaded = v.GetNodes("PART").SelectMany(p => p.GetNodes("MODULE")).Any(m => m.GetValue("name") is "ModuleAsteroid" or "ModuleComet"),
            OreAbundance = v.GetNodes("PART").SelectMany(p => p.GetNodes("MODULE"))
                .Where(m => m.GetValue("name") == "ModuleAsteroidResource" && m.GetValue("resourceName") == "Ore")
                .Select(m => m.GetValue("abundance") is { } a ? Number(a) : double.NaN).Where(double.IsFinite).Cast<double?>().FirstOrDefault(),
            Parts = parts,
            DockedNames = v.GetNodes("PART").SelectMany(p => p.GetNodes("MODULE"))
                .Where(m => m.GetValue("name") == "ModuleDockingNode" && (m.GetValue("state") ?? "").StartsWith("Docked", StringComparison.Ordinal))
                .Select(m => m.GetNode("DOCKEDVESSEL")?.GetValue("vesselName"))
                .OfType<string>().Concat(DockedCraft.HoseNames(parts)).ToHashSet(),
            RootIndex = int.TryParse(v.GetValue("root"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var root) ? root : 0,
            LaunchUt = Number(v.GetValue("lct")),
            MissionTimeS = Number(v.GetValue("met")),
            LatitudeDeg = Number(v.GetValue("lat")),
            LongitudeDeg = Number(v.GetValue("lon")),
            AltitudeM = Number(v.GetValue("alt")),
            CarriedScience = v.GetNodes("PART").SelectMany(p => p.GetNodes("MODULE")).SelectMany(m => m.GetNodes("ScienceData"))
                .Select(d => new CarriedScience(d.GetValue("subjectID") ?? "", Number(d.GetValue("data")), d.GetValue("xmit") is { } x ? Number(x) : 1))
                .Where(c => c.SubjectId.Length > 0 && double.IsFinite(c.Data))
                .ToList(),
        };
    }

    /// <summary>"x,y,z" as a vector; zero when it isn't one.</summary>
    private static System.Numerics.Vector3 Vector(string? text)
    {
        var n = (text ?? "").Split(',');
        return n.Length == 3 ? new System.Numerics.Vector3((float)Number(n[0]), (float)Number(n[1]), (float)Number(n[2])) : System.Numerics.Vector3.Zero;
    }

    private static SavedPart ReadPart(ConfigNode p)
    {
        var modules = p.GetNodes("MODULE").ToList();
        var engines = modules.Where(m => m.GetValue("name") is "ModuleEngines" or "ModuleEnginesFX" or "ModuleEnginesRF")
            .Select(m => new SavedEngineState(
                m.GetValue("thrustPercentage") is { } limit ? Number(limit) : 100,
                Flag(m, "EngineIgnited"), Flag(m, "engineShutdown"), Flag(m, "flameout")))
            .ToList();
        var resources = p.GetNodes("RESOURCE")
            .Select(r => new PartResource(r.GetValue("name") ?? "", Number(r.GetValue("amount")), Number(r.GetValue("maxAmount"))))
            .Where(r => r.Name.Length > 0).ToList();
        var multiMode = modules.FirstOrDefault(m => m.GetValue("name") == "MultiModeEngine");
        return new SavedPart(p.GetValue("name") ?? "", Number(p.GetValue("mass")), resources, engines,
            p.Values.Where(v => v.Key == "crew").Select(v => v.Value).ToList())
        {
            RunningPrimaryMode = multiMode is null ? null : !bool.TryParse(multiMode.GetValue("runningPrimary"), out var primary) || primary,
            Uid = p.GetValue("uid") ?? "",
            ParentIndex = int.TryParse(p.GetValue("parent"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parent) ? parent : 0,
            IsCommand = modules.Any(m => m.GetValue("name") == "ModuleCommand"),
            Rotation = CraftReader.Rotation(p.GetValue("rotation")),
            PersistentId = p.GetValue("persistentId") ?? "",
            Position = Vector(p.GetValue("position")),
            DockingPorts = modules.Where(m => m.GetValue("name") == "ModuleDockingNode")
                .Select(m => new SavedDockingPort(m.GetValue("state") ?? "", m.GetValue("dockUId") ?? "",
                    m.GetNode("DOCKEDVESSEL") is { } d && d.GetValue("vesselName") is { } n
                        ? new DockedVesselInfo(n, d.GetValue("vesselType") ?? "", d.GetValue("rootUId") ?? "")
                        : null))
                .ToList(),
            Hoses = ReadHoses(modules),
            LandingPad = modules.FirstOrDefault(m => m.GetValue("name") == "ModuleFoldingLandingPad") is { } pad && Flag(pad, "unfolded")
                         && Number(pad.GetValue("padLat")) is var padLat && Number(pad.GetValue("padLon")) is var padLon && Number(pad.GetValue("padAlt")) is var padAlt
                         && double.IsFinite(padLat) && double.IsFinite(padLon) && double.IsFinite(padAlt)
                ? new SavedLandingPad(Number(pad.GetValue("padNumber")) is var n1 && double.IsFinite(n1) ? (int)Math.Round(n1) : 0, padLat, padLon, padAlt + SavedLandingPad.ThicknessM / 2)
                {
                    BaseId = pad.GetValue("baseId") is { Length: > 0 } home and not "0" ? home : "",
                }
                : null,
            ModuleNames = modules.Select(m => m.GetValue("name")).OfType<string>().ToList(),
            TrafficAccess = modules.FirstOrDefault(m => m.GetValue("name") == "ModuleTrafficPort") is { } traffic ? traffic.GetValue("access") ?? "Any" : null,
            TrafficPortName = modules.FirstOrDefault(m => m.GetValue("name") == "ModuleTrafficPort")?.GetValue("portName") ?? "",
        };
    }

    /// <summary>The KAS modules' links to other parts, with the joint module's record of the two vessels.</summary>
    private static List<SavedHose> ReadHoses(List<ConfigNode> modules)
    {
        var kas = modules.Where(m => m.GetValue("name")?.StartsWith("KAS", StringComparison.Ordinal) == true).ToList();
        if (kas.Count == 0) return [];
        DockedVesselInfo? Vessel(string node) => kas.Select(m => m.GetNode(node)).OfType<ConfigNode>()
            .Where(n => n.GetValue("vesselName") is { Length: > 0 })
            .Select(n => new DockedVesselInfo(n.GetValue("vesselName")!, n.GetValue("vesselType") ?? "", n.GetValue("rootUId") ?? "")).FirstOrDefault();
        return kas.Select(m => m.GetValue("persistedLinkPartId")).Where(id => id is { Length: > 0 } and not "0")
            .Select(id => new SavedHose(id!, Vessel("persistedSrcVesselInfo"), Vessel("persistedTgtVesselInfo"))).ToList();
    }

    /// <summary>The parts, each with its stack links: the save writes "attN = bottom, 1" (the other part's index; -1 empty).</summary>
    private static List<SavedPart> WithStackLinks(List<ConfigNode> nodes)
    {
        var parts = nodes.Select(ReadPart).ToList();
        for (var i = 0; i < parts.Count; i++)
        {
            var links = new List<PartLink>();
            foreach (var v in nodes[i].Values.Where(v => v.Key == "attN"))
            {
                var comma = v.Value.IndexOf(',');
                if (comma > 0 && int.TryParse(v.Value[(comma + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var other)
                    && other >= 0 && other < parts.Count && other != i)
                    links.Add(new PartLink(v.Value[..comma].Trim(), parts[other].Uid));
            }
            parts[i] = parts[i] with { StackLinks = links };
        }
        return parts;
    }

    private static bool Flag(ConfigNode node, string key) => bool.TryParse(node.GetValue(key), out var value) && value;

    /// <summary>KSP writes invariant-culture numbers; "NaN" for orbits of landed vessels.</summary>
    private static double Number(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;

    /// <summary>The save's title from the first lines of the file ("Title = Protogen (SCIENCE_SANDBOX)").</summary>
    private static string? ReadTitle(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            for (var i = 0; i < 20 && reader.ReadLine() is { } line; i++)
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("Title", StringComparison.Ordinal) && trimmed.IndexOf('=') is var eq and > 0)
                    return trimmed[(eq + 1)..].Trim();
            }
        }
        catch (IOException) { }
        return null;
    }
}
