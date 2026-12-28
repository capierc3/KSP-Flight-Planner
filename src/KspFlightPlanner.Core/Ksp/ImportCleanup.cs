namespace KspFlightPlanner.Core.Ksp;

/// <summary>An imported location that could go. <paramref name="Suggested"/>: nothing uses it and nothing of the player's own is in it.</summary>
public sealed record OldImport(CustomLocation Location, string Why, string? Keep, bool Suggested);

/// <summary>
/// Imported locations left over (docs/SAVE-AND-LIVE-GAME.md, "Cleaning up old imports"): the vessel is gone from the save, or
/// another location already follows the same one.
/// </summary>
public static class ImportCleanup
{
    /// <param name="linked">The save's linked locations.</param>
    /// <param name="find">A vessel by save id, docked pieces too; null when it's gone.</param>
    /// <param name="usedBy">What uses a location ("mission Mun III"), or null.</param>
    /// <param name="hasImages">Whether the player added pictures to it.</param>
    public static IReadOnlyList<OldImport> Find(IEnumerable<CustomLocation> linked, Func<string, SavedVessel?> find, Func<CustomLocation, string?> usedBy,
        Func<CustomLocation, bool> hasImages)
    {
        var all = linked.Where(l => l.IsLinked).Select(l => (Location: l, Vessel: find(l.KspVesselId!), Used: usedBy(l), Own: hasImages(l) || HasOwnText(l))).ToList();
        var old = new List<OldImport>();
        foreach (var x in all.Where(x => x.Vessel is null)) Add(x, "Its ship is no longer in the save");
        // One ship, several locations: the one in use stays, else one with the player's own notes, else the newest.
        foreach (var same in all.Where(x => x.Vessel is not null).GroupBy(x => x.Vessel!.Id).Where(g => g.Count() > 1))
            foreach (var x in same.OrderByDescending(x => x.Used is not null).ThenByDescending(x => x.Own).ThenByDescending(x => x.Location.Id).Skip(1))
                Add(x, "Another copy already follows this ship");
        return old.OrderByDescending(o => o.Suggested).ThenBy(o => o.Location.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(o => o.Location.Id).ToList();

        void Add((CustomLocation Location, SavedVessel? Vessel, string? Used, bool Own) x, string why)
        {
            var keep = x.Used is { } used ? "Used by " + used : x.Own ? "Has your own notes or pictures" : null;
            old.Add(new OldImport(x.Location, why, keep, keep is null));
        }
    }

    /// <summary>The description isn't the one the import wrote.</summary>
    private static bool HasOwnText(CustomLocation l) =>
        !string.IsNullOrWhiteSpace(l.Description) && !(l.Description.StartsWith("Imported from the KSP save \"", StringComparison.Ordinal) && l.Description.TrimEnd().EndsWith(").", StringComparison.Ordinal));
}
