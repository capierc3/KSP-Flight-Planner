using System.Globalization;
using System.Text;
using KspFlightPlanner.Core;

namespace KspFlightPlanner.Data;

/// <summary>Where a program's destination stands, from its missions.</summary>
public enum DestinationStatus { Proposed, Initiated, Visited }

/// <summary>A program's statistics, worked out from its missions.</summary>
public sealed record ProgramStats(int Missions, int Drafts, int InFlight, int Done, int Failed, int StopsFlown, IReadOnlyList<string> BodiesVisited);

/// <summary>
/// The worked-out parts of a program's report (docs/PROGRAMS-AND-MISSIONS.md, "Report pages"): each destination's status,
/// the statistics, and the whole report as Markdown. Never stored: always from the program's missions as they are.
/// </summary>
public static class ProgramDocument
{
    /// <summary>
    /// Visited: a mission of the program has a stop at the body ticked done. Initiated: one has a stop there and is
    /// past Draft (ready, flying, done or failed). Proposed otherwise.
    /// </summary>
    public static DestinationStatus StatusOf(string body, IEnumerable<SavedMission> missions, DeltaVMap map)
    {
        var status = DestinationStatus.Proposed;
        foreach (var m in missions)
        {
            for (var i = 1; i < m.Definition.Stops.Count; i++)
            {
                var stop = m.Definition.Stops[i];
                if (!map.TryGet(stop.NodeKey, out var node) || !node.BodyName.Equals(body, StringComparison.OrdinalIgnoreCase)) continue;
                if (stop.Done is not null) return DestinationStatus.Visited;
                if (m.Info.State != MissionState.Draft) status = DestinationStatus.Initiated;
            }
        }
        return status;
    }

    public static ProgramStats Stats(IReadOnlyList<SavedMission> missions, DeltaVMap map)
    {
        var visited = new List<string>();
        var home = map.Root.BodyName;
        foreach (var m in missions)
            for (var i = 1; i < m.Definition.Stops.Count; i++)
                if (m.Definition.Stops[i].Done is not null && map.TryGet(m.Definition.Stops[i].NodeKey, out var node)
                    && node.BodyName != home && !visited.Contains(node.BodyName))
                    visited.Add(node.BodyName);
        return new ProgramStats(missions.Count,
            missions.Count(m => m.Info.State is MissionState.Draft or MissionState.Ready),
            missions.Count(m => m.Info.State == MissionState.InFlight),
            missions.Count(m => m.Info.State == MissionState.Done),
            missions.Count(m => m.Info.State == MissionState.Failed),
            missions.Sum(m => m.Definition.Stops.Skip(1).Count(s => s.Done is not null)),
            visited);
    }

    /// <summary>The program's missions in registry order: by number, then name.</summary>
    public static IReadOnlyList<SavedMission> Registry(MissionProgram program, IEnumerable<SavedMission> missions) =>
        missions.Where(m => m.Info.ProgramId == program.Id)
            .OrderBy(m => m.Info.Number is null)
            .ThenBy(m => m.Info.Number, NumberOrder.Instance)
            .ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>The program report as a Markdown document, for sharing outside the app.</summary>
    public static string Markdown(MissionProgram program, IReadOnlyList<SavedMission> missions, DeltaVMap map, GameCalendar calendar,
        Func<long, string?> programName)
    {
        var r = program.Report;
        var md = new StringBuilder();
        string Words(string pascal) => string.Concat(pascal.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));
        string Date(double? ut) => ut is { } t ? calendar.FormatDate(t) : "—";

        md.AppendLine($"# {program.Name}{(program.Code.Length > 0 ? $" ({program.Code})" : "")}");
        if (r.Motto is { Length: > 0 } motto) md.AppendLine().AppendLine($"*{motto}*");
        md.AppendLine();
        md.AppendLine("| | |").AppendLine("|---|---|");
        md.AppendLine($"| Status | {Words(r.Status.ToString())} |");
        md.AppendLine($"| Crew | {Words(r.Crew.ToString())} |");
        if (r.Classification is { Length: > 0 } c) md.AppendLine($"| Classification | {c} |");
        if (r.Director is { Length: > 0 } d) md.AppendLine($"| Director | {d} |");
        if (r.EstablishedUt is not null) md.AppendLine($"| Established | {Date(r.EstablishedUt)} |");

        if (program.Notes is { Length: > 0 } overview) md.AppendLine().AppendLine("## Overview").AppendLine().AppendLine(overview);

        if (r.Objectives.Count > 0)
        {
            md.AppendLine().AppendLine("## Objectives").AppendLine();
            for (var i = 0; i < r.Objectives.Count; i++)
            {
                var o = r.Objectives[i];
                md.AppendLine($"- [{(o.Done ? "x" : " ")}] **OBJ-{i + 1:00}** {o.Title}{(o.Description is { Length: > 0 } desc ? $": {desc}" : "")}");
            }
        }

        var registry = Registry(program, missions);
        var stats = Stats(registry, map);
        md.AppendLine().AppendLine("## Statistics").AppendLine();
        md.AppendLine($"{stats.Missions} mission{(stats.Missions == 1 ? "" : "s")}: {stats.Drafts} planned, {stats.InFlight} in flight, {stats.Done} done, {stats.Failed} failed. " +
                      $"{stats.StopsFlown} stop{(stats.StopsFlown == 1 ? "" : "s")} flown." +
                      (stats.BodiesVisited.Count > 0 ? $" Visited: {string.Join(", ", stats.BodiesVisited)}." : ""));

        if (registry.Count > 0)
        {
            md.AppendLine().AppendLine("## Mission registry").AppendLine();
            md.AppendLine("| # | Mission | Type | State | Spacecraft | Launched |").AppendLine("|---|---|---|---|---|---|");
            foreach (var m in registry)
                md.AppendLine($"| {m.Info.Number ?? ""} | {m.Name} | {Words((m.Info.Report.Type ?? MissionType.Other).ToString())} | {Words(m.Info.State.ToString())} | " +
                              $"{string.Join(", ", m.Definition.AllVessels.Select(v => v.Name))} | {Date(m.Info.StartedUt)} |");
        }

        if (r.Milestones.Count > 0)
        {
            md.AppendLine().AppendLine("## Milestones").AppendLine();
            foreach (var m in r.Milestones)
                md.AppendLine($"- [{(m.Done ? "x" : " ")}] {m.Title}{(m.DoneUt is { } ut ? $" ({calendar.FormatDate(ut)})" : "")}");
        }

        if (r.Destinations.Count > 0)
        {
            md.AppendLine().AppendLine("## Destinations").AppendLine();
            md.AppendLine("| Body | Research focus | Status |").AppendLine("|---|---|---|");
            foreach (var dest in r.Destinations)
                md.AppendLine($"| {dest.Body} | {dest.Focus ?? ""} | {StatusOf(dest.Body, registry, map)} |");
        }

        if (r.Risks.Count > 0)
        {
            md.AppendLine().AppendLine("## Risks and dependencies").AppendLine();
            md.AppendLine("| Risk | Depends on |").AppendLine("|---|---|");
            foreach (var risk in r.Risks) md.AppendLine($"| {risk.Risk} | {risk.Dependency ?? ""} |");
        }

        if (r.SuccessCriteria is { Length: > 0 } success) md.AppendLine().AppendLine("## Success criteria").AppendLine().AppendLine(success);

        if (r.Related.Count > 0)
        {
            md.AppendLine().AppendLine("## Related programs").AppendLine();
            foreach (var rel in r.Related)
                md.AppendLine($"- {programName(rel.ProgramId) ?? "(deleted program)"}{(rel.Relationship is { Length: > 0 } how ? $": {how}" : "")}");
        }
        return md.ToString();
    }

    /// <summary>"FROST-2" before "FROST-10", "JE II" before "JE IV": numbers within a code compare as numbers.</summary>
    private sealed class NumberOrder : IComparer<string?>
    {
        public static readonly NumberOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            var (px, nx) = Split(x ?? "");
            var (py, ny) = Split(y ?? "");
            var byPrefix = string.Compare(px, py, StringComparison.OrdinalIgnoreCase);
            return byPrefix != 0 ? byPrefix : nx.CompareTo(ny);
        }

        private static (string Prefix, int Number) Split(string s)
        {
            var i = s.Length;
            while (i > 0 && char.IsDigit(s[i - 1])) i--;
            if (i < s.Length) return (s[..i], int.Parse(s[i..], CultureInfo.InvariantCulture));
            // A roman numeral after a space: "JE IV".
            var space = s.LastIndexOf(' ');
            if (space >= 0 && FromRoman(s[(space + 1)..]) is { } n) return (s[..space], n);
            return (s, 0);
        }

        private static int? FromRoman(string s)
        {
            var values = new Dictionary<char, int> { ['I'] = 1, ['V'] = 5, ['X'] = 10, ['L'] = 50, ['C'] = 100 };
            if (s.Length == 0 || s.Any(c => !values.ContainsKey(c))) return null;
            var total = 0;
            for (var i = 0; i < s.Length; i++)
            {
                var v = values[s[i]];
                total += i + 1 < s.Length && values[s[i + 1]] > v ? -v : v;
            }
            return total;
        }
    }
}
