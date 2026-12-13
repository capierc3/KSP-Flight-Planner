using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using Xunit;

namespace KspFlightPlanner.Tests;

public class RelayGroupTests
{
    private const double MinmusMu = 1.7658e9;

    private static SavedVessel Relay(string name, double smaM, double incDeg = 0, double lanDeg = 0, double meanAnomalyRad = 0,
        string body = "Minmus", double ecc = 0.001) =>
        new(name, name, "Relay", "ORBITING", new SavedOrbit(smaM, ecc, incDeg, lanDeg, 0, meanAnomalyRad, 0, 3, "Squad/" + body));

    [Fact]
    public void Relays_in_the_same_orbit_make_one_group()
    {
        var relays = new[] { Relay("MinLink A", 1_333_000), Relay("MinLink B", 1_335_000), Relay("MinLink C", 1_331_000) };
        var group = Assert.Single(RelayGroups.Find(relays, _ => null));
        Assert.Null(group.StoredId);
        Assert.Equal(["MinLink A", "MinLink B", "MinLink C"], group.Members.Select(v => v.Name));
    }

    [Fact]
    public void A_different_height_tilt_plane_or_body_is_its_own()
    {
        var low = Relay("Low", 1_000_000);
        Assert.False(RelayGroups.SameOrbit(Relay("A", 1_333_000).Orbit!, low.Orbit!));
        Assert.False(RelayGroups.SameOrbit(Relay("A", 1_333_000).Orbit!, Relay("Polar", 1_333_000, incDeg: 90).Orbit!));
        Assert.False(RelayGroups.SameOrbit(Relay("A", 1_333_000, incDeg: 90).Orbit!, Relay("B", 1_333_000, incDeg: 90, lanDeg: 90).Orbit!));
        Assert.False(RelayGroups.SameOrbit(Relay("A", 1_333_000).Orbit!, Relay("Oval", 1_333_000, ecc: 0.2).Orbit!));
        Assert.False(RelayGroups.SameOrbit(Relay("A", 1_333_000).Orbit!, Relay("B", 1_333_000, body: "Mun").Orbit!));
        // Equatorial orbits have no node to compare, so a different LAN doesn't split them.
        Assert.True(RelayGroups.SameOrbit(Relay("A", 1_333_000, incDeg: 0.3).Orbit!, Relay("B", 1_333_000, incDeg: 0.6, lanDeg: 200).Orbit!));
        Assert.Empty(RelayGroups.Find([Relay("A", 1_333_000), low], _ => null));
    }

    [Fact]
    public void A_stored_group_keeps_exactly_its_members()
    {
        var a = Relay("A", 1_333_000);
        var b = Relay("B", 1_333_000);
        var far = Relay("Far", 3_000_000);
        var lone = Relay("Lone", 5_000_000);
        var stored = new Dictionary<string, (long, string)> { ["A"] = (7, "Ring"), ["Far"] = (7, "Ring"), ["Lone"] = (8, "Solo") };
        var groups = RelayGroups.Find([a, b, far, lone], v => stored.TryGetValue(v.Name, out var g) ? g : null);

        // B shares A's orbit but isn't in the group, so it stays out; a stored group of one is still shown.
        Assert.Equal(2, groups.Count);
        Assert.Equal((7L, "Ring"), (groups[0].StoredId, groups[0].Name));
        Assert.Equal(["A", "Far"], groups[0].Members.Select(v => v.Name));
        Assert.Equal(["Lone"], groups[1].Members.Select(v => v.Name));
    }

    [Theory]
    [InlineData("MinLink", "MinLink A", "MinLink B", "MinLink C")]
    [InlineData("Relay", "Relay 1", "Relay 2")]
    [InlineData("KerbNet", "KerbNet A1", "KerbNet B2")]
    [InlineData(null, "Alpha", "Beta")]
    public void Suggested_name_is_what_the_names_start_with(string? expected, params string[] names) =>
        Assert.Equal(expected, RelayGroups.SuggestedName(names.Select(n => Relay(n, 1_333_000)).ToList()));

    [Fact]
    public void Spacing_goes_round_the_orbit_the_way_they_fly()
    {
        var third = 2 * Math.PI / 3;
        var relays = new[] { Relay("A", 1_333_000), Relay("B", 1_333_000, meanAnomalyRad: 2 * third), Relay("C", 1_333_000, meanAnomalyRad: third) };
        var spacing = RelayGroups.Spacing(relays, 0, MinmusMu);
        Assert.Equal(["A", "C", "B"], spacing.Select(s => s.Vessel.Name));
        Assert.Equal(120, spacing[1].AngleDeg, 0.5);
        Assert.All(spacing, s => Assert.Equal(120, s.GapToNextDeg, 0.5));
    }
}

public class RelayGroupStatusTests
{
    private const double MinmusMu = 1.7658e9;
    private const double Day = 21_600;

    private static SavedVessel Relay(string name, double smaM, double meanAnomalyRad, string pid) =>
        new(name, name, "Relay", "ORBITING", new SavedOrbit(smaM, 0, 7, 92, 0, meanAnomalyRad, 0, 3, "Squad/Minmus")) { PersistentId = pid };

    private static FleetRelayGroup Ring(double bSma = 417_709, double cAnomaly = 4 * Math.PI / 3, long? stored = null) =>
        new(stored, null, [Relay("A", 417_709, 0, "1"), Relay("B", bSma, 2 * Math.PI / 3, "2"), Relay("C", 417_709, cAnomaly, "3")]);

    private static RelaySpacingJob Job(string state1, string state2 = "Locked", string state3 = "Locked", string id = "relaygroup-5")
    {
        RelaySpacingMember[] members = [new("1", "A", state1, ""), new("2", "B", state2, ""), new("3", "C", state3, "")];
        return new(id, "Min relays", "Minmus", "Jeb", RelaySpacingJob.StateOf(members), 0, members);
    }

    [Fact]
    public void Same_orbit_evenly_spread_with_no_record_is_completed()
    {
        var status = RelayGroups.Status(Ring(), [], 0, MinmusMu, Day);
        Assert.Equal(RelayGroupState.Completed, status.State);
        Assert.Null(status.Job);
        Assert.All(status.DriftDegPerDay.Values, d => Assert.Equal(0, d, 9));
    }

    [Fact]
    public void A_period_off_drifts_and_needs_attention()
    {
        // 59 m higher at 417.7 km round Minmus: T = 40,367 s, 8.55 s longer than A and C, so 5.70 s over the group's average:
        // 360 × −5.70 / (40,370 × 40,376) × 21,600 ≈ −0.0272° a day.
        var status = RelayGroups.Status(Ring(bSma: 417_768), [], 0, MinmusMu, Day);
        Assert.Equal(RelayGroupState.NeedsAttention, status.State);
        Assert.Contains("B loses", status.Reason);
        Assert.Equal(-0.0272, status.DriftDegPerDay["B"], 0.0005);
    }

    [Fact]
    public void Bunched_but_stable_needs_attention()
    {
        var status = RelayGroups.Status(Ring(cAnomaly: 2.2), [], 0, MinmusMu, Day);
        Assert.Equal(RelayGroupState.NeedsAttention, status.State);
        Assert.StartsWith("Stable, but not evenly spread", status.Reason);
    }

    [Fact]
    public void A_traffic_control_job_says_where_it_stands()
    {
        Assert.Equal(RelayGroupState.InProgress, RelayGroups.Status(Ring(stored: 5), [Job("Flying")], 0, MinmusMu, Day).State);
        Assert.Equal(RelayGroupState.Completed, RelayGroups.Status(Ring(stored: 5), [Job("Locked")], 0, MinmusMu, Day).State);
        var moved = RelayGroups.Status(Ring(stored: 5), [Job("Moved")], 0, MinmusMu, Day);
        Assert.Equal(RelayGroupState.NeedsAttention, moved.State);
        Assert.Contains("A moved", moved.Reason);
        // Found by a shared relay when the group isn't stored; a relay added since makes it need spacing again.
        var twoOnly = new RelaySpacingJob("relaygroup-9", "x", "Minmus", "", "locked", 0, [new("1", "A", "Locked", ""), new("2", "B", "Locked", "")]);
        var changed = RelayGroups.Status(Ring(), [twoOnly], 0, MinmusMu, Day);
        Assert.Equal(RelayGroupState.NeedsAttention, changed.State);
        Assert.Contains("changed", changed.Reason);
    }

    [Fact]
    public void Spacing_jobs_are_read_from_the_save()
    {
        var save = KspSaveReader.Parse("""
            GAME
            {
                Title = t
                FLIGHTSTATE
                {
                    UT = 5
                }
                SCENARIO
                {
                    name = TrafficScenario
                    SPACING_JOB
                    {
                        id = relaygroup-1
                        name = Kerbin relays
                        body = Kerbin
                        controller = Jebediah Sparkwell
                        startedUt = 5117148.5
                        MEMBER
                        {
                            vesselId = 3163107074
                            name = KRS-02
                            state = Flying
                            note = 3 burns to its slot
                        }
                        MEMBER
                        {
                            vesselId = 640353775
                            name = KRS-03
                            state = Locked
                            note = locked
                        }
                    }
                }
            }
            """);
        var job = Assert.Single(save.SpacingJobs);
        Assert.Equal(("relaygroup-1", "spacing", "Jebediah Sparkwell", 2), (job.Id, job.State, job.Controller, job.Members.Count));
    }
}
