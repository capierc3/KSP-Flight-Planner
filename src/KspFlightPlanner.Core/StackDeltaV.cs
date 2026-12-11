using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.Core;

/// <summary>
/// A design's Δv while it carries other vessels (docs/UI-OVERHAUL.md phase 4, docs/MATH.md §7.5): each stage's
/// effective exhaust speed stays as the design's own, and the payload is added to its start and end mass.
/// </summary>
public static class StackDeltaV
{
    /// <summary>Vacuum Δv of <paramref name="stages"/> with <paramref name="payloadT"/> tonnes aboard.</summary>
    public static double WithPayload(IEnumerable<StageResult> stages, double payloadT)
    {
        var total = 0.0;
        foreach (var s in stages)
        {
            if (s.DeltaVVacuum <= 0 || s.EndMassT <= 0 || s.StartMassT <= s.EndMassT) continue;
            var ve = s.DeltaVVacuum / Math.Log(s.StartMassT / s.EndMassT); // Isp·g₀ of the stage
            total += ve * Math.Log((s.StartMassT + payloadT) / (s.EndMassT + payloadT));
        }
        return total;
    }
}
