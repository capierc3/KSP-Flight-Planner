using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace KspFlightPlanner.Core.Dispatch;

/// <summary>
/// The Jobs and their needs as the add-on takes them (kRPC "PlannerJobs".SetJobs): tab-separated lines, read there by
/// <c>JobBook</c>. The stamp tells whether the game's copy is this one. docs/DISPATCHER.md "The game gets a copy".
/// </summary>
public sealed record JobSheet(string Stamp, IReadOnlyList<string> Lines)
{
    /// <summary>Lines: JOB, id, name, action, settings ("key=value;key=value"); NEED, id, job, count, trait, title, place, when, checked by. Needs switched off are left out.</summary>
    public static JobSheet Of(IEnumerable<DispatchJob> jobs, IEnumerable<JobNeed> needs)
    {
        var lines = jobs.OrderBy(j => j.Id, StringComparer.Ordinal)
            .Select(j => string.Join('\t', "JOB", Clean(j.Id), Clean(j.Name), Clean(j.Action),
                string.Join(';', j.Settings.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => Setting(s.Key) + "=" + Setting(s.Value)))))
            .Concat(needs.Where(n => n.Enabled).OrderBy(n => n.Id, StringComparer.Ordinal)
                .Select(n => string.Join('\t', "NEED", Clean(n.Id), Clean(n.JobId), n.Count.ToString(CultureInfo.InvariantCulture), Clean(n.Trait), Clean(n.Title),
                    n.Place.ToString().ToLowerInvariant(), n.When.ToString().ToLowerInvariant(), Clean(n.CheckedBy))))
            .ToList();
        return new JobSheet(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))))[..16], lines);
    }

    /// <summary>Without what a line or KSP's save format can't hold: tabs, new lines, braces and "//" (a comment there).</summary>
    internal static string Clean(string text) =>
        text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Replace('{', '(').Replace('}', ')').Replace("//", "/ /").Trim();

    internal static string Setting(string text) => Clean(text).Replace(';', ',').Replace('=', '-');
}
