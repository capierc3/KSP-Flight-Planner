using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Dispatch;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.Tests;

/// <summary>The Dispatcher's trips between a base on Minmus and a station in a polar orbit (docs/DISPATCHER.md "Trips").</summary>
public sealed class TripDeskTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly Dictionary<string, CelestialBody> _bodies;

    public TripDeskTests()
    {
        var db = new PlannerDatabase(_path);
        db.Initialize();
        var bodies = new BodyRepository(db);
        _bodies = bodies.GetBodies(bodies.GetSystems().Single(s => s.Name == "KSP Stock").Id).ToDictionary(b => b.Name);
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    private const string Station = "Minmus\t89500\t0.001\t89.8\t40\t10\t1.2\t5000000"; // 29.5 km up
    private const string Pad = "Minmus\t0.6\t12.5\t150\t0\t0\t0\t0";

    private static TripRequest Request(string kind, double dv, string from, string to) =>
        TripRequest.Parse($"3\t7\t1\t{kind}\t5000000\tSTOT-01\t{(kind == "land" ? "Min Base Pad 1" : "Min Station")}\t{dv}\t4\t{from}\t{to}")!;

    private TripPlan Plan(TripRequest r) => TripDesk.Plan(r, _bodies, 120, 0);

    [Fact]
    public void Requests_are_read()
    {
        var up = Request("liftoff", 1500, Pad, Station);
        Assert.Equal(("3", 7, true, TripKind.LiftOff, "Minmus"), (up.AutomationId, up.Token, up.Go, up.Kind, up.FromBody));
        Assert.Equal((0.6, 12.5, 150.0), up.Ground);
        Assert.Null(up.FromOrbit);
        Assert.Equal(89_500, up.ToOrbit!.SemiMajorAxisM);
        var down = Request("land", 400, Station, Pad);
        Assert.Equal((0.6, 12.5, 150.0), down.Ground);
        Assert.Equal(89.8, down.FromOrbit!.InclinationDeg);
        Assert.Null(TripRequest.Parse("3\t7\t1\twalk"));
    }

    [Fact]
    public void Lifts_off_the_cheapest_way_that_fits()
    {
        var r = Request("liftoff", 1500, Pad, Station);
        var plan = Plan(r);
        var all = LiftOffs.ToMeet(_bodies["Minmus"], "STOT-01", 0.6, 12.5, 0, new RendezvousTarget("Min Station", r.ToOrbit!), r.Now + 120);
        Assert.True(plan.LiftOff!.TotalDv <= all.Min(o => o.TotalDv) + 15);
        Assert.InRange(plan.LiftOff.TotalDv!.Value, 150, 400);
        Assert.True(plan.StartUt >= r.Now + 120);
        Assert.Equal(plan.LiftOff.MeetUt, plan.EndUt);
        Assert.Contains("Min Station", plan.Text);
        Assert.Contains("m/s of fuel", Assert.Throws<ArgumentException>(() => Plan(r with { DeltaV = 150 })).Message);
    }

    [Fact]
    public void Lands_from_the_station_on_what_a_tanker_keeps()
    {
        var plan = Plan(Request("land", 400, Station, Pad));
        Assert.Equal("Min Base Pad 1", plan.Landing!.Site.Target.Name);
        Assert.InRange(plan.Landing.DeltaV, 100, 330);
        Assert.True(plan.EndUt > plan.StartUt);
        Assert.StartsWith("Brake", plan.Landing.Burns[^1].Title);
        Assert.Throws<ArgumentException>(() => Plan(Request("land", 150, Station, Pad)));
        Assert.Throws<ArgumentException>(() => TripDesk.Plan(Request("land", 400, Station, Pad), _bodies, 120, null)); // rotation unknown
    }

    [Fact]
    public void Meets_from_orbit_after_a_trip_was_stopped()
    {
        var plan = Plan(Request("meet", 1200, "Minmus\t80000\t0\t88\t45\t0\t0.3\t5000000", Station));
        Assert.NotEmpty(plan.Meeting!.Burns);
        Assert.True(plan.Meeting.MeetUt > plan.StartUt);
    }

    [Fact]
    public void A_sweep_takes_the_best_piece_the_fuel_allows()
    {
        var r = Request("sweep", 900, "Kerbin\t750000\t0\t5\t40\t0\t0.3\t5000000", "Kerbin\t10\t0\t0\t0\t0\t0\t0");
        Assert.Equal((TripKind.Sweep, 10.0), (r.Kind, r.CraftMassT));
        var near = DebrisPiece.Parse("a\tDebris 1\t2\t0\tKerbin\t800000\t0\t5.5\t40\t0\t1.3\t5000000")!;
        var tilted = DebrisPiece.Parse("b\tDebris 2\t2\t0\tKerbin\t800000\t0\t60\t40\t0\t1.3\t5000000")!;
        var plan = TripDesk.Sweep(r, [tilted, near], _bodies, 120);
        Assert.Equal("a", plan.Sweep!.Piece.Id);
        Assert.InRange(plan.NeedDv, plan.Sweep.Meeting.DeltaV, 900);
        Assert.True(plan.EndUt > plan.StartUt);
        Assert.True(TripDesk.Sweep(r, [near with { MassT = 20 }], _bodies, 120).NeedDv > plan.NeedDv); // heavier to push down
        Assert.Contains("m/s of fuel", Assert.Throws<ArgumentException>(() => TripDesk.Sweep(r with { DeltaV = 60 }, [near], _bodies, 120)).Message);
        Assert.Throws<ArgumentException>(() => TripDesk.Sweep(r, [], _bodies, 120));
        Assert.Null(DebrisPiece.Parse("a\tb"));
    }

    [Fact]
    public void Status_lines_are_read()
    {
        var s = RunStatus.Parse(["RUN\t3\t1\t0\t2\t100\t4\tBlocked\tfull", "ALERT\t3\tfull\tBlocked\t120\tMin Station is full.\tUse some.", "RUN\t4\t0\t0\t0\t0\t0\tPaused\t"]);
        Assert.Equal((3L, true, 2, 4, RunStep.Blocked), (s[0].AutomationId, s[0].Running, s[0].Step, s[0].Trips, s[0].State));
        Assert.Equal(("Blocked", 120.0, "Use some."), (s[0].Alerts.Single().Level, s[0].Alerts.Single().SinceUt, s[0].Alerts.Single().Fix));
        Assert.Empty(s[1].Times);
        var timed = RunStatus.Parse(["RUN\t3\t1\t0\t0\t100\t4\tWorking\tfilling", "TIME\t3\t0\t100\t700.5\t600.5\tmeasured", "TIME\t3\t1\t700.5\t\t\t"]).Single().Times;
        Assert.Equal(new RunTime(100, 700.5, 600.5, "measured"), timed[0]);
        Assert.Equal(new RunTime(700.5, null, null, ""), timed[1]);
        Assert.Equal((RunStep.Paused, 0), (s[1].State, s[1].Alerts.Count));
    }
}
