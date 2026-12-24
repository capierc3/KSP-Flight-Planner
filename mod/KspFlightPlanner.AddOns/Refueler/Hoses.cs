using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KspFlightPlanner.Refueler
{
    /// <summary>
    /// KAS hoses (Kerbal Attachment System): a hose linked in its docking mode makes two vessels one, as docking does, the
    /// part at one end becoming the child of the part at the other. Read by name, so the add-on doesn't need KAS installed.
    /// The planner reads them the same way (DockedCraft in Core). docs/TRAFFIC-CONTROLLER.md, "Fuel transfer and RCS balance".
    /// </summary>
    internal static class Hoses
    {
        private const string Prefix = "KAS";

        /// <summary>What a hose piece is called when KAS has no record of the vessel it came with.</summary>
        internal const string Unnamed = "Hose-linked part";

        /// <summary>A loaded part joined to its parent by a hose.</summary>
        internal static bool Join(Part child, Part parent, out string name, out VesselType type)
        {
            name = null;
            type = VesselType.Unknown;
            if (!Linked(child, parent) && !Linked(parent, child)) return false;
            // The end with the reel keeps both vessels' records: its own (Src) and the other end's (Tgt).
            var info = Info(child, "persistedSrcVesselInfo") ?? Info(parent, "persistedTgtVesselInfo");
            name = info?.name;
            type = info?.vesselType ?? VesselType.Unknown;
            return true;
        }

        private static bool Linked(Part part, Part other)
        {
            foreach (var m in part.Modules)
            {
                if (!m.moduleName.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                var t = m.GetType();
                if (t.GetField("persistedLinkPartId")?.GetValue(m) is uint id && id != 0 && id == other.flightID) return true;
                if (t.GetProperty("otherPeer")?.GetValue(m, null) is PartModule peer && peer != null && peer.part == other) return true;
            }
            return false;
        }

        private static DockedVesselInfo Info(Part part, string field)
        {
            foreach (var m in part.Modules)
                if (m.moduleName.StartsWith(Prefix, StringComparison.Ordinal) && m.GetType().GetField(field)?.GetValue(m) is DockedVesselInfo info && !string.IsNullOrEmpty(info.name))
                    return info;
            return null;
        }

        /// <summary>The same for saved parts.</summary>
        internal static bool Join(ProtoPartSnapshot child, ProtoPartSnapshot parent, out string name, out VesselType type)
        {
            name = null;
            type = VesselType.Unknown;
            if (!Linked(child, parent) && !Linked(parent, child)) return false;
            var info = Info(child, "persistedSrcVesselInfo") ?? Info(parent, "persistedTgtVesselInfo");
            name = info?.GetValue("vesselName");
            type = TypeOf(info?.GetValue("vesselType"));
            return true;
        }

        private static IEnumerable<ConfigNode> Saved(ProtoPartSnapshot pp) =>
            pp.modules.Where(m => m.moduleName.StartsWith(Prefix, StringComparison.Ordinal) && m.moduleValues != null).Select(m => m.moduleValues);

        private static bool Linked(ProtoPartSnapshot part, ProtoPartSnapshot other) =>
            Saved(part).Any(m => uint.TryParse(m.GetValue("persistedLinkPartId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id != 0 && id == other.flightID);

        private static ConfigNode Info(ProtoPartSnapshot part, string node) =>
            Saved(part).Select(m => m.GetNode(node)).FirstOrDefault(n => !string.IsNullOrEmpty(n?.GetValue("vesselName")));

        private static VesselType TypeOf(string text)
        {
            if (string.IsNullOrEmpty(text)) return VesselType.Unknown;
            try { return (VesselType)Enum.Parse(typeof(VesselType), text); }
            catch (ArgumentException) { return VesselType.Unknown; }
        }

        /// <summary>
        /// Hose pieces with a name already in the stack get a number ("Min Base (2)"): marks and pump jobs go by name. In
        /// the order of the joining part's id, so a piece keeps its name loaded or not, and the planner's match.
        /// </summary>
        internal static void NameApart(List<StackPiece> pieces)
        {
            var taken = new HashSet<string>(pieces.Where(p => p.HosePartId == 0).Select(p => p.Name));
            foreach (var piece in pieces.Where(p => p.HosePartId != 0).OrderBy(p => p.HosePartId))
            {
                var name = piece.Name;
                for (var n = 2; !taken.Add(piece.Name); n++) piece.Name = name + " (" + n + ")";
            }
        }
    }
}
