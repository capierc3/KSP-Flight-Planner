using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;
using Xunit.Abstractions;

namespace KspFlightPlanner.Tests;

public sealed class TripPlannerTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly IReadOnlyList<CelestialBody> _bodies;

    public TripPlannerTests(ITestOutputHelper output)
    {
        _output = output;
        var db = new PlannerDatabase(_path);
        db.Initialize();
        var repo = new BodyRepository(db);
        _bodies = repo.GetBodies(repo.GetSystems()[0].Id);
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    private CelestialBody Body(string name) => _bodies.Single(b => b.Name == name);

    /// <summary>A circular equatorial orbit around <paramref name="body"/> at <paramref name="altitudeM"/>, stated at UT 1,000,000.</summary>
    private OrbitalElements Circular(string body, double altitudeM) => new(Body(body).EquatorialRadiusM + altitudeM, 0, 0, 0, 0, 0.3, 1_000_000);

    private string Route(string from, string to) => string.Join(", ", TripPlanner.Route(Body(from), Body(to), _bodies));

    private void Show(TripOption option, double now)
    {
        _output.WriteLine($"— {option.Label}: {option.DeltaV:0} m/s, leave in {(option.DepartureUt - now) / 3600:0.0} h, " +
                          $"arrive after {(option.ArrivalUt - option.DepartureUt) / 86_400:0.0} days");
        foreach (var leg in option.Legs)
        {
            _output.WriteLine($"  {leg.Hop}: periapsis {leg.Plan.Arrival.PeriapsisAltitudeM / 1000:0.000} km (asked {leg.AltitudeM / 1000:0} km), prograde {leg.Plan.Arrival.Prograde}");
            foreach (var b in leg.Plan.Burns)
                _output.WriteLine($"    {b.Title}: {b.DeltaV:0.0} m/s (pro {b.Burn.Prograde:0.0}, nrm {b.Burn.Normal:0.0}, rad {b.Burn.Radial:0.0}) at +{(b.Ut - now) / 3600:0.0} h");
        }
        foreach (var w in option.Warnings) _output.WriteLine("  ! " + w);
    }

    [Fact]
    public void A_trips_final_orbit_is_the_round_orbit_asked_for()
    {
        var now = 1_000_000.0;
        var mun = Body("Mun");
        var trip = TripPlanner.Options(Body("Kerbin"), mun, Circular("Kerbin", 80_000), now + 120, 100_000, _bodies)[0];
        var end = trip.FinalOrbit;
        Assert.NotNull(end);
        // Round, at the asked height (the capture is at periapsis), and stated at the capture's time.
        Assert.Equal(mun.EquatorialRadiusM + 100_000, Kepler.PeriapsisRadius(end), 500.0);
        Assert.True(end.Eccentricity < 0.01, $"eccentricity {end.Eccentricity}");
        Assert.Equal(trip.Burns[^1].Ut, end.EpochS, 3);
    }

    [Fact]
    public void A_trip_that_aerobrakes_has_no_final_orbit()
    {
        var now = 1_000_000.0;
        // Down into Kerbin's air from the Mun: no capture burn, so nothing to aim a background trip at.
        var trip = TripPlanner.Options(Body("Mun"), Body("Kerbin"), Circular("Mun", 30_000), now + 120, 40_000, _bodies)[0];
        Assert.Null(trip.Legs[^1].Plan.Capture);
        Assert.Null(trip.FinalOrbit);
    }

    [Fact]
    public void A_trips_dv_splits_into_leaving_on_the_way_and_capturing()
    {
        var now = 1_000_000.0;
        // From 80 km, flat: about 853 to leave and 262 to capture into a 30 km Mun orbit, nothing between.
        var flat = TripPlanner.Options(Body("Kerbin"), Body("Mun"), Circular("Kerbin", 80_000), now + 120, 30_000, _bodies)[0];
        Show(flat, now);
        Assert.Equal(853, flat.LeaveDv, 5.0);
        Assert.Equal(262, flat.CaptureDv, 5.0);
        Assert.Equal(0, flat.OnTheWayDv);
        Assert.Equal(flat.DeltaV, flat.LeaveDv + flat.OnTheWayDv + flat.CaptureDv, 6);

        // Polar at the Mun: the aim burn is on the way.
        var polar = TripPlanner.Options(Body("Kerbin"), Body("Mun"), Circular("Kerbin", 80_000), now + 120, 30_000, _bodies, inclinationDeg: 90)[0];
        Assert.True(polar.OnTheWayDv > 10, $"{polar.OnTheWayDv:0}");
        Assert.Equal(polar.DeltaV, polar.LeaveDv + polar.OnTheWayDv + polar.CaptureDv, 6);
    }

    [Fact]
    public void Routes_go_up_to_the_common_parent_across_and_down()
    {
        Assert.Equal("Down Kerbin → Mun", Route("Kerbin", "Mun"));
        Assert.Equal("Up Mun → Kerbin", Route("Mun", "Kerbin"));
        Assert.Equal("Across Mun → Minmus", Route("Mun", "Minmus"));
        Assert.Equal("Across Kerbin → Duna", Route("Kerbin", "Duna"));
        Assert.Equal("Up Mun → Kerbin, Across Kerbin → Duna", Route("Mun", "Duna"));
        Assert.Equal("Across Kerbin → Duna, Down Duna → Ike", Route("Kerbin", "Ike"));
        Assert.Equal("Up Mun → Kerbin, Across Kerbin → Duna, Down Duna → Ike", Route("Mun", "Ike"));
        Assert.Equal("Down Kerbol → Duna", Route("Kerbol", "Duna"));
        Assert.Throws<ArgumentException>(() => TripPlanner.Route(Body("Kerbin"), Body("Kerbin"), _bodies));
        Assert.Throws<ArgumentException>(() => TripPlanner.Route(Body("Kerbin"), Body("Kerbol"), _bodies));
    }

    [Fact]
    public void Kerbin_to_duna_offers_windows_and_each_arrives_at_the_asked_height()
    {
        var now = 1_000_000.0;
        var options = TripPlanner.Options(Body("Kerbin"), Body("Duna"), Circular("Kerbin", 100_000), now + 120, 100_000, _bodies);
        foreach (var o in options) Show(o, now);

        Assert.StartsWith("Cheapest", options[0].Label);
        Assert.True(options.Count >= 2);
        foreach (var o in options)
        {
            Assert.Equal(100_000, o.Arrival.PeriapsisAltitudeM, 100.0);
            Assert.True(o.Arrival.Prograde);
            var leave = o.Legs[0].Plan.Departure[0];
            Assert.StartsWith("Leave Kerbin", leave.Title);
        }
        var cheapest = options[0];
        Assert.InRange(cheapest.Legs[0].Plan.Departure[0].DeltaV, 1_000, 1_150); // the Δv map: 950 + 130 from low Kerbin orbit
        Assert.True(cheapest.Legs[0].Plan.Departure.Skip(1).Sum(b => b.DeltaV) < 100, "the course correction should be small");
        Assert.All(options.Skip(1), o => Assert.True(o.DeltaV > cheapest.DeltaV - 20));
    }

    [Fact]
    public void Planning_again_after_the_ejection_corrects_the_course_instead_of_looking_for_a_window()
    {
        var now = 4_810_000.0;
        var (kerbin, moho) = (Body("Kerbin"), Body("Moho"));
        var lko = new OrbitalElements(kerbin.EquatorialRadiusM + 80_000, 0, 0, 0, 0, 0.3, now);
        var soonest = TripPlanner.Options(kerbin, moho, lko, now + 120, 10_000, _bodies).MinBy(o => o.DepartureUt)!;
        var leave = soonest.Legs[0].Plan.Burns[0];

        // Flown 5 m/s hot, still inside Kerbin's sphere on the escape path: Go to Moho again.
        var escaping = Rendezvous.OrbitAfter(leave.Ut, leave.Burn with { Prograde = leave.Burn.Prograde + 5 }, lko, kerbin.Mu);
        Assert.True(escaping.Eccentricity > 1);
        var again = Assert.Single(TripPlanner.Options(kerbin, moho, escaping, leave.Ut + 600, 10_000, _bodies));
        Show(again, now);

        Assert.Equal(["Course correction to Moho", "Capture at Moho (10 km)"], again.Burns.Select(b => b.Title));
        Assert.Equal(10_000, again.Arrival.PeriapsisAltitudeM, 500.0);
        // No second ejection; a correction that arrives a little sooner or later can make the capture cheaper than planned.
        Assert.InRange(again.DeltaV, 0.8 * (soonest.DeltaV - soonest.LeaveDv), soonest.DeltaV);
    }

    [Fact]
    public void Re_plan_goals_keep_the_arrival_or_trade_it_for_dv()
    {
        var now = 4_810_000.0;
        var (kerbin, moho) = (Body("Kerbin"), Body("Moho"));
        var lko = new OrbitalElements(kerbin.EquatorialRadiusM + 80_000, 0, 0, 0, 0, 0.3, now);
        var plan = TripPlanner.Options(kerbin, moho, lko, now + 120, 10_000, _bodies).MinBy(o => o.DepartureUt)!;
        var leave = plan.Legs[0].Plan.Burns[0];

        // Flown 40 m/s hot: well off the plan.
        var escaping = Rendezvous.OrbitAfter(leave.Ut, leave.Burn with { Prograde = leave.Burn.Prograde + 40 }, lko, kerbin.Mu);
        TripOption Again(CorrectionGoal goal) => TripPlanner.Options(kerbin, moho, escaping, leave.Ut + 600, 10_000, _bodies, correction: goal)[0];
        var keep = Again(CorrectionGoal.Keep(plan.ArrivalUt));
        var cheapest = Again(CorrectionGoal.Cheapest(plan.ArrivalUt));
        var soonest = Again(CorrectionGoal.Soonest(null, plan.ArrivalUt));
        Show(keep, now);
        Show(cheapest, now);
        Show(soonest, now);

        Assert.True(cheapest.DeltaV <= keep.DeltaV + 1);
        Assert.True(cheapest.DeltaV <= soonest.DeltaV + 1);
        Assert.True(soonest.ArrivalUt <= cheapest.ArrivalUt + 1);
        Assert.True(Math.Abs(keep.ArrivalUt - plan.ArrivalUt) <= Math.Abs(cheapest.ArrivalUt - plan.ArrivalUt) + 3600);
    }

    [Fact]
    public void Mun_to_minmus_goes_across_around_kerbin()
    {
        var now = 1_000_000.0;
        var options = TripPlanner.Options(Body("Mun"), Body("Minmus"), Circular("Mun", 30_000), now + 120, 20_000, _bodies);
        foreach (var o in options) Show(o, now);
        Assert.All(options, o => Assert.Equal(20_000, o.Arrival.PeriapsisAltitudeM, 100.0));
        Assert.InRange(options[0].DeltaV, 300, 900);
    }

    [Fact]
    public void Mun_to_duna_stops_in_kerbin_orbit_first()
    {
        var now = 1_000_000.0;
        var options = TripPlanner.Options(Body("Mun"), Body("Duna"), Circular("Mun", 30_000), now + 120, 100_000, _bodies);
        foreach (var o in options) Show(o, now);
        var cheapest = options[0];
        Assert.Equal(2, cheapest.Legs.Count);
        Assert.Equal(Body("Kerbin").DefaultParkingAltitudeM, cheapest.Legs[0].Plan.Arrival.PeriapsisAltitudeM, 100.0);
        Assert.Equal(100_000, cheapest.Arrival.PeriapsisAltitudeM, 100.0);
        Assert.All(cheapest.Legs[1].Plan.Departure, b => Assert.Contains("once there", b.Note));
    }

    [Fact]
    public void Planned_again_around_the_sun_after_a_sloppy_ejection_it_is_a_small_correction()
    {
        var now = 1_000_000.0;
        var craft = Circular("Kerbin", 100_000);
        var cheapest = TripPlanner.Options(Body("Kerbin"), Body("Duna"), craft, now + 120, 100_000, _bodies)[0];
        var leave = cheapest.Legs[0].Plan.Departure[0];
        // 2 m/s too hard: out of Kerbin's sphere onto the path around the Sun.
        var flown = Rendezvous.OrbitAfter(leave.Ut, leave.Burn with { Prograde = leave.Burn.Prograde + 2 }, craft, Body("Kerbin").Mu);
        var exit = Hops.LeaveSoi(Body("Kerbin"), Body("Kerbol"), flown, leave.Ut, leave.Ut + 1e7)!;

        var fix = TripPlanner.Options(Body("Kerbol"), Body("Duna"), exit.Path, exit.CrossingUt + 86_400, 100_000, _bodies);
        Show(fix[0], now);
        Assert.Single(fix);
        Assert.True(fix[0].IsCorrection);
        Assert.InRange(fix[0].Legs[0].Plan.Departure.Sum(b => b.DeltaV), 0.01, 40);
        Assert.Equal(100_000, fix[0].Arrival.PeriapsisAltitudeM, 100.0);
    }

    [Fact]
    public void A_transfer_planner_window_flies_from_orbit_and_is_planned_again_on_the_way()
    {
        var (kerbin, duna, sun) = (Body("Kerbin"), Body("Duna"), Body("Kerbol"));
        var now = 1_000_000.0;
        var window = TransferPlanner.Plan(new TransferRequest(kerbin, duna, sun, 100_000, 100_000, now)).BestWindow;
        var flight = new Flight
        {
            Name = "Kerbin → Duna", Kind = FlightKind.Transfer, BodyName = "Kerbin", OriginName = "Kerbin", DestinationName = "Duna",
            TransferDepartureUt = window.DepartureUt, TransferFlightTimeS = window.FlightTimeS, AltitudeM = 100_000,
        };
        var craft = Circular("Kerbin", 100_000);
        var planned = TransferFlights.Plan(flight, _bodies, kerbin, craft, now, flight.LeadS);
        foreach (var b in planned.Burns) _output.WriteLine($"{b.Title}: {b.DeltaV:0.0} m/s at +{(b.Ut - now) / 3600:0.0} h");
        Assert.Equal("Kerbin", planned.BodyName);
        Assert.StartsWith("Leave Kerbin", planned.Burns[0].Title);
        Assert.StartsWith("Capture at Duna", planned.Burns[^1].Title);
        Assert.InRange(planned.Burns[0].Ut, window.DepartureUt - 86_400, window.DepartureUt + 86_400);

        // Flown 2 m/s hard; once out of Kerbin's sphere it's planned again from the path around the Sun.
        var leave = planned.Burns[0];
        var flown = Rendezvous.OrbitAfter(leave.Ut, leave.Burn with { Prograde = leave.Burn.Prograde + 2 }, craft, kerbin.Mu);
        var exit = Hops.LeaveSoi(kerbin, sun, flown, leave.Ut, leave.Ut + 1e7)!;
        var again = TransferFlights.Plan(planned, _bodies, sun, exit.Path, exit.CrossingUt + 86_400, flight.LeadS);
        foreach (var b in again.Burns) _output.WriteLine($"  again: {b.Title}: {b.DeltaV:0.0} m/s");
        Assert.Equal("Kerbol", again.BodyName);
        Assert.StartsWith("Course correction to Duna", again.Burns[0].Title);
        Assert.InRange(again.Burns[0].DeltaV, 0.01, 40);

        // Too late for the window, or aerobraking at the end.
        Assert.Throws<ArgumentException>(() => TransferFlights.Plan(flight, _bodies, kerbin, craft, window.DepartureUt + 0.1 * window.FlightTimeS, 300));
        var braking = TransferFlights.Plan(flight with { Arrival = ArrivalMode.Aerobrake }, _bodies, kerbin, craft, now, 300);
        Assert.DoesNotContain(braking.Burns, b => b.Title.StartsWith("Capture"));
        Assert.Contains("aerobrake", braking.Note);
    }

    [Fact]
    public void A_return_window_flies_home_and_aerobraking_aims_into_the_atmosphere()
    {
        var (kerbin, duna, sun) = (Body("Kerbin"), Body("Duna"), Body("Kerbol"));
        var now = 5_000_000.0;
        var window = TransferPlanner.Plan(new TransferRequest(duna, kerbin, sun, 60_000, 80_000, now, ArrivalMode.Aerobrake)).BestWindow;
        var flight = new Flight
        {
            Name = "Duna → Kerbin", Kind = FlightKind.Transfer, BodyName = "Duna", OriginName = "Duna", DestinationName = "Kerbin",
            TransferDepartureUt = window.DepartureUt, TransferFlightTimeS = window.FlightTimeS, AltitudeM = 80_000, Arrival = ArrivalMode.Aerobrake,
        };
        var planned = TransferFlights.Plan(flight, _bodies, duna, Circular("Duna", 60_000), now, flight.LeadS);
        foreach (var b in planned.Burns) _output.WriteLine($"{b.Title}: {b.DeltaV:0.0} m/s at +{(b.Ut - now) / 3600:0.0} h");
        _output.WriteLine(planned.Note);

        Assert.StartsWith("Leave Duna for Kerbin", planned.Burns[0].Title);
        Assert.DoesNotContain(planned.Burns, b => b.Title.StartsWith("Capture"));
        Assert.Contains("aimed at 30.1 km, in Kerbin's atmosphere", planned.Note);
        Assert.InRange(planned.Burns.Sum(b => b.DeltaV), 300, 800);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(45)]
    [InlineData(135)]
    public void Kerbin_to_the_mun_arrives_in_the_asked_inclination_for_a_small_burn_on_the_way(double inclination)
    {
        var now = 1_000_000.0;
        var flat = TripPlanner.Options(Body("Kerbin"), Body("Mun"), Circular("Kerbin", 100_000), now + 120, 30_000, _bodies)[0];
        var tilted = TripPlanner.Options(Body("Kerbin"), Body("Mun"), Circular("Kerbin", 100_000), now + 120, 30_000, _bodies, inclination)[0];
        Show(flat, now);
        Show(tilted, now);
        _output.WriteLine($"inclination {tilted.Arrival.Path.InclinationDeg:0.00}°, extra {tilted.DeltaV - flat.DeltaV:0.0} m/s");

        Assert.Equal(inclination, tilted.Arrival.Path.InclinationDeg, 0.25);
        Assert.Equal(30_000, tilted.Arrival.PeriapsisAltitudeM, 500.0);
        var plan = tilted.Legs[0].Plan;
        Assert.Equal(3, plan.Burns.Count);
        Assert.StartsWith("Aim for a", plan.Burns[1].Title);
        // Turning a 30 km Mun orbit to polar costs 2·v·sin(45°) ≈ 770 m/s; on the way it's a small part of that.
        Assert.InRange(tilted.DeltaV - flat.DeltaV, 0, 150);

        // Flying the burns exactly arrives as planned.
        var mu = Body("Kerbin").Mu;
        var orbit = Circular("Kerbin", 100_000);
        foreach (var b in plan.Departure) orbit = Rendezvous.OrbitAfter(b.Ut, b.Burn, orbit, mu);
        var arrival = Hops.EnterSoi(Body("Kerbin"), Body("Mun"), orbit, plan.Departure[^1].Ut, plan.Departure[^1].Ut + 10 * 86_400)!;
        Assert.Equal(inclination, arrival.Path.InclinationDeg, 0.3);
        Assert.Equal(30_000, arrival.PeriapsisAltitudeM, 1_000.0);
    }

    [Fact]
    public void Already_on_the_way_to_the_mun_the_course_correction_tilts_the_arrival()
    {
        var now = 1_000_000.0;
        var craft = Circular("Kerbin", 100_000);
        var plan = TripPlanner.Options(Body("Kerbin"), Body("Mun"), craft, now + 120, 30_000, _bodies)[0].Legs[0].Plan;
        var transfer = plan.Departure[0];
        var coasting = Rendezvous.OrbitAfter(transfer.Ut, transfer.Burn, craft, Body("Kerbin").Mu);

        var fix = TripPlanner.Options(Body("Kerbin"), Body("Mun"), coasting, transfer.Ut + 600, 30_000, _bodies, 90)[0];
        Show(fix, now);
        Assert.True(fix.IsCorrection);
        Assert.Single(fix.Legs[0].Plan.Departure);
        Assert.Equal(90, fix.Arrival.Path.InclinationDeg, 0.25);
        Assert.Equal(30_000, fix.Arrival.PeriapsisAltitudeM, 500.0);
        Assert.InRange(fix.Legs[0].Plan.Departure[0].DeltaV, 1, 200);
    }

    [Fact]
    public void From_the_mun_to_a_polar_kerbin_orbit()
    {
        var now = 1_000_000.0;
        var flat = TripPlanner.Options(Body("Mun"), Body("Kerbin"), Circular("Mun", 30_000), now + 120, 100_000, _bodies)[0];
        var polar = TripPlanner.Options(Body("Mun"), Body("Kerbin"), Circular("Mun", 30_000), now + 120, 100_000, _bodies, 90)[0];
        Show(polar, now);
        _output.WriteLine($"inclination {polar.Arrival.Path.InclinationDeg:0.00}°, extra {polar.DeltaV - flat.DeltaV:0.0} m/s");
        Assert.Equal(90, polar.Arrival.Path.InclinationDeg, 0.25);
        Assert.Equal(100_000, polar.Arrival.PeriapsisAltitudeM, 500.0);
    }

    [Fact]
    public void Kerbin_to_a_polar_duna_orbit_tilts_in_the_course_correction()
    {
        var now = 1_000_000.0;
        var flat = TripPlanner.Options(Body("Kerbin"), Body("Duna"), Circular("Kerbin", 100_000), now + 120, 100_000, _bodies)[0];
        var polar = TripPlanner.Options(Body("Kerbin"), Body("Duna"), Circular("Kerbin", 100_000), now + 120, 100_000, _bodies, 90)[0];
        Show(polar, now);
        _output.WriteLine($"inclination {polar.Arrival.Path.InclinationDeg:0.00}°, extra {polar.DeltaV - flat.DeltaV:0.0} m/s");
        Assert.Equal(90, polar.Arrival.Path.InclinationDeg, 0.25);
        Assert.Equal(100_000, polar.Arrival.PeriapsisAltitudeM, 500.0);
        Assert.Contains(polar.Legs[0].Plan.Departure, b => b.Title.EndsWith("inclined 90°"));
        Assert.InRange(polar.DeltaV - flat.DeltaV, -5, 60);
    }

    [Fact]
    public void Going_to_another_planet_offers_leaving_soon_within_the_craft_dv()
    {
        var now = 1_000_000.0;
        var options = TripPlanner.Options(Body("Kerbin"), Body("Duna"), Circular("Kerbin", 100_000), now + 120, 100_000, _bodies, deltaVLeft: 5000);
        var soon = Assert.Single(options, o => o.Label.StartsWith(TripPlanner.LeaveSoonLabel));
        Assert.InRange(soon.DepartureUt, now, now + 120 + TripPlanner.LeaveSoonS + 3600);
        Assert.True(soon.DeltaV <= 5000 * (1 - TripPlanner.LeaveSoonMargin) + 50, $"{soon.DeltaV:0} m/s");
        Assert.True(soon.ArrivalUt <= options.Where(o => o.DepartureUt < now + TripPlanner.LeaveSoonS + 3600).Min(o => o.ArrivalUt) + 1);
    }

    [Fact]
    public void Leaving_soon_is_offered_even_when_the_craft_is_short()
    {
        var now = 1_000_000.0;
        var options = TripPlanner.Options(Body("Kerbin"), Body("Duna"), Circular("Kerbin", 100_000), now + 120, 100_000, _bodies, deltaVLeft: 900);
        Assert.Single(options, o => o.Label.StartsWith(TripPlanner.LeaveSoonLabel));
    }
}
