using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core;

/// <summary>The craft's engines and mass, for how long its burns take (docs/MATH.md §7.1).</summary>
public sealed record BurnEngine(double MassT, double ThrustKn, double IspS)
{
    private double Exhaust => IspS * VesselAnalysis.G0;

    public static BurnEngine? From(VesselReport report) =>
        report is { FullThrustKn: > 0, EffectiveIspS: > 0, WetMassT: > 0 } ? new(report.WetMassT, report.FullThrustKn, report.EffectiveIspS) : null;

    /// <summary>Fuel burned (t) for <paramref name="dv"/> starting at <paramref name="massT"/>: m·(1 − e^(−Δv/vₑ)).</summary>
    public double Burned(double dv, double massT) => massT * (1 - Math.Exp(-dv / Exhaust));

    /// <summary>Seconds a burn of <paramref name="dv"/> takes from <paramref name="massT"/>: fuel burned ÷ fuel flow (F/vₑ).</summary>
    public double Seconds(double dv, double massT) => Burned(dv, massT) * Exhaust / ThrustKn;

    /// <summary>The Δv a burn of <paramref name="seconds"/> gives from <paramref name="massT"/>: vₑ·ln(m₀ / (m₀ − F·t/vₑ)).</summary>
    public double DeltaVIn(double seconds, double massT)
    {
        var burned = Math.Min(ThrustKn * seconds / Exhaust, 0.99 * massT);
        return Exhaust * Math.Log(massT / (massT - burned));
    }
}

/// <summary>
/// Long escape burns split into several shorter ones on earlier orbits (periapsis kicks, docs/MATH.md §3.12). A long burn
/// in a low orbit sweeps a big arc of it: held on the node, its second half pushes down towards the planet. Instead, prograde
/// kicks at the very same spot raise the apoapsis a step at a time (up to under the lowest moon), each orbit coming back
/// to that spot, and the last burn — what's left of the ejection — still happens at the planned time, in the planned
/// direction, so it leaves exactly as planned. The kicks are timed by fine-tuning their size so the orbits after them add
/// up to a whole number of the starting orbit.
/// </summary>
public static class LongBurns
{
    /// <summary>Burns longer than this are split, by default.</summary>
    public const double DefaultMaxBurnS = 180;

    /// <summary>
    /// The most of the orbit a kick may sweep, degrees (±15° about the node). Held on the node's fixed direction, a burn
    /// that far from it pushes 1 − cos 15° ≈ 3½ % sideways at its ends, about 1 % in all: a burn sweeping more throws the
    /// orbit off the plan. Burns are also kept under this where they're fastest, at the spot itself.
    /// </summary>
    public const double MaxArcDeg = 30;

    private static double ArcSeconds(double r, double speed) => MaxArcDeg * Math.PI / 180 * r / speed;

    /// <summary>
    /// <paramref name="burns"/> (from <paramref name="start"/> around <paramref name="around"/>) with each long escape burn
    /// split into apoapsis-raising kicks no longer than <paramref name="maxBurnS"/> and sweeping no more than
    /// <see cref="MaxArcDeg"/> of the orbit, none before
    /// <paramref name="earliestUt"/>. Returns the burns unchanged, with a null note, when nothing needs splitting.
    /// </summary>
    public static (IReadOnlyList<FlightBurn> Burns, string? Note) Split(IReadOnlyList<FlightBurn> burns, OrbitalElements start, CelestialBody around,
        IEnumerable<CelestialBody> bodies, BurnEngine engine, double maxBurnS, double earliestUt)
    {
        if (around.ParentId is null || maxBurnS <= 0) return (burns, null);
        var mu = around.Mu;
        var cap = ApoapsisCap(around, bodies);
        var orbit = start;
        var mass = engine.MassT;
        var result = new List<FlightBurn>();
        var notes = new List<string>();
        foreach (var b in burns.OrderBy(b => b.Ut))
        {
            if (b.ByReleasedCraft || b.Ut < orbit.EpochS) { result.Add(b); continue; }
            var s = Kepler.StateAt(orbit, mu, b.Ut);
            var dv = ToVector(s, b.Burn);
            var seconds = engine.Seconds(dv.Length, mass);
            var limit = Math.Min(maxBurnS, ArcSeconds(s.Position.Length, s.Velocity.Length));
            var kicks = seconds > limit * 1.05 && orbit.Eccentricity < 1 ? Kicks(orbit, s, dv, b, mu, cap, engine, mass, maxBurnS, earliestUt) : null;
            if (kicks is { } k)
            {
                result.AddRange(k.Burns);
                var last = engine.Seconds(k.Burns[^1].DeltaV, mass - engine.Burned(k.Burns.Take(k.Burns.Count - 1).Sum(x => x.DeltaV), mass));
                var note = $"\"{b.Title}\" would take {Min(seconds)}: it's split into {k.Count} apoapsis-raising burn{(k.Count == 1 ? "" : "s")} " +
                           $"at the same spot on the orbits before (up to {Km(cap - around.EquatorialRadiusM)}), then the rest at the planned time.";
                if (last > limit * 1.05)
                    note += $" That last burn still takes {Min(last)} (the escape itself can't be split): start it half early, hold the node, " +
                            "and re-plan afterwards to correct the course.";
                if (k.Short) note += " There wasn't time for enough kicks to keep each one short.";
                notes.Add(note);
            }
            else result.Add(b);
            orbit = Rendezvous.OrbitAfter(b.Ut, b.Burn, orbit, mu);
            mass -= engine.Burned(dv.Length, mass);
        }
        return notes.Count == 0 ? (burns, null) : (result, string.Join(" ", notes));
    }

    private sealed record KickPlan(List<FlightBurn> Burns, int Count, bool Short);

    private static KickPlan? Kicks(OrbitalElements orbit, StateVector s, Vector3d dv, FlightBurn burn, double mu, double cap, BurnEngine engine,
        double mass, double maxBurnS, double earliestUt)
    {
        var r = s.Position.Length;
        var v = s.Velocity.Length;
        var along = s.Velocity.Normalized;
        var prograde = Vector3d.Dot(dv, along);
        var after = Kepler.ElementsFrom(new StateVector(s.Position, s.Velocity + dv), mu, burn.Ut);
        // Only burns that leave (or climb past the cap), mostly prograde, from below the cap.
        if (prograde < 0.8 * dv.Length || ApoapsisR(orbit) >= cap || (after.Eccentricity < 1 && ApoapsisR(after) < cap)) return null;

        StateVector At(double speed) => new(s.Position, along * speed);
        // The prograde speed at this spot whose orbit reaches the cap, by bisection between now and escape.
        double lo = v, hi = Math.Sqrt(2 * mu / r);
        for (var i = 0; i < 60; i++)
        {
            var mid = (lo + hi) / 2;
            var o = Kepler.ElementsFrom(At(mid), mu, burn.Ut);
            if (o.Eccentricity < 1 && ApoapsisR(o) < cap) lo = mid; else hi = mid;
        }
        var kMax = Math.Min(lo - v, prograde);
        // Each kick is short enough to sweep no more than MaxArcDeg, even the last and fastest one.
        var perKick = engine.DeltaVIn(Math.Min(maxBurnS, ArcSeconds(r, lo)), mass);
        if (kMax < 0.25 * perKick) return null;

        var p0 = Kepler.OrbitalPeriod(orbit, mu);
        var passes = (int)Math.Floor((burn.Ut - earliestUt) / p0); // earlier passes over this spot still to come
        if (passes < 1) return null;
        var wanted = (int)Math.Ceiling(kMax / perKick);
        var n = Math.Min(wanted, passes);

        double Sum(double k)
        {
            var total = 0.0;
            for (var j = 1; j <= n; j++) total += Kepler.OrbitalPeriod(Kepler.ElementsFrom(At(v + k * j / n), mu, burn.Ut), mu);
            return total;
        }
        // The kicked orbits must add up to whole laps of the starting one, so the first kick is on a pass over the spot.
        var laps = Math.Min((int)Math.Floor(Sum(kMax) / p0), passes);
        if (laps < n) return null;
        double kLo = 0, kHi = kMax;
        for (var i = 0; i < 60; i++)
        {
            var mid = (kLo + kHi) / 2;
            if (Sum(mid) < laps * p0) kLo = mid; else kHi = mid;
        }
        var kTotal = (kLo + kHi) / 2;
        if (kTotal < 0.25 * perKick) return null;

        var burns = new List<FlightBurn>();
        var t = burn.Ut - laps * p0;
        var step = kTotal / n;
        for (var j = 1; j <= n; j++)
        {
            var before = At(v + step * (j - 1));
            burns.Add(new FlightBurn($"Raise apoapsis {j} of {n} (for \"{burn.Title}\")", t, NodeBurn.From(before, along * step))
            {
                Note = j == 1 ? "Prograde, at the same spot as the ejection: each orbit after it comes back there for the next." : null,
            });
            t += Kepler.OrbitalPeriod(Kepler.ElementsFrom(At(v + step * j), mu, burn.Ut), mu);
        }
        var last = At(v + kTotal);
        burns.Add(burn with { Burn = NodeBurn.From(last, s.Velocity + dv - last.Velocity) });
        return new KickPlan(burns, n, wanted > n);
    }

    /// <summary>The highest apoapsis radius for kicks: well under the lowest moon (its periapsis less 1.5 of its spheres), and 90% of the sphere.</summary>
    public static double ApoapsisCap(CelestialBody around, IEnumerable<CelestialBody> bodies)
    {
        var cap = 0.9 * around.SoiRadiusM;
        foreach (var moon in bodies.Where(m => m.ParentId == around.Id && m.Orbit is not null))
            cap = Math.Min(cap, Kepler.PeriapsisRadius(moon.Orbit!) - 1.5 * moon.SoiRadiusM);
        return cap;
    }

    private static double ApoapsisR(OrbitalElements o) => o.Eccentricity < 1 ? o.SemiMajorAxisM * (1 + o.Eccentricity) : double.PositiveInfinity;

    private static Vector3d ToVector(StateVector state, NodeBurn burn)
    {
        var prograde = state.Velocity.Normalized;
        var normal = Vector3d.Cross(state.Position, state.Velocity).Normalized;
        var radial = Vector3d.Cross(prograde, normal);
        return prograde * burn.Prograde + normal * burn.Normal + radial * burn.Radial;
    }

    private static string Min(double s) => s >= 90 ? $"{s / 60:0.#} min" : $"{s:0} s";
    private static string Km(double m) => $"{m / 1000:#,0} km";
}
