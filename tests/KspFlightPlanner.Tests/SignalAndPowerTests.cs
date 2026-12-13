using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Tests;

/// <summary>A vessel report's Signal home and Power through the night (docs/VESSELS.md).</summary>
public sealed class SignalAndPowerTests
{
    private static readonly CelestialBody Kerbol = new() { Id = 1, Name = "Kerbol", Mu = 1.1723328e18, EquatorialRadiusM = 261_600_000 };
    private static readonly CelestialBody Kerbin = new()
    {
        Id = 2, Name = "Kerbin", ParentId = 1, IsDefault = true, Mu = 3.5316e12, EquatorialRadiusM = 600_000,
        Orbit = new OrbitalElements(13_599_840_256, 0, 0, 0, 0, 0),
    };
    private static readonly CelestialBody Mun = new()
    {
        Id = 3, Name = "Mun", ParentId = 2, Mu = 6.5138398e10, EquatorialRadiusM = 200_000, Orbit = new OrbitalElements(12_000_000, 0, 0, 0, 0, 0),
    };
    private static readonly CelestialBody Duna = new()
    {
        Id = 4, Name = "Duna", ParentId = 1, Mu = 3.0136321e11, EquatorialRadiusM = 320_000, Orbit = new OrbitalElements(20_726_155_264, 0.051, 0, 0, 0, 0),
    };
    private static readonly CelestialBody[] System = [Kerbol, Kerbin, Mun, Duna];

    [Fact]
    public void In_kerbin_orbit_home_is_between_the_altitude_and_the_far_side()
    {
        var span = SignalHome.Between((Kerbin, new DistanceSpan(700_000, 700_000)), (Kerbin, new DistanceSpan(600_000, 600_000)), System)!.Value;
        Assert.Equal((100_000.0, 1_300_000.0), (span.Nearest, span.Farthest));
    }

    [Fact]
    public void At_the_mun_its_orbit_is_added_to_the_muns()
    {
        // 250 km Mun orbit (r = 450 km): 12,000 − 450 − 600 km at nearest, 12,000 + 450 + 600 km at farthest.
        var span = SignalHome.Between((Mun, new DistanceSpan(450_000, 450_000)), (Kerbin, new DistanceSpan(600_000, 600_000)), System)!.Value;
        Assert.Equal((10_950_000.0, 13_050_000.0), (span.Nearest, span.Farthest));
    }

    [Fact]
    public void At_duna_it_is_the_gap_between_the_two_planets_orbits()
    {
        var span = SignalHome.Between((Duna, new DistanceSpan(420_000, 420_000)), (Kerbin, new DistanceSpan(600_000, 600_000)), System)!.Value;
        var dunaPe = 20_726_155_264 * (1 - 0.051);
        var dunaAp = 20_726_155_264 * (1 + 0.051);
        Assert.Equal(dunaPe - 420_000 - (13_599_840_256 + 600_000), span.Nearest, 1);
        Assert.Equal(dunaAp + 420_000 + 13_599_840_256 + 600_000, span.Farthest, 1);
    }

    private static PowerBudgetResult Budget(double sun, double dark, double used, double battery, double night, double day) =>
        new([], sun, dark, used, battery, new PowerSituation("test", 1, night, day), 0, null, null, []);

    [Fact]
    public void Coverage_is_full_when_the_batteries_last_the_night()
    {
        // Uses 1 EC/s for a 600 s night: 600 EC, and the batteries hold 1,000 filled by a 2 EC/s surplus over 1,200 s.
        Assert.Equal(1, VesselPower.Coverage(Budget(3, 0, 1, 1_000, 600, 1_200)));
    }

    [Fact]
    public void Coverage_counts_the_night_until_the_batteries_run_flat()
    {
        // 300 EC lasts 300 s of a 600 s night: on for 1,200 + 300 of 1,800 s.
        Assert.Equal(1_500.0 / 1_800, VesselPower.Coverage(Budget(3, 0, 1, 300, 600, 1_200)), 9);
    }

    [Fact]
    public void Without_enough_sun_it_runs_only_as_much_as_it_makes()
    {
        // Makes half of what it uses in the day and nothing at night: on a quarter of the time with day = night.
        Assert.Equal(0.25, VesselPower.Coverage(Budget(0.5, 0, 1, 10_000, 600, 600)), 9);
    }
}
