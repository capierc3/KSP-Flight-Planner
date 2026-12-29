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

        /// <summary>When it's done: "" always, "if" when <see cref="IfKind"/> holds, "same" when the If above it did, "else" when it didn't.</summary>
        internal string When = "", IfKind = "";
        internal double IfValue;

        /// <summary>More that the If holds by: any one of them will do.</summary>
        internal readonly List<KeyValuePair<string, double>> Ors = new List<KeyValuePair<string, double>>();

        /// <summary>The If looks at this, in its first test or one after an "or".</summary>
        internal bool Asks(string kind) => IfKind == kind || Ors.Any(o => o.Key == kind);

        /// <summary>A setting's text; "" when it isn't set.</summary>
        internal string Text(string key)
        {
            foreach (var pair in Settings.Split(';'))
            {
                var at = pair.IndexOf('=');
                if (at > 0 && pair.Substring(0, at) == key) return pair.Substring(at + 1);
            }
            return "";
        }

        internal double Number(string key, double otherwise) =>
            double.TryParse(Text(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : otherwise;

        /// <summary>"if=dv-under:500", "same", "else" or "", as the planner writes it.</summary>
        internal void ReadWhen(string text)
        {
            When = text;
            if (!text.StartsWith("if=", System.StringComparison.Ordinal)) return;
            When = "if";
            var test = ReadTest(text.Substring(3));
            IfKind = test.Key;
            IfValue = test.Value;
        }

        /// <summary>"dv-under:500".</summary>
        internal static KeyValuePair<string, double> ReadTest(string text)
        {
            var at = text.LastIndexOf(':');
            double value = 0;
            if (at > 0) double.TryParse(text.Substring(at + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            return new KeyValuePair<string, double>(at > 0 ? text.Substring(0, at) : text, value);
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
        /// <summary>The parts (persistent ids) of every ship that are cargo tanks: fuel it carries, not its own. docs/VESSELS.md "Cargo tanks".</summary>
        internal readonly HashSet<uint> CargoTanks = new HashSet<uint>();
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
                    var step = new AutoStep { JobId = f[1], CraftPart = part, CraftName = f[3], PlaceId = place, PlaceName = f[5], Settings = f[6] };
                    if (f.Length > 7) step.ReadWhen(f[7]);
                    book.Automations[book.Automations.Count - 1].Steps.Add(step);
                }
                else if (f[0] == "OR" && f.Length >= 2 && book.Automations.LastOrDefault()?.Steps.LastOrDefault() is AutoStep last)
                    last.Ors.Add(AutoStep.ReadTest(f[1]));
                else if (f[0] == "CARGO" && f.Length >= 2)
                {
                    foreach (var tank in f[1].Split(','))
                        if (uint.TryParse(tank, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cargo)) book.CargoTanks.Add(cargo);
                }
                else return null;
                book.Lines.Add(line);
            }
            return book;
        }

        internal AutoEntry Find(long id) => Automations.FirstOrDefault(a => a.Id == id);
    }
}
