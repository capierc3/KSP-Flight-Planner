namespace KspFlightPlanner.Core;

/// <summary>A mission as the needs check sees it: its id, "JE I" (or its name), and its state.</summary>
public sealed record MissionNeedInfo(long Id, string Title, MissionState State);

/// <summary>Missions that need earlier ones (docs/UI-OVERHAUL.md phase 4): what's still in the way.</summary>
public static class MissionNeeds
{
    /// <summary>A needed mission is out of the way once it's done or flying (its craft are up there).</summary>
    public static bool Met(MissionState state) => state is MissionState.Done or MissionState.InFlight;

    /// <summary>
    /// "Needs JE I (draft) and JE II (failed) first." for the needed missions not done or flying; null when every one is
    /// (or none is needed). Missions no longer there (deleted) are left out.
    /// </summary>
    public static string? Unmet(IEnumerable<long> needs, IReadOnlyDictionary<long, MissionNeedInfo> missions)
    {
        var open = needs.Select(id => missions.GetValueOrDefault(id)).OfType<MissionNeedInfo>().Where(m => !Met(m.State)).ToList();
        if (open.Count == 0) return null;
        var parts = open.Select(m => $"{m.Title} ({StateWord(m.State)})").ToList();
        var list = parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
        return $"Needs {list} first.";
    }

    /// <summary>"needs JE I, JE II": the needed missions by title, for a program's list.</summary>
    public static string List(IEnumerable<long> needs, IReadOnlyDictionary<long, MissionNeedInfo> missions)
    {
        var titles = needs.Select(id => missions.GetValueOrDefault(id)?.Title).OfType<string>().ToList();
        return titles.Count == 0 ? "" : "needs " + string.Join(", ", titles);
    }

    private static string StateWord(MissionState state) => state switch
    {
        MissionState.Draft => "draft",
        MissionState.Ready => "ready, not flown",
        MissionState.Failed => "failed",
        _ => state.ToString().ToLowerInvariant(),
    };
}
