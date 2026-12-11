using System;
using System.Collections.Generic;
using System.Linq;
using KspFlightPlanner.Science;

namespace KspFlightPlanner.Roles
{
    /// <summary>
    /// When each probe will next be somewhere a run still pays (docs/OPTIMIZATIONS.md "Science Officers"). Instead of
    /// working out every linked probe's science every second, a probe's orbit is followed ahead once and the first moment
    /// it's over a place worth sending from is kept. Officers then only compare the clock with it. A probe is worked out
    /// again when its orbit changes, after a run (its subjects moved on), when the pay-at-least setting changes, when its
    /// look-ahead runs out, or when the clock said due but the probe had nothing after all.
    /// </summary>
    internal sealed class ProbeTimetable
    {
        /// <summary>How far ahead to follow an orbit (turns); past this with nothing found, it's looked at again then.</summary>
        private const int AheadOrbits = 3;

        /// <summary>The longest look-ahead (s), for long orbits: 6 Kerbin hours.</summary>
        private const double MostAheadS = 6 * 3600;

        /// <summary>Steps per orbit: half a degree of the orbit each.</summary>
        private const int StepsPerOrbit = 720;

        /// <summary>Probes worked out per tick (once a second), so a long list is filled over a few seconds, not in one frame.</summary>
        private const int WorkPerTick = 2;

        private sealed class Entry
        {
            public double DueUt;   // the first moment a run pays (or the end of the look-ahead, to look again)
            public double Threshold;
            public string Body;
            public bool Landed;
            public double Sma, Ecc, Inc, Lan, ArgPe;
        }

        private readonly Dictionary<uint, Entry> _entries = new Dictionary<uint, Entry>();
        private int _workLeft;

        /// <summary>Called once per officer tick: how many probes may be worked out this tick.</summary>
        internal void NewTick() => _workLeft = WorkPerTick;

        /// <summary>Forget a probe's time (it just sent something, or the prediction was wrong): it's worked out again.</summary>
        internal void Forget(uint probeId) => _entries.Remove(probeId);

        /// <summary>
        /// Is the probe due now? Works its time out first if it has none (or it's stale), while this tick's budget lasts;
        /// a probe left over waits for the next tick. False when it isn't due yet.
        /// </summary>
        internal bool Due(ScienceOfficers officers, Vessel probe, double now, double threshold)
        {
            var id = probe.persistentId;
            // A due time long past is still "due": the officer checks the probe for real, and if the pass is over by then
            // the officer forgets it, and it's worked out again from there.
            if (!_entries.TryGetValue(id, out var e) || Stale(e, probe, threshold))
            {
                if (_workLeft <= 0) return false;
                _workLeft--;
                _entries[id] = e = Work(officers, probe, now, threshold);
            }
            return e.DueUt <= now;
        }

        /// <summary>When the probe is next due (game time), if worked out: for the Station window and the log.</summary>
        internal double? DueUt(uint probeId) => _entries.TryGetValue(probeId, out var e) ? e.DueUt : (double?)null;

        /// <summary>The probe's orbit or the setting no longer match what its time was worked out from.</summary>
        private static bool Stale(Entry e, Vessel probe, double threshold)
        {
            if (Math.Abs(e.Threshold - threshold) > 1e-9 || e.Landed != probe.LandedOrSplashed || e.Body != probe.mainBody?.bodyName) return true;
            if (e.Landed) return false;
            var o = probe.orbit;
            return o == null || Off(e.Sma, o.semiMajorAxis) || Math.Abs(e.Ecc - o.eccentricity) > 1e-6 || Math.Abs(e.Inc - o.inclination) > 1e-4
                   || Math.Abs(e.Lan - o.LAN) > 1e-4 || Math.Abs(e.ArgPe - o.argumentOfPeriapsis) > 1e-4;
        }

        private static bool Off(double a, double b) => Math.Abs(a - b) > 1e-6 * Math.Max(1, Math.Abs(a));

        /// <summary>
        /// Follows the orbit from now for <see cref="AheadOrbits"/> turns (at most <see cref="MostAheadS"/>) and keeps the
        /// first moment a run pays at least <paramref name="threshold"/>. Values are looked up once per place (subject),
        /// not per step. A landed probe's place never changes: due now, or not until something changes.
        /// </summary>
        private static Entry Work(ScienceOfficers officers, Vessel probe, double now, double threshold)
        {
            var e = new Entry { Threshold = threshold, Body = probe.mainBody?.bodyName, Landed = probe.LandedOrSplashed, DueUt = double.PositiveInfinity };
            var o = probe.orbit;
            if (o != null)
            {
                e.Sma = o.semiMajorAxis;
                e.Ecc = o.eccentricity;
                e.Inc = o.inclination;
                e.Lan = o.LAN;
                e.ArgPe = o.argumentOfPeriapsis;
            }
            var experiments = ScienceOfficers.Experiments(probe);
            if (experiments.Count == 0 || probe.mainBody == null) return e;
            var cache = new Dictionary<string, bool>(); // place (situation + biome) → a run pays there
            bool Pays(SciencePlace place)
            {
                var key = place.Situation + "|" + place.Biome;
                if (!cache.TryGetValue(key, out var pays))
                    cache[key] = pays = officers.Runs(probe, place, experiments).Any(r => r.Sent >= threshold);
                return pays;
            }
            if (e.Landed || o == null)
            {
                if (Pays(ScienceOfficers.PlaceOf(probe, now))) e.DueUt = now;
                return e;
            }
            var period = o.period > 0 && !double.IsInfinity(o.period) ? o.period : MostAheadS;
            var until = now + Math.Min(AheadOrbits * period, MostAheadS);
            var step = Math.Max(1, period / StepsPerOrbit);
            for (var t = now; t <= until; t += step)
            {
                // Out of the body's pull or into the ground: nothing further is known from this orbit.
                if (o.patchEndTransition != Orbit.PatchTransitionType.FINAL && t > o.EndUT) break;
                var place = ScienceOfficers.PlaceAt(probe, t, now);
                if (place.Body == null) break;
                if (Pays(place))
                {
                    e.DueUt = t;
                    return e;
                }
            }
            e.DueUt = until; // nothing in reach: look again from there (the ground below has turned by then)
            return e;
        }
    }
}
