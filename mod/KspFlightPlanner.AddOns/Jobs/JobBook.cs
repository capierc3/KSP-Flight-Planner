#nullable disable // also built into the tests, which have nullable on
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KspFlightPlanner.Jobs
{
    /// <summary>A Job as the planner's <c>jobs</c> table has it: its action names the function that does it. docs/DISPATCHER.md.</summary>
    internal sealed class JobEntry
    {
        internal string Id = "", Name = "", Action = "", Settings = "";
    }

    /// <summary>One rule of Kerbal Resources for a Job (a row of <c>job_needs</c>): who has to be on duty, where and when.</summary>
    internal sealed class JobNeedEntry
    {
        internal string Id = "", JobId = "";
        internal int Count = 1;

        /// <summary>"Engineer", "Pilot"…; "" for any. And the end of their title on duty ("Traffic Controller"); "" for any.</summary>
        internal string Trait = "", Title = "";

        /// <summary>"place" (the station or base), "craft" or "soi".</summary>
        internal string Place = "place";

        /// <summary>"start", or "throughout": the work pauses while it isn't met.</summary>
        internal string When = "throughout";

        /// <summary>"" for Kerbal Resources, or the add-on that checks it itself ("traffic").</summary>
        internal string CheckedBy = "";
    }

    /// <summary>
    /// The game's copy of the planner's Jobs and their needs, from the lines the planner sends (Core <c>JobSheet</c>). Empty
    /// till it has sent them: then no Job has a rule.
    /// </summary>
    internal sealed class JobBook
    {
        internal string Stamp = "";
        internal readonly List<JobEntry> Jobs = new List<JobEntry>();
        internal readonly List<JobNeedEntry> Needs = new List<JobNeedEntry>();

        internal static JobBook Parse(string stamp, IEnumerable<string> lines)
        {
            var book = new JobBook { Stamp = stamp ?? "" };
            foreach (var line in lines)
            {
                var f = line.Split('\t');
                if (f[0] == "JOB" && f.Length >= 5) book.Jobs.Add(new JobEntry { Id = f[1], Name = f[2], Action = f[3], Settings = f[4] });
                else if (f[0] == "NEED" && f.Length >= 9 && int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
                    book.Needs.Add(new JobNeedEntry { Id = f[1], JobId = f[2], Count = count, Trait = f[4], Title = f[5], Place = f[6], When = f[7], CheckedBy = f[8] });
            }
            return book;
        }

        internal string NameOf(string jobId) => Jobs.FirstOrDefault(j => j.Id == jobId)?.Name ?? jobId;
    }
}
