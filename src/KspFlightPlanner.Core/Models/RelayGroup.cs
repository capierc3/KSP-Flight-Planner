namespace KspFlightPlanner.Core.Models;

/// <summary>
/// A relay group (docs/RELAY-KEEPING.md): a named set of craft round one body, meant to share one orbit evenly spaced.
/// Members are the craft's persistent ids in the game, as text. The formation is how the player last set up its spacing.
/// </summary>
public sealed record RelayGroup
{
    public long Id { get; init; }
    public required string Name { get; init; }
    public required string BodyName { get; init; }
    public IReadOnlyList<string> MemberIds { get; init; } = [];
    public RelayFormation Formation { get; init; } = new();

    public override string ToString() => Name;
}

/// <summary>
/// How a group is to be spaced: the orbit choice (with its altitude, or the saved constellation it's linked to), the time
/// limit, a hand-turned ring, and the player's decision for each member that isn't simply moved.
/// </summary>
public sealed record RelayFormation
{
    public string OrbitChoice { get; init; } = "WhereTheyAre";

    /// <summary>The altitude for a set altitude (m).</summary>
    public double? AltitudeM { get; init; }

    /// <summary>The saved constellation the group follows (its altitude), for the Constellation choice.</summary>
    public long? ConstellationId { get; init; }

    public double TimeLimitDays { get; init; } = 30;

    /// <summary>The ring of slots turned by hand (degrees); null to choose it for the fuel.</summary>
    public double? RingTurnDeg { get; init; }

    /// <summary>Craft id → "LockInPlace" or "LeaveOut" (members not listed move).</summary>
    public IReadOnlyDictionary<string, string> Decisions { get; init; } = new Dictionary<string, string>();

    /// <summary>The decisions as stored: "id=Decision;id=Decision".</summary>
    public string DecisionsText => string.Join(";", Decisions.Select(kv => $"{kv.Key}={kv.Value}"));

    public static IReadOnlyDictionary<string, string> ParseDecisions(string? text) =>
        (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2 && p[0].Length > 0)
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last()[1]);
}
