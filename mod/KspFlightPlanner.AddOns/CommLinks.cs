using System.Collections.Generic;
using CommNet;

namespace KspFlightPlanner
{
    /// <summary>
    /// Is there a CommNet path between two craft now? Our own search over the links CommNet has already made, in place of
    /// KSP's <c>CommNetwork.FindPath</c>. That one keeps its working state on the nodes themselves (bestLinkNode, pathingID,
    /// shared with KSP's own pathing). Asked about a craft just split off (a probe decoupled from a launcher), whose node
    /// isn't wired in yet, its walk back along bestLinkNode went round in a circle and grew its path list until KSP froze
    /// (dump of 2026-11-20). This only reads the links and touches no node state.
    /// </summary>
    internal static class CommLinks
    {
        /// <summary>
        /// True when a chain of links joins the two nodes, passing only through nodes that can relay (as stock CommNet
        /// paths do). False while the network is being rebuilt: it's asked again a moment later.
        /// </summary>
        internal static bool Path(CommNode from, CommNode to)
        {
            if (from == null || to == null) return false;
            if (from == to) return true;
            var net = CommNetNetwork.Instance?.CommNet;
            if (net == null || net.IsDirty) return false;
            var seen = new HashSet<CommNode> { from };
            var todo = new Queue<CommNode>();
            todo.Enqueue(from);
            while (todo.Count > 0)
            {
                var node = todo.Dequeue();
                foreach (var pair in node)
                {
                    var next = pair.Key;
                    var link = pair.Value;
                    if (next == null || link == null || !seen.Add(next)) continue;
                    if (next == to) return true;
                    // Onward from here only if this node relays (said by the link that reached it).
                    var relays = link.a == next ? link.aCanRelay : link.b == next ? link.bCanRelay : false;
                    if (relays) todo.Enqueue(next);
                }
            }
            return false;
        }
    }
}
