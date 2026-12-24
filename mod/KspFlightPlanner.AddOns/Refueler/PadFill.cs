#nullable disable // also built into the tests, which have nullable on
using System;
using System.Collections.Generic;
using System.Linq;

namespace KspFlightPlanner.Refueler
{
    /// <summary>One converter recipe running at a base: the ore it takes and the fuel it makes (units/s, flat out).</summary>
    internal sealed class FuelMaker
    {
        internal double Ore;

        /// <summary>Liquid fuel, oxidizer, monopropellant, as <c>FuelTransfer.Resources</c>.</summary>
        internal double[] Makes = new double[3];
    }

    /// <summary>
    /// What a base makes for the craft on its pad while nobody is there: no more than its drills dig, into the room the
    /// craft has. Works from numbers only, so it runs outside the game too. docs/LANDING-PAD.md "The fuel line".
    /// </summary>
    internal static class PadFill
    {
        private const double Full = 1e-3;

        /// <summary>
        /// Fuel made each second (units) now: every recipe with room for all it makes, sharing the ore the drills bring up in
        /// proportion to what each wants. As KSP's converters do, a recipe stops when one of its fuels has nowhere to go.
        /// </summary>
        internal static double[] Rates(double oreS, IEnumerable<FuelMaker> makers, double[] room)
        {
            var rates = new double[3];
            var working = makers.Where(m => m.Ore > 0 && m.Makes.Any(x => x > 0) && Enumerable.Range(0, 3).All(i => m.Makes[i] <= 0 || room[i] > Full)).ToList();
            var wanted = working.Sum(m => m.Ore);
            if (wanted <= 0 || oreS <= 0) return rates;
            var share = Math.Min(1, oreS / wanted);
            foreach (var m in working)
                for (var i = 0; i < 3; i++) rates[i] += m.Makes[i] * share;
            return rates;
        }

        /// <summary>Fuel made over <paramref name="seconds"/> (units), stopping each recipe as the craft fills up.</summary>
        internal static double[] Make(double seconds, double oreS, IList<FuelMaker> makers, double[] room)
        {
            var made = new double[3];
            var left = room.ToArray();
            for (var step = 0; step < 6 && seconds > 0; step++)
            {
                var rates = Rates(oreS, makers, left);
                if (rates.All(r => r <= 0)) break;
                var t = seconds;
                for (var i = 0; i < 3; i++)
                    if (rates[i] > 0) t = Math.Min(t, left[i] / rates[i]);
                for (var i = 0; i < 3; i++)
                {
                    var u = Math.Min(left[i], rates[i] * t);
                    made[i] += u;
                    left[i] -= u;
                }
                seconds -= t;
            }
            return made;
        }
    }
}
