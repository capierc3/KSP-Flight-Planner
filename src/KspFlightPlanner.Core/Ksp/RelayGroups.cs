namespace KspFlightPlanner.Core.Ksp;

/// <summary>
/// Relays flying together in the fleet list: the members, and the relay group (docs/RELAY-KEEPING.md) they're stored as, if
/// any. <paramref name="StoredId"/> null means they're only grouped because their orbits match, and have no name yet.
/// </summary>
public sealed record FleetRelayGroup(long? StoredId, string? Name, IReadOnlyList<SavedVessel> Members);

/// <summary>One relay's place in its group: how far round the orbit it is from the first, and the gap to the next one.</summary>
public sealed record RelaySpacing(SavedVessel Vessel, double AngleDeg, double GapToNextDeg);

/// <summary>Where a relay group stands: done, being worked on by Traffic Control, or needing the player.</summary>
public enum RelayGroupState { Completed, InProgress, NeedsAttention }

/// <summary>A relay group's state, why, and each member's drift against the group (degrees a Kerbin day; + gaining).</summary>
public sealed record RelayGroupStatus(RelayGroupState State, string Reason, IReadOnlyDictionary<string, double> DriftDegPerDay, RelaySpacingJob? Job)
{
    public string Label => State switch
    {
        RelayGroupState.Completed => "Completed",
        RelayGroupState.InProgress => "In progress",
        _ => "Needs attention",
    };
}

/// <summary>
/// Groups the relays in the fleet list (docs/VESSELS.md "Relay groups"). A relay group the player made (in the Relay groups
/// pane, or by naming one here) keeps exactly its members. Relays in no group are put together when they fly the same orbit
/// round the same body, by the Relay groups pane's own limits (<see cref="RelayRing"/>).
/// </summary>
public static class RelayGroups
{
    /// <summary>Eccentricities within this of each other (the ring itself only needs the size and plane to match).</summary>
    public const double EccentricityTolerance = 0.05;

    /// <summary>Same body, semi-major axes within 2%, the same plane, and about the same shape.</summary>
    public static bool SameOrbit(SavedOrbit a, SavedOrbit b) =>
        a.IsClosed && b.IsClosed && a.BodyName == b.BodyName
        && Math.Abs(a.SemiMajorAxisM - b.SemiMajorAxisM) <= RelayRing.SmaTolerance * Math.Min(a.SemiMajorAxisM, b.SemiMajorAxisM)
        && Math.Abs(a.Eccentricity - b.Eccentricity) <= EccentricityTolerance
        && RelayRing.SamePlane(a.ToElements(), b.ToElements());

    /// <summary>
    /// The groups among <paramref name="relays"/>: each stored group with a member here, and each set of two or more
    /// ungrouped relays sharing an orbit. Members in name order, groups by their first member's name.
    /// <paramref name="storedOf"/> gives the stored group a relay is in (its id and name), or null.
    /// </summary>
    public static IReadOnlyList<FleetRelayGroup> Find(IReadOnlyList<SavedVessel> relays, Func<SavedVessel, (long Id, string Name)?> storedOf)
    {
        var stored = relays.Select(storedOf).ToArray();
        var parent = Enumerable.Range(0, relays.Count).ToArray();
        int Root(int i) => parent[i] == i ? i : parent[i] = Root(parent[i]);
        for (var i = 0; i < relays.Count; i++)
            for (var j = i + 1; j < relays.Count; j++)
            {
                var linked = stored[i] is { } a ? stored[j] is { } b && a.Id == b.Id
                    : stored[j] is null && relays[i].Orbit is { } oi && relays[j].Orbit is { } oj && SameOrbit(oi, oj);
                if (linked) parent[Root(i)] = Root(j);
            }
        return Enumerable.Range(0, relays.Count).GroupBy(Root)
            .Where(g => stored[g.Key] is not null || g.Count() > 1)
            .Select(g => new FleetRelayGroup(stored[g.Key]?.Id, stored[g.Key]?.Name,
                g.Select(i => relays[i]).OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList()))
            .OrderBy(g => g.Members[0].Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Slower drift than this (degrees a Kerbin day) counts as stable: under 4° in a Kerbin year.</summary>
    public const double StableDriftDegPerDay = 0.01;

    /// <summary>A gap this far from an even share counts as uneven.</summary>
    public const double EvenToleranceDeg = 5;

    /// <summary>
    /// How fast each member gains on the group (degrees a day, + gaining), from its period against the group's average:
    /// 360° × (T̄ − T) / (T̄ · T) a second (MATH.md §12.2). Keyed by save id; members without a closed orbit are left out.
    /// </summary>
    public static IReadOnlyDictionary<string, double> Drift(IReadOnlyList<SavedVessel> members, double parentMu, double daySeconds)
    {
        var periods = members.Where(v => v.Orbit is { IsClosed: true })
            .ToDictionary(v => v.Id, v => 2 * Math.PI * Math.Sqrt(Math.Pow(v.Orbit!.SemiMajorAxisM, 3) / parentMu));
        if (periods.Count == 0) return new Dictionary<string, double>();
        var mean = periods.Values.Average();
        return periods.ToDictionary(p => p.Key, p => 360 * (mean - p.Value) / (mean * p.Value) * daySeconds);
    }

    /// <summary>
    /// Where a group stands (docs/VESSELS.md "Relay groups"). A Traffic Control spacing job for it says: being spaced is in
    /// progress, all locked is completed (unless its relays have changed since), anything else needs attention. Without a
    /// job, a group that's stable and evenly spread is taken as completed, and one that drifts or is bunched needs attention.
    /// </summary>
    /// <param name="jobs">The spacing jobs in the save (or read live); the group's is found by its stored id, else by sharing a relay.</param>
    public static RelayGroupStatus Status(FleetRelayGroup group, IReadOnlyList<RelaySpacingJob> jobs, double ut, double parentMu, double daySeconds)
    {
        var drift = Drift(group.Members, parentMu, daySeconds);
        var ids = group.Members.Select(v => v.PersistentId).Where(p => p.Length > 0).ToHashSet();
        var job = (group.StoredId is { } id ? jobs.FirstOrDefault(j => j.Id == RelaySpacingJob.IdFor(id)) : null)
            ?? jobs.FirstOrDefault(j => j.Members.Any(m => ids.Contains(m.VesselId)));
        if (job is not null)
        {
            var who = job.Controller.Length > 0 ? job.Controller : "Traffic Control";
            var locked = job.Members.Count(m => m.State == "Locked");
            var jobIds = job.Members.Select(m => m.VesselId).ToHashSet();
            var changed = !jobIds.SetEquals(ids);
            switch (job.State)
            {
                case "spacing":
                    return new(RelayGroupState.InProgress, $"Being spaced by {who}: {locked} of {job.Members.Count} locked.", drift, job);
                case "locked" when !changed:
                    return new(RelayGroupState.Completed, $"Spaced and locked by {who}: they keep their spacing.", drift, job);
                case "locked":
                    return new(RelayGroupState.NeedsAttention, "Its relays have changed since it was spaced: space it again.", drift, job);
                default:
                    var off = job.Members.Where(m => m.State is not "Locked").Select(m => $"{m.Name} {m.State.ToLowerInvariant()}");
                    return new(RelayGroupState.NeedsAttention, $"Needs spacing again ({string.Join(", ", off)}).", drift, job);
            }
        }
        var worst = drift.Count > 0 ? drift.MaxBy(d => Math.Abs(d.Value)) : default;
        if (drift.Count > 1 && Math.Abs(worst.Value) > StableDriftDegPerDay)
        {
            var name = group.Members.First(v => v.Id == worst.Key).Name;
            return new(RelayGroupState.NeedsAttention, $"Drifting: {name} {(worst.Value > 0 ? "gains" : "loses")} {Math.Abs(worst.Value):0.###}° a day against the group.", drift, null);
        }
        var spacing = Spacing(group.Members, ut, parentMu);
        if (spacing.Count > 1 && spacing.Max(s => Math.Abs(s.GapToNextDeg - 360.0 / spacing.Count)) > EvenToleranceDeg)
            return new(RelayGroupState.NeedsAttention, $"Stable, but not evenly spread (biggest gap {spacing.Max(s => s.GapToNextDeg):0}°).", drift, null);
        return new(RelayGroupState.Completed, "Stable and evenly spread. No Traffic Control record, so it's taken as done.", drift, null);
    }

    /// <summary>
    /// A name for a group without one: what its members' names start with ("MinLink A", "MinLink B" → "MinLink"), or null
    /// if they share less than three letters.
    /// </summary>
    public static string? SuggestedName(IReadOnlyList<SavedVessel> members)
    {
        if (members.Count == 0) return null;
        var prefix = members[0].Name;
        foreach (var v in members.Skip(1))
        {
            var n = 0;
            while (n < prefix.Length && n < v.Name.Length && char.ToUpperInvariant(prefix[n]) == char.ToUpperInvariant(v.Name[n])) n++;
            prefix = prefix[..n];
        }
        // "Relay 1", "Relay 2" share "Relay " (fine); "MinLink A1", "MinLink A2" share "MinLink A" (cut back to the word).
        if (members.Any(v => v.Name.Length > prefix.Length && char.IsLetterOrDigit(v.Name[prefix.Length]))
            && prefix.LastIndexOfAny([' ', '-', '_']) is var cut and > 0)
            prefix = prefix[..cut];
        prefix = prefix.TrimEnd(' ', '-', '_', '·', '.');
        return prefix.Length >= 3 ? prefix : null;
    }

    /// <summary>
    /// Where each member is round the orbit at <paramref name="ut"/>: the angle from the first member, measured the way they
    /// fly (in the first member's orbit plane), in order round the orbit, with the gap to the next. docs/MATH.md §12.1.
    /// Members without a closed orbit are left out.
    /// </summary>
    public static IReadOnlyList<RelaySpacing> Spacing(IReadOnlyList<SavedVessel> members, double ut, double parentMu)
    {
        var states = members.Where(v => v.Orbit is { IsClosed: true })
            .Select(v => (Vessel: v, State: Kepler.StateAt(v.Orbit!.ToElements(), parentMu, ut))).ToList();
        if (states.Count == 0) return [];
        var reference = states[0].State;
        var normal = Vector3d.Cross(reference.Position, reference.Velocity).Normalized;
        var angles = states.Select(s => (s.Vessel, Angle: Ahead(reference.Position, s.State.Position, normal)))
            .OrderBy(s => s.Angle).ToList();
        return angles.Select((s, i) => new RelaySpacing(s.Vessel, s.Angle,
            i + 1 < angles.Count ? angles[i + 1].Angle - s.Angle : 360 - s.Angle + angles[0].Angle)).ToList();
    }

    /// <summary>The angle from <paramref name="from"/> to <paramref name="to"/>, 0–360°, turning the way <paramref name="normal"/> says.</summary>
    private static double Ahead(Vector3d from, Vector3d to, Vector3d normal)
    {
        var deg = Math.Atan2(Vector3d.Dot(normal, Vector3d.Cross(from, to)), Vector3d.Dot(from, to)) * 180 / Math.PI;
        return deg < 0 ? deg + 360 : deg;
    }
}
