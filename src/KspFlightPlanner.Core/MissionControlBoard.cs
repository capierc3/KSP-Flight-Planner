using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.Core;

/// <summary>One craft in the fleet tree: its name and type, where it is, and the mission it's in (if any).</summary>
public sealed record FleetRow(string Id, string Name, string Type, string Where, string? Mission);

/// <summary>"Mun (3)": the craft at one body, landed first.</summary>
public sealed record FleetGroup(string Body, string Title, IReadOnlyList<FleetRow> Vessels);

/// <summary>Something coming up on the game clock: a burn, a launch window.</summary>
public sealed record UpcomingEvent(double Ut, string Kind, string Title);

/// <summary>A mission as the alerts see it.</summary>
public sealed record AlertMission(string Title, MissionState State, IReadOnlyList<string> LinkedVesselIds, string? Blocked, bool HasFlight);

/// <summary>Mission Control's desk (docs/UI-OVERHAUL.md phase 5): the fleet by body, what's coming up, and alerts.</summary>
public static class MissionControlBoard
{
    // Not ships: KSP keeps these as vessels too.
    private static readonly HashSet<string> NotShips = ["Debris", "SpaceObject", "Flag", "Unknown", "DeployedScienceController", "DeployedSciencePart"];

    /// <summary>The save's craft by the body they're at (Kerbin first, then by name), each with its mission.</summary>
    /// <param name="missionOf">Save vessel id → the mission linking it.</param>
    public static IReadOnlyList<FleetGroup> Fleet(IEnumerable<SavedVessel> vessels, IReadOnlyDictionary<string, string> missionOf, string home = "Kerbin")
    {
        return vessels.Where(v => !NotShips.Contains(v.Type))
            .Select(v => (Body: BodyOf(v), Row: new FleetRow(v.Id, v.Name, v.Type, WhereText(v), missionOf.GetValueOrDefault(v.Id))))
            .GroupBy(x => x.Body)
            .OrderBy(g => g.Key != home).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new FleetGroup(g.Key, $"{g.Key} ({g.Count()})",
                g.Select(x => x.Row).OrderBy(r => Rank(r.Where)).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList()))
            .ToList();
    }

    private static string BodyOf(SavedVessel v) => v.Orbit?.BodyName is { } b ? b == "Sun" ? "Kerbol" : b : "Unknown";

    private static int Rank(string where) => where switch { "Landed" or "Splashed" or "On the pad" => 0, "Orbiting" => 1, _ => 2 };

    /// <summary>"Landed", "Orbiting", "Escaping"…: KSP's situation in words.</summary>
    public static string WhereText(SavedVessel v) => v.Situation switch
    {
        "LANDED" => "Landed",
        "SPLASHED" => "Splashed",
        "PRELAUNCH" => "On the pad",
        "ORBITING" => "Orbiting",
        "SUB_ORBITAL" => "Sub-orbital",
        "ESCAPING" => "Escaping",
        "FLYING" => "Flying",
        "DOCKED" => "Docked",
        var s => s.Length == 0 ? "?" : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant(),
    };

    /// <summary>
    /// What's ahead, soonest first: the burns of flights flying a mission (quick flights are left out: one-off plans,
    /// often stale), KSP's own alarms, and the launch windows.
    /// </summary>
    public static IReadOnlyList<UpcomingEvent> Upcoming(double now, IEnumerable<Flight> flights, IEnumerable<(string Destination, double Ut)> windows,
        IEnumerable<(string Title, double Ut)>? alarms = null, int max = 12) =>
        flights.Where(f => f.MissionId is not null).SelectMany(f => f.Burns.Where(b => !b.ByReleasedCraft && b.Ut >= now)
                .Select(b => new UpcomingEvent(b.Ut, "Burn", $"{(f.Craft is { } c ? $"{f.Name} · {c.Name}" : f.Name)}: {b.Title}")))
            .Concat((alarms ?? []).Where(a => a.Ut >= now).Select(a => new UpcomingEvent(a.Ut, "Alarm", "⏰ " + a.Title)))
            .Concat(windows.Where(w => w.Ut >= now - GameCalendar.Kerbin.SecondsPerDay).Select(w => new UpcomingEvent(w.Ut, "Window", $"Window to {w.Destination}")))
            .OrderBy(e => e.Ut)
            .Take(max)
            .ToList();

    /// <summary>
    /// A background trip's line from the add-on ("KRS-02 → Kerbin orbit: 1 of 3 burns done, next …") split into the
    /// craft, where it's going, a short state and the rest. The state is read from the add-on's own wording.
    /// </summary>
    public static (string Vessel, string Name, string State, string Detail, double? NextUt) Trip(string line)
    {
        var split = line.Split(": ", 2);
        var name = split[0];
        var detail = split.Length > 1 ? split[1] : "";
        var arrow = name.IndexOf(" → ", StringComparison.Ordinal);
        var vessel = arrow < 0 ? name : name[..arrow];
        var state = detail switch
        {
            _ when detail.StartsWith("swept", StringComparison.Ordinal) || detail.StartsWith("arrived", StringComparison.Ordinal)
                                                                        || detail == "docked" => "done",
            _ when detail.StartsWith("stopped", StringComparison.Ordinal) => "stopped",
            _ when detail.StartsWith("off course", StringComparison.Ordinal) => "off course",
            _ when detail.StartsWith("waiting", StringComparison.Ordinal) || detail.StartsWith("parked", StringComparison.Ordinal)
                                                                          || detail.StartsWith("docked at", StringComparison.Ordinal) => "waiting",
            _ => "flying",
        };
        var next = state == "done" ? null : NextBurnUt(detail);
        // The next burn has its own column: "1 of 3 burns done, next Y1, D249, 03:51:09" → "1 of 3 burns done".
        if (next is not null) detail = NextDate.Replace(detail, "").TrimEnd(' ', ',');
        return (vessel, name, state, detail, next);
    }

    private static readonly System.Text.RegularExpressions.Regex NextDate =
        new(@"next Y(\d+), D(\d+), (\d+):(\d+):(\d+)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// The game time in "… next Y1, D249, 03:51:09" (KSP's compact date: years and days counted from 1, Kerbin's
    /// 6-hour days); null when there's none.
    /// </summary>
    public static double? NextBurnUt(string detail)
    {
        var m = NextDate.Match(detail);
        if (!m.Success) return null;
        int N(int i) => int.Parse(m.Groups[i].Value, System.Globalization.CultureInfo.InvariantCulture);
        return GameCalendar.Kerbin.ToUniversalTime(N(1), N(2)) + N(3) * 3600 + N(4) * 60 + N(5);
    }

    /// <summary>
    /// What needs a look: a mission's linked craft gone from the save, a mission under way while one it needs isn't,
    /// a mission in flight with no flight following it, a burn already past.
    /// </summary>
    public static IReadOnlyList<string> Alerts(IEnumerable<AlertMission> missions, IReadOnlySet<string> vesselsInSave)
    {
        var alerts = new List<string>();
        foreach (var m in missions)
        {
            if (m.State is MissionState.Done or MissionState.Failed) continue;
            var gone = m.LinkedVesselIds.Count(id => !vesselsInSave.Contains(id));
            if (gone > 0 && vesselsInSave.Count > 0)
                alerts.Add($"{m.Title}: {(gone == 1 ? "a linked craft is" : $"{gone} linked craft are")} no longer in the save (recovered, destroyed or renamed?).");
            if (m.Blocked is { } blocked && m.State is MissionState.Ready or MissionState.InFlight) alerts.Add($"{m.Title}: {blocked}");
            if (m.State == MissionState.InFlight && !m.HasFlight) alerts.Add($"{m.Title} is in flight but no flight follows it: Fly this mission to plan its burns.");
        }
        return alerts;
    }
}
