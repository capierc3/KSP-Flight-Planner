using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// Balancing a ship's engines so their thrust passes through the centre of mass: thrust limiters chosen so the engines'
    /// torque about the centre of mass comes as near zero as it can, keeping the strongest at 100%. For a load carried off
    /// centre, such as a base part hung between two sky cranes, the cranes on the light side are turned down until both
    /// sides come down together. Worked out from where the game says the parts and their mass are: nothing has to fire.
    /// docs/TRAFFIC-CONTROLLER.md, "Fuel transfer and RCS balance".
    /// </summary>
    internal static class EngineBalance
    {
        /// <summary>No engine goes below this share of its thrust (it would be better off shut down).</summary>
        private const float MinShare = 0.05f;

        /// <summary>The engines balanced: the ones running, or with none running, every engine that can run.</summary>
        internal static List<ModuleEngines> EnginesOf(Vessel v, out bool running)
        {
            var all = v.FindPartModulesImplementing<ModuleEngines>().Where(e => e.isEnabled && !e.flameout).ToList();
            var lit = all.Where(e => e.EngineIgnited).ToList();
            running = lit.Count > 0;
            return running ? lit : all;
        }

        /// <summary>
        /// Sets the thrust limiters of the ship's engines (see <see cref="EnginesOf"/>). Returns how far the line of thrust
        /// passes from the centre of mass, in metres, before (all at 100%) and after; false with no engine. The limiters are
        /// only changed when that helps.
        /// </summary>
        internal static bool Balance(Vessel v, out float before, out float after, out int engines, out bool running, out float least)
        {
            before = after = least = 0;
            var list = EnginesOf(v, out running);
            engines = list.Count;
            if (list.Count == 0) return false;
            var com = v.CoM;
            var atm = (float)(v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres);

            var force = new Vector3[list.Count];
            var torque = new Vector3[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var e = list[i];
                // Full thrust here: fuel flow × Isp at this pressure × g0 (the maximum when the engine has no flow set).
                var isp = e.atmosphereCurve != null ? e.atmosphereCurve.Evaluate(atm) : 0;
                var thrust = e.maxFuelFlow > 0 && isp > 0 ? e.maxFuelFlow * isp * 9.80665f : e.maxThrust;
                var transforms = e.thrustTransforms ?? new List<Transform>();
                for (var t = 0; t < transforms.Count; t++)
                {
                    if (transforms[t] == null) continue;
                    var share = e.thrustTransformMultipliers != null && e.thrustTransformMultipliers.Count == transforms.Count
                        ? e.thrustTransformMultipliers[t] : 1f / transforms.Count;
                    var f = -transforms[t].forward * (thrust * share);
                    force[i] += f;
                    torque[i] += Vector3.Cross(transforms[t].position - com, f);
                }
            }

            var shares = list.Select(_ => 1f).ToArray();
            before = Offset(shares, force, torque);
            // Projected gradient descent on |Σ s_i τ_i|², each s_i in [MinShare, 1], scaled after each step so the
            // strongest stays at 1: torque scales with the shares, so scaling up keeps the balance and the thrust.
            var step = 0.5f / Math.Max(1e-3f, torque.Sum(t => t.sqrMagnitude));
            for (var k = 0; k < 4000; k++)
            {
                var total = Vector3.zero;
                for (var i = 0; i < list.Count; i++) total += shares[i] * torque[i];
                for (var i = 0; i < list.Count; i++) shares[i] = Mathf.Clamp(shares[i] - step * 2 * Vector3.Dot(total, torque[i]), MinShare, 1);
                var top = shares.Max();
                for (var i = 0; i < list.Count; i++) shares[i] = Mathf.Clamp(shares[i] / top, MinShare, 1);
            }
            after = Offset(shares, force, torque);
            least = shares.Min();
            if (after >= before - 0.005f)
            {
                // Already as good as it gets: leave the limiters alone.
                after = before;
                least = 1;
                return true;
            }
            for (var i = 0; i < list.Count; i++) list[i].thrustPercentage = Mathf.Round(1000 * shares[i]) / 10;
            return true;
        }

        /// <summary>
        /// How far the line of thrust passes from the centre of mass: the torque across the thrust over the thrust, in metres.
        /// Turning about the thrust's own axis (roll) isn't counted.
        /// </summary>
        private static float Offset(float[] shares, Vector3[] force, Vector3[] torque)
        {
            Vector3 f = Vector3.zero, t = Vector3.zero;
            for (var i = 0; i < shares.Length; i++)
            {
                f += shares[i] * force[i];
                t += shares[i] * torque[i];
            }
            if (f.magnitude < 1e-4f) return 0;
            var across = t - Vector3.Project(t, f);
            return across.magnitude / f.magnitude;
        }

        /// <summary>What a balance did, as a sentence.</summary>
        internal static string Say(Vessel v, bool ok, float before, float after, int engines, bool running, float least)
        {
            if (!ok) return v.vesselName + " has no engine that can run.";
            var which = running ? Count(engines, "running engine") : Count(engines, "engine") + " (none running: every engine was counted; light the ones you'll land on and balance again)";
            return after < before
                ? v.vesselName + ": the thrust of its " + which + " passed " + Metres(before) + " from the centre of mass, now " + Metres(after) +
                  ". Limiters set, the strongest at 100%, the weakest at " + (100 * least).ToString("0") + "%. Balance again if the load or fuel changes a lot."
                : v.vesselName + ": its " + which + " are balanced as well as they can be (" + Metres(before) + " off the centre of mass).";
        }

        private static string Metres(float m) => m < 0.1f ? (100 * m).ToString("0") + " cm" : m.ToString("0.0#") + " m";

        private static string Count(int n, string what) => n + " " + what + (n == 1 ? "" : "s");
    }
}
