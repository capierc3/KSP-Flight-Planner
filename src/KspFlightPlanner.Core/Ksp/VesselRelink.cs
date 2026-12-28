namespace KspFlightPlanner.Core.Ksp;

/// <summary>
/// A link to a save vessel: what holds it (<paramref name="Key"/>), the name it knows the vessel by, its save id and its root
/// part's uid. <paramref name="ByName"/>: with no root part to go by, the one vessel of that name will do.
/// </summary>
public sealed record ShipLink(long Key, string Name, string VesselId, string? RootUid, bool ByName = true);

/// <summary>
/// Which vessel each linked location or mission vessel follows now. A vessel that docks or undocks can come back under a new save id (KSP
/// gives the piece that comes off a new <c>pid</c>, and so does the add-on's rails undock), so a link whose id has gone
/// from the save is moved to the vessel it became, when that's clear. docs/SAVE-AND-LIVE-GAME.md §5.
/// </summary>
public static class VesselRelink
{
    /// <summary>The vessel each linked location follows, by location id.</summary>
    public static IReadOnlyDictionary<long, SavedVessel> Follow(IEnumerable<CustomLocation> linked, KspSave now, IReadOnlyList<SavedVessel> craft, KspSave? before) =>
        Follow(linked.Where(l => l.KspVesselId is { Length: > 0 }).Select(l => new ShipLink(l.Id, l.Name, l.KspVesselId!, l.KspRootUid)), now, craft, before);

    /// <summary>
    /// The vessel each of <paramref name="linked"/> follows in <paramref name="now"/>, by key. One whose id is
    /// still there keeps it. One whose id has gone moves to, in order: the vessel or docked piece with its root part (as
    /// stored with it, or named by a piece id, or as <paramref name="before"/> had the vessel), else the one vessel in
    /// <paramref name="craft"/> with its name and type that no other location follows (and, when it vanished since
    /// <paramref name="before"/>, that is new since then). A root part is certain, so every location with it follows the
    /// vessel (one imported twice, say); two that only share a name both stay lost.
    /// Links not in the result can't be found.
    /// </summary>
    /// <param name="now">The save as read now.</param>
    /// <param name="craft">Its vessels with docked craft split out (<see cref="DockedCraft.WithDockedCraft"/>).</param>
    /// <param name="before">The previous reading of the save, if any: what the lost vessel was.</param>
    public static IReadOnlyDictionary<long, SavedVessel> Follow(IEnumerable<ShipLink> linked, KspSave now,
        IReadOnlyList<SavedVessel> craft, KspSave? before)
    {
        var byId = craft.Where(v => v.Id.Length > 0).GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.First());
        var result = new Dictionary<long, SavedVessel>();
        var lost = new List<ShipLink>();
        foreach (var link in linked)
        {
            var id = link.VesselId;
            if (byId.TryGetValue(id, out var vessel) || (vessel = now.FindVessel(id)) is not null && vessel.Id == id)
                result[link.Key] = vessel;
            else
                lost.Add(link);
        }
        if (lost.Count == 0) return result;

        // By root part first: a name only counts for a vessel nothing is sure of.
        foreach (var link in lost.ToList())
            if (ByRoot(link, now, before) is { } same)
            {
                result[link.Key] = same;
                lost.Remove(link);
            }

        var taken = result.Values.Select(v => v.Id).ToHashSet();
        var beforeIds = before is null ? null : AllIds(before);
        var found = lost.Where(l => l.ByName).Select(l => (Link: l, Vessel: ByName(l, craft, before, beforeIds, taken)))
            .Where(p => p.Vessel is not null).ToList();
        foreach (var group in found.GroupBy(p => p.Vessel!.Id).Where(g => g.Count() == 1))
            result[group.Single().Link.Key] = group.Single().Vessel!;
        return result;
    }

    private static SavedVessel? ByRoot(ShipLink link, KspSave now, KspSave? before)
    {
        var id = link.VesselId;
        if (link.RootUid is { Length: > 0 } stored && WithRoot(now, stored) is { } known) return known;
        // A docked piece's id carries its root part: FindVessel follows that part off the stack, or onto another.
        if (id.Contains('#') && now.FindVessel(id) is { } piece) return piece;
        // A whole vessel: its root part, as the last reading had it, is in the craft it became.
        return before?.FindVessel(id) is { } old && RootUid(old) is { } rootUid ? WithRoot(now, rootUid) : null;
    }

    /// <summary>The one unfollowed craft with its name and type (new since the last reading, when that had it).</summary>
    private static SavedVessel? ByName(ShipLink link, IReadOnlyList<SavedVessel> craft, KspSave? before,
        HashSet<string>? beforeIds, HashSet<string> taken)
    {
        var old = before?.FindVessel(link.VesselId);
        var name = old?.Name ?? link.Name;
        var matches = craft.Where(v => v.Name == name && (old is null || v.Type == old.Type) && !taken.Contains(v.Id)
                                       && (old is null || beforeIds?.Contains(v.Id) != true))
            .Take(2).ToList();
        return matches is [var only] ? only : null;
    }

    /// <summary>The vessel whose root part has this uid, else the docked piece rooted at it. Part uids are unique in a save.</summary>
    private static SavedVessel? WithRoot(KspSave save, string rootUid) =>
        save.Vessels.FirstOrDefault(v => RootUid(v) == rootUid)
        ?? save.Vessels.SelectMany(DockedCraft.Pieces).FirstOrDefault(p => p.Craft.Id.EndsWith("#" + rootUid, StringComparison.Ordinal))?.Craft;

    /// <summary>The uid of the vessel's root part; null when the save has no parts for it.</summary>
    public static string? RootUid(SavedVessel vessel) =>
        vessel.RootIndex >= 0 && vessel.RootIndex < vessel.Parts.Count && vessel.Parts[vessel.RootIndex].Uid is { Length: > 0 } uid ? uid : null;

    /// <summary>Every id in the save: its vessels and every docked piece, craft or not.</summary>
    private static HashSet<string> AllIds(KspSave save) =>
        save.Vessels.Select(v => v.Id).Concat(save.Vessels.SelectMany(DockedCraft.Pieces).Select(p => p.Craft.Id)).ToHashSet();
}
