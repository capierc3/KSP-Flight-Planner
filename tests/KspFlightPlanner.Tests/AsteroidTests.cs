using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Tests;

/// <summary>Asteroids from the save: what the player knows of them, and their passes by Kerbin (docs/ASTEROIDS.md).</summary>
public sealed class AsteroidTests
{
    private static readonly CelestialBody Kerbol = new() { Id = 1, Name = "Kerbol", Mu = 1.1723328e18, EquatorialRadiusM = 261_600_000, SoiRadiusM = 1e15 };
    private static readonly CelestialBody Kerbin = new()
    {
        Id = 2, Name = "Kerbin", ParentId = 1, IsDefault = true, Mu = 3.5316e12, EquatorialRadiusM = 600_000, SoiRadiusM = 84_159_286,
        Orbit = new OrbitalElements(13_599_840_256, 0, 0, 0, 0, 0),
    };

    private const string Save = """
        GAME
        {
            FLIGHTSTATE
            {
                UT = 1000
                VESSEL
                {
                    pid = a1
                    persistentId = 11
                    name = Ast. TFF-207
                    type = SpaceObject
                    sit = ORBITING
                    ORBIT
                    {
                        SMA = 14155441544.5
                        ECC = 0.05
                        INC = 0.5
                        LPE = 168
                        LAN = 224
                        MNA = 0.68
                        EPH = 0
                        REF = 0
                    }
                    PART
                    {
                        name = PotatoRoid
                        mass = 150
                    }
                    DISCOVERY
                    {
                        state = 29
                        lastObservedTime = 400
                        lifetime = 2000
                        refTime = 4000
                        size = 3
                    }
                }
                VESSEL
                {
                    pid = a2
                    name = Ast. EIQ-228
                    type = SpaceObject
                    sit = ORBITING
                    PART
                    {
                        name = PotatoRoid
                        mass = 150
                    }
                    DISCOVERY
                    {
                        state = 1
                        lastObservedTime = 400
                        lifetime = 100
                        refTime = 4000
                        size = 0
                    }
                }
            }
        }
        """;

    [Fact]
    public void Reads_discovery_and_keeps_the_unknown_hidden()
    {
        var save = KspSaveReader.Parse(Save);
        var tracked = save.Vessels.Single(v => v.Id == "a1");
        var unknown = save.Vessels.Single(v => v.Id == "a2");

        Assert.Equal(new SavedDiscovery(29, 400, 2000, 4000, 3), tracked.Discovery);
        Assert.False(tracked.AsteroidLoaded);
        Assert.Equal(AsteroidTracking.Tracked, Asteroids.TrackingOf(tracked.Discovery!, 1000));
        // Tracked: KSP keeps it, whatever its lifetime says.
        Assert.Null(Asteroids.SignalEndsUt(tracked.Discovery!));
        Assert.Equal(AsteroidTracking.Tracked, Asteroids.TrackingOf(tracked.Discovery!, 1e9));
        Assert.Equal("Ast. TFF-207", Asteroids.DisplayName(tracked));
        Assert.Equal("D", Asteroids.ClassLetter(tracked.Discovery!.Size));

        // Only detected: KSP shows an "Unknown object", without its size or orbit, though the save has them.
        Assert.Equal(AsteroidTracking.DetectedOnly, Asteroids.TrackingOf(unknown.Discovery!, 450));
        // Not tracked, it fades: its signal is the time left over the full lifetime, (500 − 450) / 4000.
        Assert.Equal(500, Asteroids.SignalEndsUt(unknown.Discovery!));
        Assert.Equal(0.0125, Asteroids.SignalStrength(unknown.Discovery!, 450), 6);
        Assert.Equal("Unknown object", Asteroids.DisplayName(unknown));
        Assert.False(Asteroids.KnowsSize(unknown));
        Assert.False(Asteroids.KnowsOrbit(unknown));
    }

    [Fact]
    public void Only_untracked_ones_fade_out_and_an_owned_one_never_does()
    {
        Assert.Equal(AsteroidTracking.Tracked, Asteroids.TrackingOf(new SavedDiscovery(29, 400, 100, 4000, 3), 1000));
        // Tracking stopped (21: presence, name, size, no orbit): it fades like an unknown one.
        Assert.Equal(AsteroidTracking.Untracked, Asteroids.TrackingOf(new SavedDiscovery(21, 400, 1000, 4000, 3), 1000));
        Assert.Equal(AsteroidTracking.SignalLost, Asteroids.TrackingOf(new SavedDiscovery(21, 400, 100, 4000, 3), 1000));
        Assert.Equal(AsteroidTracking.SignalLost, Asteroids.TrackingOf(new SavedDiscovery(1, 400, 100, 4000, 3), 1000));
        Assert.Equal(AsteroidTracking.Owned, Asteroids.TrackingOf(new SavedDiscovery(-1, 400, 100, 4000, 3), 1e9));
        Assert.Null(Asteroids.SignalEndsUt(new SavedDiscovery(-1, 400, 100, 4000, 3)));
    }

    [Fact]
    public void Gravity_bends_a_flyby_closer_than_its_miss_distance()
    {
        // Kerbin, 200 m/s far out, aimed 26,208 km from its centre: k = 2μ/v∞² = 176,580 km, r_p = (−176,580 + √(176,580² + 4 · 26,208²)) / 2 ≈ 3,808 km.
        var pe = Asteroids.Periapsis(26_208_000, 200, Kerbin.Mu);
        Assert.InRange(pe, 3_805_000, 3_810_000);
        // Fast enough, gravity hardly bends it.
        Assert.InRange(Asteroids.Periapsis(26_208_000, 20_000, Kerbin.Mu), 26_190_000, 26_208_000);
    }

    [Fact]
    public void Finds_the_pass_of_an_object_a_little_ahead_of_kerbin_on_a_slightly_bigger_orbit()
    {
        // Same plane, 1% eccentric, periapsis just inside Kerbin's orbit: it drifts by Kerbin and the step search finds the pass.
        var a = Kerbin.Orbit!.SemiMajorAxisM * 1.01;
        var asteroid = new OrbitalElements(a, 0.0095, 0, 0, 0, 0.05);
        var year = 2 * Math.PI * Math.Sqrt(Math.Pow(Kerbin.Orbit.SemiMajorAxisM, 3) / Kerbol.Mu);
        var passes = Asteroids.Passes(asteroid, Kerbol, Kerbin, 0, 4 * year, 6 * 3600);

        Assert.NotEmpty(passes);
        var pass = passes[0];
        // Its closest by straight lines matches the gap found by sampling the two orbits finely around it.
        var fine = Enumerable.Range(-200, 401).Select(i => pass.Ut + i * 60.0)
            .Min(t => (Core.Kepler.StateAt(asteroid, Kerbol.Mu, t).Position - Core.Kepler.StateAt(Kerbin.Orbit, Kerbol.Mu, t).Position).Length);
        Assert.InRange(pass.MissM, fine - 1_000, fine + 1);
    }

    [Fact]
    public void Catching_it_takes_the_flyby_speed_down_to_an_orbit_reaching_half_the_sphere()
    {
        // TFF-207's pass: r_p = 3,293 km from Kerbin's centre, v∞ 185 m/s. Flyby speed √(185² + 2μ/r_p) = 1,476.2 m/s; an
        // orbit from r_p out to r_a = 42,080 km is √(2μ·r_a / (r_p·(r_p + r_a))) = 1,410.4 m/s: about 66 m/s.
        var dv = Asteroids.CaptureDv(185, 3_293_000, Kerbin.SoiRadiusM / 2, Kerbin.Mu);
        Assert.InRange(dv, 65, 67);
        // Slower ones are cheaper to catch.
        Assert.True(Asteroids.CaptureDv(100, 3_293_000, Kerbin.SoiRadiusM / 2, Kerbin.Mu) < dv);
    }

    [Fact]
    public void The_pass_finder_finds_passes_by_moons_and_skips_planets_too_far_away()
    {
        var mun = new CelestialBody
        {
            Id = 3, Name = "Mun", ParentId = 2, Mu = 6.5138398e10, EquatorialRadiusM = 200_000, SoiRadiusM = 2_429_559,
            Orbit = new OrbitalElements(12_000_000, 0, 0, 0, 0, 0),
        };
        var jool = new CelestialBody
        {
            Id = 4, Name = "Jool", ParentId = 1, Mu = 2.82528e14, EquatorialRadiusM = 6_000_000, SoiRadiusM = 2_455_985_200,
            Orbit = new OrbitalElements(68_773_560_320, 0.05, 1.304, 52, 0, 0.1),
        };
        // An asteroid on Kerbin's own orbit a little behind it, put where the Mun will be: start from the Mun's place
        // round the Sun a day ahead, moving with it, and run it back a day.
        var finder = new PassFinder(Kerbol, [Kerbin, mun, jool], 0, 6 * 21_600, 600);
        var at = finder.StateOf(mun, 21_600);
        var kerbinAt = finder.StateOf(Kerbin, 21_600);
        var asteroid = Core.Kepler.ElementsFrom(new Core.StateVector(at.Position + new Core.Vector3d(0, 0, 500_000),
            kerbinAt.Velocity + (at.Velocity - kerbinAt.Velocity) * 0.2), Kerbol.Mu, 21_600);

        var passes = finder.Passes(asteroid);

        Assert.Contains(passes, p => p.Body == "Mun" && p.MissM < 1_000_000);
        Assert.DoesNotContain(passes, p => p.Body == "Jool");
    }

    [Fact]
    public void A_pass_by_kerbin_makes_a_capture_mission_that_waits_in_low_orbit()
    {
        var save = KspSaveReader.Parse(Save);
        var asteroid = save.Vessels.Single(v => v.Id == "a1");
        var bodies = new Dictionary<string, CelestialBody> { ["Kerbol"] = Kerbol, ["Kerbin"] = Kerbin };
        var pass = new BodyPass("Kerbin", 5_000_000, 26_208_000, 185, 3_293_000, 66, false, false);

        var plan = AsteroidMissions.Plan(asteroid, pass, "Protogen", bodies, Core.GameCalendar.Kerbin);

        Assert.Equal("Capture Ast. TFF-207", plan.Name);
        Assert.Equal(["kerbin.surface", "kerbin.lo"], plan.Definition.Stops.Select(s => s.NodeKey));
        Assert.Contains("2,693 km up", plan.Definition.Stops[1].Note);
        Assert.Contains("66 m/s", plan.Definition.Stops[1].Events![0].Note);
        Assert.Contains("class D", plan.Definition.Notes);
        Assert.Equal("Capture Ast. TFF-207", plan.Objective.Title);
    }

    [Fact]
    public void Without_a_pass_the_mission_meets_it_in_its_own_orbit_linked_to_the_save()
    {
        var save = KspSaveReader.Parse(Save);
        var asteroid = save.Vessels.Single(v => v.Id == "a1");
        var bodies = new Dictionary<string, CelestialBody> { ["Kerbol"] = Kerbol, ["Kerbin"] = Kerbin };

        var plan = AsteroidMissions.Plan(asteroid, null, "Protogen", bodies, Core.GameCalendar.Kerbin);

        Assert.Equal("Meet Ast. TFF-207", plan.Name);
        var place = Assert.Single(plan.Definition.Places!);
        Assert.True(place.IsMissionPlace);
        Assert.Equal(("Protogen", "a1"), (place.KspSave, place.KspVesselId));
        Assert.Equal(place.Key, plan.Definition.Stops[1].NodeKey);
    }
}
