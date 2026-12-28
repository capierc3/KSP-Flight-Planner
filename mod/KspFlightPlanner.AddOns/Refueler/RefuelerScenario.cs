using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace KspFlightPlanner.Refueler
{
    /// <summary>A fill or unload under way at one stack: which craft, which way, the Δv to keep, and the game time it last pumped to.</summary>
    internal sealed class PumpJob
    {
        internal uint StackId;
        internal string StackName = "";
        internal string Craft = "";
        internal bool Unload;
        internal double KeepDv;

        /// <summary>Unloading: monopropellant left in the craft for its RCS (units).</summary>
        internal double KeepMono;

        /// <summary>Which fuels, and which of the craft's tanks.</summary>
        internal FuelPick Pick = FuelPick.All;
        internal double LastUt;

        /// <summary>The pump switched the stack's SAS off (to be put back on when it ends).</summary>
        internal bool SasOff;

        /// <summary>
        /// The craft stands on a landing pad: filling goes on until it's full, waiting for the base to make more, and with
        /// nobody at the base it gets what the base would make. docs/LANDING-PAD.md "The fuel line".
        /// </summary>
        internal bool OnPad;

        /// <summary>The Job it's done as (docs/DISPATCHER.md): its rules say who has to be on duty.</summary>
        internal string JobId => RefuelJob;

        /// <summary>The Job Kerbal Resources' rules for it are on, whichever way the fuel goes.</summary>
        internal const string RefuelJob = "refuel";

        /// <summary>Why nobody may do it now, so the pump waits; null while it runs. When that was last asked (real time). Not saved.</summary>
        internal string Waiting;
        internal float NextAsk;

        /// <summary>Fuel reaching the craft now (kg/s), and what the line is doing. Not saved.</summary>
        internal double KgS = -1;
        internal string Doing = "";

        /// <summary>
        /// Game time left till it's done (s; NaN when that can't be said), and what that goes by, for the player. Reckoned every
        /// second or so (<see cref="NextReckon"/>, real time). Not saved.
        /// </summary>
        internal double LeftS = double.NaN;
        internal string LeftNote = "";
        internal float NextReckon;

        /// <summary>Filling for an automation: it goes on at 99% and this much monopropellant; NaN otherwise (till it's full). Not saved.</summary>
        internal double NeedMono = double.NaN;

        /// <summary>What really reaches the craft on the pad while the base is loaded. Not saved.</summary>
        internal readonly FlowMeter Flow = new FlowMeter();

        /// <summary>Steps in a row the craft hasn't been found: it can be out of the list for a moment while its stack or a scene loads. Not saved.</summary>
        internal int Missed;
    }

    /// <summary>How the last pumping of a craft at a stack ended, kept in the save till it's pumped there again.</summary>
    internal sealed class PumpEnd
    {
        internal uint StackId;
        internal string Craft = "";
        internal bool Unload;
        internal PumpResult Result;

        /// <summary>What it was to move (<see cref="FuelPick.Key"/>).</summary>
        internal string Pick = FuelPick.All.Key;
        internal string Note = "";
        internal double Ut;
    }

    /// <summary>
    /// The Refueler's own part of the save: the player's marks on docked vessels, by name (true for a station tank, false
    /// for a craft of its own; vessels without a mark follow the rule), and the pump jobs under way. The pump runs here,
    /// not in a window, so it keeps going whatever you fly, in the tracking station and at the space centre, loaded or on
    /// rails, through time warp. docs/TRAFFIC-CONTROLLER.md, "Fuel transfer and RCS balance".
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.TRACKSTATION, GameScenes.SPACECENTER)]
    public sealed class RefuelerScenario : ScenarioModule
    {
        internal static RefuelerScenario Instance { get; private set; }

        internal readonly Dictionary<string, bool> StationMarks = new Dictionary<string, bool>();

        internal readonly List<PumpJob> Jobs = new List<PumpJob>();

        /// <summary>What each base with a landing pad makes, as last seen with the base loaded.</summary>
        private readonly Dictionary<uint, BaseProduction> _made = new Dictionary<uint, BaseProduction>();

        private const float MeasureS = 2;

        /// <summary>Steps in a row (10 s of them) a craft can be missing before its job ends; steps, so a long loading pause counts once.</summary>
        private const int MissedSteps = 40;
        private float _nextMeasure;

        internal BaseProduction MadeAt(uint baseId) => _made.TryGetValue(baseId, out var p) ? p : null;

        /// <summary>Stacks whose SAS the pump switched off and that weren't loaded when it ended: SAS goes back on when they next are.</summary>
        private readonly HashSet<uint> _sasToRestore = new HashSet<uint>();

        /// <summary>How each craft's last pumping ended, the newest last.</summary>
        private readonly List<PumpEnd> _ended = new List<PumpEnd>();

        /// <summary>The pump runs this often (real seconds); it moves fuel by game time, so how often doesn't change how much.</summary>
        private const float StepS = 0.25f;

        /// <summary>How often a running job asks whether it may go on (real seconds).</summary>
        private const float AskS = 2;

        /// <summary>How often the time a job has left is reckoned (real seconds).</summary>
        private const float ReckonS = 1;

        private float _nextStep;

        public override void OnAwake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ---------------- Jobs ----------------

        internal IEnumerable<PumpJob> JobsAt(uint stackId) => Jobs.Where(j => j.StackId == stackId);

        internal PumpJob JobAt(uint stackId, string craft) => Jobs.FirstOrDefault(j => j.StackId == stackId && j.Craft == craft);

        internal IEnumerable<PumpEnd> EndedAt(uint stackId) => _ended.Where(e => e.StackId == stackId);

        internal string NoteAt(uint stackId, string craft) => _ended.LastOrDefault(e => e.StackId == stackId && e.Craft == craft)?.Note;

        /// <summary>
        /// Starts filling or unloading a craft docked at a stack. Several craft can be pumped at a stack at once, each through
        /// its own port; one already running for this craft is replaced. Ask <see cref="WhyNot"/> first.
        /// </summary>
        internal void Start(uint stackId, string stackName, string craft, bool unload, double keepDv, double keepMono = 0, bool onPad = false, FuelPick pick = null)
        {
            var was = JobAt(stackId, craft);
            if (was != null) Jobs.Remove(was);
            _ended.RemoveAll(e => e.StackId == stackId && e.Craft == craft);
            Jobs.Add(new PumpJob { StackId = stackId, StackName = stackName ?? "", Craft = craft, Unload = unload, KeepDv = keepDv, KeepMono = Math.Max(0, keepMono), LastUt = Planetarium.GetUniversalTime(), OnPad = onPad, Pick = pick ?? FuelPick.All, SasOff = was != null && was.SasOff });
            _nextStep = 0;
        }

        /// <summary>Room left in a craft's tanks (t).</summary>
        internal static double RoomTons(StackPiece piece, FuelPick pick)
        {
            double tons = 0;
            var tanks = piece.Tanks(pick);
            foreach (var r in FuelTransfer.Resources)
            {
                FuelTransfer.Totals(tanks, r, out var a, out var max);
                tons += (max - a) * FuelTransfer.Density(r);
            }
            return tons;
        }

        /// <summary>
        /// Why a craft can't be filled or unloaded now, or null: a rule of Kerbal Resources isn't met (docs/DISPATCHER.md "KR
        /// rules"), or nobody is at a base never seen working, so there's no rate to go by.
        /// </summary>
        internal string WhyNot(uint stackId, StackPiece piece, bool unload)
        {
            if (piece.OnPad && !unload && MadeAt(stackId) == null && Loaded(stackId) == null)
                return "What this base makes hasn't been measured yet: go to it once with the pad set up, then this works from anywhere.";
            return KerbinResources.JobDesk.WhyNot(PumpJob.RefuelJob, stackId, piece.Name, true);
        }

        internal bool Stop(uint stackId, string craft, string note)
        {
            var job = JobAt(stackId, craft);
            if (job != null) End(job, PumpResult.Stopped, note, false);
            return job != null;
        }

        /// <summary>The job being warped to the end of: when it ends sooner than reckoned (the Δv to keep, full tanks), so does the warp.</summary>
        private PumpJob _warpFor;

        /// <summary>Warps to when a job should be done, at the rate it's going now (KSP's own warp-to).</summary>
        internal void WarpToDone(PumpJob job, double seconds)
        {
            if (TimeWarp.fetch == null) return;
            _warpFor = job;
            TimeWarp.fetch.WarpTo(Planetarium.GetUniversalTime() + seconds + 2);
        }

        internal static void StopWarp()
        {
            if (TimeWarp.fetch == null) return;
            TimeWarp.fetch.CancelAutoWarp();
            if (TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, true);
        }

        private void End(PumpJob job, PumpResult result, string note, bool tell)
        {
            Jobs.Remove(job);
            // Only a warp-to still under way: one the player has since cancelled or changed is theirs.
            if (_warpFor == job && TimeWarp.fetch != null && TimeWarp.fetch.CancelAutoWarp() && TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, true);
            if (_warpFor == job) _warpFor = null;
            _ended.RemoveAll(e => e.StackId == job.StackId && e.Craft == job.Craft);
            _ended.Add(new PumpEnd { StackId = job.StackId, Craft = job.Craft, Unload = job.Unload, Pick = job.Pick.Key, Result = result, Note = note, Ut = Planetarium.GetUniversalTime() });
            if (job.SasOff)
            {
                // Another craft still being pumped here keeps SAS off, and puts it back when it ends.
                var other = JobsAt(job.StackId).FirstOrDefault(j => !j.OnPad);
                if (other != null) other.SasOff = true;
                else RestoreSas(job.StackId);
            }
            if (tell) ScreenMessages.PostScreenMessage("Refueler, " + job.StackName + ": " + note, 6f, ScreenMessageStyle.UPPER_CENTER);
        }

        // ---------------- The pump ----------------

        private void Update()
        {
            if (Time.realtimeSinceStartup < _nextStep) return;
            _nextStep = Time.realtimeSinceStartup + StepS;
            Measure();
            foreach (var job in Jobs.ToList())
            {
                try
                {
                    Step(job);
                    if (Time.realtimeSinceStartup >= job.NextReckon && Jobs.Contains(job))
                    {
                        job.NextReckon = Time.realtimeSinceStartup + ReckonS;
                        Reckon(job);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[KspFlightPlanner] Refueler: " + e);
                    End(job, PumpResult.Failed, "Stopped: something went wrong (see the log).", true);
                }
            }
            if (_sasToRestore.Count > 0)
                foreach (var id in _sasToRestore.ToList())
                {
                    var v = Loaded(id);
                    if (v == null) continue;
                    _sasToRestore.Remove(id);
                    SetSas(v, true);
                }
        }

        /// <summary>Reads what the bases with landing pads make, while they're loaded.</summary>
        private void Measure()
        {
            if (!HighLogic.LoadedSceneIsFlight || Time.realtimeSinceStartup < _nextMeasure) return;
            _nextMeasure = Time.realtimeSinceStartup + MeasureS;
            foreach (var id in LandingPad.Pads.All().Select(p => p.BaseId).Where(id => id != 0).Distinct())
            {
                var home = Loaded(id);
                if (home == null || !home.LandedOrSplashed) continue;
                if (!_made.TryGetValue(id, out var made)) _made[id] = made = new BaseProduction();
                try { made.Read(home); }
                catch (Exception e) { Debug.LogWarning("[KspFlightPlanner] Refueler, what " + home.vesselName + " makes: " + e); }
            }
        }

        /// <summary>
        /// Filling a craft on a landing pad. With the base loaded, KSP makes the fuel and it's pumped over from the base's
        /// tanks as it comes. With nobody there KSP makes none: the craft gets what the base would have made for it, and the
        /// base's own tanks are left to KSP, which catches them up at the next visit. A base that makes nothing just pumps.
        /// </summary>
        private void FillOnPad(PumpJob job, StackPiece piece, List<FuelTank> station, double now, double dt)
        {
            var craft = piece.Tanks(job.Pick);
            var made = MadeAt(job.StackId);
            var works = made != null && made.Works;
            var here = Loaded(job.StackId) != null;
            double[] Room() => FuelTransfer.Resources.Select(r =>
            {
                FuelTransfer.Totals(craft, r, out var a, out var max);
                return max - a;
            }).ToArray();
            // Two craft on a base's pads share what it makes.
            var sharing = Math.Max(1, JobsAt(job.StackId).Count(j => j.OnPad && !j.Unload && j.Waiting == null));
            double[] Making() => PadFill.Rates(made.OreS / sharing, made.Makers(1.0 / sharing), Room());
            double KgOf(double[] units) => units.Select((u, i) => u * FuelTransfer.Density(FuelTransfer.Resources[i]) * 1000).Sum();

            if (here || !works)
            {
                var kgs = FuelTransfer.PumpKgS(piece, out _);
                var kg = FuelTransfer.Pump(craft, station, false, kgs / 1000 * dt) * 1000;
                job.LastUt = now;
                FuelTransfer.Movable(craft, station, false, out var left);
                var making = works ? KgOf(Making()) : 0;
                if (left <= 1e-6 && making <= 0)
                {
                    EndFill(job, craft);
                    return;
                }
                // Drained as fast as it's made: say the rate it's made at, not the pump's.
                var dry = left * 1000 < kgs;
                if (dry) job.Flow.Add(now, kg);
                else job.Flow.Reset();
                job.KgS = !dry ? kgs : double.IsNaN(job.Flow.KgS) ? Math.Min(making, kgs) : job.Flow.KgS;
                job.Doing = dry ? "taking fuel as the base makes it" : "pumping from the base's tanks";
                if (dry && kg <= 0 && making <= 0) job.Doing = "waiting for the base to make more";
                return;
            }
            job.Flow.Reset();
            var fuel = PadFill.Make(dt, made.OreS / sharing, made.Makers(1.0 / sharing), Room());
            for (var i = 0; i < fuel.Length; i++) FuelTransfer.Put(craft, FuelTransfer.Resources[i], fuel[i]);
            job.LastUt = now;
            job.KgS = KgOf(Making());
            job.Doing = "taking what the base makes" + (made.PowerShare < 0.995 ? " (its power runs the drills and converters " + (made.PowerShare * 100).ToString("0") + "% of the time)" : "");
            if (job.KgS <= 0) EndFill(job, craft);
        }

        /// <summary>
        /// One step of a job: the port's flow (kg/s) times the game time since the last step, between the craft's tanks and
        /// the station's, live parts when the stack is loaded and saved parts when it isn't. Ends the job when it's done,
        /// when unloading reaches the Δv to keep, or when the craft or stack is gone.
        /// </summary>
        private void Step(PumpJob job)
        {
            var pieces = FuelTransfer.Pieces(job.StackId, out var stackName);
            var piece = pieces.FirstOrDefault(p => p.Name == job.Craft && !p.IsStation && p.OnPad == job.OnPad);
            // A stack that has just loaded doesn't know what's docked to it for a moment, and a craft on a pad may load after
            // its base: wait before calling it gone. The pump's time stands still meanwhile, so nothing is lost.
            if (piece == null || !job.OnPad && Loaded(job.StackId) is Vessel loading && FuelTransfer.PortsSettling(loading))
            {
                job.Missed++;
                if (job.Missed <= MissedSteps) return;
                if (piece == null)
                {
                    End(job, PumpResult.CraftGone, pieces.Count == 0 && !job.OnPad ? "Stopped: the stack is gone."
                        : "Stopped: " + job.Craft + (job.OnPad ? " has left the pad." : " isn't docked there any more."), true);
                    Debug.Log("[KspFlightPlanner] Refueler: " + job.Craft + " not found at " + job.StackName + "; there: " + string.Join(", ", pieces.Select(p => p.Name + (p.IsStation ? " (station)" : ""))));
                    return;
                }
            }
            else job.Missed = 0;
            job.StackName = stackName ?? job.StackName;
            var station = FuelTransfer.StationTanks(pieces);
            if (station.Count == 0)
            {
                End(job, PumpResult.NoTanks, "Stopped: no station tanks are ticked.", true);
                return;
            }
            // Nobody allowed to do it any more (the engineer off duty): it waits, its time standing still, and carries on after.
            if (Time.realtimeSinceStartup >= job.NextAsk)
            {
                job.NextAsk = Time.realtimeSinceStartup + AskS;
                job.Waiting = KerbinResources.JobDesk.WhyNot(job.JobId, job.StackId, job.Craft, false);
            }
            if (job.Waiting != null)
            {
                job.LastUt = Planetarium.GetUniversalTime();
                job.KgS = 0;
                job.Doing = "waiting: " + job.Waiting;
                return;
            }
            if (!job.OnPad || job.Unload)
            {
                job.KgS = -1;
                job.Doing = "";
            }
            // SAS on while fuel moves shakes a big stack: off whenever the stack is loaded, back on when the pumping ends.
            if (!job.OnPad && Loaded(job.StackId) is Vessel live && live.ActionGroups[KSPActionGroup.SAS])
            {
                SetSas(live, false);
                job.SasOff = true;
            }

            var now = Planetarium.GetUniversalTime();
            var dt = now - job.LastUt;
            if (dt <= 0)
            {
                job.LastUt = now;
                return;
            }
            if (job.OnPad && !job.Unload)
            {
                FillOnPad(job, piece, station, now, dt);
                return;
            }
            var kgs = FuelTransfer.PumpKgS(piece, out _);
            var craft = piece.Tanks(job.Pick);
            job.LastUt = now;
            if (job.Unload)
            {
                UnloadStep(job, piece, craft, station, kgs / 1000 * dt);
                return;
            }
            FuelTransfer.Pump(craft, station, false, kgs / 1000 * dt);
            FuelTransfer.Movable(craft, station, false, out var left);
            if (left <= 1e-6) EndFill(job, craft);
        }

        /// <summary>Unloads up to <paramref name="tons"/>, stopping at exactly what the craft keeps, and ends the job when nothing more can go.</summary>
        private void UnloadStep(PumpJob job, StackPiece piece, List<FuelTank> craft, List<FuelTank> station, double tons)
        {
            var n = FuelTransfer.Resources.Length;
            var was = new double[n];
            var room = new double[n];
            var density = FuelTransfer.Resources.Select(FuelTransfer.Density).ToArray();
            for (var i = 0; i < n; i++)
            {
                FuelTransfer.Totals(craft, FuelTransfer.Resources[i], out was[i], out _);
                FuelTransfer.Totals(station, FuelTransfer.Resources[i], out var b, out var bm);
                room[i] = Math.Max(0, bm - b);
            }
            var DeltaV = DeltaVHolding(piece, craft, craft.Select(t => t.Amount).ToArray());
            var held = was.ToArray();
            var moved = PumpMath.Unload(held, room, density, tons, job.KeepDv, job.KeepMono, DeltaV);
            var noRoom = moved > PumpMath.NothingT ? null : PumpMath.NoRoomFor(held, room, density, job.KeepDv, job.KeepMono, DeltaV);
            for (var i = 0; i < n; i++)
                if (was[i] > held[i]) FuelTransfer.Move(craft, station, FuelTransfer.Resources[i], was[i] - held[i]);
            // A step too short to move anything much isn't the end.
            if (noRoom == null || tons <= PumpMath.NothingT) return;
            if (noRoom.Count > 0)
                End(job, PumpResult.StationFull, "Stopped: " + job.StackName + " has no room for more " + Names(noRoom) + ".", true);
            else
                End(job, PumpResult.KeptReached, "Done: " + job.Craft + (job.Pick.IsCargo ? "'s cargo is unloaded" : " is unloaded") + (job.KeepDv > 0 || job.KeepMono > 0
                    ? ", keeping " + piece.DeltaV().ToString("0") + " m/s" + (job.KeepMono > 0 ? " and " + held[2].ToString("0") + " monopropellant" : "") : "") + ".", true);
        }

        /// <summary>
        /// The craft's Δv with other amounts of each fuel aboard, shared over its tanks as <paramref name="spread"/> is (units a
        /// tank): its tanks are set to them, read, and put back.
        /// </summary>
        private static Func<double[], double> DeltaVHolding(StackPiece piece, List<FuelTank> craft, double[] spread)
        {
            var amounts = craft.Select(t => t.Amount).ToArray();
            var which = craft.Select(t => Array.IndexOf(FuelTransfer.Resources, t.Name)).ToArray();
            var sums = new double[FuelTransfer.Resources.Length];
            for (var t = 0; t < craft.Count; t++)
                if (which[t] >= 0) sums[which[t]] += spread[t];
            return units =>
            {
                try
                {
                    for (var t = 0; t < craft.Count; t++)
                        if (which[t] >= 0) craft[t].Amount = sums[which[t]] > 0 ? spread[t] * units[which[t]] / sums[which[t]] : 0;
                    return piece.DeltaV();
                }
                finally
                {
                    for (var t = 0; t < craft.Count; t++) craft[t].Amount = amounts[t];
                }
            };
        }

        // ---------------- How long it takes ----------------

        private static double KgOfUnits(double[] units) => units.Select((u, i) => u * FuelTransfer.Density(FuelTransfer.Resources[i]) * 1000).Sum();

        /// <summary>The time a job has left (docs/DISPATCHER.md "How long it takes").</summary>
        private void Reckon(PumpJob job)
        {
            job.LeftS = double.NaN;
            job.LeftNote = "";
            if (job.Waiting != null) return;
            var pieces = FuelTransfer.Pieces(job.StackId, out _);
            var piece = pieces.FirstOrDefault(p => p.Name == job.Craft && !p.IsStation && p.OnPad == job.OnPad);
            if (piece == null) return;
            var craft = piece.Tanks(job.Pick);
            var station = FuelTransfer.StationTanks(pieces);
            var kgs = FuelTransfer.PumpKgS(piece, out _);
            if (kgs <= 0) return;
            if (job.Unload)
            {
                var held = new double[3];
                var room = new double[3];
                for (var i = 0; i < 3; i++)
                {
                    FuelTransfer.Totals(craft, FuelTransfer.Resources[i], out held[i], out _);
                    FuelTransfer.Totals(station, FuelTransfer.Resources[i], out var b, out var bm);
                    room[i] = Math.Max(0, bm - b);
                }
                job.LeftS = PumpMath.Unload(held, room, FuelTransfer.Resources.Select(FuelTransfer.Density).ToArray(), double.MaxValue, job.KeepDv, job.KeepMono,
                    DeltaVHolding(piece, craft, craft.Select(t => t.Amount).ToArray())) * 1000 / kgs;
                return;
            }
            var units = FuelTransfer.Movable(craft, station, false, out var tons);
            var stock = tons * 1000 / kgs;
            if (!job.OnPad)
            {
                job.LeftS = stock;
                return;
            }

            // On a pad: with the base loaded, what's in its tanks first, then as fast as fuel has really been coming; with nobody
            // there, what it makes on average.
            var made = MadeAt(job.StackId);
            var here = Loaded(job.StackId) != null;
            if (made == null || !made.Works)
            {
                job.LeftS = stock;
                return;
            }
            var left = new double[3];
            var enough = new double[3];
            for (var i = 0; i < 3; i++)
            {
                FuelTransfer.Totals(craft, FuelTransfer.Resources[i], out var a, out var max);
                left[i] = max - a;
                if (!double.IsNaN(job.NeedMono)) enough[i] = i < 2 ? 0.01 * max : Math.Max(0, max - job.NeedMono);
            }
            var sharing = Math.Max(1, JobsAt(job.StackId).Count(j => j.OnPad && !j.Unload && j.Waiting == null));
            var ore = made.OreS / sharing;
            var makers = made.Makers(1.0 / sharing);
            var away = PadFill.Seconds(ore, makers, left, enough);
            if (!here)
            {
                job.LeftS = away;
                job.LeftNote = "with nobody at the base";
                return;
            }
            var after = left.Select((r, i) => Math.Max(0, r - units[i])).ToArray();
            var making = PadFill.Seconds(ore, makers, after, enough);
            var measured = job.Flow.KgS;
            if (!double.IsNaN(measured) && making > 0)
            {
                if (measured < 1e-3)
                {
                    job.LeftNote = "no fuel is coming in now; about " + Span(away) + " if you leave the base";
                    return;
                }
                making *= KgOfUnits(PadFill.Rates(ore, makers, after)) / measured;
            }
            job.LeftS = stock + making;
            job.LeftNote = making <= 0 ? "" : (double.IsNaN(measured) ? "by what its drills and power should give" : "at the rate it's really coming in while you're here")
                                              + (away < 0.9 * job.LeftS ? "; about " + Span(away) + " if you leave the base" : "");
        }

        /// <summary>A length of game time, for the player.</summary>
        internal static string Span(double seconds) => KSPUtil.dateTimeFormatter.PrintTime(Math.Max(0, seconds), 2, false);

        /// <summary>
        /// How long a fill or unload that's still to come should take (s; NaN when it can't be said): the craft full before it
        /// unloads, and empty before it fills, on a pad with nobody at the base.
        /// </summary>
        internal double Forecast(uint stackId, StackPiece piece, bool unload, double keepDv, double keepMono, bool onPad, FuelPick pick)
        {
            var craft = piece.Tanks(pick);
            var full = new double[3];
            for (var i = 0; i < 3; i++) FuelTransfer.Totals(craft, FuelTransfer.Resources[i], out _, out full[i]);
            var kgs = onPad ? RefuelerSettings.Current.StandardKgS : FuelTransfer.PumpKgSDocked(piece);
            if (kgs <= 0) return double.NaN;
            if (unload)
                return PumpMath.Unload(full, full.ToArray(), FuelTransfer.Resources.Select(FuelTransfer.Density).ToArray(), double.MaxValue, keepDv, keepMono,
                    DeltaVHolding(piece, craft, craft.Select(t => t.Max).ToArray())) * 1000 / kgs;
            if (!onPad) return KgOfUnits(full) / kgs;
            var made = MadeAt(stackId);
            if (made == null || !made.Works) return double.NaN;
            return PadFill.Seconds(made.OreS, made.Makers(), full, new[] { 0.01 * full[0], 0.01 * full[1], full[2] });
        }

        /// <summary>A fill that can't go on: full, or short of something the station or base has no more of.</summary>
        private void EndFill(PumpJob job, List<FuelTank> craft)
        {
            var missing = new List<int>();
            for (var i = 0; i < FuelTransfer.Resources.Length; i++)
            {
                FuelTransfer.Totals(craft, FuelTransfer.Resources[i], out var a, out var max);
                if (max > 0 && a < max * 0.99) missing.Add(i);
            }
            if (missing.Count == 0) End(job, PumpResult.Full, "Done: " + job.Craft + (job.Pick.IsAll ? " is full." : job.Pick.IsCargo ? "'s cargo tanks are full." : " has all it was to take."), true);
            else End(job, PumpResult.NothingLeft, "Stopped filling " + job.Craft + ": " + job.StackName + "'s own tanks have no more " + Names(missing) + ".", true);
        }

        /// <summary>"oxidizer", "liquid fuel or oxidizer".</summary>
        private static string Names(IEnumerable<int> fuels) =>
            string.Join(" or ", fuels.Select(i => i == 0 ? "liquid fuel" : i == 1 ? "oxidizer" : "monopropellant").ToArray());

        private static Vessel Loaded(uint id) => FlightGlobals.Vessels?.FirstOrDefault(v => v != null && v.persistentId == id && v.loaded);

        private void RestoreSas(uint stackId)
        {
            var v = Loaded(stackId);
            if (v != null) SetSas(v, true);
            else _sasToRestore.Add(stackId);
        }

        private static void SetSas(Vessel v, bool on)
        {
            v.ActionGroups.SetGroup(KSPActionGroup.SAS, on);
            if (v == FlightGlobals.ActiveVessel)
                ScreenMessages.PostScreenMessage(on ? "Refueler: SAS back on" : "Refueler: SAS off while fuel is pumped", 4f, ScreenMessageStyle.UPPER_CENTER);
        }

        // ---------------- The save ----------------

        public override void OnSave(ConfigNode node)
        {
            foreach (var mark in StationMarks)
            {
                var n = node.AddNode("STATIONMARK");
                n.AddValue("vessel", mark.Key);
                n.AddValue("station", mark.Value);
            }
            foreach (var job in Jobs)
            {
                var n = node.AddNode("PUMP");
                n.AddValue("stack", job.StackId);
                n.AddValue("stackName", job.StackName);
                n.AddValue("craft", job.Craft);
                n.AddValue("unload", job.Unload);
                n.AddValue("keep", job.KeepDv.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("keepMono", job.KeepMono.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("lastUt", job.LastUt.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("sasOff", job.SasOff);
                n.AddValue("onPad", job.OnPad);
                n.AddValue("fuels", job.Pick.Fuels);
                n.AddValue("tanks", job.Pick.Tanks);
            }
            foreach (var end in _ended)
            {
                var n = node.AddNode("ENDED");
                n.AddValue("stack", end.StackId);
                n.AddValue("craft", end.Craft);
                n.AddValue("unload", end.Unload);
                n.AddValue("result", end.Result);
                n.AddValue("pick", end.Pick);
                n.AddValue("note", end.Note);
                n.AddValue("ut", end.Ut.ToString("R", CultureInfo.InvariantCulture));
            }
            foreach (var made in _made)
            {
                var n = node.AddNode("MADE");
                n.AddValue("base", made.Key);
                made.Value.Save(n);
            }
            foreach (var id in _sasToRestore) node.AddNode("SASRESTORE").AddValue("stack", id);
        }

        public override void OnLoad(ConfigNode node)
        {
            StationMarks.Clear();
            foreach (var n in node.GetNodes("STATIONMARK"))
                if (n.GetValue("vessel") is string name && bool.TryParse(n.GetValue("station"), out var station)) StationMarks[name] = station;
            Jobs.Clear();
            foreach (var n in node.GetNodes("PUMP"))
            {
                if (!uint.TryParse(n.GetValue("stack"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || string.IsNullOrEmpty(n.GetValue("craft"))) continue;
                bool.TryParse(n.GetValue("unload"), out var unload);
                bool.TryParse(n.GetValue("sasOff"), out var sasOff);
                bool.TryParse(n.GetValue("onPad"), out var onPad);
                double.TryParse(n.GetValue("keep"), NumberStyles.Float, CultureInfo.InvariantCulture, out var keep);
                double.TryParse(n.GetValue("keepMono"), NumberStyles.Float, CultureInfo.InvariantCulture, out var keepMono);
                if (!double.TryParse(n.GetValue("lastUt"), NumberStyles.Float, CultureInfo.InvariantCulture, out var lastUt)) lastUt = Planetarium.GetUniversalTime();
                Jobs.Add(new PumpJob { StackId = id, StackName = n.GetValue("stackName") ?? "", Craft = n.GetValue("craft"), Unload = unload, KeepDv = keep, KeepMono = keepMono, LastUt = lastUt, SasOff = sasOff, OnPad = onPad, Pick = new FuelPick(n.GetValue("fuels"), n.GetValue("tanks")) });
            }
            _ended.Clear();
            foreach (var n in node.GetNodes("ENDED"))
                if (uint.TryParse(n.GetValue("stack"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var at) && Enum.TryParse(n.GetValue("result"), out PumpResult result))
                    _ended.Add(new PumpEnd
                    {
                        StackId = at, Craft = n.GetValue("craft") ?? "", Unload = n.GetValue("unload") == "True", Result = result, Pick = n.GetValue("pick") ?? FuelPick.All.Key, Note = n.GetValue("note") ?? "",
                        Ut = double.TryParse(n.GetValue("ut"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ut) ? ut : 0,
                    });
            _made.Clear();
            foreach (var n in node.GetNodes("MADE"))
                if (uint.TryParse(n.GetValue("base"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var home)) _made[home] = BaseProduction.Load(n);
            _sasToRestore.Clear();
            foreach (var n in node.GetNodes("SASRESTORE"))
                if (uint.TryParse(n.GetValue("stack"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) _sasToRestore.Add(id);
        }
    }
}
