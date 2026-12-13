namespace KspFlightPlanner.Core.Ksp;

/// <summary>How a tug does on a capture: whether it gets there and catches the rock, and what's left (docs/ASTEROIDS.md "Capture Δv").</summary>
/// <param name="Reaches">It has the Δv to launch (if it starts on the pad) and reach the asteroid at its pass.</param>
/// <param name="Catches">It also has the Δv to make the catch with the rock attached.</param>
/// <param name="SpareDvWithRock">Δv left with the rock attached after the catch (0 if it doesn't catch it).</param>
/// <param name="ShortDv">What it's short by in the step it runs out in (0 if it catches it).</param>
/// <param name="MaxRockT">The heaviest rock it could still catch on this pass (t); 0 if it can't even reach it.</param>
public sealed record TugCapture(bool Reaches, bool Catches, double SpareDvWithRock, double ShortDv, double MaxRockT);

/// <summary>
/// The Δv a capture takes and whether a tug has it (MATH.md §13.4). A capture is three steps: launch to low Kerbin orbit,
/// reach the asteroid at its pass and match its speed (the tug alone), then the catch (the tug pushing the rock).
/// </summary>
public static class AsteroidCapture
{
    /// <summary>
    /// From a circular orbit of radius <paramref name="parkingM"/> to the asteroid at its closest, moving as fast as it is
    /// there: a Hohmann transfer to its height (§2.1), then a burn up to its flyby speed √(v∞² + 2μ/r_p). Best case: the
    /// orbit already in the plane of its pass, and the meeting at the pass's closest point.
    /// </summary>
    public static double ReachDv(double parkingM, double periapsisM, double vInfinityMs, double mu)
    {
        var r1 = parkingM;
        var r2 = periapsisM;
        var a = (r1 + r2) / 2;
        var leave = Math.Abs(Math.Sqrt(mu * (2 / r1 - 1 / a)) - Math.Sqrt(mu / r1));
        var arrive = Math.Sqrt(mu * (2 / r2 - 1 / a));
        var flyby = Math.Sqrt(vInfinityMs * vInfinityMs + 2 * mu / r2);
        return leave + Math.Abs(flyby - arrive);
    }

    /// <summary>
    /// Flies a tug's stages through the capture: <paramref name="aloneDv"/> on its own (launch and reach), then
    /// <paramref name="catchDv"/> pushing a rock of <paramref name="rockT"/> tonnes. Each stage's exhaust speed comes from its
    /// vacuum Δv and masses, v_e = Δv / ln(m_start / m_end); with the rock, a stage gives v_e · ln((m + M) / (m_end + M)).
    /// </summary>
    public static TugCapture Check(IReadOnlyList<StageResult> stages, double aloneDv, double catchDv, double rockT)
    {
        var (reaches, catches, spare, shortDv) = Fly(stages, aloneDv, catchDv, rockT);
        var max = 0.0;
        if (reaches)
        {
            // The heaviest rock it still catches: it does with none, so halve the gap between a rock it catches and one it doesn't.
            double lo = 0, hi = 1_000_000;
            if (Fly(stages, aloneDv, catchDv, hi).Catches) max = hi;
            else
            {
                for (var i = 0; i < 60; i++)
                {
                    var mid = (lo + hi) / 2;
                    if (Fly(stages, aloneDv, catchDv, mid).Catches) lo = mid; else hi = mid;
                }
                max = lo;
            }
        }
        return new TugCapture(reaches, catches, spare, shortDv, max);
    }

    private static (bool Reaches, bool Catches, double Spare, double Short) Fly(IReadOnlyList<StageResult> stages, double aloneDv,
        double catchDv, double rockT)
    {
        var step = 0; // 0: on its own, 1: the catch, 2: done, adding up what's left
        var need = aloneDv;
        var spare = 0.0;
        foreach (var s in stages)
        {
            if (s.DeltaVVacuum <= 0 || s.StartMassT <= s.EndMassT || s.EndMassT <= 0) continue;
            var ve = s.DeltaVVacuum / Math.Log(s.StartMassT / s.EndMassT);
            var m = s.StartMassT;
            while (true)
            {
                var extra = step == 0 ? 0 : rockT;
                var available = ve * Math.Log((m + extra) / (s.EndMassT + extra));
                if (step == 2)
                {
                    spare += available;
                    break;
                }
                if (need > available + 1e-9)
                {
                    need -= available;
                    break;
                }
                m = (m + extra) / Math.Exp(need / ve) - extra;
                step++;
                need = step == 1 ? catchDv : 0;
            }
        }
        return (step >= 1, step >= 2, step >= 2 ? spare : 0, step >= 2 ? 0 : need);
    }
}
