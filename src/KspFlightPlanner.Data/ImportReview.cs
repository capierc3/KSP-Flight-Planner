using KspFlightPlanner.Core;

namespace KspFlightPlanner.Data;

/// <summary>A stop at a place the Δv map doesn't have, with the likeliest places meant (best first).</summary>
public sealed record PlaceIssue(int Mission, string Key, IReadOnlyList<string> Suggestions);

/// <summary>An objective whose "serves" isn't one of the target program's objectives (OBJ-01…) or milestones.</summary>
public sealed record ServesIssue(int Mission, int Objective, string Serves, string? Suggestion);

/// <summary>A vessel tag a step names (flies a leg, released, docks, a task) that the mission doesn't list.</summary>
public sealed record VesselIssue(int Mission, string Tag);

/// <summary>A vessel's design, by craft file name, that neither the file carries nor the save has.</summary>
public sealed record DesignIssue(int Mission, string Tag, string Design);

/// <summary>
/// The import wizard's checks and fixes (docs/KSPMISSION-FORMAT.md, "The import wizard"): what in a package won't import
/// as meant, and the package with a fix applied. Every fix returns a new package; nothing is saved until
/// <see cref="MissionPackage.Import"/>.
/// </summary>
public static class ImportReview
{
    // ---------------- Places ----------------

    public static IReadOnlyList<PlaceIssue> Places(MissionPackage package, DeltaVMap map)
    {
        var keys = map.Nodes.Where(n => !n.IsCustom).Select(n => n.Key).ToList();
        var issues = new List<PlaceIssue>();
        for (var i = 0; i < package.Missions.Count; i++)
        {
            if (package.Missions[i].Definition is not { } d) continue;
            var own = (d.Places ?? []).Select(p => p.Key).ToHashSet();
            foreach (var key in d.Stops.Select(s => s.NodeKey).Distinct())
                if (!map.TryGet(key, out _) && !own.Contains(key))
                    issues.Add(new PlaceIssue(i, key, Suggest(key, keys)));
        }
        return issues;
    }

    /// <summary>Places like the one written: same body first ("duna.low" → duna.lo), then by spelling.</summary>
    private static IReadOnlyList<string> Suggest(string key, IReadOnlyList<string> keys)
    {
        var body = key.Split('.')[0];
        var where = key.Contains('.') ? key[(key.IndexOf('.') + 1)..] : "";
        // Common words for where a craft is.
        var meant = where switch
        {
            "orbit" or "low" or "loworbit" or "low_orbit" or "leo" or "lko" or "circular" => "lo",
            "land" or "landed" or "ground" or "landing" => "surface",
            "flyby" or "encounter" or "soi" when body != "kerbin" => "intercept",
            "capture" or "high" or "highorbit" or "ellipse" => "elliptical",
            _ => null,
        };
        return keys
            .Select(k => (Key: k, Score: Distance(key, k) - (k.StartsWith(body + ".", StringComparison.Ordinal) ? 3 : 0) - (meant is not null && k == $"{body}.{meant}" ? 10 : 0)))
            .OrderBy(x => x.Score).ThenBy(x => x.Key, StringComparer.Ordinal)
            .Take(5).Select(x => x.Key).ToList();
    }

    private static int Distance(string a, string b)
    {
        var d = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) d[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            var previous = d[0];
            d[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var keep = d[j];
                d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), previous + (a[i - 1] == b[j - 1] ? 0 : 1));
                previous = keep;
            }
        }
        return d[b.Length];
    }

    /// <summary>Every stop at <paramref name="key"/> moved to <paramref name="replacement"/>, or dropped (null).</summary>
    public static MissionPackage ReplacePlace(MissionPackage package, int mission, string key, string? replacement) =>
        EditDefinition(package, mission, d => d with
        {
            Stops = d.Stops.Where(s => replacement is not null || s.NodeKey != key)
                .Select(s => s.NodeKey == key ? s with { NodeKey = replacement! } : s).ToList(),
        });

    // ---------------- Program links ----------------

    /// <summary>What an objective can serve in a program: OBJ-01… for its objectives, then its milestones by title.</summary>
    public static IReadOnlyList<string> ServesChoices(ProgramReport? program) =>
        program is null ? [] :
        [
            .. program.Objectives.Select((_, i) => $"OBJ-{i + 1:00}"),
            .. program.Milestones.Select(m => m.Title),
        ];

    /// <summary>"OBJ-01: Reach Duna", or a milestone's title as it is.</summary>
    public static string ServesText(ProgramReport? program, string serves)
    {
        if (program is null || !serves.StartsWith("OBJ-", StringComparison.Ordinal) || !int.TryParse(serves[4..], out var n)) return serves;
        return n >= 1 && n <= program.Objectives.Count ? $"{serves}: {program.Objectives[n - 1].Title}" : serves;
    }

    /// <summary>Objectives serving something the program doesn't have (any "serves" is an issue with no program).</summary>
    public static IReadOnlyList<ServesIssue> Serves(MissionPackage package, ProgramReport? program, IReadOnlyList<string>? milestonesToAdd = null)
    {
        var choices = ServesChoices(program).Concat(milestonesToAdd ?? []).ToHashSet(StringComparer.Ordinal);
        var issues = new List<ServesIssue>();
        for (var i = 0; i < package.Missions.Count; i++)
        {
            var objectives = package.Missions[i].Report.Objectives;
            for (var o = 0; o < objectives.Count; o++)
                if (objectives[o].Serves is { Length: > 0 } serves && !choices.Contains(serves))
                    issues.Add(new ServesIssue(i, o, serves, SuggestServes(serves, program)));
        }
        return issues;
    }

    /// <summary>
    /// The program's objective or milestone a "serves" most likely means: the same title (any case), a program objective
    /// named instead of numbered, or the closest by shared words; null when nothing is close.
    /// </summary>
    private static string? SuggestServes(string serves, ProgramReport? program)
    {
        if (program is null) return null;
        var named = new List<(string Choice, string Title)>();
        named.AddRange(program.Objectives.Select((o, i) => ($"OBJ-{i + 1:00}", o.Title)));
        named.AddRange(program.Milestones.Select(m => (m.Title, m.Title)));
        if (named.FirstOrDefault(n => n.Title.Equals(serves.Trim(), StringComparison.OrdinalIgnoreCase)) is { Choice: not null } same) return same.Choice;
        var words = Words(serves);
        var best = named.Select(n => (n.Choice, Score: Overlap(words, Words(n.Title)))).OrderByDescending(x => x.Score).FirstOrDefault();
        return best.Score >= 0.5 ? best.Choice : null;
    }

    private static readonly HashSet<string> Small = ["a", "an", "the", "of", "to", "in", "at", "on", "and", "for", "s"];

    private static HashSet<string> Words(string text) =>
        text.ToLowerInvariant().Split([' ', '\'', '’', '-', ',', '.', ':', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !Small.Contains(w)).ToHashSet();

    private static double Overlap(HashSet<string> a, HashSet<string> b) =>
        a.Count == 0 || b.Count == 0 ? 0 : (double)a.Intersect(b).Count() / Math.Max(a.Count, b.Count);

    /// <summary>An objective set to serve <paramref name="serves"/>, or nothing in particular (null).</summary>
    public static MissionPackage SetServes(MissionPackage package, int mission, int objective, string? serves) =>
        EditReport(package, mission, r => r with
        {
            Objectives = r.Objectives.Select((o, i) => i == objective ? o with { Serves = serves } : o).ToList(),
        });

    /// <summary>An objective's title changed (blank keeps it).</summary>
    public static MissionPackage SetObjectiveTitle(MissionPackage package, int mission, int objective, string title) =>
        string.IsNullOrWhiteSpace(title) ? package : EditReport(package, mission, r => r with
        {
            Objectives = r.Objectives.Select((o, i) => i == objective ? o with { Title = title.Trim() } : o).ToList(),
        });

    // ---------------- Vessels and craft ----------------

    /// <summary>A vessel renamed (blank keeps its name).</summary>
    public static MissionPackage RenameVessel(MissionPackage package, int mission, string tag, string name) =>
        string.IsNullOrWhiteSpace(name) ? package : EditDefinition(package, mission, d => d with
        {
            Vessels = d.AllVessels.Select(v => v.Tag == tag ? v with { Name = name.Trim() } : v).ToList(),
        });

    public static IReadOnlyList<VesselIssue> Vessels(MissionPackage package)
    {
        var issues = new List<VesselIssue>();
        for (var i = 0; i < package.Missions.Count; i++)
        {
            if (package.Missions[i].Definition is not { } d) continue;
            var tags = d.AllVessels.Select(v => v.Tag).ToHashSet();
            var named = d.Stops.Select(s => s.FlownBy)
                .Concat(d.Stops.SelectMany(s => s.Events ?? []).SelectMany(e => new[] { e.Vessel, e.Other }));
            foreach (var tag in named.OfType<string>().Distinct())
                if (!tags.Contains(tag)) issues.Add(new VesselIssue(i, tag));
        }
        return issues;
    }

    /// <summary>Adds a vessel the steps name (a mission listing none gets its A kept first).</summary>
    public static MissionPackage AddVessel(MissionPackage package, int mission, string tag, string name) =>
        EditDefinition(package, mission, d => d with
        {
            Vessels = [.. d.AllVessels.Where(v => v.Tag != tag), new MissionVessel(tag, string.IsNullOrWhiteSpace(name) ? "Vessel " + tag : name.Trim())],
        });

    /// <summary>Steps naming <paramref name="tag"/> given to <paramref name="to"/> instead.</summary>
    public static MissionPackage ReassignVessel(MissionPackage package, int mission, string tag, string to) =>
        EditDefinition(package, mission, d => d with
        {
            Stops = d.Stops.Select(s => s with
            {
                FlownBy = s.FlownBy == tag ? to : s.FlownBy,
                Events = s.Events?.Where(e => !(e.Kind != StopEventKind.Task && (e.Vessel == tag ? to : e.Vessel) == (e.Other == tag ? to : e.Other)))
                    .Select(e => e with { Vessel = e.Vessel == tag ? to : e.Vessel, Other = e.Other == tag ? to : e.Other }).ToList(),
            }).ToList(),
        });

    /// <summary>
    /// Designs named that won't resolve: not among the craft files carried (when they're copied in) and not in the save
    /// (<paramref name="inSave"/> tells whether "VAB/Probe.craft" is there).
    /// </summary>
    public static IReadOnlyList<DesignIssue> Designs(MissionPackage package, bool copyingCrafts, Func<string, bool> inSave)
    {
        var carried = copyingCrafts ? package.Crafts.Select(c => $"{c.Editor}/{c.FileName}").ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
        var issues = new List<DesignIssue>();
        for (var i = 0; i < package.Missions.Count; i++)
            foreach (var v in package.Missions[i].Definition?.AllVessels ?? [])
                if (v.DesignPath is { } design && !carried.Contains(design) && !inSave(design))
                    issues.Add(new DesignIssue(i, v.Tag, design));
        return issues;
    }

    /// <summary>A vessel's design set to a craft in the save (its full path) or none; any link to a craft in flight goes.</summary>
    public static MissionPackage SetDesign(MissionPackage package, int mission, string tag, string? designPath) =>
        EditDefinition(package, mission, d => d with
        {
            Vessels = d.AllVessels.Select(v => v.Tag == tag ? v with { DesignPath = designPath, SaveVesselId = null, RootUid = null } : v).ToList(),
        });

    /// <summary>
    /// A vessel linked to a craft already flying in the save (its persistent id), the way the Mission pane links one:
    /// its design is the craft as it flies now. The mission comes in as In flight, started at
    /// <paramref name="launchUt"/> (the earliest launch when several vessels are linked).
    /// </summary>
    public static MissionPackage LinkCraft(MissionPackage package, int mission, string tag, string vesselId, double launchUt)
    {
        var linked = EditDefinition(package, mission, d => d with
        {
            Vessels = d.AllVessels.Select(v => v.Tag == tag ? v with { SaveVesselId = vesselId, RootUid = null, DesignPath = "vessel:" + vesselId } : v).ToList(),
        });
        return Edit(linked, mission, m => m with { FlyingSinceUt = Math.Min(m.FlyingSinceUt ?? double.MaxValue, launchUt) });
    }

    // ---------------- Details ----------------

    /// <summary>What a mission leaves out that its report usually says: "type", "purpose", "objectives", "route".</summary>
    public static IReadOnlyList<string> Gaps(PackageMission mission) =>
    [
        .. mission.Report.Type is null ? ["type"] : Array.Empty<string>(),
        .. string.IsNullOrWhiteSpace(mission.Report.Purpose) ? ["purpose"] : Array.Empty<string>(),
        .. mission.Report.Objectives.Count == 0 ? ["objectives"] : Array.Empty<string>(),
        .. mission.Definition is null ? ["route"] : Array.Empty<string>(),
    ];

    public static MissionPackage SetDetails(MissionPackage package, int mission, MissionType? type, string? purpose, string? successCriteria = null) =>
        EditReport(package, mission, r => r with
        {
            Type = type,
            Purpose = string.IsNullOrWhiteSpace(purpose) ? null : purpose.Trim(),
            SuccessCriteria = string.IsNullOrWhiteSpace(successCriteria) ? null : successCriteria.Trim(),
        });

    /// <summary>A mission renamed (blank keeps its name).</summary>
    public static MissionPackage RenameMission(MissionPackage package, int mission, string name) =>
        string.IsNullOrWhiteSpace(name) ? package : Edit(package, mission, m => m with { Name = name.Trim() });

    /// <summary>Missions already in the planner a mission needs first (as well as any in the file).</summary>
    public static MissionPackage SetExistingNeeds(MissionPackage package, int mission, IReadOnlyList<long> ids) =>
        Edit(package, mission, m => m with { ExistingNeeds = ids });

    // ---------------- Editing ----------------

    private static MissionPackage Edit(MissionPackage package, int mission, Func<PackageMission, PackageMission> edit) =>
        package.With(package.Missions.Select((m, i) => i == mission ? edit(m) : m).ToList());

    private static MissionPackage EditReport(MissionPackage package, int mission, Func<MissionReport, MissionReport> edit) =>
        Edit(package, mission, m => m with { Report = edit(m.Report) });

    private static MissionPackage EditDefinition(MissionPackage package, int mission, Func<MissionDefinition, MissionDefinition> edit) =>
        Edit(package, mission, m => m.Definition is { } d ? m with { Definition = edit(d) } : m);
}
