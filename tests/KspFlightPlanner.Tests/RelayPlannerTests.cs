using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Models;
using Xunit.Abstractions;

namespace KspFlightPlanner.Tests;

/// <summary>Relay keeping stage 2 (docs/RELAY-KEEPING.md): the target ring, fuel-aware slots, and burns that really land in them.</summary>
public sealed class RelayPlannerTests(ITestOutputHelper output)
{
    private static readonly CelestialBody Kerbin = new()
    {
        Name = "Kerbin", ParentId = 1, Mu = 3.5316e12, EquatorialRadiusM = 600_000, RotationPeriodS = 21_549.425, SoiRadiusM = 84_159_286,
        Atmosphere = new Atmosphere(70_000),
    };

    private static readonly CelestialBody Mun = new()
    {
        Name = "Mun", ParentId = 2, Mu = 6.5138398e10, EquatorialRadiusM = 200_000, RotationPeriodS = 138_984.38, SoiRadiusM = 2_429_559, HighestElevationM = 7_061,
    };

    private const double Sync = 2_863_334.06;
    private const double Ut = 1_000_000;

    /// <summary>A circular relay round Kerbin, <paramref name="angleDeg"/> past its node at <see cref="Ut"/>.</summary>
    private static RelayCraftInfo Relay(string id, double altitudeM, double angleDeg, double dv = 500, double inc = 0, double lan = 0, double power = 15e9)
    {
        var a = Kerbin.EquatorialRadiusM + altitudeM;
        var m0 = angleDeg * Math.PI / 180 - Math.Sqrt(Kerbin.Mu / (a * a * a)) * Ut; // so the angle at Ut is angleDeg
        return new RelayCraftInfo(id, "Relay " + id, Ut, true, power, dv, 0, dv, "Kerbin", new OrbitalElements(a, 0, inc, lan, 0, m0, 0));
    }

    /// <summary>Flies the burns on Kepler orbits (each along the velocity at its time) and returns the orbit after the last.</summary>
    private static OrbitalElements Fly(OrbitalElements orbit, IEnumerable<RelayBurn> burns)
    {
        foreach (var b in burns.OrderBy(b => b.Ut))
        {
            var s = Kepler.StateAt(orbit, Kerbin.Mu, b.Ut);
            var v = s.Velocity + s.Velocity.Normalized * b.ProgradeMs;
            orbit = Kepler.ElementsFrom(new StateVector(s.Position, v), Kerbin.Mu, b.Ut);
        }
        return orbit;
    }

    /// <summary>Each moving member, flown, ends circular at the target radius and in its slot when it's done.</summary>
    private void AssertLandsInSlots(RelayPlan plan, IReadOnlyList<RelayCraftInfo> craft, double angleTolDeg = 0.05)
    {
        foreach (var m in plan.Members.Where(m => m.Decision == RelayDecision.Move))
        {
            var c = craft.Single(x => x.Id == m.Id);
            var end = Fly(c.Orbit, m.Burns);
            var r = Kepler.StateAt(end, Kerbin.Mu, m.DoneUt).Position.Length;
            var angle = RelayRing.AngleRound(end, Kerbin.Mu, m.DoneUt, true);
            var slotThen = m.SlotDeg + 360 * (m.DoneUt - Ut) / plan.PeriodS;
            output.WriteLine($"{m.Name}: {m.Note}; Δv {m.DeltaV:0.00} m/s; e {end.Eccentricity:0.00000}; slot error {RelayRing.AngleDiff(angle, slotThen):0.0000}°");
            Assert.InRange(Math.Abs(r - plan.TargetRadiusM), 0, 200);
            Assert.InRange(end.Eccentricity, 0, 1e-4);
            Assert.InRange(Math.Abs(RelayRing.AngleDiff(angle, slotThen)), 0, angleTolDeg);
            Assert.InRange(m.DoneUt, Ut, Ut + RelayPlanner.DefaultTimeLimitS);
            Assert.All(m.Burns, b => Assert.True(b.Ut >= Ut + RelayPlanner.DefaultLeadS - 1e-6));
        }
    }

    [Fact]
    public void Synchronous_rings_are_offered_only_inside_the_sphere_of_influence()
    {
        var (sync, why) = RelayPlanner.TargetAltitude(RelayOrbitChoice.Synchronous, Kerbin, []);
        Assert.Null(why);
        Assert.Equal(Sync, sync!.Value, 0);
        var (semi, _) = RelayPlanner.TargetAltitude(RelayOrbitChoice.SemiSynchronous, Kerbin, []);
        Assert.InRange(semi!.Value, 1_581_000, 1_582_500); // half a day: a = a_sync / 2^(2/3)
        var (mun, munWhy) = RelayPlanner.TargetAltitude(RelayOrbitChoice.Synchronous, Mun, []);
        Assert.Null(mun);
        Assert.Contains("sphere of influence", munWhy);
        var (avg, _) = RelayPlanner.TargetAltitude(RelayOrbitChoice.WhereTheyAre, Kerbin, [Relay("a", 1_000_000, 0), Relay("b", 1_200_000, 90)]);
        Assert.Equal(1_100_000, avg!.Value, 3);
    }

    [Fact]
    public void Respaces_a_bunched_synchronous_ring_into_even_slots()
    {
        var craft = new[] { Relay("a", Sync, 0), Relay("b", Sync + 500, 100), Relay("c", Sync - 300, 250) };
        var plan = RelayPlanner.Plan(new RelayPlanRequest(craft, Sync, Ut), Kerbin);
        Assert.Equal(3, plan.SlotCount);
        var slots = plan.Members.Select(m => m.SlotDeg).Order().ToList();
        Assert.Equal(120, RelayRing.Wrap360(slots[1] - slots[0]), 6);
        Assert.Equal(120, RelayRing.Wrap360(slots[2] - slots[1]), 6);
        Assert.True(plan.IsReady, string.Join("; ", plan.Checks.Where(c => !c.Ok).Select(c => c.Text)));
        AssertLandsInSlots(plan, craft);
        Assert.All(plan.Members, m => Assert.InRange(m.DeltaV, 0, 40)); // a few tens of degrees in 30 days: tens of m/s at most
    }

    [Fact]
    public void Moves_a_low_ring_up_to_synchronous_with_the_phasing_folded_in()
    {
        var craft = new[] { Relay("a", 1_000_000, 10, dv: 600), Relay("b", 1_000_000, 40, dv: 600), Relay("c", 1_000_000, 300, dv: 600) };
        var plan = RelayPlanner.Plan(new RelayPlanRequest(craft, Sync, Ut), Kerbin);
        AssertLandsInSlots(plan, craft);
        // A Hohmann transfer 1,000 km → 2,863 km is about 560 m/s; respacing should add next to nothing.
        var r1 = Kerbin.EquatorialRadiusM + 1_000_000;
        var r2 = Kerbin.EquatorialRadiusM + Sync;
        var hohmann = Math.Abs(OrbitMath.VisViva(Kerbin.Mu, r1, (r1 + r2) / 2) - OrbitMath.CircularVelocity(Kerbin.Mu, r1)) +
                      Math.Abs(OrbitMath.CircularVelocity(Kerbin.Mu, r2) - OrbitMath.VisViva(Kerbin.Mu, r2, (r1 + r2) / 2));
        Assert.All(plan.Members, m => Assert.InRange(m.DeltaV, hohmann - 1, hohmann + 5));
    }

    [Fact]
    public void The_long_move_goes_to_the_relay_with_the_most_fuel()
    {
        // Two old relays almost evenly placed with a few m/s each; a new one with plenty, far from its slot.
        var craft = new[] { Relay("old1", Sync, 0, dv: 6), Relay("old2", Sync, 122, dv: 6), Relay("new", Sync, 200, dv: 400) };
        var plan = RelayPlanner.Plan(new RelayPlanRequest(craft, Sync, Ut), Kerbin);
        var moves = plan.Members.ToDictionary(m => m.Id, m => Math.Abs(m.MoveDeg));
        Assert.True(moves["new"] > moves["old1"] && moves["new"] > moves["old2"], string.Join(", ", moves));
        Assert.All(plan.Members, m => Assert.False(m.IsShort, $"{m.Name}: {m.Note}"));
        AssertLandsInSlots(plan, craft);
    }

    [Fact]
    public void A_dry_relay_is_flagged_short_and_waits_for_a_decision()
    {
        var craft = new[] { Relay("a", Sync, 0), Relay("b", Sync, 30, dv: 0), Relay("c", Sync, 250) };
        var plan = RelayPlanner.Plan(new RelayPlanRequest(craft, Sync, Ut), Kerbin);
        var dry = plan.Members.Single(m => m.Id == "b");
        Assert.True(dry.IsShort);
        Assert.Contains("short by", dry.Note);
        Assert.False(plan.IsReady);
        Assert.Equal(["b"], plan.Undecided.Select(m => m.Id));

        var leftOut = RelayPlanner.Plan(new RelayPlanRequest(craft, Sync, Ut) { Decisions = new Dictionary<string, RelayDecision> { ["b"] = RelayDecision.LeaveOut } }, Kerbin);
        Assert.Equal(2, leftOut.SlotCount);
        Assert.Empty(leftOut.Members.Single(m => m.Id == "b").Burns);
        Assert.Empty(leftOut.Undecided);
        AssertLandsInSlots(leftOut, craft);
    }

    [Fact]
    public void A_relay_locked_in_place_keeps_its_spot_and_the_others_space_round_it()
    {
        // An old relay with a few cm/s of monoprop, 2 s off the ring's period; two new ones bunched.
        var period = OrbitMath.Period(Kerbin.Mu, Kerbin.EquatorialRadiusM + Sync);
        var aOld = OrbitMath.SemiMajorAxisFromPeriod(Kerbin.Mu, period - 2);
        var old = Relay("old", aOld - Kerbin.EquatorialRadiusM, 45, dv: 0.2);
        var craft = new[] { old, Relay("n1", Sync, 60), Relay("n2", Sync, 90) };
        var decisions = new Dictionary<string, RelayDecision> { ["old"] = RelayDecision.LockInPlace };
        var plan = RelayPlanner.Plan(new RelayPlanRequest(craft, Sync, Ut) { Decisions = decisions }, Kerbin);
        var locked = plan.Members.Single(m => m.Id == "old");
        Assert.True(locked.CanLockInPlace, locked.Note);
        Assert.False(locked.IsShort);
        Assert.Equal(45, locked.SlotDeg, 6);
        Assert.InRange(locked.DeltaV, 0.02, 0.05); // docs/RELAY-KEEPING.md: about 0.03 m/s for 2 s
        var slots = plan.Members.Select(m => RelayRing.Wrap360(m.SlotDeg - 45)).Order().ToList();
        Assert.Equal([0, 120, 240], slots.Select(s => Math.Round(s, 6)));
        Assert.True(plan.IsReady);
        AssertLandsInSlots(plan, craft);
    }

    [Fact]
    public void Lock_in_place_is_not_offered_far_from_the_ring()
    {
        var craft = new[] { Relay("low", 1_000_000, 0, dv: 1), Relay("a", Sync, 120), Relay("b", Sync, 240) };
        var plan = RelayPlanner.Plan(new RelayPlanRequest(craft, Sync, Ut), Kerbin);
        Assert.False(plan.Members.Single(m => m.Id == "low").CanLockInPlace);
    }

    [Fact]
    public void A_fourth_relay_joins_and_the_ring_respaces_to_quarters()
    {
        var craft = new[] { Relay("a", Sync, 0), Relay("b", Sync, 120), Relay("c", Sync, 240), Relay("d", 2_000_000, 60, dv: 800) };
        var plan = RelayPlanner.Plan(new RelayPlanRequest(craft, Sync, Ut), Kerbin);
        Assert.Equal(4, plan.SlotCount);
        var slots = plan.Members.Select(m => m.SlotDeg).Order().ToList();
        for (var i = 1; i < 4; i++) Assert.Equal(90, RelayRing.Wrap360(slots[i] - slots[i - 1]), 6);
        AssertLandsInSlots(plan, craft);
    }

    [Fact]
    public void Checks_line_of_sight_and_relay_range()
    {
        var low = new[] { Relay("a", 400_000, 0), Relay("b", 400_000, 120), Relay("c", 400_000, 240) };
        var plan = RelayPlanner.Plan(new RelayPlanRequest(low, 400_000, Ut), Kerbin);
        Assert.False(plan.Checks.Single(c => c.Text.Contains("see each other")).Ok); // 3 relays need 600 km
        Assert.False(plan.IsReady);

        var weak = new[] { Relay("a", Sync, 0, power: 1e6), Relay("b", Sync, 120, power: 1e6), Relay("c", Sync, 240, power: 1e6) };
        var weakPlan = RelayPlanner.Plan(new RelayPlanRequest(weak, Sync, Ut), Kerbin);
        Assert.False(weakPlan.Checks.Single(c => c.Text.Contains("range")).Ok); // √(1e6·1e6) = 1,000 km reach, 6,000 km apart
        var strong = RelayPlanner.Plan(new RelayPlanRequest(weak.Select(c => c with { RelayPower = 2e9 }).ToList(), Sync, Ut), Kerbin);
        Assert.True(strong.Checks.Single(c => c.Text.Contains("range")).Ok);
    }

    [Fact]
    public void The_plan_goes_to_the_game_as_one_line_per_relay_the_add_on_reads()
    {
        var craft = new[] { Relay("a", Sync, 0), Relay("b", Sync, 100), Relay("c", Sync, 250, dv: 0) };
        var decisions = new Dictionary<string, RelayDecision> { ["c"] = RelayDecision.LeaveOut };
        var plan = RelayPlanner.Plan(new RelayPlanRequest(craft, Sync, Ut) { Decisions = decisions }, Kerbin);
        var lines = RelayPlanner.SpacingLines(plan);
        Assert.Equal(2, lines.Count); // the one left out isn't sent
        foreach (var line in lines)
        {
            // As Spacing.Start in the add-on reads it: id, seven lock elements, then (time, prograde, title) per burn.
            var f = line.Split('\t');
            Assert.True(f.Length >= 8 && (f.Length - 8) % 3 == 0, line);
            var member = plan.Members.Single(m => m.Id == f[0]);
            Assert.Equal(member.Burns.Count, (f.Length - 8) / 3);
            Assert.Equal(plan.TargetRadiusM, double.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture), 6);
            Assert.Equal(0, double.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(member.DoneUt, double.Parse(f[7], System.Globalization.CultureInfo.InvariantCulture), 6);
        }
    }

    [Fact]
    public void Reads_the_games_spacing_jobs()
    {
        var jobs = RelaySpacingJob.Parse([
            "J\trelaygroup-3\tKerbLink\tKerbin\tJebediah Kerman\tspacing\t1234.5",
            "M\trelaygroup-3\t4117\tKerbLink 1\tLocked\tlocked on the shared orbit",
            "M\trelaygroup-3\t902\tKerbLink 2\tFlying\t3 burns to its slot",
            "M\tother\t1\tstray\tLocked\tno job line for it",
            "garbage",
        ]);
        var job = Assert.Single(jobs);
        Assert.Equal("relaygroup-3", job.Id);
        Assert.Equal("spacing", job.State);
        Assert.Equal(1234.5, job.StartedUt);
        Assert.Equal(["Locked", "Flying"], job.Members.Select(m => m.State));
    }

    [Fact]
    public void A_hand_turned_ring_puts_slot_zero_where_asked()
    {
        var craft = new[] { Relay("a", Sync, 5), Relay("b", Sync, 125), Relay("c", Sync, 245) };
        var plan = RelayPlanner.Plan(new RelayPlanRequest(craft, Sync, Ut) { RingTurnDeg = 10 }, Kerbin);
        Assert.Equal(10, plan.RingTurnDeg, 9);
        Assert.Contains(plan.Members, m => Math.Abs(m.SlotDeg - 10) < 1e-6);
        AssertLandsInSlots(plan, craft);
    }
}
