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

    /// <summary>Every flight's own burns still ahead and the launch windows, soonest first.</summary>
    public static IReadOnlyList<UpcomingEvent> Upcoming(double now, IEnumerable<Flight> flights, IEnumerable<(string Destination, double Ut)> windows, int max = 12) =>
        flights.SelectMany(f => f.Burns.Where(b => !b.ByReleasedCraft && b.Ut >= now)
                .Select(b => new UpcomingEvent(b.Ut, "Burn", $"{(f.Craft is { } c ? $"{f.Name} · {c.Name}" : f.Name)}: {b.Title}")))
            .Concat(windows.Where(w => w.Ut >= now - GameCalendar.Kerbin.SecondsPerDay).Select(w => new UpcomingEvent(w.Ut, "Window", $"Window to {w.Destination}")))
            .OrderBy(e => e.Ut)
            .Take(max)
            .ToList();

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
