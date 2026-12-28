using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KRPC.Service;
using KRPC.Service.Attributes;
using KspFlightPlanner.Traffic;
using UnityEngine;

namespace KspFlightPlanner.Dispatcher
{
    /// <summary>
    /// kRPC service "PlannerDispatcher": the planner's automations, sent to the game; how each is going; its buttons; and the
    /// trips the planner is asked to plan (docs/DISPATCHER.md). Automations are named by their id in the planner, as text.
    /// </summary>
    [KRPCService(Name = "PlannerDispatcher", GameScene = GameScene.All)]
    public static class DispatcherService
    {
        private const string Tab = "\t";

        private static string Known(double x) => double.IsNaN(x) || double.IsInfinity(x) ? "" : R(x);

        private static string R(double x) => x.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>The stamp of the automations the game has: "" for none yet, "-" in a scene the add-on doesn't run in.</summary>
        [KRPCProcedure]
        public static string Stamp() => DispatcherScenario.Instance == null ? "-" : DispatcherScenario.Instance.Book.Stamp;

        /// <summary>Replaces the game's automations with these: lines as Core's AutomationSheet writes them, and their stamp. Returns how many it has now.</summary>
        [KRPCProcedure]
        public static int SetAutomations(string stamp, IList<string> lines)
        {
            var book = AutoBook.Parse(stamp, lines) ?? throw new ArgumentException("The add-on couldn't read the automations: install the add-on that came with this planner.");
            Require().Take(book);
            return book.Automations.Count;
        }

        /// <summary>
        /// How each automation is going, tab-separated: RUN, id, running (1/0), pausing after this step (1/0), step (from 0),
        /// game time it began, trips done, state (RunLogic's StepState), what it's doing; then its alerts: ALERT, id, key,
        /// level, since (game time), what's wrong, what fixes it. While it runs, TIME lines too: id, step (from 0), when it
        /// should begin and be over (game time), how long it takes from now or then (s), each empty when it can't be said, and what that goes by.
        /// </summary>
        [KRPCProcedure]
        public static IList<string> Status()
        {
            var list = new List<string>();
            var scenario = DispatcherScenario.Instance;
            if (scenario == null) return list;
            foreach (var auto in scenario.Book.Automations)
            {
                var run = scenario.RunOf(auto.Id);
                var id = auto.Id.ToString(CultureInfo.InvariantCulture);
                var v = scenario.NowOf(auto.Id).Verdict;
                list.Add(string.Join(Tab, new[]
                {
                    "RUN", id, run.Running ? "1" : "0", run.StopAfterStep ? "1" : "0", run.Step.ToString(CultureInfo.InvariantCulture), R(run.StepUt), run.Trips.ToString(CultureInfo.InvariantCulture),
                    (run.Running ? v?.State ?? StepState.Working : StepState.Paused).ToString(), run.Running ? DispatcherScenario.Clean(v?.Text ?? "looking") : "",
                }));
                var times = run.Running ? scenario.NowOf(auto.Id).Times : null;
                for (var i = 0; times != null && i < times.Length; i++)
                    list.Add(string.Join(Tab, new[] { "TIME", id, i.ToString(CultureInfo.InvariantCulture), Known(times[i].StartUt), Known(times[i].EndUt), Known(times[i].TakesS), DispatcherScenario.Clean(times[i].Note) }));
                foreach (var a in run.Alerts.Where(a => a.Shown).OrderByDescending(a => a.Level))
                    list.Add(string.Join(Tab, new[] { "ALERT", id, a.Key, a.Level.ToString(), R(a.SinceUt), DispatcherScenario.Clean(a.Text), DispatcherScenario.Clean(a.Fix) }));
            }
            return list;
        }

        /// <summary>
        /// A button in the Dispatcher: "run", "pause", "stopafter" (pause once this step is done; again to take it back), "here"
        /// (the craft is at <paramref name="step"/>, from 0), "find" (go by where the craft is), "carryon" (try this step again),
        /// "go" (fly the trip proposed), "approve" or "refuse" (burns without a controller), "clear" (hide every alert) or "clear:key"
        /// (one). Returns "" or why not.
        /// </summary>
        [KRPCProcedure]
        public static string Press(string automation, string button, int step)
        {
            var scenario = Require();
            var auto = Auto(scenario, automation);
            var run = scenario.RunOf(auto.Id);
            if (auto.Steps.Count == 0) return "It has no steps.";
            run.Step = Math.Max(0, Math.Min(run.Step, auto.Steps.Count - 1));
            var now = Planetarium.GetUniversalTime();
            if (button == "clear" || button.StartsWith("clear:", StringComparison.Ordinal))
            {
                RunLogic.Dismiss(run, button.Length > 6 ? button.Substring(6) : "");
                return "";
            }
            // Tried again: what still stops it is shown again.
            if (button == "run" || button == "here" || button == "find" || button == "carryon") foreach (var a in run.Alerts) a.Dismissed = false;
            switch (button)
            {
                case "run":
                    if (scenario.Sharing(auto, out var craft) is AutoEntry other) return craft + " is being run by " + other.Name + ": pause that first.";
                    if (!run.Running) run.Restart(now);
                    run.Running = true;
                    run.StopAfterStep = false;
                    break;
                case "pause":
                    scenario.Pause(auto, run);
                    break;
                case "stopafter":
                    if (!run.Running) return "It's paused.";
                    run.StopAfterStep = !run.StopAfterStep;
                    break;
                case "here":
                    if (step < 0 || step >= auto.Steps.Count) return "There's no step " + (step + 1) + ".";
                    RunLogic.Here(run, auto.Steps, step, now);
                    break;
                case "find":
                    var at = scenario.Find(auto);
                    if (at < 0) return "The craft isn't anywhere this automation goes: press We're here on a step instead.";
                    RunLogic.Here(run, auto.Steps, at, now);
                    break;
                case "carryon":
                    run.Restart(now);
                    break;
                case "go":
                    if (run.Proposal.Length == 0) return "There's no trip waiting for you.";
                    run.Approved = true;
                    run.Proposal = "";
                    run.Token++;
                    break;
                case "approve":
                case "refuse":
                    var route = scenario.RouteOf(auto, run);
                    if (route == null || !route.AwaitingApproval) return "There's no departure to approve.";
                    if (button == "approve") TrafficScenario.Approve(route);
                    else TrafficScenario.Stop(route, "not flown: you chose not to fly it uncontrolled.");
                    PopupDialog.DismissPopup(TrafficScenario.ApprovalDialog);
                    break;
                default: throw new ArgumentException("No such button: " + button);
            }
            var last = scenario.NowOf(auto.Id);
            last.Verdict = null;
            last.ClaimedAt = last.ProblemAt = -1000;
            scenario.LookSoon();
            return "";
        }

        /// <summary>The trips to plan now, a line each (<see cref="DispatcherScenario.Requests"/>). Asking also tells the game the planner is there.</summary>
        [KRPCProcedure]
        public static IList<string> Requests() => DispatcherScenario.Instance == null ? new List<string>() : DispatcherScenario.Instance.Requests();

        /// <summary>The debris the automation's craft could clean up now, for the planner to pick from (<see cref="DispatcherScenario.DebrisLines"/>).</summary>
        [KRPCProcedure]
        public static IList<string> Debris(string automation)
        {
            var scenario = Require();
            return scenario.DebrisLines(Auto(scenario, automation));
        }

        /// <summary>
        /// The planner is about to start the trip it planned: "" to go ahead, else why not (the step has moved on, or it's being
        /// started already). Keeps a plan that's old, or a second one, from being flown.
        /// </summary>
        [KRPCProcedure]
        public static string Claim(string automation, int token)
        {
            var scenario = Require();
            var auto = Auto(scenario, automation);
            var run = scenario.RunOf(auto.Id);
            var now = scenario.NowOf(auto.Id);
            if (!run.Running) return "It's paused.";
            if (run.Token != token || now.Verdict?.Act != RunAct.AskPlan) return "It has moved on since.";
            if (auto.AskBeforeTrips && !run.Approved) return "It's waiting for the player's yes.";
            if (Time.realtimeSinceStartup - now.ClaimedAt < 60) return "It's being started already.";
            now.ClaimedAt = Time.realtimeSinceStartup;
            return "";
        }

        /// <summary>The trip has been handed to Traffic Control.</summary>
        [KRPCProcedure]
        public static void Started(string automation, int token)
        {
            var scenario = Require();
            var run = scenario.RunOf(Auto(scenario, automation).Id);
            if (run.Token != token) return;
            run.TripSeen = true;
            run.Problem = "";
            scenario.LookSoon();
        }

        /// <summary>The trip the planner would fly, for the player's yes: in words, and the game time it's good till.</summary>
        [KRPCProcedure]
        public static void Proposed(string automation, int token, string text, double goodTill)
        {
            var scenario = Require();
            var run = scenario.RunOf(Auto(scenario, automation).Id);
            if (run.Token != token) return;
            run.Proposal = DispatcherScenario.Clean(text);
            run.ProposalUt = goodTill;
            run.Problem = "";
            scenario.LookSoon();
        }

        /// <summary>When the trip proposed or started should be over (game time).</summary>
        [KRPCProcedure]
        public static void Expect(string automation, int token, double endUt)
        {
            var scenario = Require();
            var run = scenario.RunOf(Auto(scenario, automation).Id);
            if (run.Token == token) run.ExpectEndUt = endUt;
        }

        /// <summary>Trips to come whose length the game would like to know, as <see cref="Requests"/> but with the step (from 0) for a token and the time it should begin.</summary>
        [KRPCProcedure]
        public static IList<string> ForecastRequests() => DispatcherScenario.Instance == null ? new List<string>() : DispatcherScenario.Instance.ForecastRequests();

        /// <summary>The answer: begun at startUt, that trip is over at endUt; 0 when the planner can't say.</summary>
        [KRPCProcedure]
        public static void Forecast(string automation, int step, double startUt, double endUt)
        {
            var scenario = Require();
            scenario.Forecast(Auto(scenario, automation).Id, step, startUt, endUt);
        }

        /// <summary>The trip couldn't be planned or started: told to the player, and asked for again in a minute.</summary>
        [KRPCProcedure]
        public static void Problem(string automation, int token, string why)
        {
            var scenario = Require();
            var run = scenario.RunOf(Auto(scenario, automation).Id);
            if (run.Token != token) return;
            run.Problem = DispatcherScenario.Clean(why);
            var now = scenario.NowOf(run.AutoId);
            now.ClaimedAt = -1000;
            now.ProblemAt = Time.realtimeSinceStartup;
            scenario.LookSoon();
        }

        private static DispatcherScenario Require() => DispatcherScenario.Instance ?? throw new InvalidOperationException("Load a save first (in flight, the tracking station or the space centre).");

        private static AutoEntry Auto(DispatcherScenario scenario, string id) =>
            (long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? scenario.Book.Find(n) : null) ?? throw new ArgumentException("The game doesn't have that automation yet: try again in a few seconds.");
    }
}
