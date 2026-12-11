namespace KspFlightPlanner.Core;

/// <summary>What a re-plan aims for (docs/MATH.md §8.9).</summary>
public enum ReplanGoal
{
    /// <summary>Stay with the plan: its launch window, and arriving as near its planned time as a correction can.</summary>
    Keep,
    /// <summary>The least Δv (correction and capture), wherever the arrival lands.</summary>
    Cheapest,
    /// <summary>The soonest arrival the Δv allows.</summary>
    Soonest,
}

/// <summary>
/// How a course correction picks among the arrivals it can reach: <see cref="ReplanGoal.Keep"/> nearest
/// <paramref name="PlannedArrivalUt"/> (the cheapest of those within an hour of the nearest), <see cref="ReplanGoal.Cheapest"/>
/// the least correction plus capture, <see cref="ReplanGoal.Soonest"/> the earliest costing no more than
/// <paramref name="MaxDv"/> (or, unknown, 1.5 × the cheapest).
/// </summary>
public sealed record CorrectionGoal(ReplanGoal Kind, double? PlannedArrivalUt = null, double? MaxDv = null)
{
    /// <summary>How much later than the nearest a kept arrival may be, to be cheaper.</summary>
    public const double KeepSlackS = 3600;

    /// <summary>The soonest arrival may cost this many times the cheapest when the craft's Δv isn't known.</summary>
    public const double SoonestCostRatio = 1.5;

    // The planned arrival, when given, is also searched around by every goal (not only Keep).
    public static CorrectionGoal Keep(double plannedArrivalUt) => new(ReplanGoal.Keep, plannedArrivalUt);
    public static CorrectionGoal Cheapest(double? plannedArrivalUt = null) => new(ReplanGoal.Cheapest, plannedArrivalUt);
    public static CorrectionGoal Soonest(double? maxDv, double? plannedArrivalUt = null) => new(ReplanGoal.Soonest, plannedArrivalUt, maxDv);

    /// <summary>The candidate the goal picks (the cheapest with no goal). <paramref name="candidates"/> must not be empty.</summary>
    public static T Pick<T>(IReadOnlyList<T> candidates, Func<T, double> cost, Func<T, double> arrivalUt, CorrectionGoal? goal)
    {
        var cheapest = candidates.MinBy(cost)!;
        switch (goal)
        {
            case { Kind: ReplanGoal.Keep, PlannedArrivalUt: { } planned }:
                var nearest = candidates.Min(c => Math.Abs(arrivalUt(c) - planned));
                return candidates.Where(c => Math.Abs(arrivalUt(c) - planned) <= nearest + KeepSlackS).MinBy(cost)!;
            case { Kind: ReplanGoal.Soonest }:
                var budget = goal.MaxDv ?? SoonestCostRatio * cost(cheapest);
                var fits = candidates.Where(c => cost(c) <= budget).ToList();
                return fits.Count > 0 ? fits.MinBy(arrivalUt)! : cheapest;
            default:
                return cheapest;
        }
    }
}
