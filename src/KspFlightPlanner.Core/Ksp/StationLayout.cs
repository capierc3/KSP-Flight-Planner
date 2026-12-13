namespace KspFlightPlanner.Core.Ksp;

/// <summary>One docking port on a docked stack, and what's on it.</summary>
/// <param name="Piece">The vessel of the stack the port belongs to: the station's own name for its core, else the docked vessel's.</param>
/// <param name="PartName">The port part (its catalog name).</param>
/// <param name="Size">Junior, Standard or Senior, from the part.</param>
/// <param name="State">What KSP's port module says: "Ready", "Docked (docker)", "PreAttached"…</param>
/// <param name="DockedPiece">For a docked port, the vessel on its other side; null otherwise.</param>
/// <param name="Access">Which route craft the add-on lets dock there (Any, CrewSupplies, Tankers, Closed); null without it.</param>
public sealed record StationPort(string Piece, string PartName, string PartUid, string Size, string State, string? DockedPiece, string? Access)
{
    /// <summary>The port's number on the stack: counted once over every port, core first, then each docked vessel in turn.</summary>
    public int Number { get; init; }

    /// <summary>The port part's persistent id, for the add-on's calls.</summary>
    public string PartPersistentId { get; init; } = "";

    /// <summary>Its runway-style name on the station ("09", "27L", "TOP"); empty for ports that aren't open (see <see cref="StationLayout.Open"/>).</summary>
    public string Name { get; init; } = "";

    /// <summary>The name the game has for the port now (from the save); the planner sends <see cref="Name"/> when they differ.</summary>
    public string GameName { get; init; } = "";

    /// <summary>Which way the port faces, in the stack's own axes (unit vector; a port faces along its part's +Y).</summary>
    public System.Numerics.Vector3 Facing { get; init; }

    /// <summary>Where the port sits, from the stack's root part (m).</summary>
    public System.Numerics.Vector3 Position { get; init; }

    /// <summary>Which way the port faces on the station: "Top", "Bottom", or a side's compass heading like "090°" (see <see cref="StationLayout.Heading"/>).</summary>
    public string Heading { get; init; } = "";

    public bool IsDocked => DockedPiece is not null;

    /// <summary>Joined in the editor (a port built in between two parts), not by docking.</summary>
    public bool IsBuiltIn => State == "PreAttached";

    public bool IsFree => !IsDocked && !IsBuiltIn && State is "Ready" or "Disengage" or "Acquire" or "";
}

/// <summary>One vessel in a docked stack: the station's core, a module (part of the station), or a craft of its own.</summary>
/// <param name="IsCore">The piece the stack is named for (it holds the root part).</param>
/// <param name="IsCraft">Counted as a craft of its own (by the player's say, else the rule), not part of the station.</param>
public sealed record StationPiece(string Name, string Type, bool IsCore, bool IsCraft, SavedVessel Craft, DockedPiece? Docked);

/// <summary>
/// A docked stack laid out piece by piece and port by port, from the save alone: which vessel each docking port belongs to
/// and what's docked on it, and which pieces are station modules and which are craft parked there. docs/VESSELS.md,
/// "Stations".
/// </summary>
public static class StationLayout
{
    /// <summary>The core first, then each docked vessel in part order. <paramref name="choice"/> is the player's say by name (true: a craft).</summary>
    public static IReadOnlyList<StationPiece> Pieces(SavedVessel stack, Func<string, bool?>? choice = null)
    {
        var docked = DockedCraft.Pieces(stack);
        var inPieces = docked.SelectMany(p => p.Craft.Parts.Select(x => x.Uid)).ToHashSet();
        var core = stack with { Parts = stack.Parts.Where(p => !inPieces.Contains(p.Uid)).ToList(), DockedNames = new HashSet<string>() };
        return
        [
            new StationPiece(stack.Name, stack.Type, true, false, core, null),
            .. docked.Select(p => new StationPiece(p.Name, p.Type, false, p.IsCraft(choice?.Invoke(p.Name)), p.Craft, p)),
        ];
    }

    /// <summary>Every docking port in the stack, grouped by the piece it belongs to (core first), in part order within each.</summary>
    public static IReadOnlyList<StationPort> Ports(SavedVessel stack, Func<string, bool?>? choice = null)
    {
        var pieceOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var piece in Pieces(stack))
            foreach (var part in piece.Craft.Parts)
                pieceOf[part.Uid] = piece.Name;

        var ports = new List<StationPort>();
        foreach (var part in stack.Parts)
            foreach (var port in part.DockingPorts)
            {
                var other = port.IsDocked && pieceOf.TryGetValue(port.DockedToUid, out var o) ? o : null;
                // Docked to a part of its own piece is a port joined in the editor, whatever the state says.
                var piece = pieceOf.GetValueOrDefault(part.Uid, stack.Name);
                if (other == piece) other = null;
                ports.Add(new StationPort(piece, part.Name, part.Uid, SizeOf(part.Name), port.State, other, part.TrafficAccess)
                {
                    PartPersistentId = part.PersistentId,
                    Heading = Heading(part.Rotation),
                    Facing = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY, part.Rotation),
                    Position = part.Position,
                    GameName = part.TrafficPortName,
                });
            }
        var order = Pieces(stack).Select(p => p.Name).ToList();
        var numbered = ports.OrderBy(p => order.IndexOf(p.Piece)).Select((p, i) => p with { Number = i + 1 }).ToList();
        var names = RunwayNames(Open(numbered, Pieces(stack, choice)));
        return numbered.Select(p => names.TryGetValue(p.Number, out var n) ? p with { Name = n } : p).ToList();
    }

    /// <summary>
    /// A docking port's size by its part: Junior (0.625 m), Senior (2.5 m) or Standard (1.25 m, and anything else). Stock
    /// names: dockingPort3 is the Junior, dockingPortLarge the Senior; Making History's are size-named.
    /// </summary>
    public static string SizeOf(string partName)
    {
        var name = partName.ToLowerInvariant();
        if (name is "dockingport3" || name.Contains("size0") || name.Contains("junior")) return "Junior";
        if (name is "dockingportlarge" || name.Contains("size2") || name.Contains("size3") || name.Contains("senior")) return "Senior";
        return "Standard";
    }

    /// <summary>
    /// The station itself: the stack with only its core's and modules' parts, the craft parked there left out, for its mass,
    /// fuel, engines and Δv. The parts keep their stack order; parents across a left-out craft point at themselves.
    /// </summary>
    /// <summary>
    /// The station's open ports: on the core or a module, and free or holding a craft. Ports joining a module to the
    /// station, ports built in, and ports on craft are left out.
    /// </summary>
    public static IReadOnlyList<StationPort> Open(IReadOnlyList<StationPort> ports, IReadOnlyList<StationPiece> pieces)
    {
        var station = pieces.Where(p => !p.IsCraft).Select(p => p.Name).ToHashSet();
        var craft = pieces.Where(p => p.IsCraft).Select(p => p.Name).ToHashSet();
        return ports.Where(p => station.Contains(p.Piece) && (p.IsFree || p.DockedPiece is { } d && craft.Contains(d))).ToList();
    }

    /// <summary>
    /// Runway-style names for open ports (docs/VESSELS.md "Station ports"): a side port is its heading in tens of degrees
    /// ("09" for 090°, "36" for 000°), an end port "TOP" or "BTM". Ports sharing a name get letters like parallel runways,
    /// left to right as a pilot coming in to them sees it (looking at the station, its top up; for end ports the 000° side
    /// up): two get L and R, three L, C and R, more A, B, C… Level with each other, the higher one comes first.
    /// </summary>
    public static IReadOnlyDictionary<int, string> RunwayNames(IReadOnlyList<StationPort> open)
    {
        static string Base(StationPort p) => p.Heading switch
        {
            "Top" => "TOP",
            "Bottom" => "BTM",
            var h when h.Length == 4 && int.TryParse(h[..3], out var d) => ((int)Math.Round(d / 10.0) is var n && (n == 0 || n == 36) ? 36 : n).ToString("00"),
            _ => "?",
        };
        var names = new Dictionary<int, string>();
        foreach (var group in open.GroupBy(Base))
        {
            var list = group.ToList();
            if (list.Count == 1)
            {
                names[list[0].Number] = group.Key;
                continue;
            }
            var look = -System.Numerics.Vector3.Normalize(list[0].Facing);
            var up = Math.Abs(look.Y) > 0.7f ? -System.Numerics.Vector3.UnitZ : System.Numerics.Vector3.UnitY;
            var right = System.Numerics.Vector3.Cross(up, look); // KSP's axes are left-handed: up × forward points right
            var ordered = list.OrderBy(p => Math.Round(System.Numerics.Vector3.Dot(p.Position, right) * 2))
                .ThenByDescending(p => System.Numerics.Vector3.Dot(p.Position, up)).ThenBy(p => p.Number).ToList();
            var letters = ordered.Count switch { 2 => new[] { "L", "R" }, 3 => ["L", "C", "R"], _ => ordered.Select((_, i) => ((char)('A' + i)).ToString()).ToArray() };
            for (var i = 0; i < ordered.Count; i++) names[ordered[i].Number] = group.Key + letters[i];
        }
        return names;
    }

    /// <summary>
    /// Which way a port faces, in the stack's own axes: its root part's, the first part the core was built from, which
    /// "Control from here" doesn't move (a port faces along its part's +Y). Within 45° of
    /// the station's long axis: "Top" (+Y) or "Bottom" (−Y). Otherwise a side, by compass heading like a runway, looking
    /// down from the top: 000° is the root part's −Z, 090° its +X (to the right), 180° and 270° the other two; to the
    /// nearest degree, written "090°".
    /// docs/VESSELS.md "Station ports".
    /// </summary>
    public static string Heading(System.Numerics.Quaternion rotation)
    {
        var f = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY, rotation);
        if (f.Y >= 0.7071f) return "Top";
        if (f.Y <= -0.7071f) return "Bottom";
        var degrees = ((int)Math.Round(Math.Atan2(f.X, -f.Z) * 180 / Math.PI) % 360 + 360) % 360;
        return $"{degrees:000}°";
    }

    public static SavedVessel StationOnly(SavedVessel stack, Func<string, bool?>? choice = null)
    {
        var keep = Pieces(stack, choice).Where(p => !p.IsCraft).SelectMany(p => p.Craft.Parts.Select(x => x.Uid)).ToHashSet();
        var parts = stack.Parts.Select((p, i) => (p, i)).Where(x => keep.Contains(x.p.Uid)).ToList();
        var renumber = parts.Select((x, n) => (x.i, n)).ToDictionary(x => x.i, x => x.n);
        return stack with
        {
            Parts = parts.Select((x, n) => x.p with { ParentIndex = renumber.TryGetValue(x.p.ParentIndex, out var parent) ? parent : n }).ToList(),
            RootIndex = renumber.GetValueOrDefault(stack.RootIndex),
        };
    }

    /// <summary>A stack worth a station section: a station or base, or anything with vessels docked to it.</summary>
    public static bool IsStationLike(SavedVessel vessel) =>
        vessel.DockedInId is null && (vessel.Type is "Station" or "Base" || vessel.Parts.Any(p => p.DockingPorts.Any(d => d.IsDocked)));
}
