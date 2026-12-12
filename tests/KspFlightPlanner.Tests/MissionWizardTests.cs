using KspFlightPlanner.Core;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.Tests;

/// <summary>The New Mission wizard's rough route and the mission report it saves (docs/PROGRAMS-AND-MISSIONS.md).</summary>
public sealed class MissionWizardTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly PlannerDatabase _db;
    private readonly DeltaVMap _map;

    public MissionWizardTests()
    {
        _db = new PlannerDatabase(_path) { ActiveSave = "Protogen" };
        _db.Initialize();
        _map = new DvMapRepository(_db).GetMap()!;
    }

    // ---------------- A mission already under way ----------------

    [Fact]
    public void A_craft_round_the_Sun_has_flown_up_to_Kerbin_escape()
    {
        var route = UnderWay.Build(_map, new("DOS-01", "Kerbol", false, true), [new("Duna", RouteAction.Orbit)], RouteReturn.None);
        Assert.Equal(["kerbin.surface", "kerbin.lo", "kerbin.soi", "duna.lo"], route.Keys);
        Assert.Equal(2, route.DoneThrough);
        Assert.Contains("Escape", route.Text);
    }

    [Fact]
    public void A_craft_in_Kerbin_orbit_has_flown_the_launch()
    {
        var route = UnderWay.Build(_map, new("Sat", "Kerbin", false, true), [new("Mun", RouteAction.Orbit)], RouteReturn.Surface);
        Assert.Equal(["kerbin.surface", "kerbin.lo", "mun.lo", "kerbin.surface"], route.Keys);
        Assert.Equal(1, route.DoneThrough);
    }

    [Fact]
    public void A_craft_on_the_pad_has_flown_nothing()
    {
        var route = UnderWay.Build(_map, new("Sat", "Kerbin", true, false), [new("Mun", RouteAction.Orbit)], RouteReturn.None);
        Assert.Equal(["kerbin.surface", "mun.lo"], route.Keys);
        Assert.Equal(0, route.DoneThrough);
    }

    [Fact]
    public void A_lander_passing_its_target_has_flown_up_to_the_intercept()
    {
        var route = UnderWay.Build(_map, new("L", "Duna", false, false), [new("Duna", RouteAction.Land)], RouteReturn.None);
        Assert.Equal(["kerbin.surface", "duna.intercept", "duna.surface"], route.Keys);
        Assert.Equal(1, route.DoneThrough);
    }

    [Fact]
    public void A_lander_in_orbit_of_its_target_has_flown_up_to_low_orbit()
    {
        var route = UnderWay.Build(_map, new("L", "Duna", false, true), [new("Duna", RouteAction.Land)], RouteReturn.Surface);
        Assert.Equal(["kerbin.surface", "duna.lo", "duna.surface", "kerbin.surface"], route.Keys);
        Assert.Equal(1, route.DoneThrough);
    }

    [Fact]
    public void A_craft_at_a_moon_off_the_route_is_left_for_the_user_to_tick()
    {
        var route = UnderWay.Build(_map, new("MSS-01", "Mun", false, true), [new("Duna", RouteAction.Orbit)], RouteReturn.None);
        Assert.Equal(["kerbin.surface", "duna.lo"], route.Keys);
        Assert.Equal(0, route.DoneThrough);
        Assert.Contains("Couldn't place", route.Text);
    }

    [Fact]
    public void A_craft_at_its_second_destination_has_flown_up_to_it()
    {
        var route = UnderWay.Build(_map, new("T", "Jool", false, true),
            [new("Duna", RouteAction.FlyBy), new("Jool", RouteAction.Orbit)], RouteReturn.None);
        Assert.Equal(["kerbin.surface", "duna.intercept", "jool.lo"], route.Keys);
        Assert.Equal(2, route.DoneThrough);
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    [Fact]
    public void An_orbiter_that_stays_out_goes_from_the_pad_to_low_orbit()
    {
        var stops = RoughRoute.Stops(_map, RouteStart.Surface, [new("Eeloo", RouteAction.Orbit)], RouteReturn.None);
        Assert.Equal(["kerbin.surface", "eeloo.lo"], stops);
        Assert.Equal(MissionType.Orbiter, RoughRoute.SuggestType([new("Eeloo", RouteAction.Orbit)], RouteReturn.None));
    }

    [Fact]
    public void A_lander_that_comes_home_is_a_sample_return_ending_on_Kerbin()
    {
        RouteVisit[] visits = [new("Mun", RouteAction.Land)];
        Assert.Equal(["kerbin.surface", "mun.surface", "kerbin.surface"], RoughRoute.Stops(_map, RouteStart.Surface, visits, RouteReturn.Surface));
        Assert.Equal(MissionType.SampleReturn, RoughRoute.SuggestType(visits, RouteReturn.Surface));
        Assert.Equal(MissionType.Lander, RoughRoute.SuggestType(visits, RouteReturn.LowOrbit));
    }

    [Fact]
    public void A_tour_from_orbit_flies_by_then_orbits_then_comes_back_to_orbit()
    {
        var stops = RoughRoute.Stops(_map, RouteStart.LowOrbit,
            [new("Duna", RouteAction.FlyBy), new("Jool", RouteAction.Orbit), new("Laythe", RouteAction.Land)], RouteReturn.LowOrbit);
        Assert.Equal(["kerbin.lo", "duna.intercept", "jool.lo", "laythe.surface", "kerbin.lo"], stops);
        Assert.Equal(MissionType.Flyby, RoughRoute.SuggestType([new("Duna", RouteAction.FlyBy)], RouteReturn.None));
    }

    [Fact]
    public void Unknown_bodies_are_skipped_and_named_as_problems()
    {
        RouteVisit[] visits = [new("Planet X", RouteAction.Orbit), new("Minmus", RouteAction.Orbit)];
        Assert.Equal(["kerbin.surface", "minmus.lo"], RoughRoute.Stops(_map, RouteStart.Surface, visits, RouteReturn.None));
        Assert.Equal("Planet X isn't on the Δv map.", Assert.Single(RoughRoute.Problems(_map, visits)));
    }

    [Fact]
    public void The_same_stop_twice_in_a_row_is_made_once()
    {
        // Orbiting Kerbin on a mission that starts in its orbit and comes back there: one stop, not three.
        Assert.Equal(["kerbin.lo", "mun.lo", "kerbin.lo"],
            RoughRoute.Stops(_map, RouteStart.LowOrbit, [new("Kerbin", RouteAction.Orbit), new("Mun", RouteAction.Orbit)], RouteReturn.LowOrbit));
    }

    [Fact]
    public void A_mission_keeps_its_report_through_save_and_update()
    {
        var repo = new MissionRepository(_db);
        var programId = repo.AddProgram("Frontier Research and Outer System Telemetry", "FROST");
        var report = new MissionReport
        {
            Type = MissionType.Orbiter,
            Purpose = "First reconnaissance of Eeloo.",
            Objectives = [new("Enter a stable orbit of Eeloo", "Achieve a stable Eeloo orbit"), new("Map the surface")],
            Risks = [new("Deep-space comms", "A relay at Jool")],
            SuccessCriteria = "In orbit with results sent home.",
        };
        var definition = new MissionDefinition([new("kerbin.surface"), new("eeloo.lo")], [], [],
            Vessels: [new MissionVessel("A", "Pathfinder", "Ships/VAB/Pathfinder.craft")]);
        var id = repo.Add("Eeloo Pathfinder", definition, new MissionInfo(programId, "FROST-01") { Report = report });

        var saved = repo.Get(id)!;
        Assert.Equal(report, saved.Info.Report);
        Assert.Equal("FROST-01", saved.Info.Number);
        Assert.Equal("Pathfinder", Assert.Single(saved.Definition.AllVessels).Name);

        repo.Update(id, saved.Name, saved.Definition, saved.Info with { Report = report with { OutcomeSummary = "Orbit reached." } });
        Assert.Equal("Orbit reached.", repo.Get(id)!.Info.Report.OutcomeSummary);

        // Saving without info (only the route changed) keeps the report.
        repo.Update(id, saved.Name, saved.Definition);
        Assert.Equal("Orbit reached.", repo.Get(id)!.Info.Report.OutcomeSummary);
    }

    [Fact]
    public void Ticking_an_objective_on_the_report_is_kept_and_counts_as_a_change()
    {
        var repo = new MissionRepository(_db);
        var report = new MissionReport { Objectives = [new("Orbit Duna"), new("Map Ike")] };
        var id = repo.Add("Duna Pathfinder", new MissionDefinition([new("kerbin.surface"), new("duna.lo")], [], []), new MissionInfo { Report = report });
        var saved = repo.Get(id)!;

        var ticked = saved.Info with { Report = report with { Objectives = [new("Orbit Duna", Done: true), new("Map Ike")] }, Outcome = "Partial success" };
        Assert.NotEqual(saved.Info, ticked); // the report page's Save lights up
        repo.Update(id, saved.Name, saved.Definition, ticked);

        var again = repo.Get(id)!.Info;
        Assert.True(again.Report.Objectives[0].Done);
        Assert.False(again.Report.Objectives[1].Done);
        Assert.Equal("Partial success", again.Outcome);
    }

    [Fact]
    public void A_mission_with_no_report_reads_back_an_empty_one()
    {
        var repo = new MissionRepository(_db);
        var id = repo.Add("Plain", new MissionDefinition([new("kerbin.surface"), new("mun.lo")], [], []));
        Assert.True(repo.Get(id)!.Info.Report.IsEmpty);
    }
}
