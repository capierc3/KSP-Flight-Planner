using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core.Ksp;

/// <summary>Something at a body that earns science but needs more than landing there (docs/SCIENCE.md "Extras").</summary>
/// <param name="Biomes">The biomes a surface feature stands in; empty when it isn't known, or it can be anywhere.</param>
public sealed record ScienceExtra(ScienceGapEntry Entry, bool IsSurfaceFeature, IReadOnlyList<string> Biomes);

/// <summary>
/// Science kept out of a place's total: surface features (found only on their own world, and only where one stands) and
/// experiments run by equipment deployed on the ground.
/// </summary>
public static class ScienceExtras
{
    /// <summary>A surface feature's experiment id is this and its type ("ROCScience_MunStone").</summary>
    public const string FeaturePrefix = "ROCScience_";

    /// <summary>The extras at a body that still earn something landed, most first.</summary>
    public static IReadOnlyList<ScienceExtra> At(ScienceCatalog catalog, ScienceBody body,
        IReadOnlyDictionary<string, SavedScienceSubject> subjects, IReadOnlyDictionary<string, IReadOnlyList<CarriedScience>> carried)
    {
        var list = new List<ScienceExtra>();
        foreach (var e in catalog.Experiments.Where(e => e.IsExtra && ScienceGaps.Available(e, body, ScienceSituation.SrfLanded)))
        {
            IReadOnlyList<string> biomes = [];
            if (e.IsSurfaceFeature)
            {
                if (catalog.SurfaceFeatures.Count > 0)
                {
                    var here = catalog.SurfaceFeatures.Where(f => f.ExperimentId == e.Id && f.BodyName == body.Name).ToList();
                    if (here.Count == 0) continue;
                    biomes = here.SelectMany(f => f.Biomes).Distinct().ToList();
                }
                else if (BodyByName(e.Id, catalog.Bodies) != body.Name) continue;
            }
            var entry = ScienceGaps.Entry(e, body, ScienceSituation.SrfLanded, null, subjects, carried);
            if (entry.NextRun >= 1) list.Add(new ScienceExtra(entry, e.IsSurfaceFeature, biomes));
        }
        return list.OrderByDescending(x => x.Entry.NextRun).ToList();
    }

    /// <summary>
    /// The body a surface feature belongs to going by its name, for catalogs without the game's own list: "MunStone" is
    /// the Mun's, and "DunaEjectaOnIke" is Ike's.
    /// </summary>
    public static string? BodyByName(string experimentId, IReadOnlyList<ScienceBody> bodies)
    {
        var type = experimentId.StartsWith(FeaturePrefix, StringComparison.Ordinal) ? experimentId[FeaturePrefix.Length..] : experimentId;
        return (bodies.FirstOrDefault(b => type.EndsWith("On" + b.Name, StringComparison.Ordinal))
                ?? bodies.Where(b => type.StartsWith(b.Name, StringComparison.Ordinal)).MaxBy(b => b.Name.Length))?.Name;
    }
}

/// <summary>The orbit landings are priced from: its height (the semi-major axis's) and inclination.</summary>
public sealed record ScienceOrbit(double AltitudeM, double InclinationDeg);

/// <summary>A spot to land at for science.</summary>
/// <param name="Value">What one run of everything earns in the spot's own biome, with what can be run anywhere on the ground.</param>
/// <param name="NextBiome">The most rewarding other biome close by; null when none there earns anything.</param>
/// <param name="NextDistanceM">How far the nearest grid point of <paramref name="NextBiome"/> is.</param>
/// <param name="SlopeDeg">How steep the ground is across the surface bake's grid; null without a bake.</param>
/// <param name="LandingDv">About what landing there takes from the orbit given; null without one.</param>
public sealed record ScienceSpot(string Biome, double LatitudeDeg, double LongitudeDeg, double Value,
    string? NextBiome, double NextValue, double NextDistanceM, double? SlopeDeg, double? LandingDv)
{
    /// <summary>Both biomes' science, if everything is run again at the second.</summary>
    public double Total => Value + NextValue;
}

/// <summary>Picks real spots to land at from the biome map (docs/SCIENCE.md "Where to land").</summary>
public static class ScienceSpots
{
    /// <summary>A second biome counts as next door within this distance…</summary>
    public const double NextDoorM = 10_000;

    /// <summary>…or within this many grid steps where the grid is coarser than that (a big body).</summary>
    public const int NextDoorSteps = 3;

    /// <summary>Spots whose science is within this factor of each other are told apart by how easy they are.</summary>
    private const double SameWorth = 1.05;

    /// <summary>Ground steeper than this (across the bake's grid) counts as hard to land on.</summary>
    public const double SteepDeg = 8;

    /// <summary>What one run of everything earns landed in each biome, with the <see cref="ScienceGapTable.AnywhereRow"/> apart.</summary>
    public static (IReadOnlyDictionary<string, double> Biomes, double Anywhere) LandedValues(ScienceGapTable table) =>
        (ScienceMapping.BiomeValues(table, ScienceSituation.SrfLanded),
            table.Rows.FirstOrDefault(r => r.Biome == ScienceGapTable.AnywhereRow)?.Cell(ScienceSituation.SrfLanded)?.NextRun ?? 0);

    /// <summary>The biome is open water, going by its name: nothing lands there (it splashes down).</summary>
    public static bool IsWater(string biome) =>
        new[] { "Water", "Sea", "Ocean", "Shallows", "Bay", "Lake" }.Any(w => biome.Split(' ').Contains(w, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// The best spot in each biome that earns at least <paramref name="paysAtLeast"/>, best first: most science with a
    /// second biome next door, then gentle ground, then the least Δv. The same two biomes aren't listed twice.
    /// </summary>
    public static IReadOnlyList<ScienceSpot> Best(ScienceBiomeMap map, ScienceBody body, CelestialBody? stock, ScienceGapTable table,
        ScienceOrbit? orbit, SurfaceBake? bake, double paysAtLeast = 1, int most = 10)
    {
        var (values, anywhere) = LandedValues(table);
        var best = new Dictionary<string, ScienceSpot>();
        for (var row = 1; row < map.Rows - 1; row++)
            for (var column = 0; column < map.Columns; column++)
            {
                var biome = map.BiomeOf(row * map.Columns + column);
                if (biome is null || !values.TryGetValue(biome, out var value) || value < paysAtLeast) continue;
                if (!IsInside(map, row, column, biome)) continue;
                var lat = SurfaceBake.RowLatitude(map.StepDeg, row);
                var lon = SurfaceBake.ColumnLongitude(map.StepDeg, column);
                if (body.HasOcean && IsWet(biome, lat, lon, bake)) continue;
                var spot = At(map, body, stock, values, anywhere, biome, lat, lon, orbit, bake);
                if (!best.TryGetValue(biome, out var other) || Compare(spot, other) < 0) best[biome] = spot;
            }

        var list = new List<ScienceSpot>();
        var pairs = new HashSet<(string, string)>();
        foreach (var spot in best.Values.Order(Comparer<ScienceSpot>.Create(Compare)))
        {
            var next = spot.NextBiome ?? "";
            var pair = string.CompareOrdinal(spot.Biome, next) < 0 ? (spot.Biome, next) : (next, spot.Biome);
            if (pairs.Add(pair)) list.Add(spot);
            if (list.Count == most) break;
        }
        return list;
    }

    /// <summary>The spot at a place picked by hand; null where the map has no biome.</summary>
    public static ScienceSpot? At(ScienceBiomeMap map, ScienceBody body, CelestialBody? stock, ScienceGapTable table,
        double latitudeDeg, double longitudeDeg, ScienceOrbit? orbit, SurfaceBake? bake)
    {
        if (map.BiomeAt(latitudeDeg, longitudeDeg) is not { } biome) return null;
        var (values, anywhere) = LandedValues(table);
        return At(map, body, stock, values, anywhere, biome, latitudeDeg, longitudeDeg, orbit, bake);
    }

    private static ScienceSpot At(ScienceBiomeMap map, ScienceBody body, CelestialBody? stock, IReadOnlyDictionary<string, double> values,
        double anywhere, string biome, double lat, double lon, ScienceOrbit? orbit, SurfaceBake? bake)
    {
        var (nextBiome, nextValue, distance) = NextDoor(map, body, values, biome, lat, lon, bake);
        return new ScienceSpot(biome, lat, lon, values.GetValueOrDefault(biome) + anywhere, nextBiome, nextValue, distance,
            bake is null ? null : Slope(bake, lat, lon),
            orbit is null || stock is null ? null : LandingDv(stock, lat, lon, orbit, bake));
    }

    /// <summary>Best first: science (near enough the same counts as equal), then not steep, then the Δv, then the equator.</summary>
    private static int Compare(ScienceSpot a, ScienceSpot b)
    {
        static int Worth(ScienceSpot s) => (int)Math.Round(Math.Log(Math.Max(1, s.Total)) / Math.Log(SameWorth));
        static bool Steep(ScienceSpot s) => s.SlopeDeg > SteepDeg;
        var c = Worth(b).CompareTo(Worth(a));
        if (c == 0) c = Steep(a).CompareTo(Steep(b));
        if (c == 0) c = Math.Round((a.LandingDv ?? 0) / 10).CompareTo(Math.Round((b.LandingDv ?? 0) / 10));
        if (c == 0) c = Math.Abs(a.LatitudeDeg).CompareTo(Math.Abs(b.LatitudeDeg));
        if (c == 0) c = a.NextDistanceM.CompareTo(b.NextDistanceM);
        return c != 0 ? c : a.LongitudeDeg.CompareTo(b.LongitudeDeg);
    }

    /// <summary>All the points around are the same biome, so a landing a little off is still in it.</summary>
    private static bool IsInside(ScienceBiomeMap map, int row, int column, string biome)
    {
        for (var dr = -1; dr <= 1; dr++)
            for (var dc = -1; dc <= 1; dc++)
                if (map.BiomeOf((row + dr) * map.Columns + (column + dc + map.Columns) % map.Columns) != biome) return false;
        return true;
    }

    private static bool IsWet(string biome, double lat, double lon, SurfaceBake? bake) =>
        bake?.HeightAt(lat, lon) is { } height ? height < 0 : IsWater(biome);

    private static (string? Biome, double Value, double DistanceM) NextDoor(ScienceBiomeMap map, ScienceBody body,
        IReadOnlyDictionary<string, double> values, string own, double lat, double lon, SurfaceBake? bake)
    {
        var step = map.RadiusM * map.StepDeg * Math.PI / 180;
        var reach = Math.Max(NextDoorM, NextDoorSteps * step);
        var rows = (int)Math.Ceiling(reach / step);
        var row = (int)Math.Round((lat + 90) / map.StepDeg);
        var column = (int)Math.Round((lon + 180) / map.StepDeg);
        // A degree of longitude is shorter away from the equator; near a pole the whole row is close.
        var columns = Math.Min(map.Columns / 2, (int)Math.Ceiling(rows / Math.Max(0.02, Math.Cos(lat * Math.PI / 180))));
        (string? Biome, double Value, double DistanceM) best = (null, 0, 0);
        for (var r = Math.Max(0, row - rows); r <= Math.Min(map.Rows - 1, row + rows); r++)
            for (var c = column - columns; c <= column + columns; c++)
            {
                var wrapped = (c % map.Columns + map.Columns) % map.Columns;
                var biome = map.BiomeOf(r * map.Columns + wrapped);
                if (biome is null || biome == own || !values.TryGetValue(biome, out var value) || value < 1 || value < best.Value) continue;
                double atLat = SurfaceBake.RowLatitude(map.StepDeg, r), atLon = SurfaceBake.ColumnLongitude(map.StepDeg, wrapped);
                var distance = Landing.SurfaceDistance(map.RadiusM, lat, lon, atLat, atLon);
                if (distance > reach || value == best.Value && distance >= best.DistanceM) continue;
                if (body.HasOcean && IsWet(biome, atLat, atLon, bake)) continue;
                best = (biome, value, distance);
            }
        return best;
    }

    /// <summary>How steep the ground is between the points one bake step north, south, east and west.</summary>
    public static double? Slope(SurfaceBake bake, double lat, double lon)
    {
        var step = bake.StepDeg;
        var metres = bake.RadiusM * step * Math.PI / 180;
        if (bake.HeightAt(Math.Min(90, lat + step), lon) is not { } north || bake.HeightAt(Math.Max(-90, lat - step), lon) is not { } south
            || bake.HeightAt(lat, lon + step) is not { } east || bake.HeightAt(lat, lon - step) is not { } west) return null;
        var across = Math.Max(0.02, Math.Cos(lat * Math.PI / 180));
        var rise = Math.Sqrt(Math.Pow((north - south) / (2 * metres), 2) + Math.Pow((east - west) / (2 * metres * across), 2));
        return Math.Atan(rise) * 180 / Math.PI;
    }

    /// <summary>
    /// About what landing there takes: a burn to tilt the orbit when it doesn't reach the latitude (2v·sin(Δi/2), as
    /// docs/MATH.md §2.3), then the deorbit and braking of §2.6. From here plans the real one.
    /// </summary>
    public static double LandingDv(CelestialBody body, double lat, double lon, ScienceOrbit orbit, SurfaceBake? bake)
    {
        var reach = orbit.InclinationDeg > 90 ? 180 - orbit.InclinationDeg : orbit.InclinationDeg;
        var needed = Math.Abs(lat);
        var tilted = reach < needed + LandingFlights.ReachMarginDeg && needed > LandingFlights.ReachMarginDeg;
        var flown = tilted ? Math.Min(90, needed + Landing.InclinationMarginDeg) : reach;
        var speed = OrbitMath.CircularVelocity(body.Mu, body.EquatorialRadiusM + orbit.AltitudeM);
        var tilt = tilted ? 2 * speed * Math.Sin((flown - reach) * Math.PI / 360) : 0;
        var ground = new LandingTarget("", "", lat, lon, bake?.HeightAt(lat, lon) ?? 0);
        var plan = Landing.Plan(body, orbit.AltitudeM, new LandingLeg(ground), orbit.InclinationDeg > 90 ? 180 - flown : flown);
        return tilt + plan.TotalDv;
    }
}

/// <summary>What a world still has for a landing, and how far it is.</summary>
/// <param name="BestLanding">What one run of everything earns in its best biome.</param>
/// <param name="AllLandings">The same summed over every biome.</param>
/// <param name="ThereDv">Δv from the start to its surface on the Δv map, aerobraking where it can; null when not on the map.</param>
/// <param name="HomeDv">Δv from its surface back to the home surface; null when not on the map.</param>
public sealed record ScienceWorld(string BodyName, double BestLanding, double AllLandings, double? ThereDv, double? HomeDv);

/// <summary>Where to take a ship next, and the mission that does it.</summary>
public static class ScienceTrips
{
    /// <summary>
    /// Every world with ground to stand on that still earns something there, most in one landing first; the nearer of two
    /// that earn about the same goes first.
    /// </summary>
    public static IReadOnlyList<ScienceWorld> Worlds(ScienceCatalog catalog, IReadOnlyList<ScienceExperimentDef> experiments, KspSave save,
        IReadOnlyDictionary<string, double> transmit, ScienceCounting counting, DeltaVMap? map, string? startKey)
    {
        var carried = ScienceGaps.Carried(save);
        var worlds = new List<ScienceWorld>();
        foreach (var body in catalog.Bodies.Where(b => b.HasSurface))
        {
            var (biomes, anywhere) = ScienceSpots.LandedValues(ScienceGaps.Table(body, experiments, save.ScienceSubjects, carried, transmit, counting));
            var dry = biomes.Where(b => !body.HasOcean || !ScienceSpots.IsWater(b.Key)).Select(b => b.Value).ToList();
            var best = dry.DefaultIfEmpty(0).Max() + anywhere;
            if (best < 1) continue;
            var surface = SurfaceKey(body.Name);
            worlds.Add(new ScienceWorld(body.Name, best, dry.Sum() + anywhere,
                startKey is null ? null : RouteDv(map, startKey, surface), map is null ? null : RouteDv(map, surface, map.Root.Key)));
        }
        return worlds.OrderByDescending(w => Math.Round(Math.Log(w.BestLanding) / Math.Log(1.05))).ThenBy(w => w.ThereDv ?? double.MaxValue).ToList();
    }

    public static string SurfaceKey(string body) => $"{body.ToLowerInvariant()}.surface";

    /// <summary>The Δv between two stops on the map, with aerobraking where it's possible; null when one isn't on it.</summary>
    public static double? RouteDv(DeltaVMap? map, string from, string to) =>
        map is not null && map.TryGet(from, out var a) && map.TryGet(to, out var b)
            ? map.Route(a, b).Sum(l => l.CanAerobrake ? l.AerobrakeDv : l.DeltaV)
            : null;

    /// <summary>The map stop a ship is at: its body's surface or low orbit. Without one, the home surface. Null when it isn't on the map.</summary>
    public static string? StartKey(SavedVessel? vessel, DeltaVMap map)
    {
        if (vessel is null) return map.Root.Key;
        if (vessel.Orbit?.BodyName is not { } at) return null;
        var landed = vessel.Situation is "LANDED" or "SPLASHED" or "PRELAUNCH";
        if (!landed && !vessel.Orbit.IsClosed) return null;
        var key = landed ? SurfaceKey(at) : $"{at.ToLowerInvariant()}.lo";
        return map.TryGet(key, out _) ? key : null;
    }

    /// <summary>
    /// A draft mission: from <paramref name="startKey"/> to the spot, with the experiments to run as its task, and back to
    /// the home surface when the results are brought home.
    /// </summary>
    public static (string Name, MissionDefinition Definition, MissionReport Report) Mission(string bodyName, ScienceSpot spot, LandingTarget target,
        SavedVessel? vessel, string startKey, string homeKey, bool bringHome)
    {
        var name = $"Science at {bodyName}'s {spot.Biome}";
        var science = $"about {Math.Round(spot.Value):N0} science {(bringHome ? "brought home" : "transmitted")}";
        var task = new StopEvent(StopEventKind.Task, MissionDefinition.FirstTag, Note: $"Run every experiment in {spot.Biome}: {science}");
        var stops = new List<MissionStop>
        {
            new(startKey),
            new(SurfaceKey(bodyName), $"Land at {target.Name}") { Landing = new LandingLeg(target), Events = [task] },
        };
        if (bringHome) stops.Add(new MissionStop(homeKey, "Recover the results"));
        var notes = $"{name}: {science}." + (spot.NextBiome is { } next
            ? $"\n\n{next} is next door, {spot.NextDistanceM / 1000:0.#} km away: about {Math.Round(spot.NextValue):N0} more if everything can be run again there." : "");
        return (name,
            new MissionDefinition(stops, [], [], Notes: notes + "\n\nMade from the Science pane.",
                Vessels: vessel is null ? null : [new MissionVessel(MissionDefinition.FirstTag, vessel.Name, SaveVesselId: vessel.Id)]),
            new MissionReport
            {
                Type = bringHome ? MissionType.SampleReturn : MissionType.Lander,
                Purpose = $"Collect the science left in {bodyName}'s {spot.Biome}.",
                Objectives = [new($"Land in {spot.Biome}"), new(bringHome ? "Bring the results home" : "Transmit the results")],
                SuccessCriteria = $"{char.ToUpperInvariant(science[0])}{science[1..]}.",
            });
    }
}
