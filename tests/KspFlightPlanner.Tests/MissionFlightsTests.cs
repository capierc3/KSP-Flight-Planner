using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;
using Xunit.Abstractions;

namespace KspFlightPlanner.Tests;

public sealed class MissionFlightsTests : IDisposable
{
    private const double Now = 1_000_000;

    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly Dictionary<string, CelestialBody> _bodies;
    private readonly DeltaVMap _map;

    public MissionFlightsTests(ITestOutputHelper output)
    {
        _output = output;
        var db = new PlannerDatabase(_path);
        db.Initialize();
        var repo = new BodyRepository(db);
        _bodies = repo.GetBodies(repo.GetSystems()[0].Id).ToDictionary(b => b.Name);
        _map = new DvMapRepository(db).GetMap()!;
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    private MissionPlanContext Context => new(_bodies, 120, InitialRotationDeg: _ => 90);

    private OrbitalElements Circular(string body, double altitudeM, double inclinationDeg = 0) =>
        new(_bodies[body].EquatorialRadiusM + altitudeM, 0, inclinationDeg, 0, 0, 0.3, Now);

    private IReadOnlyList<MissionStep> Steps(params MissionStop[] stops) =>
        MissionFlights.Steps(new MissionDefinition(stops, [], []), _map, _bodies, _ => null).Steps;

    private void Show(IReadOnlyList<MissionStep> steps, IReadOnlyList<MissionStepPlan> plans)
    {
        foreach (var p in plans)
        {
            _output.WriteLine($"{p.Step + 1}. {steps[p.Step].Title}: {p.DeltaV:0} m/s, from {p.StartBodyName}, ends {(p.EndUt - Now) / 3600:0.0} h" +
                              (p.Assumed ? " (assumed)" : "") + (p.Problem is { } x ? " — " + x : ""));
            foreach (var b in p.Burns) _output.WriteLine($"     {b.Title}: {b.DeltaV:0.0} m/s at +{(b.Ut - Now) / 3600:0.0} h");
        }
    }

    [Fact]
    public void A_moon_landing_and_return_becomes_launch_trip_land_launch_trip_and_reentry()
    {
        var steps = Steps(new("kerbin.surface"), new("minmus.surface", Landing: new LandingLeg(new LandingTarget("Flats", "Entered", 0.5, 30))),
            new("kerbin.surface"));
        Assert.Equal(
        [
            MissionStepKind.Launch, MissionStepKind.Trip, MissionStepKind.Land,
            MissionStepKind.Launch, MissionStepKind.Trip, MissionStepKind.Land,
        ], steps.Select(s => s.Kind));
        Assert.Equal("Minmus", steps[1].BodyName);
        Assert.Equal(_map["minmus.lo"].AltitudeM, steps[1].AltitudeM);
        // Home with nowhere in particular to land: straight into Kerbin's air, no capture.
        Assert.Equal(TransferFlights.AerobrakeFraction * _bodies["Kerbin"].AtmosphereHeightM, steps[4].AltitudeM, 1);
        Assert.Null(steps[5].Landing);
    }

    [Fact]
    public void An_orbit_change_is_only_a_step_when_the_launch_or_trip_doesnt_reach_the_stop()
    {
        Assert.Equal([MissionStepKind.Launch], Steps(new("kerbin.surface"), new("kerbin.lo")).Select(s => s.Kind));
        var keo = Steps(new("kerbin.surface"), new("kerbin.keo"));
        Assert.Equal([MissionStepKind.Launch, MissionStepKind.ChangeOrbit], keo.Select(s => s.Kind));
        Assert.Equal(_map["kerbin.keo"].AltitudeM, keo[1].AltitudeM);
        Assert.Equal([MissionStepKind.Trip], Steps(new("kerbin.lo"), new("mun.lo")).Select(s => s.Kind));
    }

    [Fact]
    public void A_constellation_is_released_after_getting_to_its_orbit()
    {
        var steps = Steps(new("kerbin.surface"), new("kerbin.keo", Deploy: new DeployStep(3)));
        Assert.Equal([MissionStepKind.Launch, MissionStepKind.ChangeOrbit, MissionStepKind.Deploy], steps.Select(s => s.Kind));
        Assert.Equal(3, steps[2].SatelliteCount);
    }

    [Fact]
    public void Steps_after_a_launch_are_planned_from_the_orbit_it_aims_for()
    {
        var steps = Steps(new("kerbin.surface"), new("minmus.lo"));
        var plans = MissionFlights.Plan(steps, 0, new MissionSituation("Kerbin", null, Landed: true, Now), Context);
        Show(steps, plans);
        Assert.Empty(plans[0].Burns);
        Assert.True(plans[0].Assumed);
        Assert.Equal(_bodies["Kerbin"].EquatorialRadiusM + steps[0].AltitudeM, plans[0].EndOrbit!.SemiMajorAxisM);
        Assert.True(plans[1].IsPlanned);
        Assert.True(plans[1].Assumed);
        Assert.True(plans[1].Burns[0].Ut >= plans[0].EndUt + Rendezvous.BurnGapS);
        Assert.Equal("Minmus", plans[1].EndBodyName);
    }

    [Fact]
    public void A_lower_orbit_than_planned_changes_the_trip_and_everything_after_it()
    {
        // Planned: launch to 80 km, then Minmus and a landing. Flown: the launch reached 75 km.
        var steps = Steps(new("kerbin.surface"), new("minmus.surface", Landing: new LandingLeg(new LandingTarget("Flats", "Entered", 0.5, 30))));
        var planned = MissionFlights.Plan(steps, 0, new MissionSituation("Kerbin", null, Landed: true, Now), Context);
        var real = Circular("Kerbin", 75_000);
        var here = new MissionSituation("Kerbin", real, Landed: false, Now + MissionFlights.AscentS);

        // The launch is done once in a stable orbit, so the trip is the step being flown.
        var current = MissionFlights.Current(steps, 0, here, planned, _bodies, 90);
        Assert.Equal(1, current);
        var replanned = MissionFlights.Plan(steps, current, here, Context);
        Show(steps, replanned);

        var trip = replanned[0];
        Assert.False(trip.Assumed);
        Assert.Equal(real, trip.StartOrbit);
        Assert.NotEqual(planned[1].Burns[0].Burn, trip.Burns[0].Burn);
        Assert.Equal(steps[1].AltitudeM, Kepler.PeriapsisRadius(trip.EndOrbit!) - _bodies["Minmus"].EquatorialRadiusM, 1_500.0);
        // The landing follows from where the new trip leaves the craft.
        var landing = replanned[1];
        Assert.True(landing.IsPlanned, landing.Problem);
        Assert.Equal(trip.EndOrbit, landing.StartOrbit);
        Assert.True(landing.Burns[0].Ut >= trip.EndUt + Rendezvous.BurnGapS);
        Assert.True(landing.EndsLanded);
    }

    [Fact]
    public void A_stops_arrival_tilt_makes_the_trip_arrive_polar()
    {
        var steps = Steps(new("kerbin.surface"), new("minmus.lo", Arrival: new ArrivalLeg(90)));
        Assert.Equal([MissionStepKind.Launch, MissionStepKind.Trip], steps.Select(s => s.Kind));
        Assert.Equal(90, steps[1].ArrivalInclinationDeg);
        Assert.Contains("polar", steps[1].Title);
        var plans = MissionFlights.Plan(steps, 1, new MissionSituation("Kerbin", Circular("Kerbin", 80_000), false, Now), Context);
        Show(steps, plans);
        Assert.True(plans[0].IsPlanned, plans[0].Problem);
        Assert.Equal(90, plans[0].EndOrbit!.InclinationDeg, 3.0);
        // Without the tilt it comes in near Minmus's equator.
        var flat = Steps(new("kerbin.surface"), new("minmus.lo"));
        Assert.Null(flat[1].ArrivalInclinationDeg);
        Assert.DoesNotContain("polar", flat[1].Title);
    }

    // ---------------- Traffic Control hand-over checks ----------------

    private (MissionStep Step, MissionStepPlan Plan, MissionSituation Here) TripFrom(OrbitalElements orbit)
    {
        var step = Steps(new("kerbin.lo"), new("minmus.lo"))[0];
        var here = new MissionSituation("Kerbin", orbit, false, Now);
        return (step, MissionFlights.Plan([step], 0, here, Context)[0], here);
    }

    [Fact]
    public void A_round_orbit_with_the_engines_off_can_be_handed_to_traffic_control()
    {
        var (step, plan, here) = TripFrom(Circular("Kerbin", 80_000));
        var check = MissionTraffic.Check(step, plan, here, _bodies["Kerbin"], _bodies["Minmus"], thrustKn: 0, deltaV: 3_000);
        Assert.True(check.CanStart, string.Join(" ", check.Problems));
        Assert.Empty(check.Warnings);
    }

    [Fact]
    public void Still_circularizing_warns_and_running_engines_or_a_low_periapsis_stop_the_hand_over()
    {
        var kerbin = _bodies["Kerbin"];
        var r = kerbin.EquatorialRadiusM;
        // 80 × 73 km: stable, but not round.
        var oval = new OrbitalElements(r + 76_500, 3_500 / (r + 76_500), 0, 0, 0, 0.3, Now);
        var (step, plan, here) = TripFrom(oval);
        var check = MissionTraffic.Check(step, plan, here, kerbin, _bodies["Minmus"], thrustKn: 0, deltaV: 3_000);
        Assert.True(check.CanStart, string.Join(" ", check.Problems));
        Assert.Contains(check.Warnings, w => w.Contains("not round"));

        var burning = MissionTraffic.Check(step, plan, here, kerbin, _bodies["Minmus"], thrustKn: 60, deltaV: 3_000);
        Assert.Contains(burning.Problems, p => p.Contains("engines are running"));

        var low = new OrbitalElements(r + 60_000, 20_000 / (r + 60_000), 0, 0, 0, 0.3, Now); // 40 × 80 km
        var dipping = MissionTraffic.Check(step, plan, here with { Orbit = low }, kerbin, _bodies["Minmus"], thrustKn: 0, deltaV: 3_000);
        Assert.Contains(dipping.Problems, p => p.Contains("atmosphere"));

        var dry = MissionTraffic.Check(step, plan, here, kerbin, _bodies["Minmus"], thrustKn: 0, deltaV: 100);
        Assert.Contains(dry.Problems, p => p.Contains("m/s"));
    }

    [Fact]
    public void Launches_landings_and_releases_stay_by_hand()
    {
        var steps = Steps(new("kerbin.surface"), new("mun.surface"));
        Assert.Equal([false, true, false], steps.Select(MissionTraffic.TrafficCanFly));
    }

    [Fact]
    public void An_orbit_change_raises_then_rounds_then_tilts_when_asked()
    {
        var step = new MissionStep(MissionStepKind.ChangeOrbit, "", "Kerbin", 1) { AltitudeM = 250_000, InclinationDeg = 10 };
        var plans = MissionFlights.Plan([step], 0, new MissionSituation("Kerbin", Circular("Kerbin", 80_000), false, Now), Context);
        Show([step], plans);
        var plan = plans[0];
        Assert.Equal(3, plan.Burns.Count);
        Assert.StartsWith("Tilt", plan.Burns[2].Title);
        var end = plan.EndOrbit!;
        var r = _bodies["Kerbin"].EquatorialRadiusM;
        Assert.Equal(250_000, end.SemiMajorAxisM * (1 - end.Eccentricity) - r, 500.0);
        Assert.Equal(250_000, end.SemiMajorAxisM * (1 + end.Eccentricity) - r, 500.0);
        Assert.Equal(10, end.InclinationDeg, 1);
        Assert.Equal(1, MissionFlights.Current([step], 0, new MissionSituation("Kerbin", end, false, plan.EndUt + 100), plans, _bodies, 90));
    }

    [Fact]
    public void Going_lower_brings_the_periapsis_down_first()
    {
        var step = new MissionStep(MissionStepKind.ChangeOrbit, "", "Kerbin", 1) { AltitudeM = 100_000 };
        var plan = MissionFlights.Plan([step], 0, new MissionSituation("Kerbin", Circular("Kerbin", 400_000), false, Now), Context)[0];
        Assert.Equal(2, plan.Burns.Count);
        Assert.StartsWith("Lower periapsis", plan.Burns[0].Title);
        var r = _bodies["Kerbin"].EquatorialRadiusM;
        Assert.Equal(100_000, plan.EndOrbit!.SemiMajorAxisM - r, 500.0);
    }

    [Fact]
    public void A_step_that_cant_be_planned_holds_the_ones_after_it()
    {
        // Landing at a spot needs the body's rotation.
        var steps = Steps(new("kerbin.lo"), new("mun.surface", Landing: new LandingLeg(new LandingTarget("Crater", "Entered", 0, 0))), new("kerbin.lo"));
        var plans = MissionFlights.Plan(steps, 0, new MissionSituation("Kerbin", Circular("Kerbin", 80_000), false, Now), Context with { InitialRotationDeg = null });
        Show(steps, plans);
        Assert.True(plans[0].IsPlanned);
        Assert.Contains("rotation", plans[1].Problem);
        Assert.All(plans.Skip(2), p => Assert.Equal("Planned once step 2 is flown.", p.Problem));
    }

    [Fact]
    public void A_trip_is_done_once_around_the_destination_and_a_landing_once_on_its_ground()
    {
        var steps = Steps(new("kerbin.lo"), new("mun.surface"));
        Assert.Equal([MissionStepKind.Trip, MissionStepKind.Land], steps.Select(s => s.Kind));
        Assert.Equal(0, MissionFlights.Current(steps, 0, new MissionSituation("Kerbin", Circular("Kerbin", 80_000), false, Now), [], _bodies, 90));
        Assert.Equal(1, MissionFlights.Current(steps, 0, new MissionSituation("Mun", Circular("Mun", 14_000), false, Now), [], _bodies, 90));
        Assert.Equal(2, MissionFlights.Current(steps, 0, new MissionSituation("Mun", null, true, Now), [], _bodies, 90));
    }

    [Fact]
    public void Planning_from_the_start_takes_every_earlier_step_as_flown()
    {
        var steps = Steps(new("kerbin.surface"), new("mun.lo"), new("kerbin.surface"));
        var flight = new Flight { Kind = FlightKind.Mission, MissionStart = new MissionStart("Kerbin", null), Steps = steps, StepIndex = 2 };
        var planned = MissionFlights.PlanFromStart(flight, Now, Context);
        Assert.Equal(2, planned.StepPlans[0].Step);
        Assert.Equal("Mun", planned.BodyName);
        Assert.Equal(planned.StepPlans[0].Burns, planned.Burns);
    }

    [Fact]
    public void A_trip_step_re_planned_for_another_goal_leaves_the_legs_window()
    {
        var lko = Circular("Kerbin", 80_000);
        var options = TripPlanner.Options(_bodies["Kerbin"], _bodies["Duna"], lko, Now + 120, 100_000, _bodies.Values.ToList(), deltaVLeft: 8_000);
        var soon = options.Single(o => o.Label.StartsWith(TripPlanner.LeaveSoonLabel));
        var w = soon.Window!.Value;
        var step = new MissionStep(MissionStepKind.Trip, "To Duna", "Duna", 1) { AltitudeM = 100_000, Window = new TransferLeg(w.DepartureUt, w.DepartureUt, w.FlightTimeS) };
        var flight = new Flight { Kind = FlightKind.Mission, Steps = [step], StepIndex = 0 };
        var here = new MissionSituation("Kerbin", lko, false, Now);

        MissionStepPlan Plan(CorrectionGoal? goal) => MissionFlights.Replan(flight, here, Context with { TripGoal = goal, DeltaVBudget = 8_000 }).StepPlans[0];
        var keep = Plan(null);
        var cheapest = Plan(CorrectionGoal.Cheapest());
        var soonest = Plan(CorrectionGoal.Soonest(8_000));
        _output.WriteLine($"keep {keep.DeltaV:0} m/s ends +{(keep.EndUt - Now) / 86_400:0} d; cheapest {cheapest.DeltaV:0} +{(cheapest.EndUt - Now) / 86_400:0} d; " +
                          $"soonest {soonest.DeltaV:0} +{(soonest.EndUt - Now) / 86_400:0} d");

        Assert.Equal(w.DepartureUt, keep.Window!.Value.DepartureUt, 1.0); // the leg's own window
        Assert.True(cheapest.DeltaV < keep.DeltaV - 100);
        Assert.NotEqual(w.DepartureUt, cheapest.Window!.Value.DepartureUt, 1.0);
        Assert.True(soonest.EndUt <= cheapest.EndUt);
        Assert.True(soonest.DeltaV <= 8_000);
    }

    [Fact]
    public void A_running_trip_is_the_step_when_it_goes_where_the_step_goes()
    {
        var meet = new MissionStep(MissionStepKind.Rendezvous, "Meet Min Station", "Minmus", 2)
        {
            Target = new FlightTarget("Min Station", "pid-1", new OrbitalElements(300_000, 0, 0, 0, 0, 0, Now), 0),
        };
        Assert.True(MissionTraffic.TripFliesStep(meet, "Min Station"));
        Assert.True(MissionTraffic.TripFliesStep(meet, "min station")); // names in the game are matched ignoring case
        Assert.True(MissionTraffic.TripFliesStep(meet, "Minmus Station", targetName: "Minmus Station")); // renamed in the game
        Assert.False(MissionTraffic.TripFliesStep(meet, "Minmus orbit"));

        var trip = new MissionStep(MissionStepKind.Trip, "Go to Minmus", "Minmus", 1);
        Assert.True(MissionTraffic.TripFliesStep(trip, "Minmus orbit"));
        Assert.False(MissionTraffic.TripFliesStep(trip, "Mun orbit"));

        var land = new MissionStep(MissionStepKind.Land, "Land", "Minmus", 3);
        Assert.False(MissionTraffic.TripFliesStep(land, "Minmus orbit"));
    }

    [Fact]
    public void A_trip_straight_to_a_ship_is_the_hop_whose_stop_then_docks_with_it()
    {
        var steps = new List<MissionStep>
        {
            new(MissionStepKind.Launch, "Launch", "Kerbin", 1),
            new(MissionStepKind.Trip, "Go to Minmus", "Minmus", 2),
            new(MissionStepKind.Event, "Dock A with S", "Minmus", 2) { Event = new StopEvent(StopEventKind.Dock, "A", "S"), EventIndex = 0, VesselTag = "A" },
        };
        string? Name(string tag) => tag == "S" ? "Min Station" : null;
        Assert.True(MissionTraffic.TripFliesStep(steps, 1, "A", "Min Station", Name));
        Assert.True(MissionTraffic.TripFliesStep(steps, 1, "A", "Minmus orbit", Name));
        Assert.False(MissionTraffic.TripFliesStep(steps, 1, "B", "Min Station", Name)); // another vessel docks there
        Assert.False(MissionTraffic.TripFliesStep(steps, 1, "A", "Other Station", Name));
    }
}
