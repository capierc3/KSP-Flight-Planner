#nullable disable // also built into the tests, which have nullable on
using System;
using System.Collections.Generic;
using System.Linq;

namespace KspFlightPlanner.Refueler
{
    /// <summary>How a pump job ended: what the Dispatcher goes by, the sentence beside it being for the player.</summary>
    internal enum PumpResult
    {
        /// <summary>Filled: every fuel it could be given is full.</summary>
        Full,

        /// <summary>Unloaded down to what it was to keep.</summary>
        KeptReached,

        /// <summary>Unloading stopped short: the station has no room for what's left.</summary>
        StationFull,

        /// <summary>Filling stopped short: the station or base has no more of something the craft has room for.</summary>
        NothingLeft,

        /// <summary>The craft undocked or left the pad, or the stack is gone.</summary>
        CraftGone,

        /// <summary>No station tanks are ticked.</summary>
        NoTanks,

        /// <summary>Stopped by the player.</summary>
        Stopped,

        /// <summary>Something went wrong in the add-on.</summary>
        Failed,
    }

    /// <summary>
    /// Unloading a craft down to exactly the Δv and monopropellant it keeps, however much game time one step covers. Works
    /// on numbers only, so it runs outside the game too. docs/TRAFFIC-CONTROLLER.md "Fuel transfer and RCS balance".
    /// </summary>
    internal static class PumpMath
    {
        /// <summary>Less than this left to move (t: 0.1 kg) is nothing.</summary>
        internal const double NothingT = 1e-4;

        /// <summary>More than this of a fuel the station has no room for (t) means it's full, not that the craft is done.</summary>
        internal const double LeftOverT = 0.01;

        private const int Monopropellant = 2;

        /// <summary>
        /// Moves up to <paramref name="budgetT"/> tons out of the craft: every fuel together, then, once the Δv to keep holds
        /// that back, each alone (oxidizer the engine has no liquid fuel for, monopropellant), so what's left is only what it
        /// keeps. Returns the tons moved.
        /// </summary>
        /// <param name="held">What the craft holds of each fuel (units); changed.</param>
        /// <param name="room">The station's room for each (units); changed.</param>
        /// <param name="density">t per unit of each.</param>
        /// <param name="deltaV">The craft's Δv holding these amounts (m/s).</param>
        internal static double Unload(double[] held, double[] room, double[] density, double budgetT, double keepDv, double keepMono, Func<double[], double> deltaV)
        {
            var all = Enumerable.Range(0, held.Length).ToArray();
            var moved = Move(held, room, density, all, budgetT, keepDv, keepMono, deltaV);
            foreach (var i in all)
            {
                if (budgetT - moved <= 1e-9) break;
                moved += Move(held, room, density, new[] { i }, budgetT - moved, keepDv, keepMono, deltaV);
            }
            return moved;
        }

        private static double Move(double[] held, double[] room, double[] density, int[] which, double budgetT, double keepDv, double keepMono, Func<double[], double> deltaV)
        {
            var units = new double[held.Length];
            foreach (var i in which) units[i] = Math.Max(0, Math.Min(i == Monopropellant ? held[i] - keepMono : held[i], room[i]));
            var tons = units.Select((u, i) => u * density[i]).Sum();
            if (tons <= 1e-9 || budgetT <= 0) return 0;
            var share = Math.Min(1, budgetT / tons);
            double[] After(double s) => held.Select((h, i) => h - units[i] * s).ToArray();
            // Monopropellant alone only makes it lighter: never held back by the Δv.
            if (which.Any(i => i != Monopropellant && units[i] > 0) && keepDv > 0 && deltaV(After(share)) < keepDv)
            {
                if (deltaV(held) < keepDv) return 0;
                double low = 0, high = share;
                for (var n = 0; n < 40; n++)
                {
                    var mid = (low + high) / 2;
                    if (deltaV(After(mid)) >= keepDv) low = mid;
                    else high = mid;
                }
                share = low;
            }
            for (var i = 0; i < held.Length; i++)
            {
                held[i] -= units[i] * share;
                room[i] -= units[i] * share;
            }
            return tons * share;
        }

        /// <summary>
        /// The fuels the craft still has to give but the station has no room for, once nothing more moves: a fuel counts when
        /// a little of it could go with the Δv and monopropellant to keep still there.
        /// </summary>
        internal static List<int> NoRoomFor(double[] held, double[] room, double[] density, double keepDv, double keepMono, Func<double[], double> deltaV)
        {
            var list = new List<int>();
            for (var i = 0; i < held.Length; i++)
            {
                var units = LeftOverT / density[i];
                if (room[i] >= units || held[i] - (i == Monopropellant ? keepMono : 0) < units) continue;
                var less = held.ToArray();
                less[i] -= units;
                if (i == Monopropellant || keepDv <= 0 || deltaV(less) >= keepDv) list.Add(i);
            }
            return list;
        }
    }

    /// <summary>What stops or slows a base making fuel, in words. docs/DISPATCHER.md "Jobs", Make fuel.</summary>
    internal static class BaseHealth
    {
        /// <param name="drillOre">Each drill's ore/s flat out (0 where there's none in the ground), and whether it's switched on.</param>
        /// <param name="convertersOn">Converters making fuel from ore, switched on; <paramref name="converters"/>, all of them.</param>
        /// <param name="powerShare">Share of the time its power can run them (1: always).</param>
        internal static List<string> Problems(IList<KeyValuePair<double, bool>> drillOre, int converters, int convertersOn, double powerShare)
        {
            var list = new List<string>();
            if (drillOre.Count == 0) list.Add("it has no drills");
            else if (drillOre.All(d => d.Key <= 1e-9)) list.Add("there's no ore in the ground here");
            else if (!drillOre.Any(d => d.Value)) list.Add("its drills are switched off");
            if (converters == 0) list.Add("it has no converter that makes fuel from ore");
            else if (convertersOn == 0) list.Add("its converters are switched off");
            if (list.Count > 0) return list;
            if (powerShare <= 0.001) list.Add("it has no power for its drills and converters");
            else if (powerShare < 0.995) list.Add("its power runs the drills and converters " + (powerShare * 100).ToString("0") + "% of the time");
            return list;
        }
    }
}
