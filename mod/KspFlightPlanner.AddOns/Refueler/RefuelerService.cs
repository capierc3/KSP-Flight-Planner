using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KRPC.Service;
using KRPC.Service.Attributes;

namespace KspFlightPlanner.Refueler
{
    /// <summary>
    /// kRPC service "PlannerRefueler": the Refueler's controls for the planner's Vessel page, so a station's fuel can be
    /// moved from the app (docs/VESSELS.md "Refuelling from the app"). The pumping itself stays a job in
    /// <see cref="RefuelerScenario"/>, exactly as when it's started from the Station window. Stacks are found by their
    /// save id (pid, a Guid), loaded or not. Answers are lines of tab-separated fields, as the other planner services give.
    /// </summary>
    [KRPCService(Name = "PlannerRefueler", GameScene = GameScene.All)]
    public static class RefuelerService
    {
        private const string Tab = "\t";

        [KRPCProcedure]
        public static string Version() => typeof(RefuelerService).Assembly.GetName().Version.ToString();

        /// <summary>
        /// A docked stack as the Refueler sees it. Empty when there's no such stack. Lines:
        /// STACK, name;
        /// JOB, one for each craft being pumped: craft, unload (1/0), Δv to keep, kg left to move, kg/s now, monopropellant to keep,
        ///   what it's doing ("" for a plain pump), waiting for someone on duty (1/0);
        /// NOTE, how a craft's last job ended: the sentence, craft, unload (1/0), result (<see cref="PumpResult"/>), game time;
        /// BASE, with a landing pad there and once it has been read: makes fuel (1/0), ore/s, share of the time it has power, game time
        ///   it was last read, now (1/0), then what stops or slows it, joined by "; ";
        /// PIECE, name, type, station tank (1/0), the player's mark (1 station, 0 craft, - none), Δv (m/s), pump kg/s,
        ///   the port it's pumped through, then held and room for liquid fuel, oxidizer and monopropellant (units),
        ///   then the landing pad it's standing on ("" when it's docked);
        /// STATION, held and room for the same three fuels in the station's tanks.
        /// </summary>
        [KRPCProcedure]
        public static IList<string> Stack(string vesselId)
        {
            var lines = new List<string>();
            var stackId = PersistentId(vesselId);
            if (stackId == 0) return lines;
            var pieces = FuelTransfer.Pieces(stackId, out var name);
            if (pieces.Count == 0) return lines;
            lines.Add("STACK" + Tab + (name ?? ""));
            var station = FuelTransfer.StationTanks(pieces);
            var scenario = RefuelerScenario.Instance;
            foreach (var job in scenario?.JobsAt(stackId).ToList() ?? new List<PumpJob>())
            {
                var piece = pieces.FirstOrDefault(p => p.Name == job.Craft && !p.IsStation);
                double tons = 0;
                if (piece != null && job.OnPad && !job.Unload) tons = RefuelerScenario.RoomTons(piece, job.Pick);
                else if (piece != null) FuelTransfer.Movable(piece.Tanks(job.Pick), station, job.Unload, out tons, job.KeepMono);
                lines.Add(string.Join(Tab, new[] { "JOB", job.Craft, job.Unload ? "1" : "0", R(job.KeepDv), R(tons * 1000), R(job.KgS >= 0 ? job.KgS : FuelTransfer.PumpKgS(piece, out _)), R(job.KeepMono), job.Doing, job.Waiting != null ? "1" : "0" }));
            }
            foreach (var end in scenario?.EndedAt(stackId).ToList() ?? new List<PumpEnd>())
                lines.Add(string.Join(Tab, new[] { "NOTE", end.Note, end.Craft, end.Unload ? "1" : "0", end.Result.ToString(), R(end.Ut) }));
            if (scenario?.MadeAt(stackId) is BaseProduction made)
                lines.Add(string.Join(Tab, new[]
                {
                    "BASE", made.Works ? "1" : "0", R(made.OreS), R(made.PowerShare), R(made.SeenUt), Planetarium.GetUniversalTime() - made.SeenUt < 10 ? "1" : "0",
                    string.Join("; ", made.Problems().ToArray()),
                }));
            foreach (var p in pieces)
            {
                var mark = FuelTransfer.StationMark(p.Name);
                var kgs = FuelTransfer.PumpKgS(p, out var through);
                var fields = new List<string>
                {
                    "PIECE", p.Name, p.Type.ToString(), p.IsStation ? "1" : "0", mark == null ? "-" : mark.Value ? "1" : "0",
                    R(p.DeltaV()), R(kgs), p.IsRoot ? "" : through,
                };
                fields.AddRange(Fuels(p.Tanks()));
                fields.Add(p.OnPad ? p.PadNumber.ToString(CultureInfo.InvariantCulture) : "");
                lines.Add(string.Join(Tab, fields.ToArray()));
            }
            lines.Add("STATION" + Tab + string.Join(Tab, Fuels(station).ToArray()));
            return lines;
        }

        /// <summary>
        /// Starts filling a craft docked at a stack from the station's tanks, or unloading it into them down to
        /// <paramref name="keepDv"/> m/s. Replaces a job already running for that craft; others there carry on. Returns "" when started, else why not.
        /// </summary>
        [KRPCProcedure]
        public static string Start(string vesselId, string craft, bool unload, double keepDv) => StartKeeping(vesselId, craft, unload, keepDv, 0);

        /// <summary>As <see cref="Start"/>, unloading leaving <paramref name="keepMono"/> units of monopropellant in the craft for its RCS.</summary>
        [KRPCProcedure]
        public static string StartKeeping(string vesselId, string craft, bool unload, double keepDv, double keepMono)
        {
            var scenario = RefuelerScenario.Instance;
            if (scenario == null) return "The Refueler isn't running in this scene.";
            var stackId = PersistentId(vesselId);
            string name = null;
            var pieces = stackId == 0 ? new List<StackPiece>() : FuelTransfer.Pieces(stackId, out name);
            if (pieces.Count == 0) return "The stack isn't in the game.";
            var piece = pieces.FirstOrDefault(p => p.Name == craft);
            if (piece == null) return craft + " isn't docked there or on one of its landing pads.";
            if (piece.IsStation) return craft + " is one of the station's tanks; count it as a craft of its own first.";
            if (FuelTransfer.StationTanks(pieces).Count == 0) return "The station has no tanks of its own: count a module as the station's.";
            if (scenario.WhyNot(stackId, piece, unload) is string why) return why;
            scenario.Start(stackId, name, craft, unload, unload ? Math.Max(0, keepDv) : 0, unload ? Math.Max(0, keepMono) : 0, piece.OnPad);
            return "";
        }

        /// <summary>Stops every job at a stack. False if none was running.</summary>
        [KRPCProcedure]
        public static bool Stop(string vesselId)
        {
            var scenario = RefuelerScenario.Instance;
            var stackId = PersistentId(vesselId);
            if (scenario == null || stackId == 0) return false;
            return scenario.JobsAt(stackId).ToList().Count(j => scenario.Stop(stackId, j.Craft, "Stopped from the planner.")) > 0;
        }

        /// <summary>Stops one craft's job at a stack. False if it had none.</summary>
        [KRPCProcedure]
        public static bool StopCraft(string vesselId, string craft)
        {
            var stackId = PersistentId(vesselId);
            return stackId != 0 && RefuelerScenario.Instance?.Stop(stackId, craft, "Stopped from the planner.") == true;
        }

        /// <summary>
        /// The player's say on a docked vessel, by name: 1 counts it as one of the station's tanks, 0 as a craft of its own,
        /// anything else goes back to the rule (as the Station window's ticks and the planner's "Counts as").
        /// </summary>
        [KRPCProcedure]
        public static void SetMark(string name, int mark)
        {
            var scenario = RefuelerScenario.Instance;
            if (scenario == null || string.IsNullOrEmpty(name)) return;
            if (mark == 1) scenario.StationMarks[name] = true;
            else if (mark == 0) scenario.StationMarks[name] = false;
            else scenario.StationMarks.Remove(name);
        }

        /// <summary>A vessel's persistent id from its save id (a Guid), whether it's in flight or only in the save; 0 if not found.</summary>
        private static uint PersistentId(string vesselId)
        {
            Guid id;
            try { id = new Guid(vesselId ?? ""); }
            catch (FormatException) { return 0; }
            var v = FlightGlobals.Vessels?.FirstOrDefault(x => x != null && x.id == id);
            if (v != null) return v.persistentId;
            var pv = HighLogic.CurrentGame?.flightState?.protoVessels?.FirstOrDefault(p => p != null && p.vesselID == id);
            return pv?.persistentId ?? 0;
        }

        private static IEnumerable<string> Fuels(IList<FuelTank> tanks)
        {
            foreach (var res in FuelTransfer.Resources)
            {
                FuelTransfer.Totals(tanks, res, out var amount, out var max);
                yield return R(amount);
                yield return R(max);
            }
        }

        private static string R(double x) => x.ToString("R", CultureInfo.InvariantCulture);
    }
}
