using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core;

/// <summary>What a hand-over check found: reasons not to start it, and things to tell the player before they confirm.</summary>
public sealed record TrafficCheck(IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings)
{
    public bool CanStart => Problems.Count == 0;
}

/// <summary>
/// Mission steps flown by a Traffic Controller in the game (docs/ROCKETS-AND-MISSIONS.md, "Steps flown by Traffic Control").
/// The planner plans each step from the craft's real orbit at the moment it's handed over; the add-on flies its burns on
/// rails. These are the rules for which steps it can fly and when a hand-over is safe.
/// </summary>
public static class MissionTraffic
{
    /// <summary>The first burn must be at least this far off when handed over: time for the add-on to take it.</summary>
    public const double MinLeadS = 60;

    /// <summary>An orbit whose sides differ by more than this isn't round: the player may still be circularizing.</summary>
    public const double RoundM = 5_000;

    /// <summary>Engines making more than this (kN) are running.</summary>
    public const double RunningKn = 0.01;

    /// <summary>
    /// The steps a Traffic Controller can fly: a trip to another body's orbit, an orbit change and a meeting. A launch,
    /// a landing, a release or a stop flown by hand stays with the player; so does a satellite release (each satellite
    /// flies its own burn).
    /// </summary>
    public static bool TrafficCanFly(MissionStep step) =>
        step.Kind is MissionStepKind.Trip or MissionStepKind.ChangeOrbit or MissionStepKind.Rendezvous;

    /// <summary>
    /// Whether a trip the add-on is flying (its line's "→ <paramref name="destination"/>") is <paramref name="step"/>: a
    /// meeting goes to the step's target ship (by its name in the game now, <paramref name="targetName"/>, or the
    /// mission's), a trip or orbit change to "&lt;body&gt; orbit". Names are matched ignoring case.
    /// </summary>
    public static bool TripFliesStep(MissionStep step, string destination, string? targetName = null)
    {
        if (!TrafficCanFly(step)) return false;
        bool Same(string? a) => a is not null && string.Equals(a.Trim(), destination.Trim(), StringComparison.OrdinalIgnoreCase);
        return step.Kind == MissionStepKind.Rendezvous
            ? Same(targetName) || Same(step.Target?.Name)
            : Same($"{step.BodyName} orbit");
    }

    /// <summary>
    /// Whether a trip the add-on is flying is step <paramref name="index"/> of <paramref name="steps"/>, flown by vessel
    /// <paramref name="tag"/>. As <see cref="TripFliesStep(MissionStep, string, string?)"/>, and also a trip straight to a
    /// ship for a trip or orbit change whose stop then has the vessel dock with that ship: the add-on gets there and docks
    /// in one go. <paramref name="nameOfTag"/> gives a mission vessel's name in the game now.
    /// </summary>
    public static bool TripFliesStep(IReadOnlyList<MissionStep> steps, int index, string tag, string destination, Func<string, string?> nameOfTag,
        string? targetName = null)
    {
        if (steps.ElementAtOrDefault(index) is not { } step) return false;
        if (TripFliesStep(step, destination, targetName)) return true;
        if (step.Kind is not (MissionStepKind.Trip or MissionStepKind.ChangeOrbit)) return false;
        return steps.Skip(index + 1).TakeWhile(s => s.StopIndex == step.StopIndex && s.Kind == MissionStepKind.Event)
            .Any(s => s.Event is { Kind: StopEventKind.Dock, Other: { } other } e && e.Vessel == tag
                      && nameOfTag(other) is { } otherName && string.Equals(otherName.Trim(), destination.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether <paramref name="step"/>, planned as <paramref name="plan"/> from the craft's real situation
    /// <paramref name="here"/>, can be handed to a Traffic Controller now.
    /// </summary>
    /// <param name="body">The body the craft is around.</param>
    /// <param name="destination">The body the step ends at.</param>
    /// <param name="thrustKn">The craft's engines' thrust now, when it's the one being flown (null: not known).</param>
    /// <param name="deltaV">The craft's whole Δv as the save last recorded it (null: not known). More than that stops it;
    /// eating into the last <see cref="TripPlanner.LeaveSoonMargin"/> of it only warns.</param>
    public static TrafficCheck Check(MissionStep step, MissionStepPlan plan, MissionSituation here, CelestialBody body, CelestialBody destination,
        double? thrustKn, double? deltaV)
    {
        var problems = new List<string>();
        var warnings = new List<string>();
        if (!TrafficCanFly(step)) problems.Add("Traffic Control doesn't fly this kind of step: fly it by hand.");
        if (!plan.IsPlanned) problems.Add($"It couldn't be planned: {plan.Problem}");
        if (here.Landed) problems.Add($"The craft is on the ground on {here.BodyName}.");
        if (thrustKn is > RunningKn) problems.Add("Its engines are running: finish the burn and cut the throttle first.");
        if (problems.Count > 0) return new TrafficCheck(problems, warnings);

        if (here.Orbit is not { } orbit)
            problems.Add("The craft's orbit isn't known.");
        else
        {
            var pe = Kepler.PeriapsisRadius(orbit) - body.EquatorialRadiusM;
            var floor = Math.Max(body.AtmosphereHeightM, 0) + (body.AtmosphereHeightM > 0 ? 0 : 3_000);
            if (pe < floor)
                problems.Add(body.AtmosphereHeightM > 0
                    ? $"Its periapsis ({Km(pe)}) is inside {body.Name}'s atmosphere: get to a stable orbit first."
                    : $"Its periapsis ({Km(pe)}) is too close to {body.Name}'s surface: get to a stable orbit first.");
            if (orbit.Eccentricity < 1)
            {
                var ap = orbit.SemiMajorAxisM * (1 + orbit.Eccentricity) - body.EquatorialRadiusM;
                if (ap - pe > RoundM)
                    warnings.Add($"Its orbit is {Km(pe)} × {Km(ap)}, not round. The step is planned from that orbit: if you're still circularizing, finish first.");
            }
            else if (step.Kind != MissionStepKind.Trip)
                problems.Add($"It's on a path that escapes {body.Name}: capture into orbit first.");
        }

        if (plan.Burns.Count(b => !b.ByReleasedCraft) == 0)
            problems.Add("It has no burns to fly: it's already done. Click Next step.");
        else if (plan.Burns.Where(b => !b.ByReleasedCraft).Min(b => b.Ut) - here.Now < MinLeadS)
            problems.Add("Its first burn is under a minute away: Re-plan from here, then hand it over.");

        // An orbit to end in (not a path down into the air): the add-on knows it's there once the last burn is made.
        if (step.Kind != MissionStepKind.Rendezvous)
        {
            if (plan.EndOrbit is not { Eccentricity: < 1 } end)
                problems.Add($"It doesn't end in an orbit round {destination.Name} (the air does the braking): fly it by hand.");
            else if (Kepler.PeriapsisRadius(end) - destination.EquatorialRadiusM < Math.Max(destination.AtmosphereHeightM, 0))
                problems.Add($"It ends dipping into {destination.Name}'s atmosphere: fly it by hand.");
        }

        if (deltaV is { } all && plan.DeltaV > all)
            problems.Add($"It needs {plan.DeltaV:#,0} m/s and the craft has about {all:#,0} m/s.");
        else if (deltaV is { } dv && plan.DeltaV > dv * (1 - TripPlanner.LeaveSoonMargin))
            warnings.Add($"It needs {plan.DeltaV:#,0} m/s of the craft's {dv:#,0} m/s: less than {TripPlanner.LeaveSoonMargin:0%} left to spare for corrections.");
        else if (deltaV is null)
            warnings.Add("The craft's Δv isn't known: Traffic Control stops the trip if it runs dry.");
        return new TrafficCheck(problems, warnings);
    }

    private static string Km(double metres) => $"{metres / 1000:#,0.#} km";
}
