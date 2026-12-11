using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core;

/// <summary>One piece of debris the sweep could go to next, planned as a rendezvous leg (one way of getting there).</summary>
/// <param name="Key">The caller's key for it (the Rendezvous pane's craft key).</param>
/// <param name="Phasing">The phasing pick the leg was planned with (null: the planner's own choice).</param>
public sealed record SweepCandidate(string Key, RendezvousTarget Target, LegPlan Leg, PhasingChoice? Phasing)
{
    public double DeltaV => Leg.TotalDv;
    public double ArrivalUt => Leg.ArrivalUt;

    /// <summary>Δv plus time to arrival priced at <paramref name="msPerHour"/>: the "balanced" measure. docs/DEBRIS-SWEEP.md.</summary>
    public double Score(double startUt, double msPerHour) => DeltaV + msPerHour * Math.Max(0, ArrivalUt - startUt) / 3600;
}

/// <summary>A pick offered for the next debris: what it's best at ("Cheapest", "Balanced", "Meets soonest", or several joined).</summary>
public sealed record SweepPick(string Label, SweepCandidate Candidate);

/// <summary>
/// The result of a search: the picks, best first (Balanced, then Cheapest, then Meets soonest, merged where they're the
/// same), and how much work it took: every piece of debris checked, how many were planned in full and how many the
/// plane-change floor ruled out.
/// </summary>
public sealed record SweepSearch(IReadOnlyList<SweepPick> Picks, int Checked, int Planned, int RuledOut, int Unreachable);

/// <summary>
/// The sweep's fuel picture after the meeting (the user's klaw method, docs/DEBRIS-SWEEP.md): fuel taken from the debris
/// through the klaw, whose engine makes the deorbit burn (the debris's own when it has one with fuel enough, else the
/// sweeper's, pushing both), and the sweeper's Δv before and after.
/// </summary>
/// <param name="Taken">Units moved from the debris to the sweeper, per resource (only what the sweeper's engines burn).</param>
/// <param name="DebrisEngine">The debris's engine that makes the deorbit burn; null when the sweeper makes it.</param>
/// <param name="DeorbitFuelT">Propellant the deorbit burn uses (t), from whichever craft's tanks make it.</param>
/// <param name="SweeperDvBefore">The sweeper's Δv at the meeting, before anything is moved (m/s).</param>
/// <param name="SweeperDvAfter">Its Δv once the debris is gone and it has climbed back (m/s).</param>
public sealed record SweepFuel(IReadOnlyList<FuelAmount> Taken, string? DebrisEngine, double DeorbitFuelT, double SweeperDvBefore, double SweeperDvAfter,
    double JoinedMassT)
{
    public bool DebrisDeorbits => DebrisEngine is not null;

    /// <summary>The sweeper runs dry before it has climbed back (it can't finish the sweep).</summary>
    public bool RunsDry => SweeperDvAfter < 0;
}

/// <summary>
/// Debris sweeping: picking the next piece to go to (Δv against time to arrival), and the sweep after the meeting —
/// grab it with the klaw, take its fuel, drop its periapsis deep into the air, let go, and climb back to a safe orbit.
/// docs/DEBRIS-SWEEP.md; the formulas are in docs/MATH.md §4.8.
/// </summary>
public static class DebrisSweep
{
    /// <summary>An hour of waiting is worth this much Δv by default (m/s): a day = 120 m/s. 100 m/s to meet in 2 h beats 20 m/s to meet in a day.</summary>
    public const double DefaultMsPerHour = 5;

    /// <summary>
    /// After the deorbit burn, the sweeper lets go and climbs back this long later (s). Soon matters: the deorbit leaves both
    /// craft heading down from there, and in low orbit the climb from 80 km back to a 75 km periapsis costs 48 m/s after
    /// 30 s, 53 m/s after a minute and 86 m/s after two (docs/MATH.md §4.8).
    /// </summary>
    public const double ReleaseS = 30;

    /// <summary>Letting go below the climb's periapsis: it climbs to this far under the height it lets go at instead.</summary>
    public const double ClimbBelowReleaseM = 500;

    /// <summary>How many candidates are planned in full at once.</summary>
    private static int Batch => Math.Max(4, Environment.ProcessorCount);

    /// <summary>
    /// Where the debris's periapsis is dropped to: deep enough in the air that KSP removes it on rails and it burns up
    /// (22 km on Kerbin, the user's 20–25 km), or into the ground on a body without air.
    /// </summary>
    public static double DeorbitPeriapsisAltitudeM(CelestialBody body) =>
        body.AtmosphereHeightM > 0 ? Math.Round(body.AtmosphereHeightM * 0.314 / 1000) * 1000 : 0;

    /// <summary>The periapsis the sweeper climbs back to: 4 km over the lowest safe pass (75 km on Kerbin). Not circular; just stable.</summary>
    public static double ClimbPeriapsisAltitudeM(CelestialBody body) => Rendezvous.LowestPassRadiusM(body) - body.EquatorialRadiusM + 4_000;

    /// <summary>
    /// The cheapest a meeting could possibly be, from the plane change alone: turning the velocity through the angle Δi
    /// between the orbit planes costs at least 2·v·sin(Δi/2), and v is at least the slower of the two orbits' apoapsis
    /// speeds. A piece whose floor is already over the best pick's whole score can't win, so it isn't planned in full.
    /// docs/MATH.md §4.8.
    /// </summary>
    public static double PlaneChangeFloor(OrbitalElements chaser, OrbitalElements target, double mu)
    {
        var di = Rendezvous.RelativeInclinationDeg(chaser, target, mu) * Math.PI / 180;
        var v = Math.Min(ApoapsisSpeed(chaser, mu), ApoapsisSpeed(target, mu));
        return 2 * v * Math.Sin(di / 2);
    }

    private static double ApoapsisSpeed(OrbitalElements o, double mu) =>
        Math.Sqrt(mu * (1 - o.Eccentricity) / (o.SemiMajorAxisM * (1 + o.Eccentricity)));

    /// <summary>
    /// The next debris to sweep, from <paramref name="chaser"/>'s orbit at <paramref name="startUt"/>. Every piece is
    /// checked: its plane-change floor first, cheapest first, then planned in full (the planner's own phasing pick, waiting
    /// instead, and the soonest phasing orbit) until the floor of the next one is over the best Balanced score so far.
    /// </summary>
    public static SweepSearch Nearest(CelestialBody body, OrbitalElements chaser, IReadOnlyList<(string Key, RendezvousTarget Target)> debris, double startUt,
        double msPerHour = DefaultMsPerHour, CancellationToken cancel = default)
    {
        var mu = body.Mu;
        var floor = Rendezvous.LowestPassRadiusM(body);
        var unreachable = 0;
        var ordered = new List<(string Key, RendezvousTarget Target, double Floor)>();
        foreach (var (key, target) in debris)
        {
            // Already dipping into the air (or low over the ground): it comes down by itself, and meeting it there isn't safe.
            if (Kepler.PeriapsisRadius(target.Orbit) < floor) { unreachable++; continue; }
            ordered.Add((key, target, PlaneChangeFloor(chaser, target.Orbit, mu)));
        }
        ordered.Sort((a, b) => a.Floor.CompareTo(b.Floor));

        var candidates = new List<SweepCandidate>();
        var best = double.PositiveInfinity;
        var planned = 0;
        var i = 0;
        while (i < ordered.Count && ordered[i].Floor < best)
        {
            cancel.ThrowIfCancellationRequested();
            var batch = ordered.Skip(i).Take(Batch).TakeWhile(c => c.Floor < best).ToList();
            i += batch.Count;
            var found = new List<SweepCandidate>[batch.Count];
            Parallel.For(0, batch.Count, new ParallelOptions { CancellationToken = cancel }, j =>
                found[j] = Ways(body, chaser, batch[j].Key, batch[j].Target, startUt));
            planned += batch.Count;
            foreach (var ways in found)
            foreach (var c in ways)
            {
                candidates.Add(c);
                best = Math.Min(best, c.Score(startUt, msPerHour));
            }
            unreachable += found.Count(f => f.Count == 0);
        }

        return new SweepSearch(Picks(candidates, startUt, msPerHour), debris.Count, planned, ordered.Count - i, unreachable);
    }

    /// <summary>
    /// The ways of meeting one piece: the planner's own pick, waiting for the window instead, and the phasing orbit that
    /// meets soonest. The same leg twice is kept once; a way that can't be planned is left out.
    /// </summary>
    public static List<SweepCandidate> Ways(CelestialBody body, OrbitalElements chaser, string key, RendezvousTarget target, double startUt)
    {
        var ways = new List<SweepCandidate>();
        void Add(PhasingChoice? phasing)
        {
            try
            {
                var leg = Rendezvous.PlanLeg(body, chaser, target, startUt, phasing);
                if (ways.Any(w => Math.Abs(w.ArrivalUt - leg.ArrivalUt) < 1 && Math.Abs(w.DeltaV - leg.TotalDv) < 0.1)) return;
                ways.Add(new SweepCandidate(key, target, leg, phasing ?? leg.Phasing?.Choice ?? PhasingChoice.None));
            }
            catch (ArgumentException)
            {
                // No intercept this way (flying in step with it, or every path dips into the air).
            }
        }
        Add(null);
        var auto = ways.FirstOrDefault();
        if (auto?.Leg.Phasing is not null) Add(PhasingChoice.None);
        if (auto?.Leg.PhasingOptions.OrderBy(o => o.DepartureUt).FirstOrDefault() is { } soonest && soonest.Choice != auto.Leg.Phasing?.Choice)
            Add(soonest.Choice);
        return ways;
    }

    /// <summary>
    /// Balanced (the lowest Δv + time score), Cheapest (the lowest Δv) and Meets soonest (the earliest arrival among those
    /// whose Δv alone is no more than the Balanced pick's whole score: anything dearer isn't worth the time it saves).
    /// The same candidate under two labels is shown once, its labels joined.
    /// </summary>
    public static IReadOnlyList<SweepPick> Picks(IReadOnlyList<SweepCandidate> candidates, double startUt, double msPerHour)
    {
        if (candidates.Count == 0) return [];
        var balanced = candidates.MinBy(c => c.Score(startUt, msPerHour))!;
        var cheapest = candidates.MinBy(c => c.DeltaV)!;
        var limit = balanced.Score(startUt, msPerHour);
        var soonest = candidates.Where(c => c.DeltaV <= limit + 1e-9).MinBy(c => c.ArrivalUt)!;
        var picks = new List<SweepPick>();
        foreach (var (label, c) in new[] { ("Balanced", balanced), ("Cheapest", cheapest), ("Meets soonest", soonest) })
        {
            var same = picks.FindIndex(p => p.Candidate == c);
            if (same >= 0) picks[same] = picks[same] with { Label = picks[same].Label + ", " + label.ToLowerInvariant() };
            else picks.Add(new SweepPick(label, c));
        }
        return picks;
    }

    /// <summary>
    /// The climb back after letting go: a burn <see cref="ReleaseS"/> after the deorbit burn that raises the sweeper's
    /// periapsis back to <paramref name="periapsisAltitudeM"/>, or to <see cref="ClimbBelowReleaseM"/> under the height it
    /// lets go at when that's lower (a burn can't raise the periapsis above where it's made). It's made along the horizon (in the orbit plane, square to
    /// the radius), not prograde: the periapsis follows the angular momentum h = r·v_horizontal, and two minutes past the
    /// deorbit point the path already tilts down, so a prograde burn spends part of itself on the climb rate. Its size is
    /// found by bisection (the periapsis rises steadily with it). docs/MATH.md §4.8.
    /// </summary>
    public static Maneuver ClimbBack(CelestialBody body, OrbitalElements afterDeorbit, double ut, double periapsisAltitudeM)
    {
        var mu = body.Mu;
        var s = Kepler.StateAt(afterDeorbit, mu, ut);
        // No burn lifts the periapsis above where it's made: from debris met low (a 72 km orbit), it climbs to just under
        // where it lets go instead, so long as that's still above the lowest safe pass.
        var want = Math.Min(body.EquatorialRadiusM + periapsisAltitudeM, s.Position.Length - ClimbBelowReleaseM);
        if (want < Rendezvous.LowestPassRadiusM(body))
            throw new ArgumentException($"It lets go only {(s.Position.Length - body.EquatorialRadiusM) / 1000:0.#} km up, too low to climb back above the air. " +
                                        "Pick another piece.");
        var up = s.Position.Normalized;
        var horizontal = (s.Velocity - up * Vector3d.Dot(s.Velocity, up)).Normalized;
        double Pe(double dv) => Kepler.PeriapsisRadius(Kepler.ElementsFrom(new StateVector(s.Position, s.Velocity + horizontal * dv), mu, ut));
        double lo = 0, hi = 50;
        while (Pe(hi) < want && hi < 5_000) hi *= 2;
        if (Pe(hi) < want) throw new ArgumentException("No burn along the horizon raises the periapsis that far from here.");
        for (var k = 0; k < 60; k++)
        {
            var mid = 0.5 * (lo + hi);
            if (Pe(mid) < want) lo = mid; else hi = mid;
        }
        var dvVec = horizontal * hi;
        var after = Kepler.ElementsFrom(new StateVector(s.Position, s.Velocity + dvVec), mu, ut);
        return new Maneuver(ManeuverKind.ClimbBack, ut, NodeBurn.From(s, dvVec),
            after.SemiMajorAxisM * (1 - after.Eccentricity) - body.EquatorialRadiusM,
            after.SemiMajorAxisM * (1 + after.Eccentricity) - body.EquatorialRadiusM);
    }

    /// <summary>The sizes a klaw can hold: 1.25 m and up, and the Mk2/Mk3 spaceplane hulls.</summary>
    private static readonly HashSet<string> GraspableProfiles = ["size1", "size1p5", "size2", "size3", "size4", "size5", "mk2", "mk3"];

    /// <summary>
    /// Whether a klaw has something to hold on this debris: a tank, an engine or a pod/probe core of 1.25 m or more. A
    /// lone decoupler, nose cone, fairing base or small part is too small or too thin (2026-11-20: a piece that was just a
    /// decoupler). Parts the catalog doesn't know count as graspable, so a piece is never hidden for want of data.
    /// </summary>
    public static bool Graspable(SavedVessel debris, PartCatalog catalog)
    {
        if (catalog.IsEmpty || debris.Parts.Count == 0) return true;
        foreach (var saved in debris.Parts)
        {
            if (catalog.Part(saved.Name) is not { } part) return true;
            var body = part.Engines.Count > 0 || part.CrewCapacity > 0 || part.Category == "Pods"
                       || part.Resources.Any(r => r.MaxAmount > 0 && r.Name is not ("ElectricCharge" or "Ablator"));
            var profiles = part.BulkheadProfiles ?? [];
            if (body && (profiles.Count == 0 || profiles.Any(GraspableProfiles.Contains))) return true;
        }
        return false;
    }

    /// <summary>
    /// The fuel side of a sweep, in the order it's flown: the klaw is on, so fuel is moved from the debris into the
    /// sweeper's tanks (only what its engines burn, up to the room it has), keeping back what the debris's own engine
    /// needs when it can make the deorbit burn for both craft; otherwise the sweeper's engine makes it, pushing both. Then
    /// the sweeper lets go and climbs back alone. Every burn: m_fuel = m₀·(1 − e^(−Δv/(Isp·g₀))). docs/MATH.md §4.8.
    /// </summary>
    public static SweepFuel Fuel(VesselReport sweeper, VesselReport debris, PartCatalog catalog, double deorbitDv, double climbDv)
    {
        var g0 = VesselAnalysis.G0;
        var joined = sweeper.WetMassT + debris.WetMassT;
        var sweeperDvBefore = sweeper.DeltaVVacuum;

        // The debris's engine makes the deorbit burn when it has the fuel for it, pushing both craft.
        var debrisNeeds = debris.EffectiveIspS > 0 && debris.DeltaVVacuum > 0
            ? FuelPlan.Split(debris, catalog, joined * (1 - Math.Exp(-deorbitDv / (debris.EffectiveIspS * g0)))).ToList()
            : null;
        var debrisDeorbits = debrisNeeds is not null && debrisNeeds.All(n => (debris.Resources.FirstOrDefault(r => r.Name == n.Resource)?.Amount ?? 0) >= n.Units);
        var keep = debrisDeorbits ? debrisNeeds!.ToDictionary(n => n.Resource, n => n.Units) : [];

        // What the sweeper burns, and the room it has for each.
        var burns = sweeper.Engines.Where(e => e.CountedForDeltaV).SelectMany(e => e.Propellants.Select(p => p.Name)).Distinct().ToList();
        var taken = new List<FuelAmount>();
        foreach (var name in burns)
        {
            var mine = sweeper.Resources.FirstOrDefault(r => r.Name == name);
            var room = mine is null ? 0 : Math.Max(0, mine.MaxAmount - mine.Amount);
            var there = Math.Max(0, (debris.Resources.FirstOrDefault(r => r.Name == name)?.Amount ?? 0) - keep.GetValueOrDefault(name));
            var units = Math.Min(room, there);
            if (units > 1e-6) taken.Add(new FuelAmount(name, catalog.DisplayName(name), units, units * catalog.Density(name)));
        }
        var takenT = taken.Sum(t => t.MassT);

        // The sweeper's propellant and mass as the burns go.
        var sweeperMass = sweeper.WetMassT + takenT;
        var propellant = sweeper.PropellantMassT + takenT;
        var exhaust = sweeper.EffectiveIspS * g0;
        double deorbitFuel;
        if (debrisDeorbits)
            deorbitFuel = debrisNeeds!.Sum(n => n.MassT);
        else
        {
            // Moving fuel between the two doesn't change their total: the burn pushes the joined mass.
            deorbitFuel = joined * (1 - Math.Exp(-deorbitDv / Math.Max(1e-9, exhaust)));
            sweeperMass -= deorbitFuel;
            propellant -= deorbitFuel;
        }
        var climbFuel = sweeperMass * (1 - Math.Exp(-climbDv / Math.Max(1e-9, exhaust)));
        sweeperMass -= climbFuel;
        propellant -= climbFuel;
        var after = exhaust <= 0 ? 0
            : propellant < 0 ? -1
            : exhaust * Math.Log(sweeperMass / Math.Max(1e-9, sweeperMass - propellant));
        return new SweepFuel(taken, debrisDeorbits ? debris.Engines.FirstOrDefault(e => e.CountedForDeltaV)?.Title : null, deorbitFuel, sweeperDvBefore, after, joined);
    }
}
