using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Tests;

/// <summary>Where to go next for science: extras kept apart, landing spots, worlds and the mission made (docs/SCIENCE.md).</summary>
public sealed class ScienceTripTests
{
    private static readonly ScienceExperimentDef Sample = new("surfaceSample", "Surface Sample", 30, 40, 1, 3, 3, false, false);
    private static readonly ScienceExperimentDef MunStone = new("ROCScience_MunStone", "Mun Stone Scan", 30, 30, 1, 1, 0, false, false);
    private static readonly ScienceExperimentDef Baobab = new("ROCScience_KerbinBaobabTree", "Baobab Tree Scan", 30, 30, 1, 1, 0, false, false);
    private static readonly ScienceExperimentDef Ejecta = new("ROCScience_DunaEjectaOnIke", "Duna Ejecta Scan", 30, 30, 1, 1, 0, false, false);
    private static readonly ScienceExperimentDef Seismic = new("deployedSeismicSensor", "Seismic Sensor", 40, 40, 1, 1, 0, false, false);

    private static ScienceBody Body(string name, bool ocean = false, params string[] biomes) =>
        new(name, 4, 0, 0, 0, 3, 2, false, ocean, true, 0, 60_000, biomes, []);

    private static readonly ScienceBody Mun = Body("Mun", false, "North", "South", "Done");
    private static readonly ScienceCatalog Catalog = new([Sample, MunStone, Baobab, Ejecta, Seismic], new Dictionary<string, IReadOnlyList<string>>(),
        [Mun, Body("Kerbin"), Body("Duna"), Body("Ike")], DateTime.UnixEpoch);

    private static readonly Dictionary<string, IReadOnlyList<CarriedScience>> None = [];

    private static Dictionary<string, SavedScienceSubject> Finished(string body, params string[] biomes) =>
        biomes.Select(b => $"surfaceSample@{body}SrfLanded{b}").ToDictionary(id => id, id => new SavedScienceSubject(id, 160, 160, 4));

    private static ScienceGapTable Table(ScienceBody body, Dictionary<string, SavedScienceSubject>? subjects = null) =>
        ScienceGaps.Table(body, Catalog.Experiments, subjects ?? [], None);

    /// <summary>A 1° map whose biome comes from its latitude and longitude.</summary>
    private static ScienceBiomeMap Map(string body, double radius, IReadOnlyList<string> names, Func<double, double, int> biome)
    {
        int rows = SurfaceBake.GridRows(1), columns = SurfaceBake.GridColumns(1);
        var cells = Enumerable.Range(0, rows * columns)
            .Select(i => (short)biome(SurfaceBake.RowLatitude(1, i / columns), SurfaceBake.ColumnLongitude(1, i % columns))).ToArray();
        return new ScienceBiomeMap(body, 1, radius, 138_984, 0, cells, names, DateTime.UnixEpoch);
    }

    [Fact]
    public void Surface_features_and_deployed_equipment_are_never_in_a_places_total()
    {
        var table = Table(Mun);
        Assert.DoesNotContain(table.Rows, r => r.Biome == ScienceGapTable.AnywhereRow);
        Assert.Equal(120, table.Rows[0].Cell(ScienceSituation.SrfLanded)!.NextRun, 6);
    }

    [Fact]
    public void Surface_features_belong_to_their_own_world_by_name_until_the_game_says_where()
    {
        IEnumerable<string> At(ScienceCatalog c, string body) => ScienceExtras.At(c, c.Body(body)!, new Dictionary<string, SavedScienceSubject>(), None)
            .Where(x => x.IsSurfaceFeature).Select(x => x.Entry.Title);
        Assert.Equal(["Mun Stone Scan"], At(Catalog, "Mun"));
        Assert.Equal(["Baobab Tree Scan"], At(Catalog, "Kerbin"));
        Assert.Equal(["Duna Ejecta Scan"], At(Catalog, "Ike"));
        Assert.Empty(At(Catalog, "Duna"));

        var told = Catalog with { SurfaceFeatures = [new("ROCScience_MunStone", "Mun", ["North"])] };
        var stone = Assert.Single(ScienceExtras.At(told, Mun, new Dictionary<string, SavedScienceSubject>(), None), x => x.IsSurfaceFeature);
        Assert.Equal(["North"], stone.Biomes);
        Assert.Empty(At(told, "Kerbin"));
    }

    [Fact]
    public void The_reader_takes_the_add_ons_surface_features()
    {
        var catalog = ScienceCatalogReader.Parse([], [], [], DateTime.UnixEpoch, ["ROCScience_MunStone\tMun\tMidlands|East Crater"]);
        Assert.Equal(["Midlands", "East Crater"], Assert.Single(catalog.SurfaceFeatures).Biomes);
    }

    [Fact]
    public void The_best_spot_has_a_second_unfinished_biome_next_door_and_is_inside_its_own()
    {
        // North above the equator, South below; everything east of 0° is done.
        var map = Map("Mun", 200_000, Mun.Biomes, (lat, lon) => lon >= 0 ? 2 : lat > 0 ? 0 : 1);
        var spots = ScienceSpots.Best(map, Mun, null, Table(Mun, Finished("Mun", "Done")), null, null);
        var best = Assert.Single(spots); // North + South is the same trip as South + North
        Assert.Equal(240, best.Total, 6);
        Assert.InRange(Math.Abs(best.LatitudeDeg), 1, 2.9);
        Assert.InRange(best.LongitudeDeg, -179, -2);
        Assert.Equal(best.Biome, map.BiomeAt(best.LatitudeDeg + 1, best.LongitudeDeg));
        Assert.Equal(best.Biome, map.BiomeAt(best.LatitudeDeg - 1, best.LongitudeDeg));
        Assert.True(best.NextDistanceM <= 10_500);
    }

    [Fact]
    public void Open_water_is_not_a_landing_spot()
    {
        var sea = Body("Mun", ocean: true, "Water", "Land");
        var map = Map("Mun", 200_000, sea.Biomes, (lat, _) => lat < 0 ? 0 : 1);
        var spot = Assert.Single(ScienceSpots.Best(map, sea, null, Table(sea), null, null));
        Assert.Equal("Land", spot.Biome);
        Assert.Null(spot.NextBiome);
    }

    [Fact]
    public void Between_equal_spots_gentle_ground_wins()
    {
        // One biome; the bake is a steep ramp northward everywhere but a flat patch near 30° N, 40° E.
        var one = Body("Mun", false, "Plain");
        var map = Map("Mun", 200_000, one.Biomes, (_, _) => 0);
        int rows = SurfaceBake.GridRows(1), columns = SurfaceBake.GridColumns(1);
        var heights = Enumerable.Range(0, rows * columns).Select(i =>
        {
            double lat = SurfaceBake.RowLatitude(1, i / columns), lon = SurfaceBake.ColumnLongitude(1, i % columns);
            return Math.Abs(lat - 30) <= 2 && Math.Abs(lon - 40) <= 2 ? 0f : (i / columns) * 2_000f;
        }).ToArray();
        var bake = new SurfaceBake("Mun", 1, 0, 138_984, 200_000, 6.5138e10, DateTime.UnixEpoch, heights, [], [], []);
        var spot = Assert.Single(ScienceSpots.Best(map, one, null, Table(one), null, bake));
        Assert.True(spot.SlopeDeg <= ScienceSpots.SteepDeg);
        Assert.InRange(spot.LatitudeDeg, 28, 32);
    }

    [Fact]
    public void Landing_away_from_the_orbits_plane_costs_the_tilt()
    {
        // The Mun from 14 km: v = √(6.5138e10 / 214,000) = 551.7 m/s; tilting 0° → 31° is 2v·sin 15.5° = 294.9 m/s.
        var mun = new CelestialBody { Name = "Mun", EquatorialRadiusM = 200_000, Mu = 6.5138398e10, RotationPeriodS = 138_984 };
        var equator = ScienceSpots.LandingDv(mun, 0, 0, new(14_000, 0), null);
        var north = ScienceSpots.LandingDv(mun, 30, 0, new(14_000, 0), null);
        var polar = ScienceSpots.LandingDv(mun, 30, 0, new(14_000, 90), null);
        Assert.InRange(equator, 500, 800);
        Assert.InRange(north - equator, 280, 310);
        Assert.InRange(polar - equator, -20, 30);
    }

    private static readonly DeltaVMap Dv = new(
    [
        new() { Id = 1, Key = "kerbin.surface", BodyName = "Kerbin", Kind = "Surface", Label = "Surface" },
        new() { Id = 2, Key = "kerbin.lo", ParentId = 1, BodyName = "Kerbin", Kind = "LowOrbit", Label = "Low orbit", DvFromParent = 3400, AerobrakeUp = true },
        new() { Id = 3, Key = "mun.lo", ParentId = 2, BodyName = "Mun", Kind = "LowOrbit", Label = "Low orbit", DvFromParent = 1170 },
        new() { Id = 4, Key = "mun.surface", ParentId = 3, BodyName = "Mun", Kind = "Surface", Label = "Surface", DvFromParent = 580 },
    ]);

    [Fact]
    public void Worlds_show_whats_left_and_the_way_there_and_back()
    {
        var save = KspSaveReader.Parse("GAME\n{\n\tTitle = Test\n\tMode = SCIENCE_SANDBOX\n\tFLIGHTSTATE\n\t{\n\t\tUT = 1\n\t}\n}\n");
        var catalog = Catalog with { Bodies = [Mun, Body("Duna", false, "Plain")] };
        var worlds = ScienceTrips.Worlds(catalog, [Sample], save, new Dictionary<string, double>(), ScienceCounting.Recovered, Dv, "kerbin.lo");
        Assert.Equal(["Mun", "Duna"], worlds.Select(w => w.BodyName)); // the same in one landing: the one on the map first
        var mun = worlds[0];
        Assert.Equal(120, mun.BestLanding, 6);
        Assert.Equal(360, mun.AllLandings, 6);
        Assert.Equal(1750, mun.ThereDv);
        Assert.Equal(1750, mun.HomeDv); // into Kerbin's air for nothing
    }

    [Fact]
    public void The_mission_lands_at_the_spot_and_comes_home_with_the_results()
    {
        var spot = new ScienceSpot("North", 2, -40, 120, "South", 120, 7_000, null, 600);
        var target = new LandingTarget("North science", "Science", 2, -40);
        var (_, mission, _) = ScienceTrips.Mission("Mun", spot, target, null, "kerbin.surface", "kerbin.surface", bringHome: true);
        Assert.Equal(["kerbin.surface", "mun.surface", "kerbin.surface"], mission.Stops.Select(s => s.NodeKey));
        Assert.Equal(target, mission.Stops[1].Landing!.Target);

        var bodies = new[] { "Kerbin", "Mun" }.ToDictionary(n => n, n => new CelestialBody { Name = n, EquatorialRadiusM = 200_000, Mu = 6.5138e10 });
        var (_, steps) = MissionFlights.Steps(mission, Dv, bodies, _ => null);
        Assert.Contains(steps, s => s.Kind == MissionStepKind.Land && s.Landing?.Target == target);

        var sent = ScienceTrips.Mission("Mun", spot, target, null, "kerbin.lo", "kerbin.surface", bringHome: false).Definition;
        Assert.Equal(["kerbin.lo", "mun.surface"], sent.Stops.Select(s => s.NodeKey));
    }
}
