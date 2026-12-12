namespace KspFlightPlanner.Core;

/// <summary>What kind of mission it is, as the report and Mission Control list it.</summary>
public enum MissionType
{
    Flyby, Orbiter, Lander, Rover, SampleReturn, CrewTransport, StationBuild, BaseBuild, Relay, Tanker, TechDemo, Other,
}

/// <summary>
/// One of a mission's aims. <paramref name="Serves"/> names the program objective or milestone it works toward
/// (OBJ-01, or a milestone's title); null when it serves none in particular.
/// </summary>
public sealed record MissionObjective(string Title, string? Serves = null, bool Done = false);

/// <summary>
/// A mission's report beyond its route and vessels (docs/PROGRAMS-AND-MISSIONS.md, "The mission"): the written and
/// picked parts. Everything else in the report (status, dates, spacecraft, flight plan, log) is worked out.
/// </summary>
public sealed record MissionReport
{
    public MissionType? Type { get; init; }

    /// <summary>Why it flies, in a line or two.</summary>
    public string? Purpose { get; init; }

    public IReadOnlyList<MissionObjective> Objectives { get; init; } = [];
    public IReadOnlyList<ProgramRisk> Risks { get; init; } = [];
    public string? SuccessCriteria { get; init; }

    /// <summary>How it went, written once it's over (the outcome line stays on <c>MissionInfo.Outcome</c>).</summary>
    public string? OutcomeSummary { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Type is null && string.IsNullOrWhiteSpace(Purpose) && Objectives.Count == 0 && Risks.Count == 0
                           && string.IsNullOrWhiteSpace(SuccessCriteria) && string.IsNullOrWhiteSpace(OutcomeSummary);

    public bool Equals(MissionReport? other) =>
        other is not null && Type == other.Type && Purpose == other.Purpose && Objectives.SequenceEqual(other.Objectives)
        && Risks.SequenceEqual(other.Risks) && SuccessCriteria == other.SuccessCriteria && OutcomeSummary == other.OutcomeSummary;

    public override int GetHashCode() => HashCode.Combine(Type, Purpose, Objectives.Count, Risks.Count, SuccessCriteria, OutcomeSummary);
}

/// <summary>What a mission does at one of its destinations, in the New Mission wizard's rough route.</summary>
public enum RouteAction { FlyBy, Orbit, Land }

/// <summary>Where a mission begins: on the launch pad, or already in low orbit of home (a craft up there).</summary>
public enum RouteStart { Surface, LowOrbit }

/// <summary>Whether it comes home at the end, and to where.</summary>
public enum RouteReturn { None, LowOrbit, Surface }

/// <summary>One destination in a rough route: a body and what to do there.</summary>
public sealed record RouteVisit(string Body, RouteAction Action);

/// <summary>
/// The New Mission wizard's rough route: a start, destinations in order, and the way home, turned into stops on the
/// Δv map (Kerbin surface › Eeloo low orbit › Kerbin surface). Mission Planning refines them afterwards.
/// </summary>
public static class RoughRoute
{
    /// <summary>The stops' node keys, in order; a visit the map has no place for is skipped (see <see cref="Problems"/>).</summary>
    public static IReadOnlyList<string> Stops(DeltaVMap map, RouteStart start, IEnumerable<RouteVisit> visits, RouteReturn back)
    {
        var home = map.Root.BodyName.ToLowerInvariant();
        var keys = new List<string> { start == RouteStart.LowOrbit && map.TryGet($"{home}.lo", out _) ? $"{home}.lo" : map.Root.Key };
        foreach (var visit in visits)
            if (KeyFor(map, visit) is { } key && key != keys[^1]) keys.Add(key);
        var homeKey = back switch
        {
            RouteReturn.Surface => map.Root.Key,
            RouteReturn.LowOrbit when map.TryGet($"{home}.lo", out _) => $"{home}.lo",
            _ => null,
        };
        if (homeKey is not null && homeKey != keys[^1]) keys.Add(homeKey);
        return keys;
    }

    /// <summary>The visits the map can't do as asked: no surface to land on (Jool), or no such body.</summary>
    public static IReadOnlyList<string> Problems(DeltaVMap map, IEnumerable<RouteVisit> visits) =>
        visits.Where(v => !string.IsNullOrWhiteSpace(v.Body) && KeyFor(map, v) is null)
            .Select(v => map.Nodes.Any(n => n.BodyName.Equals(v.Body, StringComparison.OrdinalIgnoreCase))
                ? $"{v.Body} has nowhere to {Verb(v.Action)} on the Δv map."
                : $"{v.Body} isn't on the Δv map.")
            .ToList();

    /// <summary>The node for a visit: its intercept, low orbit or surface.</summary>
    public static string? KeyFor(DeltaVMap map, RouteVisit visit)
    {
        if (string.IsNullOrWhiteSpace(visit.Body)) return null;
        var body = visit.Body.Trim().ToLowerInvariant();
        var key = visit.Action switch
        {
            RouteAction.FlyBy => $"{body}.intercept",
            RouteAction.Orbit => $"{body}.lo",
            _ => $"{body}.surface",
        };
        if (map.TryGet(key, out var node) && !node.IsCustom) return key;
        // Home has no intercept: flying by it means being in its low orbit.
        return visit.Action == RouteAction.FlyBy && map.TryGet($"{body}.lo", out _) ? $"{body}.lo" : null;
    }

    /// <summary>A sensible type for the route: lands and comes home → sample return, lands → lander, and so on.</summary>
    public static MissionType SuggestType(IReadOnlyList<RouteVisit> visits, RouteReturn back)
    {
        var lands = visits.Any(v => v.Action == RouteAction.Land);
        if (lands && back == RouteReturn.Surface) return MissionType.SampleReturn;
        if (lands) return MissionType.Lander;
        if (visits.Any(v => v.Action == RouteAction.Orbit)) return MissionType.Orbiter;
        return visits.Count > 0 ? MissionType.Flyby : MissionType.Other;
    }

    private static string Verb(RouteAction action) => action switch
    {
        RouteAction.FlyBy => "fly by",
        RouteAction.Orbit => "orbit",
        _ => "land",
    };
}

/// <summary>Where a craft already flying is now, from the save: the body whose sphere it's in, landed or not, and on a closed orbit or not.</summary>
public sealed record CraftNow(string Name, string BodyName, bool Landed, bool ClosedOrbit);

/// <summary>A mission already under way: its stops, how many of them (after the start) the craft has flown, and why.</summary>
public sealed record UnderWayRoute(IReadOnlyList<string> Keys, int DoneThrough, string Text);

/// <summary>
/// Writing up a mission that is already flying (docs/PROGRAMS-AND-MISSIONS.md): the rough route from home's surface, with
/// a stop added where the craft has got to if the route has none there, and the stops up to it ticked. Places it by body
/// and by orbit shape only: a craft in orbit round the star is taken to be on its way out to the first destination.
/// </summary>
public static class UnderWay
{
    public static UnderWayRoute Build(DeltaVMap map, CraftNow now, IReadOnlyList<RouteVisit> visits, RouteReturn back)
    {
        var keys = RoughRoute.Stops(map, RouteStart.Surface, visits, back).ToList();
        var home = map.Root.BodyName;
        var homeKey = home.ToLowerInvariant();
        string Name(string key) => map.TryGet(key, out var n) ? n.DisplayName : key;

        // Inserts key before index (unless it's already the stop before) and returns where it is.
        int Ensure(string key, int before)
        {
            if (before > 0 && keys[before - 1] == key) return before - 1;
            keys.Insert(before, key);
            return before;
        }

        if (now.BodyName.Equals(home, StringComparison.OrdinalIgnoreCase))
        {
            if (now.Landed)
                return new(keys, 0, $"{now.Name} is still on {home}: nothing flown yet.");
            if (now.ClosedOrbit && map.TryGet($"{homeKey}.lo", out _))
            {
                var at = keys.Count > 1 && keys[1] == $"{homeKey}.lo" ? 1 : Ensure($"{homeKey}.lo", 1);
                return new(keys, at, $"{now.Name} is in orbit around {home}: ticked up to {Name(keys[at])}.");
            }
        }

        // At one of the destinations: in its sphere, on it, or in orbit round it.
        for (var i = 0; i < visits.Count; i++)
        {
            if (!visits[i].Body.Trim().Equals(now.BodyName, StringComparison.OrdinalIgnoreCase)) continue;
            if (RoughRoute.KeyFor(map, visits[i]) is not { } visitKey) continue;
            var index = keys.IndexOf(visitKey, 1);
            if (index < 0) continue;
            var body = now.BodyName.Trim().ToLowerInvariant();
            var reached = now.Landed ? $"{body}.surface" : now.ClosedOrbit ? $"{body}.lo" : $"{body}.intercept";
            var place = now.Landed ? $"on {now.BodyName}" : now.ClosedOrbit ? $"in orbit around {now.BodyName}" : $"passing {now.BodyName}";
            // Already there, or further than the route goes at that body (an orbiter that landed): ticked up to the visit.
            if (reached == visitKey || Depth(reached) > Depth(visitKey) || !map.TryGet(reached, out _))
                return new(keys, index, $"{now.Name} is {place}: ticked up to {Name(keys[index])}.");
            var at = Ensure(reached, index);
            return new(keys, at, $"{now.Name} is {place}: ticked up to {Name(keys[at])}.");
        }

        // Anywhere else outside home's sphere (leaving home, round the star, passing a planet off the route): on the way to
        // the first destination. A craft at one of home's moons off the route hasn't left home: it can't be placed.
        if (map.TryGet($"{homeKey}.soi", out _) && FirstLeavesHome(map, keys) && !AtHomeMoon(map, now.BodyName))
        {
            var lo = keys.Count > 1 && keys[1] == $"{homeKey}.lo" ? 1 : map.TryGet($"{homeKey}.lo", out _) ? Ensure($"{homeKey}.lo", 1) : 0;
            var at = keys.Count > lo + 1 && keys[lo + 1] == $"{homeKey}.soi" ? lo + 1 : Ensure($"{homeKey}.soi", lo + 1);
            var where = now.ClosedOrbit ? $"in orbit around {now.BodyName}" : $"leaving {now.BodyName}";
            return new(keys, at, $"{now.Name} is {where}: ticked up to {Name(keys[at])}. Tick any destinations it has already visited.");
        }
        return new(keys, 0, $"Couldn't place {now.Name} ({now.BodyName}) on this route: tick the stops it has flown by hand.");
    }

    // A moon of home: its nodes hang from home's low orbit, not from leaving home's sphere.
    private static bool AtHomeMoon(DeltaVMap map, string body)
    {
        var home = map.Root.BodyName;
        if (body.Equals(home, StringComparison.OrdinalIgnoreCase)) return false;
        if (!map.TryGet($"{body.Trim().ToLowerInvariant()}.intercept", out var node)) return false;
        for (var n = node; map.ParentOf(n) is { } p; n = p)
            if (p.Key == $"{home.ToLowerInvariant()}.soi") return false;
        return true;
    }

    // Surface is deeper than low orbit, which is deeper than passing by.
    private static int Depth(string key) => key.EndsWith(".surface") ? 3 : key.EndsWith(".lo") ? 2 : key.EndsWith(".intercept") ? 1 : 0;

    // The first destination is outside home's sphere (a planet, not one of home's moons).
    private static bool FirstLeavesHome(DeltaVMap map, IReadOnlyList<string> keys)
    {
        var home = map.Root.BodyName;
        foreach (var key in keys.Skip(1))
        {
            if (!map.TryGet(key, out var node)) continue;
            if (node.BodyName == home) continue;
            for (var n = node; map.ParentOf(n) is { } p; n = p)
                if (p.Key == $"{home.ToLowerInvariant()}.soi") return true;
            return false;
        }
        return true;
    }
}
