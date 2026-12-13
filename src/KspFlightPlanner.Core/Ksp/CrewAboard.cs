using System.Globalization;

namespace KspFlightPlanner.Core.Ksp;

/// <summary>A kerbal aboard a part: their trait (Pilot, Engineer, Scientist, Tourist…) and job on duty ("" when off duty or unknown).</summary>
public sealed record AboardKerbal(string Name, string Trait, string Job = "");

/// <summary>
/// A part with seats aboard a craft or docked stack: its title, the craft of the stack it came with, its seats and who's in
/// them. <see cref="PartId"/> is KSP's persistent id, what the add-on moves a kerbal into.
/// </summary>
public sealed record CrewPart(string PartId, string Title, string Craft, int Seats, bool Command, bool Lab, IReadOnlyList<AboardKerbal> Crew)
{
    public int FreeSeats => Math.Max(0, Seats - Crew.Count);
}

/// <summary>
/// Who sits where aboard a craft (a docked stack counts as one): from the save, or from the game through the add-on
/// (PlannerCrew.Aboard), which is current after a move. docs/KERBIN-RESOURCES.md "Moving crew".
/// </summary>
public static class CrewAboard
{
    /// <summary>
    /// The parts with seats as the save has them, the stack's own craft first. <paramref name="craftOf"/> names the craft
    /// a part (by uid) came with, for a docked stack; without it every part is <paramref name="vessel"/>'s own.
    /// </summary>
    public static IReadOnlyList<CrewPart> FromSave(SavedVessel vessel, PartCatalog catalog, IReadOnlyDictionary<string, string>? traits = null,
        Func<string, string?>? craftOf = null)
    {
        var parts = new List<CrewPart>();
        foreach (var p in vessel.Parts)
        {
            var info = catalog.Part(p.Name);
            var seats = Math.Max(info?.CrewCapacity ?? 0, p.Crew.Count);
            if (seats == 0) continue;
            parts.Add(new CrewPart(p.PersistentId, info?.Title ?? p.Name, craftOf?.Invoke(p.Uid) ?? vessel.Name, seats,
                p.IsCommand && (info?.CrewCapacity ?? 0) > 0, p.ModuleNames.Contains("ModuleScienceLab"),
                p.Crew.Select(k => new AboardKerbal(k, traits?.GetValueOrDefault(k) ?? "")).ToList()));
        }
        return parts.OrderBy(p => p.Craft == vessel.Name ? 0 : 1).ToList();
    }

    /// <summary>
    /// The add-on's Aboard lines (tab-separated: part persistent id, title, craft, seats, flags "command,lab", crew as
    /// "name:trait:job" joined by "; "). Lines it can't read are skipped.
    /// </summary>
    public static IReadOnlyList<CrewPart> Parse(IEnumerable<string> lines)
    {
        var parts = new List<CrewPart>();
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            if (f.Length < 6 || !int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seats)) continue;
            var flags = f[4].Split(',', StringSplitOptions.RemoveEmptyEntries);
            var crew = f[5].Split("; ", StringSplitOptions.RemoveEmptyEntries).Select(k =>
            {
                var bits = k.Split(':', 3);
                return new AboardKerbal(bits[0], bits.Length > 1 ? bits[1] : "", bits.Length > 2 ? bits[2] : "");
            }).ToList();
            parts.Add(new CrewPart(f[0], f[1], f[2], seats, flags.Contains("command"), flags.Contains("lab"), crew));
        }
        return parts;
    }
}
