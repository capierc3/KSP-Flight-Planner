using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace KspFlightPlanner.Traffic
{
    /// <summary>One planned burn of a route, in KSP's maneuver-node axes, at a game time.</summary>
    internal sealed class RouteBurn
    {
        public double Ut;
        public double Prograde, Normal, Radial;
        public string Title = "";
        public bool Done;

        // The controller rules (docs/TRAFFIC-CONTROLLER.md "Controllers"), for a probe's burns. Set when the burn is uploaded:
        // what kind of burn it is (CrewRules.KindOf), its priority (1 most urgent to 10), whether skipping it would lose the
        // ship (always priority 1), and the controller who uploaded it, the body whose SOI they cover and their post.
        public string Kind = "";
        public int Priority;
        public bool Critical;
        public bool Uploaded;
        public string Controller = "";
        public string ControllerBody = "";
        public string ControllerPost = "";

        /// <summary>Nobody could upload it: not made (Done is set too), and the trip planned again.</summary>
        public bool Missed;

        /// <summary>The SOI it happens in on the planned path, and its slot length (s): for the controllers' load forecast (stage C) and departure approval (stage D).</summary>
        public string PlannedBody = "";
        public double SlotSeconds;

        /// <summary>Why the last upload try failed (not saved).</summary>
        internal string LastProblem;

        public double DeltaV => Math.Sqrt(Prograde * Prograde + Normal * Normal + Radial * Radial);
    }

    /// <summary>
    /// Flying the burns; Arrived = parked beside the target, docking as soon as both are loaded; Docked; Stopped;
    /// OffCourse = a check found it would miss: paused, no more burns, until the planner sends a new plan;
    /// Approaching = met the target with the player there: lined up on a free port's axis, the physics flyer brings it in;
    /// Waiting = met the target with no free port: parked 3 km behind it on its orbit till one frees up (PortBooking);
    /// InOrbit = a trip to an orbit (no target craft) has made its last burn: done, like Docked;
    /// Held = still docked at its station, waiting for a free Traffic Controller there to clear it to leave (no craft of its
    /// own yet: VesselId 0, FromId the station). It undocks by itself once one is free (TrafficScenario.WatchHeld);
    /// Swept = a debris sweep is done: the debris deorbited and let go, the craft climbed back (docs/DEBRIS-SWEEP.md).
    /// Surface legs (docs/SURFACE-TRAFFIC.md): Grounded = on the ground, waiting to lift off; Climbing = lifting off and
    /// climbing till the apoapsis is high enough (then Flying, the circularising burn); Descending = braking and setting
    /// down after a landing's burns; Landed = down at the spot: done, like Docked.
    /// </summary>
    internal enum RouteState { Flying, Arrived, Docked, Stopped, OffCourse, Approaching, Waiting, InOrbit, Held, Swept, Grounded, Climbing, Descending, Landed }

    /// <summary>
    /// A ship flying a planned trip without anyone at the controls: at each burn's time its orbit is changed as that burn
    /// would, and its fuel burnt; at the meeting time it's parked beside the target.
    /// </summary>
    internal sealed class Route
    {
        public uint VesselId;
        public string VesselName = "";
        public uint TargetId;
        public string TargetName = "";
        public double MeetUt;

        /// <summary>
        /// A trip to an orbit round a body instead of to a craft (TargetId 0): the planned orbit after the last burn, in KSP's
        /// own elements (degrees, mean anomaly in radians, its epoch). It stands in for the target: the checks and course
        /// corrections aim the ship at where this orbit puts it at <see cref="MeetUt"/> (the last burn's time), and the last
        /// burn is the "match" onto it. docs/MATH.md §10.4.
        /// </summary>
        public string GoalBody = "";
        public double GoalSma, GoalEcc, GoalInc, GoalLan, GoalArgPe, GoalMeanAnomaly, GoalEpoch;

        /// <summary>The trip ends in an orbit (no meeting, no port, no docking).</summary>
        public bool EndsInOrbit => GoalBody.Length > 0;

        /// <summary>
        /// A landing (docs/SURFACE-TRAFFIC.md): the burns bring it down to a low point short of the spot at
        /// <see cref="LandLat"/>, <see cref="LandLon"/> (degrees); from there the physics flyer brakes and sets it down. The
        /// planner's braking burn isn't flown as a burn: <see cref="BrakeUt"/> is its time, for stopping time warp ahead.
        /// </summary>
        public bool Lands;
        public double LandLat, LandLon, BrakeUt;

        /// <summary>How far the craft's root sits over its lowest point (m), measured when the landing started: for setting it down on rails.</summary>
        public double LandHeightM;

        /// <summary>
        /// Where the plan has it when braking starts, on the ground's own frame (degrees, m above the datum): what the course
        /// check steers it back to after it's been pushed off its path (docs/SURFACE-TRAFFIC.md "Course check"). NaN: not known.
        /// </summary>
        public double BrakeLat = double.NaN, BrakeLon = double.NaN, BrakeAlt = double.NaN;

        /// <summary>When the descent is due to take over from the coast (game time; not saved): the planned time, or sooner for high ground under the path.</summary>
        internal double DescentDueUt = double.NaN;

        /// <summary>
        /// A lift-off (docs/SURFACE-TRAFFIC.md): at <see cref="LiftUt"/> it lifts off and climbs toward compass heading
        /// <see cref="LiftHeading"/> (degrees) till its apoapsis is <see cref="LiftApM"/> above the datum, then circularises
        /// there as an ordinary burn. With <see cref="LiftMeetId"/> set, once round, the planner plans the meeting with that craft.
        /// </summary>
        public bool LiftsOff;
        public double LiftUt, LiftHeading, LiftApM;
        public uint LiftMeetId;
        public string LiftMeetName = "";

        /// <summary>
        /// The controller rules are left out for this route (a surface leg, while those rules aren't built for lift-offs
        /// and landings yet): its burns need no upload.
        /// </summary>
        public bool NoControllers;

        /// <summary>On or near the ground: the parts of a surface leg that aren't orbits (no course checks, no rails flying).</summary>
        public bool OnSurfaceLeg => Lands || State == RouteState.Grounded || State == RouteState.Climbing;

        /// <summary>
        /// A debris sweep (docs/DEBRIS-SWEEP.md): the target is debris, met without a port. At the meeting the craft grabs it with
        /// its klaw, takes its fuel, drops its periapsis to <see cref="SweepDeorbitPeM"/> (with the debris's own engine when it
        /// can), lets go and climbs back to <see cref="SweepClimbPeM"/>. On rails all at once (<see cref="SweepFlyer.OnRails"/>),
        /// near the player flown for real (PhysicsFlyer, "Sweeping").
        /// </summary>
        public bool Sweep;
        public double SweepDeorbitPeM, SweepClimbPeM;

        /// <summary>
        /// The relay spacing job this trip belongs to (docs/RELAY-KEEPING.md), "" for any other trip. A spacing trip may burn on
        /// RCS when the relay has no engine fuel for a burn (<see cref="Ships.SpacingEngine"/>).
        /// </summary>
        public string SpacingJob = "";

        /// <summary>How far the physics flyer has got with the sweep (<see cref="SweepFlyer.Stage"/>), kept so a new pilot picks it up.</summary>
        public int SweepStage;

        /// <summary>The klaw part, and the debris part it grabs (part persistent ids; 0 = not picked yet).</summary>
        public uint SweepKlawPartId, SweepDebrisPartId;

        /// <summary>The craft's own parts when the sweep started (part persistent ids), to tell them from the debris's once they're joined. Not saved.</summary>
        internal HashSet<uint> SweepOwnParts;

        /// <summary>Swept: the debris let go (vessel persistent id; 0 once it's gone), and its periapsis time, after which it's removed if KSP hasn't.</summary>
        public uint SweptDebrisId;
        public double SweptDebrisPeUt;

        /// <summary>The planned orbit as a KSP orbit (null when it isn't an orbit trip, or the body isn't in this game).</summary>
        public Orbit GoalOrbit()
        {
            if (!EndsInOrbit) return null;
            var body = FlightGlobals.Bodies?.FirstOrDefault(b => b.bodyName == GoalBody);
            return body == null ? null : new Orbit(GoalInc, GoalEcc, GoalSma, GoalLan, GoalArgPe, GoalMeanAnomaly, GoalEpoch, body);
        }

        /// <summary>
        /// Where the trip left from, for the pilots' log: the station it undocked from (vessel persistent id and name), or
        /// 0 and the body it was round when it started free-flying.
        /// </summary>
        public uint FromId;
        public string FromName = "";

        /// <summary>The kerbals aboard when it started (names): the trip goes on each one's flight log (Kerbin Resources) when it docks.</summary>
        public List<string> Crew = new List<string>();

        /// <summary>When it first started (game time): the flight log's departure. Kept when it's planned again on the way.</summary>
        public double StartedUt;

        /// <summary>The trip has gone on the flight log (once per route).</summary>
        public bool Credited;

        /// <summary>What it carries (<see cref="ModuleTrafficRole"/>: crew & supplies, or tanker), read from its command parts when the route starts: the ports it may use.</summary>
        public string Role = ModuleTrafficRole.CrewSupplies;

        /// <summary>The station port booked for it (part persistent id; 0 = none yet): docs/TRAFFIC-CONTROLLER.md, "Booking a port, and waiting for one".</summary>
        public uint BookedPortId;

        /// <summary>Waiting for a free port since (game time), and whether it has said it's been a day.</summary>
        public double WaitSince;
        public bool ToldLongWait;

        /// <summary>When it next looks for a free port (real time; not saved).</summary>
        internal float NextBookTry;

        /// <summary>Which way of making the trip the player picked ("Meets soonest", "Cheapest"…; empty when there was one): replans keep it when the fuel allows.</summary>
        public string Way = "";
        public RouteState State = RouteState.Flying;
        public List<RouteBurn> Burns = new List<RouteBurn>();
        public List<string> Log = new List<string>();

        /// <summary>
        /// The ship or the target has been off rails (physics running: the player flying it or near it) since the plan was
        /// last checked, so something may have moved it. Checked again once both are back on rails, or before the next burn.
        /// </summary>
        public bool Disturbed;

        /// <summary>The physics flyer may fly it when it's loaded near the player (the panel's switch; off once the player takes the controls).</summary>
        public bool Autopilot = true;

        /// <summary>Not saved: parked and unwatched, when it next tries docking on rails (real s), and why the last try failed.</summary>
        public float AwayDockTry;
        public string AwayDockNote;

        /// <summary>Why the planner couldn't plan it again yet (off course only), so the same reason isn't shown twice.</summary>
        internal string ReplanNote;

        /// <summary>The body whose SOI had no controller to upload its next burn, so the warning is said once (not saved).</summary>
        internal string NoControllerFor;

        /// <summary>
        /// Docking clearance granted at its station (CrewRules.ClearArrival), and why it was last held without it, said once.
        /// Not saved: a save made mid-approach meets again on load and asks again.
        /// </summary>
        internal bool ArrivalCleared;

        /// <summary>
        /// Parked beside its station with no monopropellant to dock with, and that it has said it's low (not saved: seen
        /// again on load).
        /// </summary>
        internal bool OutOfRcs, ToldLowRcs;

        /// <summary>
        /// The Traffic Controller handling it inside a station's keep-out zone (kerbal name, and the station's persistent id),
        /// set when it's cleared to leave or to dock. A controller handles one craft in the zone at a time
        /// (CrewRules.Occupies). Not saved.
        /// </summary>
        internal string ZoneController;
        internal uint ZoneStationId;

        /// <summary>When a held departure next asks for clearance again (real time; not saved).</summary>
        internal float NextHeldTry;
        internal string ArrivalHeldNote;

        /// <summary>
        /// Controllers (stage B): the SOI whose controllers know of the flight (handed over, or where it was last controlled),
        /// and who has it now (kerbal, and their post). Empty before any controller has had it.
        /// </summary>
        public string KnownTo = "";
        public string HandledBy = "";
        public string HandledByPost = "";

        /// <summary>A burn made with no controller linked to check it (1-based; 0 = none), and how long it took: checked once one is.</summary>
        public int PendingCheck;
        public double PendingCheckSeconds;

        /// <summary>Departure approval (stage D): held for the player's answer, and the burns that won't be covered, one a line.</summary>
        public bool AwaitingApproval;
        public string ApprovalNote = "";

        /// <summary>The approval question is on screen (not saved: asked again after a scene change).</summary>
        internal bool ApprovalShown;

        /// <summary>Just into another SOI: the flight is handed to its controllers when it can be (not saved: an upload tries too).</summary>
        internal bool HandOffDue;
        internal float NextHandOffTry;

        /// <summary>When it next tries to upload its next burn (real time; not saved).</summary>
        internal float NextUploadTry;

        /// <summary>Why the crew rules last kept the autopilot off it (not saved), so it's said once.</summary>
        internal string NotAllowedNote;

        /// <summary>The body it was round when found off course: leaving it is worth stopping time warp for.</summary>
        internal string OffCourseBody;

        // Off course: since when (real time), for holding warp while the planner plans it again, and whether the player
        // has been told the planner isn't answering.
        internal float OffCourseSince = -1;

        /// <summary>It has just moved into this body's sphere of influence: checked next frame (not saved).</summary>
        internal string CheckSoon;
        internal bool WarnedNoPlanner;

        // Docking, in this scene only (not saved): when both ships were first seen loaded and unpacked, which port is
        // docking and since when (real time), and whether this scene already tried.
        internal float BothLoadedSince = -1;
        internal uint DockingPortId;
        internal float DockingSince = -1;
        internal bool DockTried;

        // Arriving with the player there (not saved: a save made mid-approach parks it on load): the station port it
        // comes in to (part id) and since when (real time).
        internal uint ApproachPortId;
        internal float ApproachSince = -1;
        // When it started coming in (real time; not saved, not moved by warp): its place in the queue at the station.
        internal float QueueSince;

        // Coming in (not saved, but kept while the pilot is remade after warp): the side of the station it holds at, the
        // checkpoint it's reached, and when the next one comes (game time), for stopping warp before it.
        internal Vector3d ApproachHoldDir;
        internal int ApproachStage = -1;
        internal double ApproachNextCheckUt = double.NaN;

        // Leaving a station it was docked at (not saved): its own port's part (to find the ship again if KSP renumbers
        // it after undocking), the station port it left (part id), and whether it's still backing off from it.
        internal uint ShipPortPartId;
        internal uint BackOffPortId;
        internal bool BackingOff;
        /// <summary>Just undocked with its port's shield or airlock still open: shut once it's clear (not saved).</summary>
        internal bool ShutPortWhenClear;

        /// <summary>
        /// Undocked on rails, 60 m ahead of the station, from <see cref="BackOffPortId"/>: if it's loaded near the station
        /// before its first burn, it backs off and leaves by the departure lane as a craft undocked in physics does (saved).
        /// docs/TRAFFIC-CONTROLLER.md, "Docking and undocking on rails".
        /// </summary>
        internal bool LaneWhenNear;

        /// <summary>The next thing due: a burn's time, or the meeting once the burns are done.</summary>
        public double NextUt
        {
            get
            {
                var burn = Burns.FirstOrDefault(b => !b.Done);
                return burn != null ? burn.Ut : MeetUt;
            }
        }

        /// <summary>Finished: docked at its target, in its orbit, or done sweeping.</summary>
        public bool Finished => State == RouteState.Docked || State == RouteState.InOrbit || State == RouteState.Swept || State == RouteState.Landed;

        public string Summary()
        {
            var done = Burns.Count(b => b.Done);
            var head = VesselName + " → " + TargetName + ": ";
            switch (State)
            {
                case RouteState.Arrived when Sweep:
                    return head + (SweepStage > 0 ? "sweeping it (" + SweepFlyer.StageText(SweepStage) + ")" : "parked beside it: sweeps it on rails once you're away, or with the klaw near you");
                case RouteState.Swept: return head + "swept: deorbited and let go";
                case RouteState.Arrived:
                    // Loaded, it's docking now; else it docks on its own once someone's there (nothing for the player to do).
                    return head + (Ships.Find(VesselId) is { loaded: true } ? "docking" : "parked beside it; docks on rails while you're away from both");
                case RouteState.Approaching: return head + "coming in to its port";
                case RouteState.Waiting:
                    return head + "waiting 3 km behind it for a free port, since " + KSPUtil.dateTimeFormatter.PrintDateCompact(WaitSince, true, true) +
                           (ToldLongWait ? " (over a day: free a port there)" : "");
                case RouteState.Held when AwaitingApproval:
                    return head + "waiting for your approval in KSP: some burns won't have a controller";
                case RouteState.Held:
                    return head + "docked at " + FromName + ", holding for clearance to leave since " + KSPUtil.dateTimeFormatter.PrintDateCompact(WaitSince, true, true) +
                           (ReplanNote != null ? " (" + ReplanNote + ")" : "");
                case RouteState.Docked: return head + "docked";
                case RouteState.Grounded: return head + "on the ground, lifts off " + KSPUtil.dateTimeFormatter.PrintDateCompact(LiftUt, true, true);
                case RouteState.Climbing: return head + "climbing";
                case RouteState.Descending: return head + "coming down";
                case RouteState.Landed: return head + "landed";
                case RouteState.InOrbit: return head + "arrived in orbit";
                case RouteState.OffCourse: return head + "off course, waiting to be planned again" + (ReplanNote != null ? " (" + ReplanNote + ")" : "");
                case RouteState.Stopped: return head + "stopped (" + (Log.Count > 0 ? Log[Log.Count - 1] : "") + ")";
                default: return head + done + " of " + Burns.Count + " burns done, next " + KSPUtil.dateTimeFormatter.PrintDateCompact(NextUt, true, true);
            }
        }

        public void Save(ConfigNode node)
        {
            node.AddValue("vesselId", VesselId);
            node.AddValue("vesselName", VesselName);
            node.AddValue("targetId", TargetId);
            node.AddValue("targetName", TargetName);
            node.AddValue("meetUt", MeetUt.ToString("R", CultureInfo.InvariantCulture));
            if (SpacingJob.Length > 0) node.AddValue("spacingJob", SpacingJob);
            if (EndsInOrbit)
            {
                var goal = node.AddNode("GOAL");
                goal.AddValue("body", GoalBody);
                goal.AddValue("sma", GoalSma.ToString("R", CultureInfo.InvariantCulture));
                goal.AddValue("ecc", GoalEcc.ToString("R", CultureInfo.InvariantCulture));
                goal.AddValue("inc", GoalInc.ToString("R", CultureInfo.InvariantCulture));
                goal.AddValue("lan", GoalLan.ToString("R", CultureInfo.InvariantCulture));
                goal.AddValue("argPe", GoalArgPe.ToString("R", CultureInfo.InvariantCulture));
                goal.AddValue("mEp", GoalMeanAnomaly.ToString("R", CultureInfo.InvariantCulture));
                goal.AddValue("epoch", GoalEpoch.ToString("R", CultureInfo.InvariantCulture));
            }
            if (Lands)
            {
                var land = node.AddNode("LAND");
                land.AddValue("lat", LandLat.ToString("R", CultureInfo.InvariantCulture));
                land.AddValue("lon", LandLon.ToString("R", CultureInfo.InvariantCulture));
                land.AddValue("brakeUt", BrakeUt.ToString("R", CultureInfo.InvariantCulture));
                land.AddValue("heightM", LandHeightM.ToString("R", CultureInfo.InvariantCulture));
                if (!double.IsNaN(BrakeLat))
                {
                    land.AddValue("brakeLat", BrakeLat.ToString("R", CultureInfo.InvariantCulture));
                    land.AddValue("brakeLon", BrakeLon.ToString("R", CultureInfo.InvariantCulture));
                    land.AddValue("brakeAlt", BrakeAlt.ToString("R", CultureInfo.InvariantCulture));
                }
            }
            if (LiftsOff || LiftMeetId != 0)
            {
                var lift = node.AddNode("LIFT");
                lift.AddValue("on", LiftsOff);
                lift.AddValue("ut", LiftUt.ToString("R", CultureInfo.InvariantCulture));
                lift.AddValue("heading", LiftHeading.ToString("R", CultureInfo.InvariantCulture));
                lift.AddValue("apM", LiftApM.ToString("R", CultureInfo.InvariantCulture));
                lift.AddValue("meetId", LiftMeetId);
                lift.AddValue("meetName", LiftMeetName);
            }
            if (NoControllers) node.AddValue("noControllers", true);
            if (Sweep)
            {
                var sweep = node.AddNode("SWEEP");
                sweep.AddValue("deorbitPe", SweepDeorbitPeM.ToString("R", CultureInfo.InvariantCulture));
                sweep.AddValue("climbPe", SweepClimbPeM.ToString("R", CultureInfo.InvariantCulture));
                sweep.AddValue("stage", SweepStage);
                sweep.AddValue("klaw", SweepKlawPartId);
                sweep.AddValue("debrisPart", SweepDebrisPartId);
                sweep.AddValue("sweptDebris", SweptDebrisId);
                sweep.AddValue("sweptPeUt", SweptDebrisPeUt.ToString("R", CultureInfo.InvariantCulture));
            }
            node.AddValue("fromId", FromId);
            node.AddValue("fromName", FromName);
            foreach (var kerbal in Crew) node.AddValue("crew", kerbal);
            node.AddValue("startedUt", StartedUt.ToString("R", CultureInfo.InvariantCulture));
            node.AddValue("credited", Credited);
            node.AddValue("role", Role);
            node.AddValue("bookedPort", BookedPortId);
            node.AddValue("waitSince", WaitSince.ToString("R", CultureInfo.InvariantCulture));
            node.AddValue("toldLongWait", ToldLongWait);
            node.AddValue("way", Way);
            node.AddValue("state", State.ToString());
            node.AddValue("disturbed", Disturbed);
            if (LaneWhenNear) node.AddValue("laneFrom", BackOffPortId);
            node.AddValue("autopilot", Autopilot);
            node.AddValue("knownTo", KnownTo);
            node.AddValue("handledBy", HandledBy);
            node.AddValue("handledByPost", HandledByPost);
            node.AddValue("pendingCheck", PendingCheck);
            node.AddValue("pendingCheckS", PendingCheckSeconds.ToString("R", CultureInfo.InvariantCulture));
            node.AddValue("awaitingApproval", AwaitingApproval);
            node.AddValue("approvalNote", (ApprovalNote ?? "").Replace("\n", " | "));
            foreach (var b in Burns)
            {
                var n = node.AddNode("BURN");
                n.AddValue("ut", b.Ut.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("prograde", b.Prograde.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("normal", b.Normal.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("radial", b.Radial.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("title", b.Title);
                n.AddValue("done", b.Done);
                if (b.PlannedBody.Length > 0) n.AddValue("body", b.PlannedBody);
                if (b.SlotSeconds > 0) n.AddValue("slotS", b.SlotSeconds.ToString("R", CultureInfo.InvariantCulture));
                if (b.Uploaded || b.Missed || b.Kind.Length > 0)
                {
                    n.AddValue("kind", b.Kind);
                    n.AddValue("priority", b.Priority);
                    n.AddValue("critical", b.Critical);
                    n.AddValue("uploaded", b.Uploaded);
                    n.AddValue("controller", b.Controller);
                    n.AddValue("controllerBody", b.ControllerBody);
                    n.AddValue("controllerPost", b.ControllerPost);
                    n.AddValue("missed", b.Missed);
                }
            }
            var log = node.AddNode("LOG");
            foreach (var line in Log) log.AddValue("line", line);
        }

        public static Route Load(ConfigNode node)
        {
            double D(ConfigNode n, string key) => double.Parse(n.GetValue(key), CultureInfo.InvariantCulture);
            var route = new Route
            {
                VesselId = uint.Parse(node.GetValue("vesselId"), CultureInfo.InvariantCulture),
                VesselName = node.GetValue("vesselName") ?? "",
                TargetId = uint.Parse(node.GetValue("targetId"), CultureInfo.InvariantCulture),
                TargetName = node.GetValue("targetName") ?? "",
                MeetUt = D(node, "meetUt"),
                FromId = uint.TryParse(node.GetValue("fromId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var fromId) ? fromId : 0,
                FromName = node.GetValue("fromName") ?? "",
                Credited = node.GetValue("credited") == "True",
                Role = node.GetValue("role") ?? ModuleTrafficRole.CrewSupplies,
                BookedPortId = uint.TryParse(node.GetValue("bookedPort"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var booked) ? booked : 0,
                WaitSince = double.TryParse(node.GetValue("waitSince"), NumberStyles.Float, CultureInfo.InvariantCulture, out var waitSince) ? waitSince : 0,
                ToldLongWait = node.GetValue("toldLongWait") == "True",
                Way = node.GetValue("way") ?? "",
                State = (RouteState)Enum.Parse(typeof(RouteState), node.GetValue("state")),
                Disturbed = node.GetValue("disturbed") == "True",
                Autopilot = node.GetValue("autopilot") != "False",
                KnownTo = node.GetValue("knownTo") ?? "",
                HandledBy = node.GetValue("handledBy") ?? "",
                HandledByPost = node.GetValue("handledByPost") ?? "",
                PendingCheck = int.TryParse(node.GetValue("pendingCheck"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pending) ? pending : 0,
                PendingCheckSeconds = double.TryParse(node.GetValue("pendingCheckS"), NumberStyles.Float, CultureInfo.InvariantCulture, out var pendingS) ? pendingS : 0,
                AwaitingApproval = node.GetValue("awaitingApproval") == "True",
                ApprovalNote = (node.GetValue("approvalNote") ?? "").Replace(" | ", "\n"),
            };
            route.Crew.AddRange(node.GetValues("crew"));
            route.Crew.AddRange(node.GetValues("pilot")); // saves from before Kerbin Resources kept pilots only
            route.StartedUt = double.TryParse(node.GetValue("startedUt"), NumberStyles.Float, CultureInfo.InvariantCulture, out var started) ? started : 0;
            route.SpacingJob = node.GetValue("spacingJob") ?? "";
            var goal = node.GetNode("GOAL");
            if (goal != null)
            {
                route.GoalBody = goal.GetValue("body") ?? "";
                route.GoalSma = D(goal, "sma");
                route.GoalEcc = D(goal, "ecc");
                route.GoalInc = D(goal, "inc");
                route.GoalLan = D(goal, "lan");
                route.GoalArgPe = D(goal, "argPe");
                route.GoalMeanAnomaly = D(goal, "mEp");
                route.GoalEpoch = D(goal, "epoch");
            }
            var land = node.GetNode("LAND");
            if (land != null)
            {
                route.Lands = true;
                route.LandLat = D(land, "lat");
                route.LandLon = D(land, "lon");
                route.BrakeUt = D(land, "brakeUt");
                route.LandHeightM = land.HasValue("heightM") ? D(land, "heightM") : 0;
                if (land.HasValue("brakeLat"))
                {
                    route.BrakeLat = D(land, "brakeLat");
                    route.BrakeLon = D(land, "brakeLon");
                    route.BrakeAlt = D(land, "brakeAlt");
                }
            }
            var lift = node.GetNode("LIFT");
            if (lift != null)
            {
                route.LiftsOff = lift.GetValue("on") == "True";
                route.LiftUt = D(lift, "ut");
                route.LiftHeading = D(lift, "heading");
                route.LiftApM = D(lift, "apM");
                route.LiftMeetId = uint.TryParse(lift.GetValue("meetId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var meetId) ? meetId : 0;
                route.LiftMeetName = lift.GetValue("meetName") ?? "";
            }
            route.NoControllers = node.GetValue("noControllers") == "True";
            var sw = node.GetNode("SWEEP");
            if (sw != null)
            {
                uint U(string key) => uint.TryParse(sw.GetValue(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var u) ? u : 0;
                route.Sweep = true;
                route.SweepDeorbitPeM = D(sw, "deorbitPe");
                route.SweepClimbPeM = D(sw, "climbPe");
                route.SweepStage = int.TryParse(sw.GetValue("stage"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var stage) ? stage : 0;
                route.SweepKlawPartId = U("klaw");
                route.SweepDebrisPartId = U("debrisPart");
                route.SweptDebrisId = U("sweptDebris");
                route.SweptDebrisPeUt = double.TryParse(sw.GetValue("sweptPeUt"), NumberStyles.Float, CultureInfo.InvariantCulture, out var peUt) ? peUt : 0;
            }
            foreach (var n in node.GetNodes("BURN"))
                route.Burns.Add(new RouteBurn
                {
                    Ut = D(n, "ut"),
                    Prograde = D(n, "prograde"),
                    Normal = D(n, "normal"),
                    Radial = D(n, "radial"),
                    Title = n.GetValue("title") ?? "",
                    Done = n.GetValue("done") == "True",
                    Kind = n.GetValue("kind") ?? "",
                    Priority = int.TryParse(n.GetValue("priority"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var priority) ? priority : 0,
                    Critical = n.GetValue("critical") == "True",
                    Uploaded = n.GetValue("uploaded") == "True",
                    Controller = n.GetValue("controller") ?? "",
                    ControllerBody = n.GetValue("controllerBody") ?? "",
                    ControllerPost = n.GetValue("controllerPost") ?? "",
                    Missed = n.GetValue("missed") == "True",
                    PlannedBody = n.GetValue("body") ?? "",
                    SlotSeconds = double.TryParse(n.GetValue("slotS"), NumberStyles.Float, CultureInfo.InvariantCulture, out var slot) ? slot : 0,
                });
            // Saved mid-approach: meet again on load (it parks, or lines up again if the player is there).
            if (route.State == RouteState.Approaching) route.State = RouteState.Flying;
            // Saved mid-way through a sweep flown for real: the joined craft (or the craft beside it) is swept again from the start
            // of whatever is left; with the klaw already on, the pilot finds it so and carries on (SweepFlyer.Resume).
            if (route.Sweep && route.State == RouteState.Arrived && route.SweepStage > 0) route.SweepStage = SweepFlyer.Resume(route.SweepStage);
            var log = node.GetNode("LOG");
            if (log != null) route.Log.AddRange(log.GetValues("line"));
            if (uint.TryParse(node.GetValue("laneFrom"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var laneFrom) && laneFrom != 0)
            {
                route.LaneWhenNear = true;
                route.BackOffPortId = laneFrom;
            }
            return route;
        }
    }
}
