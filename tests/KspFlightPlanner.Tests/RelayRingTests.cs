using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Tests;

/// <summary>Relay groups (docs/RELAY-KEEPING.md, stage 1): finding rings, and reading spacing, drift and plane.</summary>
public sealed class RelayRingTests
{
    private const double Mu = 3.5316e12, R = 600_000, Day = 21_600;
    private const double Sync = 2_863_334.06; // Kerbin's synchronous altitude (m), MATH.md §2.4

    /// <summary>A circular orbit, with the craft <paramref name="angleDeg"/> past its ascending node (ω = 0) at UT 0.</summary>
    private static RelayCraftInfo Craft(string id, double altitudeM, double angleDeg, double inc = 0, double lan = 0, bool relay = true, double e = 0, double dv = 50) =>
        new(id, "Relay " + id, 0, relay, 1e10, dv, 0, dv, "Kerbin", new OrbitalElements(R + altitudeM, e, inc, lan, 0, angleDeg * Math.PI / 180, 0));

    private static RelayGroup Group(params RelayCraftInfo[] craft) => new() { Name = "Kerbin relays", BodyName = "Kerbin", MemberIds = craft.Select(c => c.Id).ToList() };

    [Fact]
    public void Finds_one_ring_and_keeps_polar_and_equatorial_relays_apart()
    {
        var craft = new[]
        {
            Craft("1", Sync, 0), Craft("2", Sync + 20_000, 120), Craft("3", Sync - 10_000, 240), // one equatorial ring
            Craft("4", Sync, 0, inc: 90), Craft("5", Sync, 180, inc: 90),                      // a polar pair
            Craft("6", Sync, 60, relay: false),                                                  // no relay antenna
            Craft("7", Sync, 300, e: 0.05),                                                      // too eccentric
            Craft("8", 1_000_000, 0),                                                            // alone lower down
        };
        var found = RelayRing.Suggest(craft, new HashSet<string>());
        Assert.Equal(2, found.Count);
        Assert.Contains(found, g => g.Select(c => c.Id).OrderBy(x => x).SequenceEqual(["1", "2", "3"]));
        Assert.Contains(found, g => g.Select(c => c.Id).OrderBy(x => x).SequenceEqual(["4", "5"]));
    }

    [Fact]
    public void Craft_already_in_a_group_are_not_suggested_again()
    {
        var craft = new[] { Craft("1", Sync, 0), Craft("2", Sync, 120), Craft("3", Sync, 240) };
        var found = RelayRing.Suggest(craft, new HashSet<string> { "1", "2" });
        Assert.Empty(found); // only one left: not a group
    }

    [Fact]
    public void A_relay_outside_the_plane_says_why()
    {
        var ring = new[] { Craft("1", Sync, 0), Craft("2", Sync, 120) };
        Assert.Null(RelayRing.WhyNot(Craft("3", Sync, 240, inc: 0.5), ring));
        Assert.Contains("inclination", RelayRing.WhyNot(Craft("4", Sync, 240, inc: 90), ring));
        var inclined = new[] { Craft("1", Sync, 0, inc: 30, lan: 10), Craft("2", Sync, 120, inc: 30, lan: 10) };
        Assert.Contains("LAN", RelayRing.WhyNot(Craft("5", Sync, 240, inc: 30, lan: 20), inclined));
    }

    [Fact]
    public void An_evenly_spaced_ring_on_one_period_has_no_error_or_drift()
    {
        var craft = new[] { Craft("a", Sync, 10), Craft("b", Sync, 130), Craft("c", Sync, 250) };
        var r = RelayRing.Read(Group(craft), craft, Mu, R, 5000, Day);
        Assert.Equal(3, r.InOrbit);
        Assert.True(r.Equatorial);
        Assert.InRange(r.WorstSlotErrorDeg, 0, 1e-6);
        Assert.All(r.Members, m => Assert.InRange(Math.Abs(m.DriftDegPerDay), 0, 1e-9));
        Assert.Equal(Sync, r.AltitudeM, 3);
        Assert.Equal(21_549.4, r.PeriodS, 0); // one Kerbin sidereal day
    }

    [Fact]
    public void A_relay_off_its_slot_shows_how_far_ahead_or_behind()
    {
        // Slots at 0/120/240 turned to fit; one relay 12° ahead of even: the others each look about 4° behind (circular mean).
        var craft = new[] { Craft("a", Sync, 0), Craft("b", Sync, 132), Craft("c", Sync, 240) };
        var r = RelayRing.Read(Group(craft), craft, Mu, R, 0, Day);
        var b = r.Members.Single(m => m.Id == "b");
        Assert.Equal(8, b.SlotErrorDeg, 1);
        Assert.Equal(-4, r.Members.Single(m => m.Id == "a").SlotErrorDeg, 1);
        Assert.Equal(-4, r.Members.Single(m => m.Id == "c").SlotErrorDeg, 1);
        Assert.Equal(8, r.WorstSlotErrorDeg, 1);
    }

    [Fact]
    public void Slots_wrap_round_zero_degrees()
    {
        var craft = new[] { Craft("a", Sync, 355), Craft("b", Sync, 115), Craft("c", Sync, 235) };
        var r = RelayRing.Read(Group(craft), craft, Mu, R, 0, Day);
        Assert.InRange(r.WorstSlotErrorDeg, 0, 1e-6);
    }

    [Fact]
    public void A_shorter_period_drifts_ahead_at_the_doc_rate()
    {
        // docs/RELAY-KEEPING.md: 2 s shorter at synchronous altitude gains 360 × 2 ÷ 21,549 ≈ 0.033° an orbit.
        var aSync = R + Sync;
        var period = OrbitMath.Period(Mu, aSync);
        var aFast = OrbitMath.SemiMajorAxisFromPeriod(Mu, period - 2);
        var craft = new[] { Craft("a", Sync, 0), Craft("b", aFast - R, 180) };
        var r = RelayRing.Read(Group(craft), craft, Mu, R, 0, period); // a "day" of one orbit
        var fast = r.Members.Single(m => m.Id == "b");
        var slow = r.Members.Single(m => m.Id == "a");
        Assert.True(fast.DriftDegPerDay > 0 && slow.DriftDegPerDay < 0);
        Assert.Equal(360.0 * 2 / period, fast.DriftDegPerDay - slow.DriftDegPerDay, 4);
        Assert.Equal(-1, fast.PeriodErrorS, 3);
    }

    [Fact]
    public void Members_not_in_orbit_round_the_body_are_listed_with_why()
    {
        var craft = new[] { Craft("a", Sync, 0), Craft("b", Sync, 180) };
        var group = Group(craft) with { MemberIds = ["a", "b", "gone"] };
        var r = RelayRing.Read(group, craft, Mu, R, 0, Day);
        Assert.Equal(2, r.InOrbit);
        Assert.NotNull(r.Members.Single(m => m.Id == "gone").Problem);
        Assert.Equal(["a", "b", "gone"], r.Members.Select(m => m.Id));
    }

    [Fact]
    public void Inclined_rings_measure_from_the_ascending_node()
    {
        var craft = new[] { Craft("a", Sync, 0, inc: 45, lan: 100), Craft("b", Sync, 180, inc: 45, lan: 100) };
        var r = RelayRing.Read(Group(craft), craft, Mu, R, 0, Day);
        Assert.False(r.Equatorial);
        Assert.Equal(0, r.Members.Single(m => m.Id == "a").AngleDeg, 6);
        Assert.Equal(180, r.Members.Single(m => m.Id == "b").AngleDeg, 6);
        Assert.Equal(100, r.LanDeg, 6);
    }

    [Fact]
    public void Parses_the_add_ons_line()
    {
        var line = string.Join('\t', "4117", "KerbLink 1", "1234.5", "1", "15000000000", "120.5", "4.2", "124.7",
            "Kerbin", "3463334", "0.001", "0.1", "12", "0", "1.5", "0");
        var c = RelayCraftInfo.Parse(line)!;
        Assert.Equal("4117", c.Id);
        Assert.True(c.IsRelay);
        Assert.Equal(124.7, c.TotalDv);
        Assert.Equal("Kerbin", c.BodyName);
        Assert.Equal(3_463_334, c.Orbit.SemiMajorAxisM);
        Assert.Null(RelayCraftInfo.Parse("too\tshort"));
    }
}
