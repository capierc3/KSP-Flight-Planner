using System;
using System.Collections.Generic;
using System.Linq;
using KRPC.Service;
using KRPC.Service.Attributes;

namespace KspFlightPlanner.Jobs
{
    /// <summary>
    /// kRPC service "PlannerJobs": the planner's Jobs and rules, sent to the game, and whether a Job may be done now
    /// (docs/DISPATCHER.md).
    /// </summary>
    [KRPCService(Name = "PlannerJobs", GameScene = GameScene.All)]
    public static class JobsService
    {
        /// <summary>The stamp of the copy the game has: "" for none yet, "-" in a scene the add-on doesn't run in.</summary>
        [KRPCProcedure]
        public static string Stamp() => JobsScenario.Instance == null ? "-" : JobsScenario.Instance.Book.Stamp;

        /// <summary>
        /// Replaces the game's Jobs and rules with these: lines as Core's JobSheet writes them, and their stamp. Returns how
        /// many Jobs it has now.
        /// </summary>
        [KRPCProcedure]
        public static int SetJobs(string stamp, IList<string> lines)
        {
            var scenario = JobsScenario.Instance ?? throw new InvalidOperationException("The add-on isn't running in this scene.");
            var book = JobBook.Parse(stamp, lines);
            if (book.Jobs.Count + book.Needs.Count != lines.Count) throw new ArgumentException("The add-on couldn't read the Jobs: install the add-on that came with this planner.");
            scenario.Book = book;
            KerbinResources.JobDesk.Forget();
            return book.Jobs.Count;
        }

        /// <summary>
        /// Why a Job can't be started now by the rules of Kerbal Resources, or "": at the vessel with this save id, with the
        /// craft of this name.
        /// </summary>
        [KRPCProcedure]
        public static string WhyNot(string jobId, string vesselId, string craft)
        {
            Guid id;
            try { id = new Guid(vesselId ?? ""); }
            catch (FormatException) { throw new ArgumentException("\"" + vesselId + "\" isn't a vessel id."); }
            var place = FlightGlobals.Vessels?.FirstOrDefault(v => v != null && v.id == id)?.persistentId
                        ?? HighLogic.CurrentGame?.flightState?.protoVessels?.FirstOrDefault(p => p != null && p.vesselID == id)?.persistentId
                        ?? throw new ArgumentException("That vessel isn't in the game.");
            return KerbinResources.JobDesk.WhyNot(jobId, place, craft, true) ?? "";
        }
    }
}
