using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KSP.UI.Screens;
using KspFlightPlanner.Refueler;
using KspFlightPlanner.Traffic;
using UnityEngine;

namespace KspFlightPlanner.Dispatcher
{
    /// <summary>The craft of a step as it is in the game: a vessel of its own, or a piece of the stack it's docked in.</summary>
    internal sealed class FoundCraft
    {
        /// <summary>The vessel its parts are in: its own, or the stack's.</summary>
        internal Vessel Vessel;
        internal StackPiece Piece;
        internal bool Docked;

        internal string Name => Docked ? Piece.Name : Vessel.vesselName;
    }

    /// <summary>What a run last came to, not kept in the save.</summary>
    internal sealed class RunNow
    {
        internal Verdict Verdict;

        /// <summary>Looks in a row the craft wasn't found: it can be out of the list for a moment while something loads.</summary>
        internal int Missed;

        /// <summary>When the planner took the plan on, and when it last failed (real time).</summary>
        internal float ClaimedAt = -1000, ProblemAt = -1000;

        /// <summary>When each step should be over; null while nothing can be said.</summary>
        internal StepTime[] Times;

        /// <summary>How long the pumping steps to come should take (s), worked out now and then (real time).</summary>
        internal readonly Dictionary<int, double> Pumps = new Dictionary<int, double>();
        internal float PumpsAt = -1000;

        /// <summary>The planner's word on the trips to come, by step.</summary>
        internal readonly Dictionary<int, TripForecast> Trips = new Dictionary<int, TripForecast>();
    }

    /// <summary>A trip to come, as the planner reckons it: begun at StartUt it's over at EndUt (NaN: it can't say).</summary>
    internal sealed class TripForecast
    {
        internal double StartUt, EndUt = double.NaN;

        /// <summary>When the planner was last asked (real time).</summary>
        internal float AskedAt;
    }

    /// <summary>
    /// Runs the planner's automations in the game (docs/DISPATCHER.md): every second it looks at each running one's step
    /// (<see cref="RunLogic"/> decides), starts the pump or asks the planner for a trip, goes on when the step is done, and
    /// says what's in the way. Steps are done by the add-ons that do them by hand too: the Refueler, and Traffic Control.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.TRACKSTATION, GameScenes.SPACECENTER)]
    public sealed class DispatcherScenario : ScenarioModule
    {
        internal static DispatcherScenario Instance { get; private set; }

        internal AutoBook Book = new AutoBook();
        internal readonly List<RunState> Runs = new List<RunState>();
        private readonly Dictionary<long, RunNow> _now = new Dictionary<long, RunNow>();

        private const float LookS = 1;

        /// <summary>After a scene loads, crafts and ports settle first (real s).</summary>
        private const float SettleS = 5;

        private const int MissedLooks = 10;

        /// <summary>The planner not asking for this long (real s) isn't there.</summary>
        private const float SilentS = 20;

        /// <summary>A plan taken on and not started by then is asked for again; one that failed is tried again (real s).</summary>
        private const float ClaimS = 60, RetryS = 60;

        /// <summary>A trip to come is reckoned again when its start has moved this much (game s), at most this often (real s).</summary>
        private const double ForecastMovedS = 900;
        private const float ForecastEveryS = 30;

        private float _nextLook, _askedAt;

        public override void OnAwake()
        {
            Instance = this;
            _nextLook = Time.realtimeSinceStartup + SettleS;
            _askedAt = Time.realtimeSinceStartup;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ---------------- The save ----------------

        private static string R(double x) => x.ToString("R", CultureInfo.InvariantCulture);

        public override void OnSave(ConfigNode node)
        {
            node.AddValue("stamp", Book.Stamp);
            // A line's fields are values of their own, each after a "|": KSP trims a value, and an empty one may not come back.
            foreach (var line in Book.Lines)
            {
                var n = node.AddNode("LINE");
                foreach (var f in line.Split('\t')) n.AddValue("f", "|" + f);
            }
            foreach (var r in Runs)
            {
                var n = node.AddNode("RUN");
                n.AddValue("automation", r.AutoId.ToString(CultureInfo.InvariantCulture));
                n.AddValue("running", r.Running);
                n.AddValue("stopAfterStep", r.StopAfterStep);
                n.AddValue("step", r.Step);
                n.AddValue("stepUt", R(r.StepUt));
                n.AddValue("trips", r.Trips);
                n.AddValue("token", r.Token);
                n.AddValue("approved", r.Approved);
                n.AddValue("tripSeen", r.TripSeen);
                if (!double.IsNaN(r.ExpectEndUt)) n.AddValue("expectEnd", R(r.ExpectEndUt));
                n.AddValue("fuelT", R(r.FuelT));
                n.AddValue("fuelUt", R(r.FuelUt));
                foreach (var a in r.Alerts)
                {
                    var an = n.AddNode("ALERT");
                    an.AddValue("key", a.Key);
                    an.AddValue("level", a.Level.ToString());
                    an.AddValue("text", Clean(a.Text));
                    an.AddValue("fix", Clean(a.Fix));
                    an.AddValue("since", R(a.SinceUt));
                    if (!a.Active) an.AddValue("cleared", R(a.ClearedUt));
                }
            }
        }

        public override void OnLoad(ConfigNode node)
        {
            Book = AutoBook.Parse(node.GetValue("stamp"), node.GetNodes("LINE").Select(n => string.Join("\t", n.GetValues("f").Select(f => f.Substring(Math.Min(1, f.Length))).ToArray()))) ?? new AutoBook();
            Runs.Clear();
            _now.Clear();
            double D(ConfigNode n, string key, double otherwise) => double.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : otherwise;
            foreach (var n in node.GetNodes("RUN"))
            {
                if (!long.TryParse(n.GetValue("automation"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
                var run = new RunState
                {
                    AutoId = id, Running = n.GetValue("running") == "True", StopAfterStep = n.GetValue("stopAfterStep") == "True",
                    Step = (int)D(n, "step", 0), StepUt = D(n, "stepUt", 0), Trips = (int)D(n, "trips", 0), Token = (int)D(n, "token", 1),
                    Approved = n.GetValue("approved") == "True", TripSeen = n.GetValue("tripSeen") == "True", FuelT = D(n, "fuelT", -1), FuelUt = D(n, "fuelUt", 0),
                    ExpectEndUt = D(n, "expectEnd", double.NaN),
                };
                foreach (var a in n.GetNodes("ALERT"))
                    run.Alerts.Add(new RunAlert
                    {
                        Key = a.GetValue("key") ?? "", Text = a.GetValue("text") ?? "", Fix = a.GetValue("fix") ?? "", SinceUt = D(a, "since", 0), ClearedUt = D(a, "cleared", double.NaN),
                        Level = a.GetValue("level") == "Blocked" ? AlertLevel.Blocked : a.GetValue("level") == "Warning" ? AlertLevel.Warning : AlertLevel.Note,
                    });
                Runs.Add(run);
            }
        }

        /// <summary>One line, without what KSP's save format or a tab-separated answer can't hold.</summary>
        internal static string Clean(string text) =>
            (text ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Replace('{', '(').Replace('}', ')').Replace("//", "/ /").Trim();

        // ---------------- Asked by the planner ----------------

        internal RunState RunOf(long autoId)
        {
            var run = Runs.FirstOrDefault(r => r.AutoId == autoId);
            if (run == null) Runs.Add(run = new RunState { AutoId = autoId });
            return run;
        }

        internal RunNow NowOf(long autoId) => _now.TryGetValue(autoId, out var now) ? now : _now[autoId] = new RunNow();

        /// <summary>New automations from the planner: runs of those deleted are dropped, the others keep their step.</summary>
        internal void Take(AutoBook book)
        {
            Book = book;
            Runs.RemoveAll(r => book.Find(r.AutoId) == null);
            _now.Clear();
            foreach (var r in Runs) r.Step = Math.Max(0, Math.Min(r.Step, book.Find(r.AutoId).Steps.Count - 1));
            LookSoon();
        }

        internal void LookSoon() => _nextLook = Math.Min(_nextLook, Time.realtimeSinceStartup + 0.1f);

        internal static string ActionOf(AutoStep step)
        {
            var action = Jobs.JobsScenario.Instance?.Book.Jobs.FirstOrDefault(j => j.Id == step.JobId)?.Action;
            return string.IsNullOrEmpty(action) ? step.JobId : action;
        }

        /// <summary>Pauses: a craft in flight flies on, a pump stops.</summary>
        internal void Pause(AutoEntry auto, RunState run)
        {
            run.Running = run.StopAfterStep = false;
            var step = auto.Steps[run.Step];
            if (!RunLogic.IsTrip(ActionOf(step)) && Look(step, ActionOf(step), out _, out var place, out var piece) != null && piece != null)
                RefuelerScenario.Instance?.Stop(place.persistentId, piece.Name, "Paused in the Dispatcher.");
            RunLogic.Merge(run, new RunAlert[0], Planetarium.GetUniversalTime());
        }

        /// <summary>The step the craft is at now, or -1.</summary>
        internal int Find(AutoEntry auto) =>
            RunLogic.Find(auto.Steps.Select(ActionOf).ToList(), auto.Steps, auto.Steps.Select(s => Look(s, ActionOf(s), out _, out _, out _) ?? new Seen()).ToList());

        /// <summary>
        /// The trips the planner is asked to plan now, one tab-separated line each: automation id, token, 1 to fly it (0: only
        /// say what it would be, for the player's yes), kind ("liftoff", "meet" or "land"), game time, craft, target, Δv
        /// (m/s), thrust over its weight on the body's surface; then where it starts and where it's going, each as body and
        /// orbit (as TrafficService's Elements), or body, latitude, longitude, height (m) and zeros on the ground.
        /// </summary>
        internal List<string> Requests()
        {
            var real = Time.realtimeSinceStartup;
            _askedAt = real;
            var list = new List<string>();
            foreach (var run in Runs.Where(r => r.Running))
            {
                var auto = Book.Find(run.AutoId);
                var now = NowOf(run.AutoId);
                if (auto == null || now.Verdict?.Act != RunAct.AskPlan || real - now.ClaimedAt < ClaimS || run.Problem.Length > 0 && real - now.ProblemAt < RetryS) continue;
                var step = auto.Steps[run.Step];
                if (Look(step, ActionOf(step), out var craft, out var place, out _) == null || craft == null || place == null) continue;
                try
                {
                    if (Request(auto, run, ActionOf(step) == "land", craft, place) is string line) list.Add(line);
                }
                catch (Exception e) { Debug.LogWarning("[KspFlightPlanner] Dispatcher, trip request: " + e); }
            }
            return list;
        }

        private static string Request(AutoEntry auto, RunState run, bool land, FoundCraft craft, Vessel place)
        {
            string Ground(CelestialBody body, double lat, double lon, double alt) => string.Join("\t", new[] { body.bodyName, R(lat), R(lon), R(alt), "0", "0", "0", "0" });
            var v = craft.Vessel;
            string kind, from, to, target;
            if (land)
            {
                var pad = FreePad(place, v.persistentId, out _);
                if (pad == null) return null;
                kind = "land";
                target = pad.Name;
                from = TrafficService.Elements(v.orbitDriver.orbit);
                to = Ground(pad.Body, pad.Lat, pad.Lon, pad.DeckAlt);
            }
            else
            {
                kind = v.LandedOrSplashed ? "liftoff" : "meet";
                target = place.vesselName;
                from = v.LandedOrSplashed ? Ground(v.mainBody, v.latitude, v.longitude, v.altitude) : TrafficService.Elements(v.orbitDriver.orbit);
                to = TrafficService.Elements(place.orbitDriver.orbit);
            }
            Power(craft, (land ? place : v).mainBody, out var dv, out var twr);
            return string.Join("\t", new[]
            {
                auto.Id.ToString(CultureInfo.InvariantCulture), run.Token.ToString(CultureInfo.InvariantCulture), run.Approved || !auto.AskBeforeTrips ? "1" : "0", kind,
                R(Planetarium.GetUniversalTime()), craft.Name, target, R(dv), R(twr), from, to,
            });
        }

        /// <summary>The Δv a craft has (m/s), and its thrust over its weight on a body's surface.</summary>
        private static void Power(FoundCraft craft, CelestialBody home, out double dv, out double twr)
        {
            var v = craft.Vessel;
            Ships.Engine engine;
            double mass;
            if (craft.Docked && craft.Piece.Parts.Count > 0)
            {
                dv = Ships.DeltaVLeft(craft.Piece.Parts, out engine);
                mass = craft.Piece.Parts.Sum(p => p.mass + p.GetResourceMass());
            }
            else if (craft.Docked)
            {
                dv = Ships.DeltaVLeft(craft.Piece.Saved, out engine);
                mass = craft.Piece.Saved.Sum(p => p.mass + p.resources.Sum(r => r.amount * (PartResourceLibrary.Instance.GetDefinition(r.resourceName)?.density ?? 0)));
            }
            else
            {
                dv = Ships.DeltaVLeft(v, out engine);
                mass = Ships.Mass(v);
            }
            var g = home.gravParameter / (home.Radius * home.Radius);
            twr = engine == null || mass <= 0 ? 0 : engine.ThrustKn / mass / g;
        }

        // ---------------- How long it takes (docs/DISPATCHER.md) ----------------

        /// <summary>
        /// The trips to come whose length the planner is asked for, as <see cref="Requests"/> but with the step in the token's
        /// place and the time the trip should begin; fuel is taken as enough.
        /// </summary>
        internal List<string> ForecastRequests()
        {
            var real = Time.realtimeSinceStartup;
            var list = new List<string>();
            foreach (var run in Runs.Where(r => r.Running))
            {
                var auto = Book.Find(run.AutoId);
                var now = NowOf(run.AutoId);
                if (auto == null || now.Times == null || now.Times.Length != auto.Steps.Count) continue;
                for (var i = 0; i < auto.Steps.Count; i++)
                {
                    var start = now.Times[i].StartUt;
                    if (i == run.Step || !IsTripStep(auto, i) || double.IsNaN(start)) continue;
                    if (now.Trips.TryGetValue(i, out var had) && (Math.Abs(had.StartUt - start) < ForecastMovedS || real - had.AskedAt < ForecastEveryS)) continue;
                    try
                    {
                        if (ForecastRequest(auto, i, start) is string line) list.Add(line);
                    }
                    catch (Exception e) { Debug.LogWarning("[KspFlightPlanner] Dispatcher, forecast: " + e); }
                }
            }
            return list;
        }

        private static bool IsTripStep(AutoEntry auto, int i) => RunLogic.IsTrip(ActionOf(auto.Steps[i]));

        private static string ForecastRequest(AutoEntry auto, int i, double start)
        {
            var step = auto.Steps[i];
            var before = auto.Steps[(i + auto.Steps.Count - 1) % auto.Steps.Count];
            var place = Ships.Find(step.PlaceId) ?? ByName(step.PlaceName);
            var from = Ships.Find(before.PlaceId) ?? ByName(before.PlaceName);
            var craft = FindCraft(step, place);
            if (place == null || from == null || craft == null) return null;
            string Ground(CelestialBody body, double lat, double lon, double alt) => string.Join("\t", new[] { body.bodyName, R(lat), R(lon), R(alt), "0", "0", "0", "0" });
            string Spot(Vessel at) => LandingPad.Pads.All().Where(p => p.BaseId == at.persistentId).OrderBy(p => p.Number).FirstOrDefault() is LandingPad.Pad pad
                ? Ground(pad.Body, pad.Lat, pad.Lon, pad.DeckAlt) : Ground(at.mainBody, at.latitude, at.longitude, at.altitude);
            var land = ActionOf(step) == "land";
            if (land && from.LandedOrSplashed || !land && place.LandedOrSplashed) return null;
            Power(craft, (land ? place : from).mainBody, out _, out var twr);
            return string.Join("\t", new[]
            {
                auto.Id.ToString(CultureInfo.InvariantCulture), i.ToString(CultureInfo.InvariantCulture), "0", land ? "land" : from.LandedOrSplashed ? "liftoff" : "meet",
                R(start), craft.Name, place.vesselName, "1E6", R(twr),
                from.LandedOrSplashed ? Spot(from) : TrafficService.Elements(from.orbitDriver.orbit), land ? Spot(place) : TrafficService.Elements(place.orbitDriver.orbit),
            });
        }

        /// <summary>The planner's answer: a trip begun at startUt is over at endUt (not after it: it can't say).</summary>
        internal void Forecast(long autoId, int step, double startUt, double endUt) =>
            NowOf(autoId).Trips[step] = new TripForecast { StartUt = startUt, EndUt = endUt > startUt ? endUt : double.NaN, AskedAt = Time.realtimeSinceStartup };

        /// <summary>When the step under way and those after it should be over.</summary>
        private static void Reckon(AutoEntry auto, RunState run, RunNow now, Seen seen, string action, PumpJob job)
        {
            var end = double.NaN;
            var state = now.Verdict.State;
            if (RunLogic.IsTrip(action))
            {
                if (seen.Trip == TripState.Active) end = double.IsNaN(seen.TripEndUt) ? run.ExpectEndUt : seen.TripEndUt;
                else if (state == StepState.NeedsYou || run.TripSeen && state != StepState.Blocked) end = run.ExpectEndUt;
            }
            else if (job != null && state == StepState.Working) end = seen.Now + job.LeftS;
            if (end < seen.Now) end = double.NaN; // overdue: nothing to go by any more

            var real = Time.realtimeSinceStartup;
            if (real - now.PumpsAt > ForecastEveryS)
            {
                now.PumpsAt = real;
                now.Pumps.Clear();
                for (var i = 0; i < auto.Steps.Count; i++)
                    if (i != run.Step && !IsTripStep(auto, i)) now.Pumps[i] = PumpTakes(auto.Steps[i]);
            }
            now.Times = RunLogic.Times(auto.Steps.Count, run.Step, auto.Repeats, seen.Now, end, (i, start) =>
            {
                if (now.Pumps.TryGetValue(i, out var takes)) return takes;
                if (!now.Trips.TryGetValue(i, out var trip) || !(trip.EndUt > start)) return double.NaN;
                return Math.Abs(trip.StartUt - start) < 2 * ForecastMovedS ? trip.EndUt - start : double.NaN;
            });
            now.Times[run.Step].Note = job != null && !double.IsNaN(end) || job != null && double.IsNaN(job.LeftS) ? job.LeftNote : "";
        }

        private static double PumpTakes(AutoStep step)
        {
            var pump = RefuelerScenario.Instance;
            var place = Ships.Find(step.PlaceId) ?? ByName(step.PlaceName);
            var craft = FindCraft(step, place);
            if (pump == null || place == null || craft == null) return double.NaN;
            try
            {
                return pump.Forecast(place.persistentId, craft.Piece, ActionOf(step) == "unload", step.Number("keepDv", 0), step.Number("keepMono", 0),
                    LandingPad.Pads.All().Any(p => p.BaseId == place.persistentId));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[KspFlightPlanner] Dispatcher, how long pumping takes: " + e);
                return double.NaN;
            }
        }

        /// <summary>The automations running a trip step (or a pumping one) now, for the windows in the game.</summary>
        internal IEnumerable<KeyValuePair<AutoEntry, RunState>> Under(bool trip) =>
            Runs.Where(r => r.Running).Select(r => new KeyValuePair<AutoEntry, RunState>(Book.Find(r.AutoId), r))
                .Where(p => p.Key != null && p.Value.Step < p.Key.Steps.Count && IsTripStep(p.Key, p.Value.Step) == trip);

        // ---------------- The runner ----------------

        private void Update()
        {
            if (Time.realtimeSinceStartup < _nextLook) return;
            _nextLook = Time.realtimeSinceStartup + LookS;
            // The space centre can have no crafts to look at: everything stands as it is till there are.
            if (FlightGlobals.Vessels == null || FlightGlobals.Vessels.Count == 0) return;
            foreach (var run in Runs.Where(r => r.Running).ToList())
            {
                var auto = Book.Find(run.AutoId);
                if (auto == null || auto.Steps.Count == 0) continue;
                try { Step(auto, run); }
                catch (Exception e)
                {
                    run.Running = false;
                    Debug.LogException(e);
                    Tell(auto, run, RunLogic.Merge(run, new[]
                    {
                        new RunAlert { Key = "error", Level = AlertLevel.Blocked, Text = "Something went wrong in the add-on, so it's paused (see KSP.log): " + e.Message, Fix = "Press Run to try again." },
                    }, Planetarium.GetUniversalTime()));
                }
            }
        }

        private void Step(AutoEntry auto, RunState run)
        {
            run.Step = Math.Max(0, Math.Min(run.Step, auto.Steps.Count - 1));
            var step = auto.Steps[run.Step];
            var action = ActionOf(step);
            var seen = Look(step, action, out var craft, out var place, out var piece);
            if (seen == null) return; // ports settling
            var now = NowOf(run.AutoId);
            if (!seen.CraftFound || !seen.PlaceFound)
            {
                if (++now.Missed < MissedLooks) return;
            }
            else now.Missed = 0;
            // Renamed since: the parts say who it is.
            if (craft != null) step.CraftName = craft.Name;
            var v = now.Verdict = RunLogic.Decide(step, action, auto.AskBeforeTrips, run, seen);
            Tell(auto, run, RunLogic.Merge(run, v.Alerts, seen.Now));
            var pump = RefuelerScenario.Instance;
            var job = piece == null ? null : pump?.JobAt(place.persistentId, piece.Name);
            if (job != null && action == "fill" && !job.Unload) job.NeedMono = step.Number("needMono", RunLogic.DefaultMono);
            Reckon(auto, run, now, seen, action, job);
            switch (v.Act)
            {
                case RunAct.StartPump when pump != null:
                    pump.Start(place.persistentId, place.vesselName, piece.Name, action == "unload", step.Number("keepDv", 0), step.Number("keepMono", 0), piece.OnPad);
                    break;
                case RunAct.StopPump when pump != null:
                    pump.Stop(place.persistentId, piece.Name, "Done: the Dispatcher goes on.");
                    break;
            }
            if (v.State != StepState.Done) return;
            var goesOn = RunLogic.Advance(run, auto.Steps.Count, auto.Repeats, seen.Now);
            now.Verdict = null;
            now.Times = null;
            now.PumpsAt = -1000;
            now.ClaimedAt = now.ProblemAt = -1000;
            var next = auto.Steps[run.Step];
            var told = auto.Name + ": step done. " + (goesOn ? "Next: " + NameOf(next) + "." : "Paused before: " + NameOf(next) + ".");
            Debug.Log("[KspFlightPlanner] Dispatcher, " + told);
            ScreenMessages.PostScreenMessage(told, 6f, ScreenMessageStyle.UPPER_CENTER);
            // A trip is planned from now, and its window may be soon: time stands at 1× for it.
            if (goesOn && RunLogic.IsTrip(ActionOf(next))) CourseCheck.StopWarp();
            LookSoon();
        }

        internal static string NameOf(AutoStep step)
        {
            switch (ActionOf(step))
            {
                case "fill": return "fill " + step.CraftName + " at " + step.PlaceName;
                case "unload": return "unload " + step.CraftName + " at " + step.PlaceName;
                case "dock": return "fly " + step.CraftName + " to " + step.PlaceName;
                case "land": return "land " + step.CraftName + " at " + step.PlaceName;
                default: return step.JobId + " " + step.CraftName;
            }
        }

        /// <summary>New alerts, on screen and in KSP's messages; one that blocks stops time warp.</summary>
        private static void Tell(AutoEntry auto, RunState run, List<RunAlert> fresh)
        {
            foreach (var a in fresh)
            {
                Debug.Log("[KspFlightPlanner] Dispatcher, " + auto.Name + ", " + a.Level + ": " + a.Text);
                if (a.Level == AlertLevel.Note) continue;
                ScreenMessages.PostScreenMessage(auto.Name + ": " + a.Text, 10f, ScreenMessageStyle.UPPER_CENTER);
                if (a.Level != AlertLevel.Blocked) continue;
                CourseCheck.StopWarp();
                if (MessageSystem.Instance != null)
                    MessageSystem.Instance.AddMessage(new MessageSystem.Message("Dispatcher: " + auto.Name, a.Text + "\n\n" + a.Fix, MessageSystemButton.MessageButtonColor.ORANGE, MessageSystemButton.ButtonIcons.ALERT));
            }
        }

        // ---------------- Looking ----------------

        /// <summary>What there is to see for a step; null while docking ports settle after loading (look again in a moment).</summary>
        private static Seen Look(AutoStep step, string action, out FoundCraft craft, out Vessel place, out StackPiece piece)
        {
            piece = null;
            place = Ships.Find(step.PlaceId) ?? ByName(step.PlaceName);
            craft = null;
            if (place != null && place.loaded && FuelTransfer.PortsSettling(place)) return null;
            craft = FindCraft(step, place);
            var seen = new Seen { Now = Planetarium.GetUniversalTime(), PlaceFound = place != null, CraftFound = craft != null };
            if (craft == null || place == null) return seen;
            var v = craft.Vessel;
            var id = v.persistentId;
            var body = v.mainBody != null ? v.mainBody.bodyName : "?";
            seen.OnPad = !craft.Docked && LandingPad.Pads.CraftAt(place.persistentId).Any(c => c.Value.Id == id);
            seen.AtPlace = seen.OnPad || craft.Docked && v == place;
            seen.Landed = !craft.Docked && v.LandedOrSplashed && !seen.OnPad;
            seen.Where = craft.Docked ? "docked at " + v.vesselName : v.LandedOrSplashed ? "on the ground on " + body : "in space near " + body;

            var tanks = craft.Piece.Tanks();
            double Share(string resource)
            {
                FuelTransfer.Totals(tanks, resource, out var amount, out var max);
                return max > 0 ? amount / max : 1;
            }
            seen.LiquidShare = Share("LiquidFuel");
            seen.OxidizerShare = Share("Oxidizer");
            FuelTransfer.Totals(tanks, "MonoPropellant", out seen.Mono, out seen.MonoMax);
            seen.FuelT = tanks.Sum(t => t.Amount * FuelTransfer.Density(t.Name));
            seen.DeltaV = craft.Piece.DeltaV();
            if (RunLogic.IsTrip(action)) LookTrip(seen, craft, place, action == "land");
            else if (seen.AtPlace) piece = LookPump(seen, craft, place, action == "unload");
            return seen;
        }

        /// <summary>From where braking is planned to touchdown (s), about.</summary>
        private const double BrakingS = 180;

        private static StackPiece LookPump(Seen seen, FoundCraft craft, Vessel place, bool unload)
        {
            var pump = RefuelerScenario.Instance;
            var id = place.persistentId;
            var name = craft.Name;
            var onPad = seen.OnPad;
            // As the Refueler names it (a craft on a pad with a name already in the base has the pad's number after it).
            var piece = FuelTransfer.Pieces(id, out _).FirstOrDefault(p => p.OnPad == onPad && (p.Name == name || p.Name.StartsWith(name + " (pad ", StringComparison.Ordinal)));
            if (piece == null || pump == null)
            {
                seen.AtPlace = false;
                return null;
            }
            seen.CountsAsStation = piece.IsStation;
            var job = pump.JobAt(id, piece.Name);
            seen.Pumping = job != null && job.Unload == unload;
            seen.PumpWaiting = job?.Waiting;
            seen.PumpDoing = job?.Doing ?? "";
            if (!seen.Pumping) seen.PumpWhyNot = pump.WhyNot(id, piece, unload);
            var end = pump.EndedAt(id).LastOrDefault(e => e.Craft == piece.Name && e.Unload == unload);
            if (end != null)
            {
                seen.PumpEnd = end.Result.ToString();
                seen.PumpEndNote = end.Note;
                seen.PumpEndUt = end.Ut;
            }
            if (onPad && pump.MadeAt(id) is BaseProduction made)
            {
                seen.BaseWorks = made.Works;
                seen.BaseProblems = made.Problems();
            }
            return piece;
        }

        private static void LookTrip(Seen seen, FoundCraft craft, Vessel place, bool land)
        {
            var real = Time.realtimeSinceStartup;
            seen.PlannerSilent = Instance != null && real - Instance._askedAt > SilentS;
            if (land)
            {
                seen.FreePad = FreePad(place, craft.Vessel.persistentId, out var taken)?.Name;
                seen.PadsTakenBy = taken;
            }
            var route = RouteOf(craft);
            if (route == null) return;
            seen.Trip = route.State == RouteState.Stopped ? TripState.Stopped : route.Finished ? TripState.Finished : TripState.Active;
            seen.TripText = route.Summary();
            // A lift-off's meeting is planned once it's up: till then the planner's word goes (RunState.ExpectEndUt).
            if (route.Lands) seen.TripEndUt = route.BrakeUt > 0 ? route.BrakeUt + BrakingS : double.NaN;
            else if (!route.LiftsOff && route.LiftMeetId == 0 && route.State != RouteState.OffCourse && route.MeetUt > seen.Now) seen.TripEndUt = route.MeetUt;
            if (route.AwaitingApproval) seen.TripApproval = Clean(route.ApprovalNote);
            else if (route.State == RouteState.Held) seen.TripWaiting = "Holding for clearance to leave " + route.FromName + (string.IsNullOrEmpty(route.ReplanNote) ? "." : ": " + route.ReplanNote + ".");
            else if (route.State == RouteState.OffCourse && !string.IsNullOrEmpty(route.ReplanNote)) seen.TripWaiting = "Its trip can't be planned again yet: " + route.ReplanNote + ".";
            else if (route.State == RouteState.Waiting) seen.TripWaiting = "Waiting near " + route.TargetName + " for a free docking port.";
        }

        internal static Route RouteOf(FoundCraft craft) =>
            TrafficScenario.Instance?.Routes.LastOrDefault(r => r.VesselName == craft.Name || !craft.Docked && r.VesselId == craft.Vessel.persistentId);

        /// <summary>The route of the craft at an automation's step now, for answering its approval; null for none.</summary>
        internal Route RouteOf(AutoEntry auto, RunState run) =>
            Look(auto.Steps[run.Step], ActionOf(auto.Steps[run.Step]), out var craft, out _, out _) != null && craft != null ? RouteOf(craft) : null;

        /// <summary>The base's first pad with nobody on it or coming in to it; else null, with who is.</summary>
        private static LandingPad.Pad FreePad(Vessel home, uint except, out string takenBy)
        {
            var names = new List<string>();
            foreach (var pad in LandingPad.Pads.All().Where(p => p.BaseId == home.persistentId).OrderBy(p => p.Number))
            {
                var on = LandingPad.Pads.On(pad, except)?.Name;
                if (on == null)
                {
                    var coming = TrafficScenario.Instance?.Routes.FirstOrDefault(r => r.Lands && !r.Finished && r.State != RouteState.Stopped && r.VesselId != except &&
                                                                                     LandingPad.Pads.At(pad.Body, r.LandLat, r.LandLon) == pad);
                    if (coming == null)
                    {
                        takenBy = "";
                        return pad;
                    }
                    on = coming.VesselName + " (coming in)";
                }
                names.Add(on);
            }
            takenBy = string.Join(", ", names.ToArray());
            return null;
        }

        private static Vessel ByName(string name) =>
            name.Length == 0 ? null : FlightGlobals.Vessels.FirstOrDefault(v => v != null && v.vesselName == name && v.vesselType != VesselType.Debris && v.vesselType != VesselType.Flag);

        private static bool Has(Vessel v, uint part) =>
            v.loaded ? v.parts.Any(p => p.persistentId == part) : v.protoVessel != null && v.protoVessel.protoPartSnapshots.Any(p => p.persistentId == part);

        /// <summary>
        /// The craft wherever it is: by one of its own parts, which stays the same when docking gives it a new vessel id, else
        /// by its name (a craft of its own first, then the place's docked ones).
        /// </summary>
        private static FoundCraft FindCraft(AutoStep step, Vessel place)
        {
            var part = step.CraftPart;
            if (part != 0)
            {
                var within = FlightGlobals.Vessels.FirstOrDefault(v => v != null && Has(v, part));
                if (within != null)
                {
                    var pieces = FuelTransfer.Pieces(within);
                    var own = pieces.FirstOrDefault(p => p.Parts.Any(x => x.persistentId == part) || p.Saved.Any(x => x.persistentId == part));
                    if (own != null) return new FoundCraft { Vessel = within, Piece = own, Docked = !own.IsRoot };
                }
            }
            if (ByName(step.CraftName) is Vessel named && FuelTransfer.Pieces(named).FirstOrDefault(p => p.IsRoot) is StackPiece root)
                return new FoundCraft { Vessel = named, Piece = root };
            var docked = place == null ? null : FuelTransfer.Pieces(place).FirstOrDefault(p => !p.IsRoot && p.Name == step.CraftName);
            return docked == null ? null : new FoundCraft { Vessel = place, Piece = docked, Docked = true };
        }
    }
}
