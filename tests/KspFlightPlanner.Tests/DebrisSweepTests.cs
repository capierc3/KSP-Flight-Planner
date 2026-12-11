using System.Diagnostics;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;
using Xunit.Abstractions;

namespace KspFlightPlanner.Tests;

public sealed class DebrisSweepTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly CelestialBody _kerbin;
    private readonly PartCatalog _catalog = PartCatalogReader.Parse(VesselAnalysisTests.Cache);

    public DebrisSweepTests(ITestOutputHelper output)
    {
        _output = output;
        var db = new PlannerDatabase(_path);
        db.Initialize();
        var repo = new BodyRepository(db);
        _kerbin = repo.GetBodies(repo.GetSystems()[0].Id).Single(b => b.Name == "Kerbin");
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    private OrbitalElements Orbit(double altitudeM, double inclinationDeg = 0, double lanDeg = 0, double meanAnomalyDeg = 0, double e = 0) =>
        new(_kerbin.EquatorialRadiusM + altitudeM, e, inclinationDeg, lanDeg, 0, meanAnomalyDeg * Math.PI / 180, 0);

    [Fact]
    public void Kerbin_sweep_heights_follow_the_users_method()
    {
        Assert.Equal(22_000, DebrisSweep.DeorbitPeriapsisAltitudeM(_kerbin)); // 20–25 km
        Assert.Equal(75_000, DebrisSweep.ClimbPeriapsisAltitudeM(_kerbin)); // stable, over the 70 km air
    }

    [Theory]
    [InlineData(90_000, 0, 0, 120_000, 3, 40)]
    [InlineData(80_000, 0, 0, 80_000, 8, 200)]
    [InlineData(100_000, 5, 30, 150_000, 1, 90)]
    public void The_plane_change_floor_is_never_more_than_the_planned_meeting(double alt, double inc, double lan, double targetAlt, double targetInc, double targetMa)
    {
        var chaser = Orbit(alt, inc, lan);
        var target = new RendezvousTarget("Debris", Orbit(targetAlt, targetInc, lan + 20, targetMa));
        var floor = DebrisSweep.PlaneChangeFloor(chaser, target.Orbit, _kerbin.Mu);
        var leg = Rendezvous.PlanLeg(_kerbin, chaser, target, 0);
        _output.WriteLine($"floor {floor:0.0} m/s, planned {leg.TotalDv:0.0} m/s");
        Assert.True(floor > 0);
        Assert.True(floor <= leg.TotalDv + 1e-6);
    }

    [Fact]
    public void Nearest_checks_every_piece_and_rules_out_the_far_planes_without_planning_them()
    {
        var chaser = Orbit(90_000);
        // 44 pieces like the user's: most in low equatorial orbits, a few in very different planes.
        var rng = new Random(7);
        var debris = Enumerable.Range(0, 44).Select(i =>
        {
            var far = i % 9 == 0;
            var orbit = Orbit(75_000 + rng.Next(0, 150_000), far ? 40 + rng.Next(0, 50) : rng.NextDouble() * 4, rng.Next(0, 360), rng.Next(0, 360),
                rng.NextDouble() * 0.01);
            return ($"vessel:{i}", new RendezvousTarget($"Debris {i}", orbit));
        }).ToList();

        var clock = Stopwatch.StartNew();
        var search = DebrisSweep.Nearest(_kerbin, chaser, debris, 1_000);
        _output.WriteLine($"{search.Checked} checked, {search.Planned} planned, {search.RuledOut} ruled out, {search.Unreachable} unreachable, in {clock.ElapsedMilliseconds} ms");
        foreach (var p in search.Picks)
            _output.WriteLine($"{p.Label}: {p.Candidate.Target.Name} {p.Candidate.DeltaV:0} m/s, meets in {(p.Candidate.ArrivalUt - 1_000) / 3600:0.0} h");

        Assert.Equal(44, search.Checked);
        Assert.Equal(44, search.Planned + search.RuledOut + debris.Count(d => Kepler.PeriapsisRadius(d.Item2.Orbit) < Rendezvous.LowestPassRadiusM(_kerbin)));
        Assert.True(search.RuledOut > 0);
        Assert.NotEmpty(search.Picks);
        // None of the far planes (40°+, over 1,500 m/s to reach) wins.
        Assert.All(search.Picks, p => Assert.True(Rendezvous.RelativeInclinationDeg(chaser, p.Candidate.Target.Orbit, _kerbin.Mu) < 10));
        var balanced = search.Picks.First(p => p.Label.StartsWith("Balanced"));
        var cheapest = search.Picks.First(p => p.Label.Contains("heapest"));
        Assert.True(cheapest.Candidate.DeltaV <= balanced.Candidate.DeltaV + 1e-9);
    }

    [Fact]
    public void Balanced_takes_a_dearer_piece_that_meets_much_sooner()
    {
        var chaser = Orbit(100_000);
        // Just behind on almost the same orbit: cheap, but it only drifts closer slowly. Further round on a lower orbit: dearer, sooner.
        var near = new RendezvousTarget("Same orbit", Orbit(101_000, 0, 0, -4));
        var low = new RendezvousTarget("Lower", Orbit(80_000, 0, 0, 30));
        var nearWays = DebrisSweep.Ways(_kerbin, Orbit(100_000), "a", near, 0);
        var lowWays = DebrisSweep.Ways(_kerbin, Orbit(100_000), "b", low, 0);
        var picks = DebrisSweep.Picks([.. nearWays, .. lowWays], 0, DebrisSweep.DefaultMsPerHour);
        foreach (var w in nearWays.Concat(lowWays))
            _output.WriteLine($"{w.Target.Name}: {w.DeltaV:0.0} m/s, {w.ArrivalUt / 3600:0.0} h, score {w.Score(0, DebrisSweep.DefaultMsPerHour):0}");
        var balanced = picks[0].Candidate;
        Assert.StartsWith("Balanced", picks[0].Label);
        // Whatever wins, it's the lowest Δv + 5 m/s an hour of all the ways.
        Assert.Equal(nearWays.Concat(lowWays).Min(w => w.Score(0, 5)), balanced.Score(0, 5), 6);
        Assert.Equal(nearWays.Concat(lowWays).Min(w => w.DeltaV), picks.First(p => p.Label.Contains("heapest")).Candidate.DeltaV, 6);
    }

    [Fact]
    public void The_climb_back_raises_the_periapsis_to_75_km_after_letting_go()
    {
        var debris = Orbit(110_000, 1);
        var deorbit = Rendezvous.Deorbit(_kerbin, debris, 5_000, 22_000);
        var after = Rendezvous.OrbitAfter(deorbit, debris, _kerbin.Mu);
        Assert.Equal(22_000, Kepler.PeriapsisRadius(after) - _kerbin.EquatorialRadiusM, 1);

        var climb = DebrisSweep.ClimbBack(_kerbin, after, deorbit.Ut + DebrisSweep.ReleaseS, 75_000);
        var back = Rendezvous.OrbitAfter(climb, after, _kerbin.Mu);
        Assert.Equal(75_000, Kepler.PeriapsisRadius(back) - _kerbin.EquatorialRadiusM, 1);
        Assert.Equal(ManeuverKind.ClimbBack, climb.Kind);
        Assert.True(climb.Burn.Prograde > 0);
        Assert.Equal(0, climb.Burn.Normal, 6);
        // A little under the deorbit burn itself: it only climbs to 75 km, not back to 110 km.
        _output.WriteLine($"deorbit {deorbit.DeltaV:0.0} m/s, climb back {climb.DeltaV:0.0} m/s");
        Assert.InRange(climb.DeltaV, 0.5 * deorbit.DeltaV, deorbit.DeltaV);
    }

    [Fact]
    public void Debris_met_below_75_km_climbs_back_to_just_under_where_it_lets_go()
    {
        // A 72 km orbit: no burn there can lift the periapsis to 75 km, so it climbs to half a km under the release height.
        var debris = Orbit(72_000, 0);
        var deorbit = Rendezvous.Deorbit(_kerbin, debris, 5_000, 22_000);
        var after = Rendezvous.OrbitAfter(deorbit, debris, _kerbin.Mu);
        var ut = deorbit.Ut + DebrisSweep.ReleaseS;
        var release = Kepler.StateAt(after, _kerbin.Mu, ut).Position.Length;

        var climb = DebrisSweep.ClimbBack(_kerbin, after, ut, 75_000);
        var back = Rendezvous.OrbitAfter(climb, after, _kerbin.Mu);
        Assert.Equal(release - DebrisSweep.ClimbBelowReleaseM, Kepler.PeriapsisRadius(back), 1);
        Assert.True(Kepler.PeriapsisRadius(back) >= Rendezvous.LowestPassRadiusM(_kerbin));
    }

    [Fact]
    public void A_sweep_plan_lets_go_and_climbs_back_after_the_deorbit()
    {
        var request = new RendezvousRequest(_kerbin, [new RendezvousTarget("Debris", Orbit(120_000, 0.5, 10, 90))], 0, 600,
            new RendezvousTarget("Space Sweeper", Orbit(90_000)), DeorbitPeriapsisAltitudeM: 22_000)
        {
            ClimbPeriapsisAltitudeM = 75_000,
        };
        var plan = Rendezvous.Plan(request);
        Assert.NotNull(plan.Deorbit);
        Assert.NotNull(plan.Climb);
        Assert.Equal(plan.Deorbit!.Ut + DebrisSweep.ReleaseS, plan.Climb!.Ut, 6);
        Assert.Equal(75_000, plan.Climb.PeriapsisAltitudeM, 1);
        var burns = RendezvousFlights.Burns(plan);
        Assert.Equal("Let go and climb back", burns[^1].Title);
        Assert.Equal(plan.Legs.Sum(l => l.TotalDv) + plan.Deorbit.DeltaV + plan.Climb.DeltaV, plan.OrbitalDv, 6);
    }

    /// <summary>An Ant on an FL-T50: the sweeper, its tank <paramref name="share"/> full.</summary>
    private static SavedVessel Sweeper(double share) => new("pid-s", "Space Sweeper", "Ship", "ORBITING", null)
    {
        Parts =
        [
            new SavedPart("microEngine_v2", 0.02, [], [new SavedEngineState(100, false, false, false)], []),
            new SavedPart("miniFuelTank", 0.025, [new PartResource("LiquidFuel", 18 * share, 18), new PartResource("Oxidizer", 22 * share, 22)], [], []),
        ],
    };

    /// <summary>A spent stage: an FL-T50 with <paramref name="lf"/>/<paramref name="ox"/> left, with or without its Ant.</summary>
    private static SavedVessel Stage(double lf, double ox, bool engine) => new("pid-d", "Debris", "Debris", "ORBITING", null)
    {
        Parts =
        [
            .. engine ? new[] { new SavedPart("microEngine_v2", 0.02, [], [new SavedEngineState(100, false, false, false)], []) } : [],
            new SavedPart("miniFuelTank", 0.025, [new PartResource("LiquidFuel", lf, 18), new PartResource("Oxidizer", ox, 22)], [], []),
        ],
    };

    [Fact]
    public void A_tank_without_an_engine_gives_its_fuel_and_the_sweeper_pushes_both_down()
    {
        var sweeper = VesselAnalysis.Analyze(Sweeper(0.5), _catalog);
        var debris = VesselAnalysis.Analyze(Stage(6, 8, engine: false), _catalog);
        var fuel = DebrisSweep.Fuel(sweeper, debris, _catalog, 25, 20);
        Assert.False(fuel.DebrisDeorbits);
        // Room for 9 LF and 11 Ox; the tank has 6 and 8: all of it comes across.
        Assert.Equal(6, fuel.Taken.Single(t => t.Resource == "LiquidFuel").Units, 6);
        Assert.Equal(8, fuel.Taken.Single(t => t.Resource == "Oxidizer").Units, 6);
        var joined = sweeper.WetMassT + debris.WetMassT;
        Assert.Equal(joined * (1 - Math.Exp(-25 / (315 * VesselAnalysis.G0))), fuel.DeorbitFuelT, 9);
        Assert.False(fuel.RunsDry);
        _output.WriteLine($"sweeper Δv {fuel.SweeperDvBefore:0} → {fuel.SweeperDvAfter:0} m/s");
    }

    [Fact]
    public void A_stage_with_its_engine_and_fuel_deorbits_itself_and_keeps_back_what_that_needs()
    {
        var sweeper = VesselAnalysis.Analyze(Sweeper(0.2), _catalog);
        var debris = VesselAnalysis.Analyze(Stage(18, 22, engine: true), _catalog);
        var fuel = DebrisSweep.Fuel(sweeper, debris, _catalog, 30, 25);
        Assert.True(fuel.DebrisDeorbits);
        Assert.NotNull(fuel.DebrisEngine);
        var lf = fuel.Taken.Single(t => t.Resource == "LiquidFuel");
        // The sweeper's tank has room for 14.4 LF; the debris keeps what its Ant needs to push both 30 m/s.
        Assert.Equal(18 * 0.8, lf.Units, 6);
        Assert.True(fuel.SweeperDvAfter > fuel.SweeperDvBefore); // it comes away with more than it brought
    }

    [Fact]
    public void Picks_merge_labels_when_one_piece_is_best_at_everything()
    {
        var chaser = Orbit(90_000);
        var ways = DebrisSweep.Ways(_kerbin, chaser, "k", new RendezvousTarget("Only", Orbit(95_000, 0, 0, 40)), 0);
        var picks = DebrisSweep.Picks(ways.Take(1).ToList(), 0, 5);
        var pick = Assert.Single(picks);
        Assert.Equal("Balanced, cheapest, meets soonest", pick.Label);
    }

    [Fact]
    public void A_lone_decoupler_or_nose_cone_is_too_small_for_the_klaw_but_a_tank_is_not()
    {
        var catalog = new PartCatalog([
            new KspPart("decoupler", "TD-12", "Coupling", null, 0.04, 200, 0, [], [], [], BulkheadProfiles: ["size1"]),
            new KspPart("cone", "Nose cone", "Aero", null, 0.03, 100, 0, [], [], [], BulkheadProfiles: ["size1"]),
            new KspPart("tinyTank", "Oscar-B", "FuelTank", null, 0.08, 70, 0, [new("LiquidFuel", 18, 18)], [], [], BulkheadProfiles: ["size0"]),
            new KspPart("tank", "FL-T400", "FuelTank", null, 2.25, 500, 0, [new("LiquidFuel", 180, 180)], [], [], BulkheadProfiles: ["size1"]),
        ], []);
        SavedVessel Piece(params string[] parts) =>
            new("d", "Debris", "Debris", "ORBITING", null) { Parts = parts.Select(n => new SavedPart(n, 0.1, [], [], [])).ToList() };

        Assert.False(DebrisSweep.Graspable(Piece("decoupler"), catalog));
        Assert.False(DebrisSweep.Graspable(Piece("cone", "decoupler"), catalog));
        Assert.False(DebrisSweep.Graspable(Piece("tinyTank"), catalog)); // 0.625 m: smaller than the klaw
        Assert.True(DebrisSweep.Graspable(Piece("decoupler", "tank"), catalog));
        Assert.True(DebrisSweep.Graspable(Piece("modPart"), catalog));   // not in the catalog: not hidden
    }
}
