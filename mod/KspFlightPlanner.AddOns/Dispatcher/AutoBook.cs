#nullable disable // also built into the tests, which have nullable on
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KspFlightPlanner.Dispatcher
{
    /// <summary>One step of an automation: a Job, the craft that does it, where, and its settings. docs/DISPATCHER.md.</summary>
    internal sealed class AutoStep
    {
        internal string JobId = "";

        /// <summary>One of the craft's own parts (persistent id): found by it wherever the craft is docked, else by name.</summary>
        internal uint CraftPart;
        internal string CraftName = "";

        /// <summary>The station or base (vessel persistent id), else found by name.</summary>
        internal uint PlaceId;
        internal string PlaceName = "";
        internal string Settings = "";

        internal double Number(string key, double otherwise)
        {
            foreach (var pair in Settings.Split(';'))
            {
                var at = pair.IndexOf('=');
                if (at > 0 && pair.Substring(0, at) == key && double.TryParse(pair.Substring(at + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return x;
            }
            return otherwise;
        }
    }

    internal sealed class AutoEntry
    {
        internal long Id;
        internal string Name = "";
        internal bool Repeats = true, AskBeforeTrips = true;
        internal readonly List<AutoStep> Steps = new List<AutoStep>();
    }

    /// <summary>The game's copy of the planner's automations, from the lines the planner sends (Core <c>AutomationSheet</c>).</summary>
    internal sealed class AutoBook
    {
        internal string Stamp = "";
        internal readonly List<AutoEntry> Automations = new List<AutoEntry>();

        /// <summary>The lines it was read from: kept in the save as they are.</summary>
        internal readonly List<string> Lines = new List<string>();

        /// <summary>Null when a line can't be read (an add-on older than the planner).</summary>
        internal static AutoBook Parse(string stamp, IEnumerable<string> lines)
        {
            var book = new AutoBook { Stamp = stamp ?? "" };
            foreach (var line in lines)
            {
                var f = line.Split('\t');
                if (f[0] == "AUTO" && f.Length >= 5 && long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                    book.Automations.Add(new AutoEntry { Id = id, Name = f[2], Repeats = f[3] == "1", AskBeforeTrips = f[4] == "1" });
                else if (f[0] == "STEP" && f.Length >= 7 && book.Automations.Count > 0)
                {
                    uint.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var part);
                    uint.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var place);
                    book.Automations[book.Automations.Count - 1].Steps.Add(new AutoStep { JobId = f[1], CraftPart = part, CraftName = f[3], PlaceId = place, PlaceName = f[5], Settings = f[6] });
                }
                else return null;
                book.Lines.Add(line);
            }
            return book;
        }

        internal AutoEntry Find(long id) => Automations.FirstOrDefault(a => a.Id == id);
    }
}
