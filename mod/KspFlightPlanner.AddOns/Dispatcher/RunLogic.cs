#nullable disable // also built into the tests, which have nullable on
using System;
using System.Collections.Generic;
using System.Linq;

namespace KspFlightPlanner.Dispatcher
{
    internal enum StepState { Paused, Working, NeedsPlan, NeedsYou, Blocked, Done }

    internal enum AlertLevel { Note, Warning, Blocked }

    /// <summary>What the runner should do about a step now.</summary>
    internal enum RunAct { None, StartPump, StopPump, AskPlan }

    /// <summary>Something the player should know: what's wrong, what fixes it, and since when. docs/DISPATCHER.md "Alerts".</summary>
    internal sealed class RunAlert
    {
        internal string Key = "", Text = "", Fix = "";
        internal AlertLevel Level;
        internal double SinceUt;

        /// <summary>When it stopped being so (game time); NaN while it still is. Kept a while, so one that comes and goes is told once.</summary>
        internal double ClearedUt = double.NaN;
        internal bool Active => double.IsNaN(ClearedUt);

        /// <summary>The player cleared it: not shown again till it goes away and comes back, or gets worse.</summary>
        internal bool Dismissed;
        internal bool Shown => Active && !Dismissed;
    }

    /// <summary>Where an automation has got to. Kept in the KSP save, so a quickload takes it back with everything else.</summary>
    internal sealed class RunState
    {
        internal long AutoId;
        internal bool Running;

        /// <summary>Pause once the step under way is done.</summary>
        internal bool StopAfterStep;
        internal int Step;

        /// <summary>When this step began, or was last told to carry on (game time).</summary>
        internal double StepUt;

        /// <summary>Times round, all steps done.</summary>
        internal int Trips;

        /// <summary>Goes up at every new step or plan: a plan made for an older one is refused.</summary>
        internal int Token = 1;

        /// <summary>The planner's plan for the trip, waiting for the player's yes; and when it would start (game time).</summary>
        internal string Proposal = "";
        internal double ProposalUt;
        internal bool Approved;

        /// <summary>When the trip planned, proposed or under way should be over, as the planner has it (game time; NaN: not known).</summary>
        internal double ExpectEndUt = double.NaN;

        /// <summary>The trip has been handed to Traffic Control in this step.</summary>
        internal bool TripSeen;

        /// <summary>Why the planner couldn't plan or start the trip; "" for none.</summary>
        internal string Problem = "";

        /// <summary>The craft's fuel (t) when it last changed, and when that was: tells a fill that has stalled.</summary>
        internal double FuelT = -1, FuelUt;

        /// <summary>The step's If has been asked and it's being done: it isn't asked again half-way (a fill puts the fuel over it).</summary>
        internal bool Entered;

        /// <summary>What the last If came to: steps under the same If, and those done otherwise, go by it.</summary>
        internal bool IfHeld;

        /// <summary>A step has been done this time round.</summary>
        internal bool Worked;

        internal readonly List<RunAlert> Alerts = new List<RunAlert>();

        internal void Begin(int step, double now)
        {
            Step = step;
            Entered = false;
            Restart(now);
        }

        /// <summary>The same step from its start: Carry on, or what was waiting is over.</summary>
        internal void Restart(double now)
        {
            StepUt = now;
            Token++;
            Proposal = Problem = "";
            Approved = TripSeen = false;
            ExpectEndUt = double.NaN;
            FuelT = -1;
            FuelUt = now;
        }
    }

    /// <summary>How a craft's trip is going, as Traffic Control has it.</summary>
    internal enum TripState { None, Active, Stopped, Finished }

    /// <summary>What the runner sees in the game for one step.</summary>
    internal sealed class Seen
    {
        internal double Now;
        internal bool CraftFound, PlaceFound;

        /// <summary>Where the craft is when it isn't at the place, for the player ("docked at Min Station", "in orbit round Minmus").</summary>
        internal string Where = "";

        /// <summary>Docked at the place or standing on one of its pads (<see cref="OnPad"/>).</summary>
        internal bool AtPlace, OnPad;

        /// <summary>On the ground, but not on a pad of the place.</summary>
        internal bool Landed;

        /// <summary>Counted as one of the station's own tanks, so it can't be filled or unloaded.</summary>
        internal bool CountsAsStation;

        /// <summary>How full it is (0–1; 1 with no tank for it), its monopropellant and room for it (units), its fuel (t) and Δv (m/s).</summary>
        internal double LiquidShare = 1, OxidizerShare = 1, Mono, MonoMax, FuelT, DeltaV;

        /// <summary>What the step moves (FuelPick): the shares above are of its tanks; how full they are of monopropellant, and the fuel in them (t).</summary>
        internal double PickedMonoShare = 1, PickedT;

        /// <summary>How full the cargo tanks are of the fuel they have most of (0–1): with oxidizer full, no more comes in whatever room there is for the rest.</summary>
        internal double CargoShare;

        internal bool Pumping;

        /// <summary>Why the pump under way is waiting (a rule of Kerbal Resources), or why one can't start; null when it's fine.</summary>
        internal string PumpWaiting, PumpWhyNot;
        internal string PumpDoing = "";

        /// <summary>How the last pumping here ended ("" for none; the Refueler's PumpResult), the sentence, and when.</summary>
        internal string PumpEnd = "", PumpEndNote = "";
        internal double PumpEndUt;

        /// <summary>What stops or slows the base making fuel, and whether it makes any.</summary>
        internal List<string> BaseProblems = new List<string>();
        internal bool BaseWorks = true;

        /// <summary>Why Kerbal Resources won't have the trip started now; null when it may.</summary>
        internal string TripWhyNot;

        /// <summary>Pieces of debris round the craft's body it could clean up; only counted for a step that asks.</summary>
        internal int Debris;
        internal string Body = "";

        /// <summary>The trip was a debris sweep, and it's done.</summary>
        internal bool TripSwept;

        internal TripState Trip;
        internal string TripText = "";

        /// <summary>When the trip under way meets its target or lands (game time); NaN when its plan doesn't say yet.</summary>
        internal double TripEndUt = double.NaN;

        /// <summary>The burns the player has to approve flying uncontrolled; null when there's nothing to approve.</summary>
        internal string TripApproval;

        /// <summary>What the trip is waiting for on its way (a controller, a new plan); null for nothing.</summary>
        internal string TripWaiting;

        /// <summary>Landing: the pad it would land on, else who is on the pads ("" when the base has none).</summary>
        internal string FreePad;
        internal string PadsTakenBy = "";

        /// <summary>The planner hasn't asked for work for a while: closed, or not connected.</summary>
        internal bool PlannerSilent;
    }

    /// <summary>When a step should begin and end (game time), and how long it takes from now or from then (s). NaN: can't be said.</summary>
    internal sealed class StepTime
    {
        internal double StartUt = double.NaN, EndUt = double.NaN, TakesS = double.NaN;

        /// <summary>What the time goes by, for the player; "" for nothing to say.</summary>
        internal string Note = "";
    }

    internal sealed class Verdict
    {
        internal StepState State;
        internal RunAct Act;

        /// <summary>What it's doing, for the step's line.</summary>
        internal string Text = "";
        internal readonly List<RunAlert> Alerts = new List<RunAlert>();

        internal Verdict Tell(string key, AlertLevel level, string text, string fix)
        {
            Alerts.Add(new RunAlert { Key = key, Level = level, Text = text, Fix = fix });
            return this;
        }
    }

    /// <summary>
    /// What an automation's step needs next, from what's in the game: nothing here touches KSP, so it runs in the tests too.
    /// It goes by where the craft is and what's in its tanks, not by what it was told, so a step done by hand is a step done.
    /// docs/DISPATCHER.md.
    /// </summary>
    internal static class RunLogic
    {
        /// <summary>Liquid fuel and oxidizer at this share is full: a base making them never quite balances the two.</summary>
        internal const double FullShare = 0.99;

        /// <summary>A pump that ended short is tried again after this long (game s): room or fuel may have come.</summary>
        internal const double RetryS = 600;

        /// <summary>No more fuel in the craft for this long (game s) while filling: it isn't flowing.</summary>
        internal const double StalledS = 3600;

        /// <summary>An alert that comes back within this long (game s) isn't told again.</summary>
        internal const double ToldS = 6 * 3600;

        /// <summary>The monopropellant docking needs, when a step doesn't say (units).</summary>
        internal const double DefaultMono = 70;

        private const string HereFix = "Bring it there, or press We're here on the step it's really at.";

        internal static bool IsTrip(string action) => action == "dock" || action == "land" || action == "sweep";

        /// <summary>
        /// What a step does, from its Job's action: Refuel is a fill or an unload by which way the fuel goes, and Rendezvous
        /// ends docked.
        /// </summary>
        internal static string ActionOf(string action, AutoStep step) =>
            action == "refuel" ? step.Text("to") == "place" ? "unload" : "fill" : action == "rendezvous" ? "dock" : action;

        /// <summary>Whether an If holds, from what's seen of its step's craft and place. Core's StepIf lists the same kinds.</summary>
        internal static bool Holds(AutoStep step, Seen s) => Holds(step.IfKind, step.IfValue, s) || step.Ors.Any(o => Holds(o.Key, o.Value, s));

        private static bool Holds(string kind, double value, Seen s)
        {
            switch (kind)
            {
                case "dv-over": return s.DeltaV > value;
                case "dv-under": return s.DeltaV < value;
                case "mono-over": return s.Mono > value;
                case "mono-under": return s.Mono < value;
                case "pad-free": return s.FreePad != null || s.AtPlace && s.OnPad;
                case "debris": return s.Debris > 0;
                case "cargo-over": return s.CargoShare * 100 > value;
                default: return false;
            }
        }

        /// <summary>
        /// Moves the run to the step to do, from the one it's at, passing over those whose If says no. <paramref name="look"/>
        /// sees to a step (null: nothing to go by yet). False when there's none to do: it can't tell yet, none holds in a
        /// whole round (it stays where it is and asks again), or an automation that doesn't repeat is over.
        /// </summary>
        internal static bool Enter(RunState run, IList<AutoStep> steps, bool repeats, double now, Func<int, Seen> look, out bool idle)
        {
            idle = false;
            if (run.Entered) return true;
            var first = run.Step;
            var i = first;
            // Twice round: steps done otherwise may come before the If that sends it to them is asked again.
            for (var n = 0; n < 2 * steps.Count; n++)
            {
                var step = steps[i];
                var goes = true;
                if (step.When == "if")
                {
                    var s = look(i);
                    if (s == null) return false;
                    if (!s.CraftFound)
                    {
                        // Gone, or out of the list for a moment: the step says so, and the If is asked again.
                        if (i != run.Step) run.Begin(i, now);
                        return true;
                    }
                    goes = run.IfHeld = Holds(step, s);
                }
                else if (step.When == "same") goes = run.IfHeld;
                else if (step.When == "else") goes = !run.IfHeld;
                if (goes)
                {
                    if (i != run.Step) run.Begin(i, now);
                    run.Entered = true;
                    return true;
                }
                if (i == steps.Count - 1)
                {
                    if (run.Worked) run.Trips++;
                    run.Worked = false;
                    if (!repeats)
                    {
                        run.Begin(0, now);
                        run.Running = run.StopAfterStep = false;
                        return false;
                    }
                }
                i = (i + 1) % steps.Count;
            }
            idle = true;
            return false;
        }

        /// <summary>The player says the craft is at this step: it's done whatever its If says, and those after it go by that.</summary>
        internal static void Here(RunState run, IList<AutoStep> steps, int step, double now)
        {
            run.Begin(step, now);
            run.Entered = true;
            if (steps[step].When == "else") run.IfHeld = false;
            else if (steps[step].When.Length > 0) run.IfHeld = true;
        }

        /// <summary>
        /// Puts the player's own words on what stops a step, with what's really wrong kept beside what fixes it. A question
        /// (a trip to say yes to) isn't one.
        /// </summary>
        internal static void OwnWords(AutoStep step, Verdict v)
        {
            var own = step.Text("alert").Trim();
            if (own.Length == 0) return;
            foreach (var a in v.Alerts.Where(a => a.Level == AlertLevel.Blocked && !IsQuestion(a.Key)))
            {
                a.Fix = a.Text + " " + a.Fix;
                a.Text = own;
            }
        }

        internal static bool IsQuestion(string alertKey) => alertKey == "ask" || alertKey == "approval";

        internal static Verdict Decide(AutoStep step, string action, bool asks, RunState run, Seen s)
        {
            var v = new Verdict();
            var craft = step.CraftName;
            var place = step.PlaceName;
            if (!s.CraftFound) return Block(v, "gone", craft + " isn't in the game any more.", "Pick another craft for this automation.");
            if (action == "sweep") return Sweep(v, step, asks, run, s);
            if (!s.PlaceFound) return Block(v, "no-place", place + " isn't in the game any more.", "Pick another place for this step.");
            switch (action)
            {
                case "fill": return Fill(v, step, run, s);
                case "unload": return Unload(v, step, run, s);
                case "dock":
                case "land": return Trip(v, step, action == "land", asks, run, s);
                default: return Block(v, "action", "This add-on can't do the Job \"" + step.JobId + "\" in an automation yet.", "Take the step out, or do it by hand and press We're here on the next.");
            }
        }

        private static Verdict Block(Verdict v, string key, string text, string fix)
        {
            v.State = StepState.Blocked;
            v.Text = text;
            return v.Tell(key, AlertLevel.Blocked, text, fix);
        }

        private static Verdict Done(Verdict v, Seen s)
        {
            v.State = StepState.Done;
            v.Act = s.Pumping ? RunAct.StopPump : RunAct.None;
            return v;
        }

        /// <summary>What both pumping steps check first; null when the craft is there and can be pumped.</summary>
        private static Verdict NotThere(Verdict v, AutoStep step, Seen s)
        {
            if (!s.AtPlace) return Block(v, "not-there", step.CraftName + " isn't at " + step.PlaceName + ": it's " + s.Where + ".", HereFix);
            if (s.CountsAsStation)
                return Block(v, "station-tank", step.CraftName + " is counted as one of " + step.PlaceName + "'s own tanks.", "Count it as a craft of its own on the station's report.");
            return null;
        }

        /// <summary>The pump isn't running: why it stopped short, till it's time to try again; null to start it.</summary>
        private static Verdict NotPumping(Verdict v, AutoStep step, RunState run, Seen s)
        {
            if (s.PumpEnd.Length > 0 && s.PumpEndUt >= run.StepUt)
            {
                if (s.PumpEnd == "Stopped")
                    return Block(v, "stopped", "The pump was stopped by hand.", "Press Carry on to start it again.");
                if (s.Now < s.PumpEndUt + RetryS)
                {
                    if (s.PumpEnd == "StationFull")
                        return Block(v, "full", step.PlaceName + " is full: " + s.PumpEndNote, "Use some of its fuel or add tanks. It carries on by itself as room appears.");
                    return Block(v, "pump-end", s.PumpEndNote, "It tries again by itself every 10 minutes of game time; Carry on tries now.");
                }
            }
            if (s.PumpWhyNot != null) return Block(v, "rule", s.PumpWhyNot, "It starts by itself once that's put right.");
            v.State = StepState.Working;
            v.Act = RunAct.StartPump;
            v.Text = "starting the pump";
            return null;
        }

        private static Verdict Fill(Verdict v, AutoStep step, RunState run, Seen s)
        {
            if (NotThere(v, step, s) is Verdict no) return no;
            var pick = Refueler.FuelPick.Of(step);
            var mono = Math.Min(step.Number("needMono", DefaultMono), s.MonoMax * FullShare);
            var hasMono = !pick.Fuel("MonoPropellant") || (pick.IsCargo ? s.PickedMonoShare >= FullShare : s.Mono >= mono);
            var ended = s.PumpEnd == "Full" && s.PumpEndUt >= run.StepUt;
            if (ended || s.LiquidShare >= FullShare && s.OxidizerShare >= FullShare && hasMono) return Done(v, s);

            // The base is watched while it fills (the Job Make fuel): slow is worth knowing, stopped blocks.
            if (s.OnPad && s.BaseProblems.Count > 0)
            {
                var why = step.PlaceName + (s.BaseWorks ? " is slow to make fuel: " : " isn't making fuel: ") + string.Join("; ", s.BaseProblems.ToArray()) + ".";
                if (s.BaseWorks) v.Tell("base", AlertLevel.Note, why, "More power or batteries there would speed it up.");
                else v.Tell("base", AlertLevel.Warning, why, "Put it right at " + step.PlaceName + "; the fill goes on with what's in its tanks.");
            }
            if (!s.Pumping)
            {
                NotPumping(v, step, run, s);
                return v;
            }
            if (s.PumpWaiting != null) return Block(v, "rule", s.PumpWaiting, "It carries on by itself once that's put right.");
            if (run.FuelT < 0 || Math.Abs(s.FuelT - run.FuelT) > 1e-3)
            {
                run.FuelT = s.FuelT;
                run.FuelUt = s.Now;
            }
            else if (s.Now - run.FuelUt > StalledS)
                return Block(v, "stalled", "No fuel has reached " + step.CraftName + " for over an hour.", "Check " + step.PlaceName + "'s drills, converters, ore and power.");
            v.State = StepState.Working;
            var fuels = new List<string>();
            if (pick.Fuel("LiquidFuel")) fuels.Add("liquid fuel " + Percent(s.LiquidShare));
            if (pick.Fuel("Oxidizer")) fuels.Add("oxidizer " + Percent(s.OxidizerShare));
            if (pick.Fuel("MonoPropellant")) fuels.Add("monopropellant " + s.Mono.ToString("0"));
            v.Text = (pick.Tanks.Length == 0 ? "" : pick.IsCargo ? "cargo tanks: " : "engine tanks: ") + string.Join(", ", fuels.ToArray()) + (s.PumpDoing.Length > 0 ? "; " + s.PumpDoing : "");
            return v;
        }

        private static string Percent(double share) => Math.Floor(share * 100) + "%";

        private static Verdict Unload(Verdict v, AutoStep step, RunState run, Seen s)
        {
            if (NotThere(v, step, s) is Verdict no) return no;
            var dv = step.Number("keepDv", 0);
            var mono = step.Number("keepMono", 0);
            var pick = Refueler.FuelPick.Of(step);
            if (s.PumpEnd == "KeptReached" && s.PumpEndUt >= run.StepUt || !s.Pumping && (pick.IsAll ? s.DeltaV <= dv + 1 && s.Mono <= mono + 0.5 : s.PickedT <= 1e-3)) return Done(v, s);
            // All there was room for has gone over, and the player would rather it went on than waited for more.
            if (s.PumpEnd == "StationFull" && s.PumpEndUt >= run.StepUt && step.Text("ifFull") == "go-on") return Done(v, s);
            if (!s.Pumping)
            {
                NotPumping(v, step, run, s);
                return v;
            }
            if (s.PumpWaiting != null) return Block(v, "rule", s.PumpWaiting, "It carries on by itself once that's put right.");
            v.State = StepState.Working;
            v.Text = !pick.IsAll ? (pick.IsCargo ? "cargo tanks: " : "") + (s.PickedT * 1000).ToString("N0") + " kg left to hand over"
                : s.DeltaV.ToString("0") + " m/s and " + s.Mono.ToString("0") + " monopropellant left; keeps " + dv.ToString("0") + " m/s and " + mono.ToString("0");
            return v;
        }

        /// <summary>A trip Traffic Control is flying: how it's going.</summary>
        private static Verdict Flying(Verdict v, RunState run, Seen s)
        {
            run.TripSeen = true;
            run.Problem = "";
            v.State = StepState.Working;
            v.Text = s.TripText;
            if (s.TripApproval != null)
            {
                v.State = StepState.NeedsYou;
                return v.Tell("approval", AlertLevel.Blocked, "Some burns won't have a Traffic Controller: " + s.TripApproval,
                    "Put a pilot on duty there, or approve it: a burn without a controller is missed and the trip planned again.");
            }
            return s.TripWaiting != null ? v.Tell("trip-waits", AlertLevel.Warning, s.TripWaiting, "It carries on by itself once that's put right.") : v;
        }

        private static Verdict Sweep(Verdict v, AutoStep step, bool asks, RunState run, Seen s)
        {
            if (run.TripSeen && s.Trip == TripState.Finished && s.TripSwept) return Done(v, s);
            if (s.Trip == TripState.Active) return Flying(v, run, s);
            if (run.TripSeen)
                return s.Trip == TripState.Stopped ? Block(v, "trip-stopped", s.TripText, "Put it right, then press Carry on: it picks the next piece from where it is.")
                    : Block(v, "trip-gone", step.CraftName + "'s sweep is over without the debris cleaned up; it's " + s.Where + ".", "Press Carry on: it picks the next piece from where it is.");
            if (s.Landed || s.OnPad) return Block(v, "on-ground", step.CraftName + " is on the ground: it cleans up debris from orbit.", "Fly it up first.");
            if (s.Debris == 0)
            {
                v.State = StepState.Working;
                v.Text = "no debris to clean up round " + s.Body + " now; it goes when there is";
                return v;
            }
            return Plan(v, asks, run, s);
        }

        private static Verdict Trip(Verdict v, AutoStep step, bool land, bool asks, RunState run, Seen s)
        {
            if (s.AtPlace && s.OnPad == land) return Done(v, s);
            if (s.Trip == TripState.Active) return Flying(v, run, s);
            if (run.TripSeen)
            {
                if (s.Trip == TripState.Stopped) return Block(v, "trip-stopped", s.TripText, "Put it right, then press Carry on to have it planned again from where it is.");
                if (land && s.Landed)
                    return Block(v, "off-pad", step.CraftName + " is down, but not on one of " + step.PlaceName + "'s pads.", "Move it onto a pad: it carries on by itself.");
                return Block(v, "trip-gone", step.CraftName + "'s trip is over, but it's " + s.Where + ".", "Press Carry on to have it planned again from where it is.");
            }
            if (land && s.Landed)
                return Block(v, "landed-elsewhere", step.CraftName + " is on the ground, but not on one of " + step.PlaceName + "'s pads.", "Move it onto a pad, or fly it up.");
            if (land && s.FreePad == null)
                return s.PadsTakenBy.Length == 0
                    ? Block(v, "no-pad", step.PlaceName + " has no unfolded landing pad" + (step.Text("pad").Length > 0 ? " " + step.Text("pad") : "") + ".", "Unfold one within 200 m of it.")
                    : Block(v, "pad-taken", "No pad is free at " + step.PlaceName + ": " + s.PadsTakenBy + " is there.", "Move it off: " + step.CraftName + " stays where it is till then.");

            return Plan(v, asks, run, s);
        }

        /// <summary>The planner works the trip out, when it's asked to; with <paramref name="asks"/>, the player says yes first.</summary>
        private static Verdict Plan(Verdict v, bool asks, RunState run, Seen s)
        {
            if (s.TripWhyNot != null) return Block(v, "rule", s.TripWhyNot, "It goes by itself once that's put right.");
            if (asks && !run.Approved && run.Proposal.Length > 0)
            {
                if (s.Now < run.ProposalUt)
                {
                    v.State = StepState.NeedsYou;
                    v.Text = run.Proposal;
                    return v.Tell("ask", AlertLevel.Blocked, run.Proposal, "Press Fly it in the background and Traffic Control flies it.");
                }
                // Too late for that one: the next is worked out.
                run.Proposal = "";
                run.Token++;
            }
            v.State = StepState.NeedsPlan;
            v.Act = RunAct.AskPlan;
            v.Text = "waiting for the planner to plan the trip";
            if (run.Problem.Length > 0) return Block(v, "plan", run.Problem, "It's tried again every minute; Carry on tries now.");
            return s.PlannerSilent ? Block(v, "planner", "The planner isn't answering, and it plans the trips.", "Open KSP Flight Planner and connect it to KSP.") : v;
        }

        /// <summary>
        /// When each step should be over, one after another from the one under way, which ends at <paramref name="currentEnd"/>
        /// (NaN: can't be said). <paramref name="takes"/> says how long a later step takes (s) beginning at a time that may be
        /// NaN. Steps before this one are the next round's; with no next round they have no times.
        /// </summary>
        internal static StepTime[] Times(int steps, int current, bool repeats, double now, double currentEnd, Func<int, double, double> takes)
        {
            var times = Enumerable.Range(0, steps).Select(_ => new StepTime()).ToArray();
            var end = Math.Max(now, currentEnd);
            times[current].StartUt = now;
            times[current].EndUt = end;
            times[current].TakesS = end - now;
            for (var k = 1; k < steps; k++)
            {
                var i = (current + k) % steps;
                if (i < current && !repeats) break;
                times[i].StartUt = end;
                times[i].TakesS = takes(i, end);
                times[i].EndUt = end += times[i].TakesS;
            }
            return times;
        }

        /// <summary>
        /// Goes on from a finished step: the next one, or round again. False when it stops there (all done, or told to pause
        /// after this step).
        /// </summary>
        internal static bool Advance(RunState run, int steps, bool repeats, double now)
        {
            var last = run.Step >= steps - 1;
            run.Worked = !last;
            if (last) run.Trips++;
            run.Begin(last ? 0 : run.Step + 1, now);
            if (run.StopAfterStep || last && !repeats) run.Running = false;
            run.StopAfterStep = false;
            return run.Running;
        }

        /// <summary>
        /// Puts what's wrong now in the run's alerts: keeps the time an alert began, marks those that are over. Returns the
        /// ones to tell the player about: new, and not told of in the last hours.
        /// </summary>
        internal static List<RunAlert> Merge(RunState run, IEnumerable<RunAlert> now, double ut)
        {
            var fresh = new List<RunAlert>();
            var current = now.ToList();
            foreach (var a in run.Alerts.Where(a => a.Active && current.All(c => c.Key != a.Key))) a.ClearedUt = ut;
            foreach (var c in current)
            {
                var was = run.Alerts.FirstOrDefault(a => a.Key == c.Key);
                if (was == null)
                {
                    c.SinceUt = ut;
                    run.Alerts.Add(c);
                    fresh.Add(c);
                    continue;
                }
                if (!was.Active && ut - was.ClearedUt > ToldS || c.Level > was.Level)
                {
                    was.SinceUt = ut;
                    was.Dismissed = false;
                    fresh.Add(was);
                }
                was.ClearedUt = double.NaN;
                was.Text = c.Text;
                was.Fix = c.Fix;
                was.Level = c.Level;
            }
            run.Alerts.RemoveAll(a => !a.Active && ut - a.ClearedUt > ToldS);
            return fresh;
        }

        /// <summary>
        /// The player clears an alert, or every one (<paramref name="key"/> ""). It only hides them: a step that's blocked stays
        /// so. Questions stay, as they wait for an answer.
        /// </summary>
        internal static void Dismiss(RunState run, string key)
        {
            foreach (var a in run.Alerts.Where(a => a.Active && !IsQuestion(a.Key) && (key.Length == 0 || a.Key == key))) a.Dismissed = true;
        }

        /// <summary>
        /// The step the craft is at now, from where it is ("Find it"); -1 when none fits. <paramref name="seen"/> has a look at each step.
        /// </summary>
        internal static int Find(IList<string> actions, IList<AutoStep> steps, IList<Seen> seen)
        {
            for (var i = 0; i < actions.Count; i++)
                if (!IsTrip(actions[i]) && seen[i].AtPlace && seen[i].CraftFound) return i;
            // Under way, or free in orbit: with more than it would keep, on its way to unload; else on its way back.
            var trips = Enumerable.Range(0, actions.Count).Where(i => IsTrip(actions[i]) && seen[i].CraftFound && !(seen[i].Landed && actions[i] == "land")).ToList();
            if (trips.Count <= 1) return trips.Count == 1 ? trips[0] : -1;
            foreach (var i in trips)
            {
                var next = (i + 1) % actions.Count;
                if (actions[next] == "unload" && seen[i].DeltaV > steps[next].Number("keepDv", 0) * 1.5) return i;
            }
            return trips.FirstOrDefault(i => actions[(i + 1) % actions.Count] != "unload");
        }
    }
}
