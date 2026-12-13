using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core.Ksp;

/// <summary>Where the player stands with an asteroid or comet (docs/ASTEROIDS.md "Tracking").</summary>
public enum AsteroidTracking
{
    /// <summary>Tracked in the Tracking Station: KSP shows its name, size and orbit, and keeps it while it's tracked.</summary>
    Tracked,
    /// <summary>Not tracked and its signal has run out: KSP removes it (the save may still have it until then).</summary>
    SignalLost,
    /// <summary>Only detected ("Unknown object"): the save knows its name, size and orbit, but the player doesn't yet. Fades.</summary>
    DetectedOnly,
    /// <summary>Known by name but not tracked (tracking was stopped): its orbit isn't shown, and it fades like an unknown one.</summary>
    Untracked,
    /// <summary>The player has it (docked to it, or it's been grabbed): its signal never runs out.</summary>
    Owned,
}

/// <summary>A close pass by Kerbin within the time looked at (docs/ASTEROIDS.md "Passes by Kerbin").</summary>
/// <param name="Ut">When the two are closest.</param>
/// <param name="MissM">How close they'd pass if Kerbin didn't pull it in: the straight-line miss distance from Kerbin's centre.</param>
/// <param name="VInfinityMs">Its speed relative to Kerbin there, what it arrives with.</param>
/// <param name="PeriapsisM">Its closest to Kerbin's centre once Kerbin's gravity bends its path; only inside the SOI.</param>
public sealed record KerbinPass(double Ut, double MissM, double VInfinityMs, double? PeriapsisM, bool InsideSoi);

/// <summary>A pass close enough to a planet or moon to enter its sphere of influence (docs/ASTEROIDS.md "Asteroids pane").</summary>
/// <param name="Body">The planet or moon passed.</param>
/// <param name="CaptureDvMs">The burn at its closest that leaves it caught, in an orbit reaching half the sphere of
/// influence out (MATH.md §13.3); null when it passes too low to catch (into the air, or into the ground).</param>
public sealed record BodyPass(string Body, double Ut, double MissM, double VInfinityMs, double PeriapsisM, double? CaptureDvMs,
    bool Hits, bool InAir);

/// <summary>
/// Asteroids and comets as the save has them (docs/ASTEROIDS.md): their class and size, what the player knows of them, and
/// when they pass Kerbin. Everything comes from the save, so it works with the game closed; kRPC doesn't list asteroids.
/// </summary>
public static class Asteroids
{
    public const int PresenceFlag = 1, NameFlag = 4, OrbitFlag = 8, AppearanceFlag = 16;

    /// <summary>KSP's size class letter (0 → A … 8 → I).</summary>
    public static string ClassLetter(int size) => size is >= 0 and <= 8 ? ((char)('A' + size)).ToString() : "?";

    /// <summary>
    /// About how big each class is across (m): the size of its drag cube in the stock part file
    /// (GameData/Squad/Parts/Misc/PotatoRoid/part.cfg, TypeA … TypeI).
    /// </summary>
    public static readonly double[] ClassSizeM = [2.5, 6, 13, 20.5, 35, 58.38, 97.3, 162.12, 270.2];

    /// <summary>
    /// The KSP wiki's mass estimate for classes A–D (t): wide, as masses vary a lot within a class. Null above D, where
    /// the wiki gives none; an E is at least as heavy as the heaviest D (<see cref="HeaviestD"/>).
    /// </summary>
    public static (double Low, double High)? MassRangeT(int size) => size switch
    {
        0 => (2.1, 9.5),
        1 => (9.5, 42.5),
        2 => (42.5, 190.6),
        3 => (190.6, 854),
        _ => null,
    };

    public const double HeaviestD = 854;

    /// <summary>The 150 t every asteroid's part holds in the save until KSP first loads it and works its real mass out.</summary>
    public const double PlaceholderMassT = 150;

    public static bool IsSpaceObject(SavedVessel vessel) => vessel.Type == "SpaceObject";

    public static bool IsComet(SavedVessel vessel) => vessel.Parts.FirstOrDefault()?.Name == "PotatoComet";

    /// <summary>
    /// What the player has of it. Tracking (the orbit flag, 8, set by Start Tracking) keeps it: only objects that aren't
    /// tracked fade, and KSP removes one once its signal runs out.
    /// </summary>
    public static AsteroidTracking TrackingOf(SavedDiscovery discovery, double ut) =>
        discovery.State < 0 ? AsteroidTracking.Owned
        : (discovery.State & OrbitFlag) != 0 ? AsteroidTracking.Tracked
        : discovery.LastObservedUt + discovery.LifetimeS < ut ? AsteroidTracking.SignalLost
        : (discovery.State & NameFlag) == 0 ? AsteroidTracking.DetectedOnly
        : AsteroidTracking.Untracked;

    /// <summary>Whether its signal can run out: anything not tracked and not yours.</summary>
    public static bool Fades(SavedDiscovery discovery) => discovery.State >= 0 && (discovery.State & OrbitFlag) == 0;

    /// <summary>When an object that isn't tracked fades out and KSP removes it (UT); null for tracked and owned ones.</summary>
    public static double? SignalEndsUt(SavedDiscovery discovery) =>
        Fades(discovery) ? discovery.LastObservedUt + discovery.LifetimeS : null;

    /// <summary>Its signal now, as KSP's tracking station shows it: time left over its full-strength lifetime (0 to 1); full while tracked.</summary>
    public static double SignalStrength(SavedDiscovery discovery, double ut) =>
        !Fades(discovery) ? 1
        : discovery.ReferenceLifetimeS > 0 ? Math.Clamp((discovery.LastObservedUt + discovery.LifetimeS - ut) / discovery.ReferenceLifetimeS, 0, 1) : 0;

    public static bool KnowsName(SavedVessel vessel) => vessel.Discovery is not { } d || d.State < 0 || (d.State & NameFlag) != 0;
    public static bool KnowsOrbit(SavedVessel vessel) => vessel.Discovery is not { } d || d.State < 0 || (d.State & OrbitFlag) != 0;
    public static bool KnowsSize(SavedVessel vessel) => vessel.Discovery is not { } d || d.State < 0 || (d.State & AppearanceFlag) != 0;

    /// <summary>What the player calls it: its name once known, else "Unknown object", as KSP does.</summary>
    public static string DisplayName(SavedVessel vessel) =>
        IsSpaceObject(vessel) && !KnowsName(vessel) ? "Unknown object" : vessel.Name;

    /// <summary>
    /// Its close passes by home over a time span, found by stepping both orbits round the Sun (KSP's own map can miss
    /// encounters between near-matching orbits, so it isn't relied on). Every <paramref name="stepS"/> the gap is measured;
    /// each dip is narrowed down to its closest, and its miss distance d and speed v∞ relative to home taken there, as if
    /// home had no gravity. Inside home's SOI the path is then bent by home's gravity: a hyperbola with miss distance d and
    /// v∞ has periapsis r_p = (−k + √(k² + 4d²)) / 2, k = 2μ / v∞². Every pass inside the SOI is kept; if there's none, the
    /// single closest.
    /// </summary>
    public static IReadOnlyList<KerbinPass> Passes(OrbitalElements asteroid, CelestialBody sun, CelestialBody home, double fromUt, double toUt,
        double stepS = 3600)
    {
        if (home.Orbit is not { } homeOrbit || sun.Mu <= 0 || toUt <= fromUt) return [];
        double Gap(double t) => (Kepler.StateAt(asteroid, sun.Mu, t).Position - Kepler.StateAt(homeOrbit, sun.Mu, t).Position).Length;

        var dips = new List<double>();
        var t0 = fromUt;
        var g0 = Gap(t0);
        var g1 = Gap(t0 + stepS);
        for (var t = t0 + stepS; t + stepS <= toUt; t += stepS)
        {
            var g2 = Gap(t + stepS);
            if (g1 <= g0 && g1 <= g2) dips.Add(t);
            (g0, g1) = (g1, g2);
        }

        var passes = new List<KerbinPass>();
        foreach (var dip in dips)
        {
            // Narrow down to the closest moment between the samples either side (the gap has one low point there).
            double lo = dip - stepS, hi = dip + stepS;
            for (var i = 0; i < 60; i++)
            {
                var m1 = lo + (hi - lo) / 3;
                var m2 = hi - (hi - lo) / 3;
                if (Gap(m1) < Gap(m2)) hi = m2; else lo = m1;
            }
            var ut = (lo + hi) / 2;
            var a = Kepler.StateAt(asteroid, sun.Mu, ut);
            var h = Kepler.StateAt(homeOrbit, sun.Mu, ut);
            var miss = (a.Position - h.Position).Length;
            var vInf = (a.Velocity - h.Velocity).Length;
            var inside = miss <= home.SoiRadiusM;
            double? pe = inside && vInf > 0 ? Periapsis(miss, vInf, home.Mu) : null;
            passes.Add(new KerbinPass(ut, miss, vInf, pe, inside));
        }
        var close = passes.Where(p => p.InsideSoi).ToList();
        return close.Count > 0 ? close : passes.OrderBy(p => p.MissM).Take(1).ToList();
    }

    /// <summary>
    /// The burn at the periapsis of a flyby that catches it: from the flyby's speed there, √(v∞² + 2μ/r_p), down to the
    /// speed of an orbit with that periapsis and its apoapsis at <paramref name="apoapsisM"/>, √(2μ·r_a / (r_p·(r_p + r_a))).
    /// </summary>
    public static double CaptureDv(double vInfinityMs, double periapsisM, double apoapsisM, double mu) =>
        Math.Sqrt(vInfinityMs * vInfinityMs + 2 * mu / periapsisM)
        - Math.Sqrt(2 * mu * apoapsisM / (periapsisM * (periapsisM + apoapsisM)));

    /// <summary>The periapsis of a flyby with miss distance <paramref name="missM"/> and speed <paramref name="vInfinityMs"/>: r_p = (−k + √(k² + 4d²)) / 2, k = 2μ / v∞².</summary>
    public static double Periapsis(double missM, double vInfinityMs, double mu)
    {
        var k = 2 * mu / (vInfinityMs * vInfinityMs);
        return (-k + Math.Sqrt(k * k + 4 * missM * missM)) / 2;
    }
}

/// <summary>
/// Finds an asteroid's passes through the spheres of influence of every planet and moon over a span of time
/// (docs/ASTEROIDS.md, MATH.md §13). Every body's place round the Sun is worked out once per step and kept, so many
/// asteroids can be checked against the same bodies cheaply. A planet is only checked when the asteroid's nearest and
/// farthest from the Sun come within its sphere of its orbit; a moon only when its planet is.
/// </summary>
public sealed class PassFinder
{
    private readonly CelestialBody _sun;
    private readonly IReadOnlyList<CelestialBody> _bodies;
    private readonly Dictionary<long, CelestialBody> _byId;
    private readonly double _fromUt, _toUt, _stepS;
    private readonly int _steps;
    private readonly Dictionary<long, Vector3d[]> _tracks = [];

    public PassFinder(CelestialBody sun, IEnumerable<CelestialBody> bodies, double fromUt, double toUt, double stepS = 3600)
    {
        _sun = sun;
        _bodies = bodies.Where(b => b.Orbit is not null && b.ParentId is not null && !b.IsCustomLocation).ToList();
        _byId = _bodies.Append(sun).GroupBy(b => b.Id).ToDictionary(g => g.Key, g => g.First());
        _fromUt = fromUt;
        _toUt = toUt;
        _stepS = stepS;
        _steps = Math.Max(0, (int)Math.Floor((toUt - fromUt) / stepS)) + 1;
    }

    public double FromUt => _fromUt;
    public double ToUt => _toUt;

    /// <summary>The bodies checked, planets first.</summary>
    public IReadOnlyList<CelestialBody> Bodies => _bodies;

    /// <summary>Where <paramref name="body"/> is relative to the Sun, and how fast, at <paramref name="ut"/>.</summary>
    public StateVector StateOf(CelestialBody body, double ut)
    {
        var pos = new Vector3d(0, 0, 0);
        var vel = new Vector3d(0, 0, 0);
        for (var b = body; b.Orbit is { } orbit && b.ParentId is { } parentId && _byId.TryGetValue(parentId, out var parent); b = parent)
        {
            var s = Kepler.StateAt(orbit, parent.Mu, ut);
            pos += s.Position;
            vel += s.Velocity;
        }
        return new StateVector(pos, vel);
    }

    private Vector3d[] Track(CelestialBody body)
    {
        if (_tracks.TryGetValue(body.Id, out var track)) return track;
        track = new Vector3d[_steps];
        for (var i = 0; i < _steps; i++) track[i] = StateOf(body, _fromUt + i * _stepS).Position;
        return _tracks[body.Id] = track;
    }

    private CelestialBody? PlanetOf(CelestialBody body)
    {
        var b = body;
        while (b.ParentId is { } p && p != _sun.Id && _byId.TryGetValue(p, out var parent)) b = parent;
        return b.ParentId == _sun.Id ? b : null;
    }

    /// <summary>Every pass of an asteroid round the Sun through a body's sphere of influence, in time order.</summary>
    public IReadOnlyList<BodyPass> Passes(OrbitalElements asteroid)
    {
        if (asteroid.Eccentricity >= 1 || asteroid.SemiMajorAxisM <= 0 || _steps < 3) return [];
        var nearest = asteroid.SemiMajorAxisM * (1 - asteroid.Eccentricity);
        var farthest = asteroid.SemiMajorAxisM * (1 + asteroid.Eccentricity);
        var planets = _bodies.Where(b => b.ParentId == _sun.Id && b.Orbit is { } o
                && o.SemiMajorAxisM * (1 - o.Eccentricity) - b.SoiRadiusM <= farthest
                && o.SemiMajorAxisM * (1 + o.Eccentricity) + b.SoiRadiusM >= nearest)
            .Select(b => b.Id).ToHashSet();
        var checks = _bodies.Where(b => PlanetOf(b) is { } planet && planets.Contains(planet.Id)).ToList();
        if (checks.Count == 0) return [];

        var mine = new Vector3d[_steps];
        for (var i = 0; i < _steps; i++) mine[i] = Kepler.StateAt(asteroid, _sun.Mu, _fromUt + i * _stepS).Position;

        var passes = new List<BodyPass>();
        foreach (var body in checks)
        {
            var track = Track(body);
            double Gap(int i) => (mine[i] - track[i]).Length;
            double GapAt(double t) => (Kepler.StateAt(asteroid, _sun.Mu, t).Position - StateOf(body, t).Position).Length;
            for (var i = 1; i + 1 < _steps; i++)
            {
                var g = Gap(i);
                // Only near the sphere is worth narrowing down: a body moves at most a few km/s against the asteroid.
                if (g > body.SoiRadiusM + 20_000 * _stepS || g > Gap(i - 1) || g > Gap(i + 1)) continue;
                double lo = _fromUt + (i - 1) * _stepS, hi = _fromUt + (i + 1) * _stepS;
                for (var k = 0; k < 60; k++)
                {
                    var m1 = lo + (hi - lo) / 3;
                    var m2 = hi - (hi - lo) / 3;
                    if (GapAt(m1) < GapAt(m2)) hi = m2; else lo = m1;
                }
                var ut = (lo + hi) / 2;
                var a = Kepler.StateAt(asteroid, _sun.Mu, ut);
                var b = StateOf(body, ut);
                var miss = (a.Position - b.Position).Length;
                if (miss > body.SoiRadiusM) continue;
                var vInf = (a.Velocity - b.Velocity).Length;
                var pe = vInf > 0 ? Asteroids.Periapsis(miss, vInf, body.Mu) : 0;
                var air = body.Atmosphere?.HeightM ?? 0;
                var hits = pe < body.EquatorialRadiusM;
                var inAir = !hits && pe < body.EquatorialRadiusM + air;
                double? capture = hits || inAir ? null : Asteroids.CaptureDv(vInf, pe, Math.Max(pe, body.SoiRadiusM / 2), body.Mu);
                passes.Add(new BodyPass(body.Name, ut, miss, vInf, pe, capture, hits, inAir));
            }
        }
        return passes.OrderBy(p => p.Ut).ToList();
    }
}
