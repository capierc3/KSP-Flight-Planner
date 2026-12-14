using System.Collections.Generic;
using System.Globalization;

namespace KspFlightPlanner.KerbinResources
{
    /// <summary>
    /// One shift of a post's schedule: on Kerbin day <see cref="Day"/> (counted from game time 0), from <see cref="StartHour"/>
    /// hours into it, <see cref="Kerbal"/> works <see cref="Job"/> at the post for one shift; a shift can run on into the next
    /// day (docs/KERBIN-RESOURCES.md "The manager's window").
    /// </summary>
    internal sealed class RotaSlot
    {
        public uint PostId;          // the post's craft (persistent id), 0 at KSC
        public string PostName = "";
        public string Job = "";
        public long Day;
        public double StartHour;
        public string Kerbal = "";
    }

    /// <summary>
    /// Duty schedules, planned in the planner and kept in the save. For now they're the plan only: the hand-overs (off duty,
    /// seat swap, on duty) are carried out in a later step.
    /// </summary>
    internal sealed class ShiftRotas
    {
        private readonly List<RotaSlot> _slots = new List<RotaSlot>();

        internal IReadOnlyList<RotaSlot> Slots => _slots;

        /// <summary>Replaces a post's schedule (found by id, or by name at KSC).</summary>
        internal void SetPost(uint postId, string postName, IEnumerable<RotaSlot> slots)
        {
            _slots.RemoveAll(s => postId != 0 ? s.PostId == postId : s.PostId == 0 && s.PostName == postName);
            foreach (var s in slots)
            {
                s.PostId = postId;
                s.PostName = postName ?? "";
                if (s.Kerbal.Length > 0 && s.Job.Length > 0) _slots.Add(s);
            }
        }

        internal void Renumber(uint from, uint to)
        {
            foreach (var s in _slots) if (s.PostId == from) s.PostId = to;
        }

        internal void RenameKerbal(string from, string to)
        {
            foreach (var s in _slots) if (s.Kerbal == from) s.Kerbal = to;
        }

        internal void Save(ConfigNode node)
        {
            foreach (var s in _slots)
            {
                var n = node.AddNode("DAY");
                n.AddValue("post", s.PostId);
                n.AddValue("postName", s.PostName);
                n.AddValue("job", s.Job);
                n.AddValue("day", s.Day);
                n.AddValue("start", s.StartHour.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("kerbal", s.Kerbal);
            }
        }

        internal void Load(ConfigNode node)
        {
            _slots.Clear();
            if (node == null) return;
            foreach (var n in node.GetNodes("DAY"))
            {
                uint.TryParse(n.GetValue("post"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var post);
                long.TryParse(n.GetValue("day"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var day);
                double.TryParse(n.GetValue("start"), NumberStyles.Float, CultureInfo.InvariantCulture, out var start);
                var s = new RotaSlot { PostId = post, PostName = n.GetValue("postName") ?? "", Job = n.GetValue("job") ?? "", Day = day, StartHour = start, Kerbal = n.GetValue("kerbal") ?? "" };
                if (s.Kerbal.Length > 0 && s.Job.Length > 0) _slots.Add(s);
            }
        }
    }
}
