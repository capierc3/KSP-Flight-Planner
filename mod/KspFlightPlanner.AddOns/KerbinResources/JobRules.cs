#nullable disable // also built into the tests, which have nullable on
using System;
using System.Collections.Generic;
using System.Linq;
using KspFlightPlanner.Jobs;

namespace KspFlightPlanner.KerbinResources
{
    /// <summary>A kerbal on duty, as the rules look at them.</summary>
    internal sealed class DutyKerbal
    {
        internal string Name = "", Trait = "", Title = "";

        /// <summary>The post: a stack's persistent id (0: KSC); and the craft they sit in, and the body whose SOI it's in.</summary>
        internal uint PostId;
        internal string Craft = "", Body = "";
    }

    /// <summary>
    /// Kerbal Resources' yes or no to a Job, from its needs and who's on duty (docs/DISPATCHER.md "KR rules"). A Job with no
    /// needs is always a yes. Works from what it's given only, so it runs outside the game too.
    /// </summary>
    internal static class JobRules
    {
        /// <summary>Why the Job can't be done, in a sentence, or null when it can.</summary>
        /// <param name="atStart">Starting it now; false while it's under way, when only the needs that last all the way through count.</param>
        /// <param name="idle">Kerbals at the place, off duty, with this trait: asked only to say who could do it.</param>
        internal static string WhyNot(JobBook book, string jobId, uint placeId, string placeName, string craft, string body, bool atStart,
            IList<DutyKerbal> onDuty, Func<string, IEnumerable<string>> idle)
        {
            foreach (var need in book.Needs.Where(n => n.JobId == jobId && n.CheckedBy.Length == 0 && (atStart || n.When == "throughout")))
            {
                var there = onDuty.Count(k =>
                    (need.Trait.Length == 0 || k.Trait == need.Trait) &&
                    (need.Title.Length == 0 || k.Title.EndsWith(need.Title, StringComparison.Ordinal)) &&
                    (need.Place == "craft" ? k.Craft == craft : need.Place == "soi" ? k.Body == body : k.PostId == placeId));
                if (there >= need.Count) continue;
                var who = (need.Title.Length > 0 ? need.Title : need.Trait.Length > 0 ? need.Trait.ToLowerInvariant() : "kerbal") + (need.Count > 1 ? "s" : "");
                var article = need.Count > 1 ? need.Count.ToString() : "aeiou".IndexOf(char.ToLowerInvariant(who[0])) >= 0 ? "an" : "a";
                var where = need.Place == "craft" ? "aboard " + craft : need.Place == "soi" ? "around " + body : "at " + placeName;
                var could = need.Place == "place" && need.Trait.Length > 0 && idle != null ? idle(need.Trait).ToList() : new List<string>();
                return book.NameOf(jobId) + " needs " + article + " " + who + " on duty " + where + (need.Count > 1 && there > 0 ? " (" + there + " now)" : "") + "." +
                       (could.Count > 0 ? " " + string.Join(" and ", could.ToArray()) + (could.Count == 1 ? " is there, off duty." : " are there, off duty.") : "");
            }
            return null;
        }
    }
}
