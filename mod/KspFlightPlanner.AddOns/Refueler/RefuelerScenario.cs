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
        internal double LastUt;

        /// <summary>The pump switched the stack's SAS off (to be put back on when it ends).</summary>
        internal bool SasOff;

        /// <summary>
        /// The craft stands on a landing pad: filling goes on until it's full, waiting for the base to make more, and with
        /// nobody at the base it gets what the base would make. docs/LANDING-PAD.md "The fuel line".
        /// </summary>
        internal bool OnPad;

        /// <summary>Fuel reaching the craft now (kg/s), and what the line is doing. Not saved.</summary>
        internal double KgS = -1;
        internal string Doing = "";

        /// <summary>Steps in a row the craft hasn't been found: it can be out of the list for a moment while its stack or a scene loads. Not saved.</summary>
        internal int Missed;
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

        /// <summary>How each stack's last pumping ended ("Done: …", "Stopped: …"), for the windows. Not saved.</summary>
        private readonly Dictionary<uint, string> _notes = new Dictionary<uint, string>();

        /// <summary>The pump runs this often (real seconds); it moves fuel by game time, so how often doesn't change how much.</summary>
        private const float StepS = 0.25f;

        /// <summary>Unloading moves at most this much game time per check of the Δv to keep, so it can't run far past it.</summary>
        private const double UnloadSliceS = 60;

        private float _nextStep;

        public override void OnAwake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ---------------- Jobs ----------------

        internal PumpJob JobAt(uint stackId) => Jobs.FirstOrDefault(j => j.StackId == stackId);

        internal string NoteAt(uint stackId) => _notes.TryGetValue(stackId, out var note) ? note : null;

        /// <summary>Starts filling or unloading a craft docked at a stack (one job per stack: a running one is replaced).</summary>
        internal void Start(uint stackId, string stackName, string craft, bool unload, double keepDv, double keepMono = 0, bool onPad = false)
        {
            Jobs.RemoveAll(j => j.StackId == stackId);
            _notes.Remove(stackId);
            Jobs.Add(new PumpJob { StackId = stackId, StackName = stackName ?? "", Craft = craft, Unload = unload, KeepDv = keepDv, KeepMono = Math.Max(0, keepMono), LastUt = Planetarium.GetUniversalTime(), OnPad = onPad });
            _nextStep = 0;
        }

        /// <summary>Room left in a craft's tanks (t).</summary>
        internal static double RoomTons(StackPiece piece)
        {
            double tons = 0;
            var tanks = piece.Tanks();
            foreach (var r in FuelTransfer.Resources)
            {
                FuelTransfer.Totals(tanks, r, out var a, out var max);
                tons += (max - a) * FuelTransfer.Density(r);
            }
            return tons;
        }

        /// <summary>Why a craft on a pad can't be filled now, or null: with nobody at a base never seen working, there's no rate to go by.</summary>
        internal string WhyNotFill(uint stackId, StackPiece piece, bool unload) =>
            piece.OnPad && !unload && MadeAt(stackId) == null && Loaded(stackId) == null
                ? "What this base makes hasn't been measured yet: go to it once with the pad set up, then this works from anywhere." : null;

        internal void Stop(uint stackId, string note)
        {
            var job = JobAt(stackId);
            if (job != null) End(job, note, false);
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

        private void End(PumpJob job, string note, bool tell)
        {
            Jobs.Remove(job);
            // Only a warp-to still under way: one the player has since cancelled or changed is theirs.
            if (_warpFor == job && TimeWarp.fetch != null && TimeWarp.fetch.CancelAutoWarp() && TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, true);
            if (_warpFor == job) _warpFor = null;
            _notes[job.StackId] = note;
            if (job.SasOff) RestoreSas(job.StackId);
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
                try { Step(job); }
                catch (Exception e)
                {
                    Debug.LogWarning("[KspFlightPlanner] Refueler: " + e);
                    End(job, "Stopped: something went wrong (see the log).", true);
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
            var craft = piece.Tanks();
            var made = MadeAt(job.StackId);
            var works = made != null && made.Works;
            var here = Loaded(job.StackId) != null;
            double[] Room() => FuelTransfer.Resources.Select(r =>
            {
                FuelTransfer.Totals(craft, r, out var a, out var max);
                return max - a;
            }).ToArray();
            double KgOf(double[] units) => units.Select((u, i) => u * FuelTransfer.Density(FuelTransfer.Resources[i]) * 1000).Sum();

            if (here || !works)
            {
                var kgs = FuelTransfer.PumpKgS(piece, out _);
                var kg = FuelTransfer.Pump(craft, station, false, kgs / 1000 * dt) * 1000;
                job.LastUt = now;
                FuelTransfer.Movable(craft, station, false, out var left);
                var making = works ? KgOf(PadFill.Rates(made.OreS, made.Makers(), Room())) : 0;
                if (left <= 1e-6 && making <= 0)
                {
                    End(job, "Done: " + job.Craft + " is full, or the base has no more to give it.", true);
                    return;
                }
                // Drained as fast as it's made: say the rate it's made at, not the pump's.
                var dry = left * 1000 < kgs;
                job.KgS = dry ? Math.Min(making, kgs) : kgs;
                job.Doing = dry ? "taking fuel as the base makes it" : "pumping from the base's tanks";
                if (dry && kg <= 0 && making <= 0) job.Doing = "waiting for the base to make more";
                return;
            }
            var fuel = PadFill.Make(dt, made.OreS, made.Makers(), Room());
            for (var i = 0; i < fuel.Length; i++) FuelTransfer.Put(craft, FuelTransfer.Resources[i], fuel[i]);
            job.LastUt = now;
            job.KgS = KgOf(PadFill.Rates(made.OreS, made.Makers(), Room()));
            job.Doing = "taking what the base makes" + (made.PowerShare < 0.995 ? " (its power runs the drills and converters " + (made.PowerShare * 100).ToString("0") + "% of the time)" : "");
            if (job.KgS <= 0) End(job, "Done: " + job.Craft + " is full of what the base makes.", true);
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
                    End(job, pieces.Count == 0 && !job.OnPad ? "Stopped: the stack is gone."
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
                End(job, "Stopped: no station tanks are ticked.", true);
                return;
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
            var craft = piece.Tanks();
            if (!job.Unload)
            {
                FuelTransfer.Pump(craft, station, false, kgs / 1000 * dt);
                job.LastUt = now;
            }
            else
            {
                // A slice at a time, the Δv checked before each; in a big time-warp step it catches up over the next steps.
                for (var i = 0; i < 50 && job.LastUt < now; i++)
                {
                    if (piece.DeltaV() <= job.KeepDv)
                    {
                        End(job, "Stopped: " + job.Craft + " keeps " + job.KeepDv.ToString("0") + " m/s.", true);
                        return;
                    }
                    var slice = Math.Min(UnloadSliceS, now - job.LastUt);
                    FuelTransfer.Pump(craft, station, true, kgs / 1000 * slice, job.KeepMono);
                    job.LastUt += slice;
                    FuelTransfer.Movable(craft, station, true, out var still, job.KeepMono);
                    if (still <= 1e-6) break;
                }
            }
            FuelTransfer.Movable(craft, station, job.Unload, out var left, job.KeepMono);
            if (left <= 1e-6)
                End(job, job.Unload ? "Done: " + job.Craft + " is empty" + (job.KeepMono > 0 ? " (keeping " + job.KeepMono.ToString("0") + " monopropellant)" : "") + " or the station's tanks are full." : "Done: " + job.Craft + " is full or the station's tanks are empty.", true);
        }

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
                Jobs.Add(new PumpJob { StackId = id, StackName = n.GetValue("stackName") ?? "", Craft = n.GetValue("craft"), Unload = unload, KeepDv = keep, KeepMono = keepMono, LastUt = lastUt, SasOff = sasOff, OnPad = onPad });
            }
            _made.Clear();
            foreach (var n in node.GetNodes("MADE"))
                if (uint.TryParse(n.GetValue("base"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var home)) _made[home] = BaseProduction.Load(n);
            _sasToRestore.Clear();
            foreach (var n in node.GetNodes("SASRESTORE"))
                if (uint.TryParse(n.GetValue("stack"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) _sasToRestore.Add(id);
        }
    }
}
