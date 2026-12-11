namespace KspFlightPlanner.Core;

/// <summary>Where a vessel of a mission is now, from the save: around (or on) which body, and whether it's landed.</summary>
public sealed record VesselWhere(string BodyName, bool Landed);

/// <summary>"Relay B is in orbit around the Mun: tick the steps up to stop 3?"</summary>
public sealed record DoneHint(int StopIndex, string Text);

/// <summary>
/// Suggests done ticks from the save (docs/UI-OVERHAUL.md phase 4): a vessel already where a stop it flies to is
/// (that body, landed or in orbit) has flown the steps up to it. Only a suggestion: the user ticks them.
/// </summary>
public static class MissionDoneHints
{
    /// <param name="where">Where each vessel (by tag) is now; null for one not linked or not launched yet.</param>
    public static DoneHint? Suggest(MissionDefinition mission, DeltaVMap map, Func<string, VesselWhere?> where)
    {
        DoneHint? best = null;
        foreach (var vessel in mission.AllVessels)
        {
            if (where(vessel.Tag) is not { } now) continue;
            // The furthest stop not done that this vessel goes to (flies, or rides to) and is at now.
            for (var i = mission.Stops.Count - 1; i > 0; i--)
            {
                if (i <= (best?.StopIndex ?? 0)) break;
                if (!Reaches(mission, vessel.Tag, i) || !map.TryGet(mission.Stops[i].NodeKey, out var node)) continue;
                if (node.BodyName != now.BodyName || (node.Kind == "Surface") != now.Landed) continue;
                if (Enumerable.Range(1, i).All(s => mission.Stops[s].Done is not null)) break; // up to there is ticked already
                var place = now.Landed ? $"on {node.BodyName}" : $"in orbit around {node.BodyName}";
                best = new DoneHint(i, $"{vessel.Name} is {place} in the save: tick the steps up to stop {i + 1}?");
                break;
            }
        }
        return best;
    }

    // The vessel gets to stop i: it flies the leg there, or rides on the one that does.
    private static bool Reaches(MissionDefinition mission, string tag, int i)
    {
        if (mission.FlownBy(i) == tag || mission.Flyer(i) == tag) return true;
        var depth = 0;
        for (var carrier = mission.CarrierOf(tag, i); carrier is not null && depth++ < 10; carrier = mission.CarrierOf(carrier, i))
            if (mission.Flyer(i) == carrier) return true;
        return false;
    }
}
