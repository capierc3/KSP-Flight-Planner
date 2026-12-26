using System.Collections.Generic;
using System.Globalization;

namespace KspFlightPlanner.Jobs
{
    /// <summary>
    /// Keeps the game's copy of the planner's Jobs and rules in the save (docs/DISPATCHER.md "The game gets a copy"), so the
    /// rules hold with the planner closed. The planner's database is the original: it sends them again when the stamp differs.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.TRACKSTATION, GameScenes.SPACECENTER)]
    public sealed class JobsScenario : ScenarioModule
    {
        internal static JobsScenario Instance { get; private set; }

        internal JobBook Book = new JobBook();

        public override void OnAwake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public override void OnSave(ConfigNode node)
        {
            node.AddValue("stamp", Book.Stamp);
            foreach (var j in Book.Jobs)
            {
                var n = node.AddNode("JOB");
                n.AddValue("id", j.Id);
                n.AddValue("title", j.Name);
                n.AddValue("action", j.Action);
                n.AddValue("settings", j.Settings);
            }
            foreach (var r in Book.Needs)
            {
                var n = node.AddNode("NEED");
                n.AddValue("id", r.Id);
                n.AddValue("job", r.JobId);
                n.AddValue("count", r.Count.ToString(CultureInfo.InvariantCulture));
                n.AddValue("trait", r.Trait);
                n.AddValue("title", r.Title);
                n.AddValue("place", r.Place);
                n.AddValue("when", r.When);
                n.AddValue("checkedBy", r.CheckedBy);
            }
        }

        public override void OnLoad(ConfigNode node)
        {
            string V(ConfigNode n, string key) => n.GetValue(key) ?? "";
            var lines = new List<string>();
            foreach (var n in node.GetNodes("JOB"))
                lines.Add(string.Join("\t", new[] { "JOB", V(n, "id"), V(n, "title"), V(n, "action"), V(n, "settings") }));
            foreach (var n in node.GetNodes("NEED"))
                lines.Add(string.Join("\t", new[] { "NEED", V(n, "id"), V(n, "job"), V(n, "count"), V(n, "trait"), V(n, "title"), V(n, "place"), V(n, "when"), V(n, "checkedBy") }));
            Book = JobBook.Parse(node.GetValue("stamp"), lines);
            KerbinResources.JobDesk.Forget();
        }
    }
}
