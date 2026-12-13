using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.Tests;

/// <summary>The Δv a capture takes, and whether a tug has it (docs/ASTEROIDS.md "Capture Δv", MATH.md §13.4).</summary>
public sealed class AsteroidCaptureTests
{
    private const double KerbinMu = 3.5316e12;

    private static StageResult Stage(double start, double end, double dv) =>
        new(0, start, end, dv, dv, 0, 0, 0, 0, 0, []);

    [Fact]
    public void Reaching_tff_207_from_low_orbit_is_a_climb_and_a_speed_match()
    {
        // 80 km orbit (r 680 km) to its pass at r_p 3,293 km, v∞ 185 m/s: 655.3 m/s to climb, then from 605.9 m/s at the
        // top up to its 1,476.2 m/s, 870.3 m/s: 1,525.6 m/s in all.
        var dv = AsteroidCapture.ReachDv(680_000, 3_293_000, 185, KerbinMu);
        Assert.InRange(dv, 1_524, 1_527);
    }

    [Fact]
    public void A_20_t_tug_has_2_345_m_s_alone_but_only_66_m_s_holding_500_t()
    {
        // 20 t full, 10 t empty, Isp 345 s: v_e = 3,383.3 m/s, Δv = v_e · ln 2 = 2,345.1 m/s. With 500 t more on both ends,
        // ln(520 / 510) · v_e = 65.7 m/s. The heaviest rock it catches with 66 m/s: ln((20 + M)/(10 + M)) = 66 / v_e, M = 497.6 t.
        var tug = new[] { Stage(20, 10, 3_383.3 * Math.Log(2)) };

        var light = AsteroidCapture.Check(tug, 0, 66, 400);
        var heavy = AsteroidCapture.Check(tug, 0, 66, 500);

        Assert.True(light.Catches);
        Assert.False(heavy.Catches);
        Assert.InRange(heavy.ShortDv, 0.2, 0.4);
        Assert.InRange(light.MaxRockT, 497, 498.5);
    }

    [Fact]
    public void The_trip_out_comes_from_the_tug_alone_before_the_rock_is_added()
    {
        var tug = new[] { Stage(20, 10, 3_383.3 * Math.Log(2)) };

        // 2,000 m/s on its own leaves m = 20 / e^(2000 / 3383.3) = 11.07 t; then with 50 t: ln(61.07 / 60) · v_e = 60.0 m/s.
        var result = AsteroidCapture.Check(tug, 2_000, 30, 50);

        Assert.True(result.Catches);
        Assert.InRange(result.SpareDvWithRock, 29.5, 30.5); // 60.0 − 30
        Assert.False(AsteroidCapture.Check(tug, 2_400, 30, 50).Reaches);
    }

    [Fact]
    public void Dropped_stages_are_left_behind_before_the_next_one_burns()
    {
        // A transfer stage (30 → 22 t) dropped to leave a 12 t tug (12 → 8 t).
        var stages = new[] { Stage(30, 22, 1_000), Stage(12, 8, 1_200) };

        var result = AsteroidCapture.Check(stages, 1_000, 0, 0);

        Assert.True(result.Catches);
        Assert.InRange(result.SpareDvWithRock, 1_199, 1_201);
    }
}
