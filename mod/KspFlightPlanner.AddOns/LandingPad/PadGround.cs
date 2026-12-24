#nullable disable // also built into the tests, which have nullable on
using System;
using System.Collections.Generic;

namespace KspFlightPlanner.LandingPad
{
    /// <summary>
    /// How an unfolded pad stands on the ground below it: the deck's height, each leg's length and the ramp. Works from
    /// ground heights only, so it runs outside the game too. docs/LANDING-PAD.md, "Standing level".
    /// </summary>
    internal sealed class PadGround
    {
        internal const float Radius = 8f, Thickness = 0.3f, LegRadius = 6.6f, MaxLeg = 3f;
        internal const int LegCount = 6;
        internal const float RampHalfWidth = 2.2f;
        /// <summary>Where the ramp leaves the deck, tucked under its round edge.</summary>
        internal const float RampStart = 7.65f;
        private const float Clear = 0.2f, RampDrop = 15f, MaxRamp = 14f;
        /// <summary>The ramp's end goes this far into the ground (m): the ground drawn isn't quite the ground that's solid.</summary>
        internal const float RampToe = 0.4f;

        /// <summary>Heights (m) from the level the ground was measured from.</summary>
        internal float DeckTop;
        internal readonly float[] Legs = new float[LegCount];
        internal float SlopeDeg;
        /// <summary>The ramp's bearing in the pad's own frame (rad, clockwise from its +Z), and its length past the edge (0: none).</summary>
        internal float RampAngle, RampLength;
        /// <summary>Why the pad can't unfold here; null when it can.</summary>
        internal string Problem;

        internal float DeckBottom => DeckTop - Thickness;
        internal static float LegAngle(int leg) => (float)(2 * Math.PI * (leg + 0.5) / LegCount);

        /// <param name="ground">The ground's height at x, z in the pad's own level frame; NaN where there's none.</param>
        /// <param name="rampAngles">Bearings to try for the ramp; the shortest wins. Empty for no ramp.</param>
        internal static PadGround Measure(Func<float, float, float> ground, IEnumerable<float> rampAngles)
        {
            var p = new PadGround();
            var high = ground(0, 0);
            const int around = 24;
            var edge = new float[around];
            for (var ring = 1; ring <= 8; ring++)
                for (var i = 0; i < around; i++)
                {
                    var a = 2 * Math.PI * i / around;
                    var h = ground((float)(Math.Sin(a) * Radius * ring / 8), (float)(Math.Cos(a) * Radius * ring / 8));
                    high = Math.Max(high, h);
                    if (ring == 8) edge[i] = h;
                }
            if (float.IsNaN(high))
            {
                p.Problem = "There's no solid ground under all of the pad here.";
                return p;
            }
            for (var i = 0; i < around / 2; i++)
                p.SlopeDeg = Math.Max(p.SlopeDeg, (float)(Math.Atan2(Math.Abs(edge[i] - edge[i + around / 2]), 2 * Radius) * 180 / Math.PI));

            p.DeckTop = high + Clear + Thickness;
            var longest = 0f;
            for (var i = 0; i < LegCount; i++)
            {
                p.Legs[i] = p.DeckBottom - ground((float)Math.Sin(LegAngle(i)) * LegRadius, (float)Math.Cos(LegAngle(i)) * LegRadius);
                longest = Math.Max(longest, p.Legs[i]);
            }
            if (longest > MaxLeg)
            {
                p.Problem = "Too steep or rough here (" + p.SlopeDeg.ToString("0") + "°): a leg would have to be " + longest.ToString("0.0") + " m long, and they reach " + MaxLeg.ToString("0") + " m.";
                return p;
            }

            var best = float.MaxValue;
            foreach (var angle in rampAngles)
            {
                var length = p.RampTo(ground, angle);
                if (length <= 0 || length >= best - 0.01f) continue;
                best = length;
                p.RampAngle = angle;
                p.RampLength = length;
            }
            return p;
        }

        /// <summary>How far a 15° ramp runs before all of its width is in the ground by the toe's depth, or as deep as it gets; 0 when it never reaches the ground.</summary>
        private float RampTo(Func<float, float, float> ground, float angle)
        {
            float s = (float)Math.Sin(angle), c = (float)Math.Cos(angle), fall = (float)Math.Tan(RampDrop * Math.PI / 180);
            float reached = 0, deepest = 0;
            for (var run = 0.5f; run <= MaxRamp; run += 0.1f)
            {
                var low = float.MaxValue;
                for (var side = -1; side <= 1; side++)
                {
                    var h = ground(s * (Radius + run) + c * side * RampHalfWidth, c * (Radius + run) - s * side * RampHalfWidth);
                    if (float.IsNaN(h)) return reached;
                    low = Math.Min(low, h);
                }
                var depth = low - (DeckTop - run * fall);
                if (depth >= RampToe) return run;
                if (depth < 0 || reached > 0 && depth <= deepest) continue;
                reached = run;
                deepest = depth;
            }
            return reached;
        }

        /// <summary>The ramp's fall over its length (m).</summary>
        internal static float RampFall(float length) => (float)(length * Math.Tan(RampDrop * Math.PI / 180));
    }
}
