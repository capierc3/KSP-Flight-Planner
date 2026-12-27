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
    /// The flow into a craft as it really comes, averaged over the last half hour of game time: at a base you're at, its
    /// batteries run out and fill again, so no moment's rate tells how long a fill takes.
    /// </summary>
    internal sealed class FlowMeter
    {
        internal const double WindowS = 1800, MinS = 60, EveryS = 10;

        private readonly Queue<KeyValuePair<double, double>> _seen = new Queue<KeyValuePair<double, double>>();
        private double _total, _last;

        internal void Reset() => _seen.Clear();

        /// <summary>Fuel (kg) that came since the last call, up to this game time. The first after a reset only starts the clock.</summary>
        internal void Add(double ut, double kg)
        {
            if (_seen.Count == 0) _total = 0;
            else
            {
                _total += kg;
                if (ut - _last < EveryS) return;
            }
            _last = ut;
            _seen.Enqueue(new KeyValuePair<double, double>(ut, _total));
            while (_seen.Count > 2 && ut - _seen.ElementAt(1).Key >= WindowS) _seen.Dequeue();
        }

        /// <summary>kg/s; NaN till there's a minute to go by.</summary>
        internal double KgS
        {
            get
            {
                if (_seen.Count < 2) return double.NaN;
                var first = _seen.Peek();
                var last = _seen.Last();
                return last.Key - first.Key < MinS ? double.NaN : (last.Value - first.Value) / (last.Key - first.Key);
            }
        }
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

        /// <summary>
        /// How long till each fuel has no more than <paramref name="enough"/> room left (units), or till nothing more can be
        /// made for it (s).
        /// </summary>
        internal static double Seconds(double oreS, IList<FuelMaker> makers, double[] room, double[] enough)
        {
            var left = room.ToArray();
            double seconds = 0;
            for (var step = 0; step < 12; step++)
            {
                var lacking = Enumerable.Range(0, 3).Where(i => left[i] > Math.Max(Full, enough[i])).ToList();
                if (lacking.Count == 0) break;
                var rates = Rates(oreS, makers, left);
                if (rates.All(r => r <= 0)) break;
                // To the next fuel that has enough, or that is full (which stops its recipes).
                var t = double.PositiveInfinity;
                for (var i = 0; i < 3; i++)
                {
                    if (rates[i] <= 0) continue;
                    t = Math.Min(t, left[i] / rates[i]);
                    if (lacking.Contains(i)) t = Math.Min(t, (left[i] - enough[i]) / rates[i]);
                }
                for (var i = 0; i < 3; i++) left[i] = Math.Max(0, left[i] - rates[i] * t);
                seconds += t;
            }
            return seconds;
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
