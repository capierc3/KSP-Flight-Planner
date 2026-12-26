using System;
using System.Collections.Generic;
using System.Linq;
using KspFlightPlanner.Jobs;
using UnityEngine;

namespace KspFlightPlanner.KerbinResources
{
    /// <summary>
    /// Where an add-on asks Kerbal Resources whether a Job may be done, before and while it does it, whoever started it: the
    /// Dispatcher, the planner or the player's hand. The rules are <see cref="JobRules"/>. docs/DISPATCHER.md.
    /// </summary>
    internal static class JobDesk
    {
        /// <summary>An answer is kept this long (real seconds): windows ask every frame.</summary>
        private const float KeepS = 1;

        private static readonly Dictionary<string, KeyValuePair<float, string>> Answers = new Dictionary<string, KeyValuePair<float, string>>();

        internal static void Forget() => Answers.Clear();

        /// <summary>Why a Job can't be done at this stack (persistent id) with this craft, or null when it can.</summary>
        internal static string WhyNot(string jobId, uint placeId, string craft, bool atStart)
        {
            var book = JobsScenario.Instance?.Book;
            var roster = KerbinResourcesScenario.Instance?.Duty;
            if (book == null || roster == null || !book.Needs.Any(n => n.JobId == jobId && n.CheckedBy.Length == 0)) return null;
            var key = jobId + "\n" + placeId + "\n" + craft + "\n" + atStart;
            if (Answers.TryGetValue(key, out var kept) && Time.realtimeSinceStartup < kept.Key) return kept.Value;

            var live = FlightGlobals.Vessels?.FirstOrDefault(v => v != null && v.persistentId == placeId);
            var saved = live == null ? HighLogic.CurrentGame?.flightState?.protoVessels?.FirstOrDefault(p => p != null && p.persistentId == placeId) : null;
            var name = live != null ? live.vesselName : saved?.vesselName ?? "the station";
            var index = saved?.orbitSnapShot?.ReferenceBodyIndex ?? -1;
            var body = live != null ? live.mainBody?.bodyName : index >= 0 && index < FlightGlobals.Bodies.Count ? FlightGlobals.Bodies[index].bodyName : null;
            var onDuty = roster.OnDuty.Select(s => new DutyKerbal
            {
                Name = s.Kerbal, Trait = FlightLog.TraitOf(s.Kerbal), Title = s.Job ?? "", PostId = s.PostId, Craft = s.Seat, Body = s.Body,
            }).ToList();
            var why = JobRules.WhyNot(book, jobId, placeId, name, craft, body ?? "", atStart, onDuty, trait => Idle(roster, placeId, trait));
            Answers[key] = new KeyValuePair<float, string>(Time.realtimeSinceStartup + KeepS, why);
            return why;
        }

        /// <summary>Kerbals of a trait aboard the stack and off duty.</summary>
        private static IEnumerable<string> Idle(DutyRoster roster, uint placeId, string trait) =>
            (HighLogic.CurrentGame?.CrewRoster?.Crew ?? Enumerable.Empty<ProtoCrewMember>())
            .Where(k => k != null && k.trait == trait && k.rosterStatus == ProtoCrewMember.RosterStatus.Assigned && roster.ShiftOf(k.name) == null
                        && DutyRoster.Locate(k)?.VesselId == placeId)
            .Select(k => k.name).ToList();
    }
}
