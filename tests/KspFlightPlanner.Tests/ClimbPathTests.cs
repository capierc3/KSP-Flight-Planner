using KspFlightPlanner.Traffic;

namespace KspFlightPlanner.Tests;

/// <summary>A lift-off's way over high ground (docs/SURFACE-TRAFFIC.md "Over high ground"), on the Mun.</summary>
public class ClimbPathTests
{
    private const double R = 200_000, Mu = 6.5138e10;

    /// <summary>Ground at <paramref name="low"/> with a hill between two distances downrange (km).</summary>
    private static Func<double, double, double> Hill(double low, double high, double fromKm, double toKm) =>
        (angle, _) => angle * R / 1000 is var km && km >= fromKm && km <= toKm ? high : low;

    [Fact]
    public void Flat_ground_is_climbed_as_before()
    {
        var cut = ClimbPath.Find(R, Mu, 0, 10_000, 10, (_, _) => 0)!;
        Assert.Equal((3000.0, 10_000.0, 0.0), (cut.AltM, cut.ApM, cut.ExtraDv));
        Assert.InRange(cut.Speed, 465, 500);
    }

    [Fact]
    public void Out_of_East_Crater_it_climbs_higher_than_the_5_km_that_killed_the_lander()
    {
        var ground = Hill(2893, 5500, 9, 25);
        var cut = ClimbPath.Find(R, Mu, 2893, 10_000, 11, ground)!;
        Assert.True(cut.AltM >= 5800, $"{cut.AltM:0}");
        Assert.Equal(10_000, cut.ApM);
        Assert.True(cut.ExtraDv is > 0 and < 100, $"{cut.ExtraDv:0}");
        Assert.True(cut.ClearanceM >= ClimbPath.ClearM);
    }

    [Fact]
    public void A_hill_further_on_is_seen_on_the_coast()
    {
        var cut = ClimbPath.Find(R, Mu, 0, 10_000, 10, Hill(0, 7000, 30, 40))!;
        Assert.True(cut.AltM > 3000);
        Assert.True(ClimbPath.CoastClearance(R, Mu, R + cut.AltM, cut.Up, cut.Across, cut.Angle, Hill(0, 7000, 30, 40)) >= ClimbPath.ClearM);
    }

    [Fact]
    public void Ground_higher_than_the_orbit_asked_for_raises_the_orbit()
    {
        var cut = ClimbPath.Find(R, Mu, 0, 10_000, 10, Hill(0, 12_000, 5, 60))!;
        Assert.InRange(cut.ApM, 12_300, 14_000);
    }

    [Fact]
    public void A_coast_going_down_is_only_as_clear_as_it_is_now() =>
        Assert.Equal(500, ClimbPath.CoastClearance(R, Mu, R + 500, -1, 400, 0, (_, _) => 0), 6);
}
