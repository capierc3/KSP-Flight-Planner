namespace KspFlightPlanner.Core;

/// <summary>
/// When a re-plan is close enough to the plan before it to apply without asking (docs/MATH.md §8.9): the Δv of the
/// burns still to fly moves no more than <paramref name="DeltaV"/>, the next burn no more than <paramref name="TimeS"/>,
/// and the arrival no more than <paramref name="TimeS"/> or <see cref="ArrivalShare"/> of the time left to it, whichever
/// is more (a few hours on a two-year flight is nothing).
/// </summary>
public sealed record ReplanLimits(double DeltaV, double TimeS)
{
    public const double DefaultDv = 100;
    public const double DefaultHours = 1;
    public const double ArrivalShare = 0.01;

    /// <summary>A plan from <c>now</c> on: the Δv still to burn, when the next burn is, and when it arrives.</summary>
    public readonly record struct Shape(double DeltaV, double NextBurnUt, double ArrivalUt);

    /// <summary>The shape of <paramref name="flight"/> from <paramref name="now"/>; null with nothing left to burn.</summary>
    public static Shape? Measure(Flight flight, double now)
    {
        var left = flight.Burns.Where(b => !b.ByReleasedCraft && b.Ut >= now - 60).OrderBy(b => b.Ut).ToList();
        if (left.Count == 0) return null;
        return new Shape(left.Sum(b => b.DeltaV), left[0].Ut, flight.PlannedArrivalUt ?? left[^1].Ut);
    }

    public bool Close(Shape was, Shape replanned, double now) =>
        Math.Abs(replanned.DeltaV - was.DeltaV) <= DeltaV
        && Math.Abs(replanned.NextBurnUt - was.NextBurnUt) <= TimeS
        && Math.Abs(replanned.ArrivalUt - was.ArrivalUt) <= Math.Max(TimeS, ArrivalShare * Math.Max(0, was.ArrivalUt - now));
}
