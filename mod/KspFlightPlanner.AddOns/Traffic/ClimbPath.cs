using System;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// A lift-off's way up over high ground (docs/SURFACE-TRAFFIC.md "Over high ground"). Free of KSP types so it's tested
    /// without the game. The ground is asked for by how far round the body from where it starts (radians) and how long from
    /// now (s, the body turning under the path); its height is over the datum.
    /// </summary>
    internal static class ClimbPath
    {
        /// <summary>The path stays this far over the ground (m).</summary>
        internal const double ClearM = 300;

        /// <summary>The engines cut this share of the way up to the apoapsis, and at least this far up, when nothing is in the way.</summary>
        internal const double CutShare = 0.3, MinCutM = 1000;

        private const double CutStepM = 250, ApStepM = 1000, SampleM = 400;
        private const int ApSteps = 20;

        /// <summary>Where a climb's engines cut, and how it moves there.</summary>
        internal sealed class Cut
        {
            /// <summary>Height the engines cut, and the apoapsis coasted up to (m over the datum).</summary>
            internal double AltM, ApM;

            /// <summary>Speed there: whole, along the ground, up (m/s, not turning with the body).</summary>
            internal double Speed, Across, Up;

            /// <summary>How far round the body from the start (radians).</summary>
            internal double Angle;

            /// <summary>What climbing steeper than usual costs more (m/s).</summary>
            internal double ExtraDv;

            /// <summary>Its closest to the ground from there to the apoapsis (m).</summary>
            internal double ClearanceM;
        }

        /// <summary>
        /// The lowest cut whose climb and coast clear the ground: the usual one, then steeper ones up to the apoapsis itself,
        /// then a higher apoapsis. Null only when no way over was found at all.
        /// </summary>
        internal static Cut Find(double radius, double mu, double startM, double apM, double accel, Func<double, double, double> ground)
        {
            for (var i = 0; i <= ApSteps; i++)
            {
                var ap = apM + i * ApStepM;
                var usual = Math.Min(ap, startM + Math.Max(MinCutM, CutShare * (ap - startM)));
                for (var alt = usual; ; alt = Math.Min(ap, alt + CutStepM))
                {
                    var cut = At(radius, mu, alt, ap, accel);
                    cut.ExtraDv = Math.Sqrt(2 * mu / (radius * radius) * (alt - usual));
                    if (HighestOnClimb(radius, cut.Angle, ground) + ClearM <= alt)
                    {
                        cut.ClearanceM = CoastClearance(radius, mu, radius + alt, cut.Up, cut.Across, cut.Angle, ground);
                        if (cut.ClearanceM >= ClearM) return cut;
                    }
                    if (alt >= ap) break;
                }
            }
            return null;
        }

        private static Cut At(double radius, double mu, double altM, double apM, double accel)
        {
            // On an orbit from deep inside the body up to the apoapsis.
            var ra = radius + apM;
            var rp = 0.5 * radius;
            var r = radius + altM;
            var sma = (ra + rp) / 2;
            var ecc = (ra - rp) / (ra + rp);
            var speed = Math.Sqrt(mu * (2 / r - 1 / sma));
            var across = Math.Min(speed, Math.Sqrt(mu * sma * (1 - ecc * ecc)) / r);
            // Downrange by the ground covered on the climb: about half its speed across for as long as reaching it takes.
            var climbS = Math.Max(20, Math.Min(600, speed / Math.Max(0.5, accel * 0.7)));
            return new Cut
            {
                AltM = altM, ApM = apM, Speed = speed, Across = across,
                Up = Math.Sqrt(Math.Max(0, speed * speed - across * across)),
                Angle = 0.5 * across * climbS / r,
            };
        }

        private static double HighestOnClimb(double radius, double angle, Func<double, double, double> ground)
        {
            var steps = Math.Max(1, (int)Math.Ceiling(angle * radius / SampleM));
            var high = double.MinValue;
            for (var i = 0; i <= steps; i++) high = Math.Max(high, ground(angle * i / steps, 0));
            return high;
        }

        /// <summary>
        /// The closest a coast comes to the ground from here till its apoapsis (m; negative: into it), from the distance to
        /// the body's centre and the speeds up and across. Going down already: how high it is now.
        /// </summary>
        internal static double CoastClearance(double radius, double mu, double r, double up, double across, double angle, Func<double, double, double> ground)
        {
            var h = r * across;
            var dt = Math.Min(2, SampleM / Math.Max(1, across));
            double t = 0;
            var least = r - radius - ground(angle, 0);
            // An escape has no apoapsis: long enough to be clear of any hill.
            while (up > 0 && t < 3600)
            {
                var mid = up + (h * h / (r * r * r) - mu / (r * r)) * dt / 2;
                r += mid * dt;
                up = mid + (h * h / (r * r * r) - mu / (r * r)) * dt / 2;
                angle += h / (r * r) * dt;
                t += dt;
                least = Math.Min(least, r - radius - ground(angle, t));
            }
            return least;
        }
    }
}
