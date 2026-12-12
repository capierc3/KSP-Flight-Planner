namespace KspFlightPlanner.Core;

/// <summary>Where a program stands (docs/PROGRAMS-AND-MISSIONS.md, "The program").</summary>
public enum ProgramStatus { Proposed, Active, OnHold, Complete, Cancelled }

/// <summary>Who flies the program's missions.</summary>
public enum ProgramCrew { Uncrewed, Crewed, Mixed }

/// <summary>How the program's missions are numbered: "JE IV" or "FROST-04".</summary>
public enum NumberStyle { Roman, Numbered }

/// <summary>Something the app can see happen at a body, so a milestone made of one ticks itself.</summary>
public enum MilestoneEvent { EnterSoi, Orbit, Land, PlantFlag, ReturnFrom, FirstScience }

/// <summary>A body the program goes to, with what it's there to study.</summary>
public sealed record ProgramDestination(string Body, string? Focus = null);

/// <summary>A broad aim (OBJ-01…), written and ticked by hand.</summary>
public sealed record ProgramObjective(string Title, string? Description = null, string? Priority = null, bool Done = false);

/// <summary>
/// A step on the way. Picked ones (a <see cref="Body"/> and an <see cref="Event"/>) tick themselves when the app sees
/// it happen; written ones are ticked by hand. <see cref="DoneUt"/> is the game time it was reached, when known.
/// </summary>
public sealed record ProgramMilestone(string Title, string? Body = null, MilestoneEvent? Event = null, bool Done = false, double? DoneUt = null)
{
    /// <summary>The title a picked milestone gets: "Orbit Eeloo", "Enter Jool's SOI".</summary>
    public static string TitleFor(MilestoneEvent e, string body) => e switch
    {
        MilestoneEvent.EnterSoi => $"Enter {body}'s sphere of influence",
        MilestoneEvent.Orbit => $"Achieve a stable {body} orbit",
        MilestoneEvent.Land => $"Land on {body}",
        MilestoneEvent.PlantFlag => $"Plant a flag on {body}",
        MilestoneEvent.ReturnFrom => $"Return from {body}",
        MilestoneEvent.FirstScience => $"Transmit first {body} science",
        _ => body,
    };

    /// <summary>True for one the app can tick itself.</summary>
    public bool IsPicked => Body is not null && Event is not null;
}

/// <summary>A risk and what it depends on.</summary>
public sealed record ProgramRisk(string Risk, string? Dependency = null);

/// <summary>Another program and how the two relate.</summary>
public sealed record RelatedProgram(long ProgramId, string? Relationship = null);

/// <summary>
/// A program's report: everything written or picked about it beyond its name, code and overview. Worked-out parts
/// (statistics, the mission registry) are never stored. Kept as JSON with the program.
/// </summary>
public sealed record ProgramReport
{
    public string? Motto { get; init; }
    public ProgramStatus Status { get; init; } = ProgramStatus.Proposed;
    public ProgramCrew Crew { get; init; } = ProgramCrew.Uncrewed;
    public string? Classification { get; init; }
    public string? Director { get; init; }
    public NumberStyle Numbering { get; init; } = NumberStyle.Roman;

    /// <summary>Game times; null: the established date is worked out (first launch), the end is open-ended.</summary>
    public double? EstablishedUt { get; init; }
    public double? EndUt { get; init; }

    public IReadOnlyList<ProgramDestination> Destinations { get; init; } = [];
    public IReadOnlyList<ProgramObjective> Objectives { get; init; } = [];
    public IReadOnlyList<ProgramMilestone> Milestones { get; init; } = [];
    public IReadOnlyList<ProgramRisk> Risks { get; init; } = [];
    public string? SuccessCriteria { get; init; }
    public IReadOnlyList<RelatedProgram> Related { get; init; } = [];

    /// <summary>The classifications offered (any other may be typed).</summary>
    public static readonly IReadOnlyList<string> Classifications =
        ["Planetary science", "Exploration", "Crewed exploration", "Infrastructure", "Resource mining", "Communications", "Technology demonstration", "Logistics"];

    public bool Equals(ProgramReport? other) =>
        other is not null && Motto == other.Motto && Status == other.Status && Crew == other.Crew && Classification == other.Classification
        && Director == other.Director && Numbering == other.Numbering && EstablishedUt == other.EstablishedUt && EndUt == other.EndUt
        && Destinations.SequenceEqual(other.Destinations) && Objectives.SequenceEqual(other.Objectives) && Milestones.SequenceEqual(other.Milestones)
        && Risks.SequenceEqual(other.Risks) && SuccessCriteria == other.SuccessCriteria && Related.SequenceEqual(other.Related);

    public override int GetHashCode() => HashCode.Combine(Motto, Status, Crew, Destinations.Count, Objectives.Count, Milestones.Count);
}

/// <summary>Program codes and mission numbers.</summary>
public static class ProgramCodes
{
    private static readonly HashSet<string> Small = new(StringComparer.OrdinalIgnoreCase) { "and", "of", "the", "for", "to", "a", "an", "in", "on", "at", "&" };

    /// <summary>
    /// A code from a name's initials, leaving out small words: "Frontier Research and Outer System Telemetry" → FROST,
    /// "Jool Exploration" → JE. A one-word name gives its first four letters ("Artemis" → ARTE).
    /// </summary>
    public static string FromName(string name)
    {
        var words = name.Split([' ', '-', '_', '/'], StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).ToList();
        if (words.Count == 0) return "";
        if (words.Count == 1) return new string(words[0].Where(char.IsLetterOrDigit).Take(4).ToArray()).ToUpperInvariant();
        var kept = words.Where(w => !Small.Contains(w)).ToList();
        return new string((kept.Count > 0 ? kept : words).Select(w => char.ToUpperInvariant(w[0])).ToArray());
    }

    /// <summary>The <paramref name="n"/>th mission's number: "JE IV" (Roman) or "FROST-04" (Numbered).</summary>
    public static string Number(string code, int n, NumberStyle style) =>
        style == NumberStyle.Numbered ? $"{code}-{n:00}" : $"{code} {Roman(n)}";

    /// <summary>1 → I, 4 → IV, 14 → XIV. Numbers past 3999 are written as digits.</summary>
    public static string Roman(int n)
    {
        if (n is < 1 or > 3999) return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        (int Value, string Text)[] digits = [(1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")];
        var text = new System.Text.StringBuilder();
        foreach (var (value, roman) in digits)
            while (n >= value) { text.Append(roman); n -= value; }
        return text.ToString();
    }
}
