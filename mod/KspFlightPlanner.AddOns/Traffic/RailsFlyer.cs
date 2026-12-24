using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// The on-rails route flyer: flies a route while the ship is packed (the tracking station, map view from another ship,
    /// time warp, or far from the player). Every burn is an instant change of orbit applied at its own planned time, even
    /// when time warp has already gone past it: the new orbit is pinned to the burn's time, so the ship ends up exactly
    /// where it would be had it burnt on time. Overdue events are applied in order, so nothing is missed after a long warp
    /// or a scene change. At the meeting it parks the ship beside the target; docking places it at a port (a stand-in
    /// until the physics flyer flies the approach for real). docs/MATH.md §10.1–2.
    /// </summary>
    internal static class RailsFlyer
    {
        /// <summary>The furthest behind the target a ship is parked: inside KSP's 200 m unpack range in orbit.</summary>
        private const double MaxParkM = 180;

        /// <summary>How long both ships must sit loaded and unpacked before docking (real seconds): let physics settle.</summary>
        private const float SettleS = 2f;

        /// <summary>How long the magnets get to pull the ship in (real seconds) before giving up.</summary>
        private const float DockWaitS = 10f;

        /// <summary>How long a shut port (shield or inflatable airlock) gets to open before docking gives up.</summary>
        private const float OpenWaitS = 30f;

        /// <summary>Routes whose ship's port is opening, since when (Time.time): cleared, so not asked again each frame.</summary>
        private static readonly Dictionary<Route, float> OpeningSince = new Dictionary<Route, float>();

        /// <summary>
        /// Docking needs both ships loaded with physics running, so it happens when the player is near (flying either ship
        /// or something beside them, not in time warp). Then the ship is placed with its port just in front of a free port
        /// on the target, and the ports' own magnets finish the job. Tried once per scene; if it fails, it's left parked
        /// to dock by hand, and tried again the next time the scene loads.
        /// </summary>
        internal static void Dock(Route route)
        {
            if (route.Sweep) return; // a sweep grabs with the klaw (the physics flyer), or is swept on rails once nobody's near
            var ship = Ships.Find(route.VesselId);
            var station = Ships.Find(route.TargetId);

            if (route.DockingSince >= 0)
            {
                // Docked: the ship has become part of the station (its own vessel is gone, its port is the station's).
                if (Ships.PortDocked(route.DockingPortId))
                {
                    TrafficScenario.Note(route, "Docked at " + route.TargetName + "." + PhysicsFlyer.ShutDown(route), true);
                    TrafficScenario.Docked(route);
                    return;
                }
                if (Time.time - route.DockingSince > DockWaitS)
                {
                    route.DockingSince = -1;
                    TrafficScenario.Note(route, "Didn't dock: the magnets didn't catch it. It's beside the port: dock by hand.", true);
                }
                return;
            }

            if (route.DockTried || ship == null || station == null) return;
            if (!ship.loaded || ship.packed || !station.loaded || station.packed || TimeWarp.CurrentRate > 1f)
            {
                route.BothLoadedSince = -1;
                OpeningSince.Remove(route);
                return;
            }
            if (route.BothLoadedSince < 0) route.BothLoadedSince = Time.time;
            if (Time.time - route.BothLoadedSince < SettleS) return;

            // Cleared to dock by the station's controller (a probe with nobody to fly it in stays parked, asked again next scene).
            var opening = OpeningSince.TryGetValue(route, out var openingSince);
            if (!opening && !CrewRules.MayDockOnRails(route, ship, station))
            {
                route.DockTried = true;
                return;
            }
            if (!Ships.PickPorts(ship, station, out var mine, out var theirs, TrafficScenario.PortsNotFor(route, station), PortAccess.KeptFor(station, route.Role)))
            {
                OpeningSince.Remove(route);
                route.DockTried = true;
                TrafficScenario.Note(route, "Couldn't dock: " + PortBooking.WhyNone(route, ship, station) + ".", true);
                return;
            }
            // A shielded port or inflatable airlock shut: opened first, placed for docking once it's open (a few seconds).
            if (!Ships.OpenPort(mine, out _))
            {
                if (!opening)
                {
                    OpeningSince[route] = Time.time;
                    TrafficScenario.Note(route, "Opening the " + mine.part.partInfo.title + " to dock.", false);
                }
                else if (Time.time - openingSince > OpenWaitS)
                {
                    OpeningSince.Remove(route);
                    route.DockTried = true;
                    TrafficScenario.Note(route, "Couldn't dock: the " + mine.part.partInfo.title + " didn't open. Open it and dock by hand.", true);
                }
                return;
            }
            OpeningSince.Remove(route);
            route.DockTried = true;
            try
            {
                Ships.PlaceForDocking(ship, mine, station, theirs);
                route.DockingPortId = mine.part.persistentId;
                route.DockingSince = Time.time;
                TrafficScenario.Note(route, "Docking: " + mine.part.partInfo.title + " to " + station.vesselName + "'s " + theirs.part.partInfo.title + ".", false);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                TrafficScenario.Note(route, "Couldn't dock: " + e.Message, true);
            }
        }

        internal static void Step(Route route, double now)
        {
            var ship = Ships.Find(route.VesselId);
            if (ship == null)
            {
                TrafficScenario.Stop(route, route.VesselName + " is gone (recovered, destroyed or merged by docking).");
                return;
            }
            route.VesselName = ship.vesselName;
            try
            {
                var burn = route.Burns.FirstOrDefault(b => !b.Done);
                // The autopilot is flying it (the ship is near the player with physics on): it owns the route, burns and
                // meeting alike; a check or a burn from here would fight it (the crash of 2026-11-05).
                if (PhysicsFlyer.Flies(route)) return;
                var ut = burn != null ? burn.Ut : route.MeetUt;
                // Still off rails (the player is flying it or near it) when a burn comes up: check from where it is now.
                if (route.Disturbed)
                {
                    if (!CourseCheck.Check(route, ship, Math.Min(now, ut), "Before " + (burn != null ? "burn " + (route.Burns.IndexOf(burn) + 1) : "the meeting"))) return;
                    route.Disturbed = CourseCheck.OffRails(ship) || CourseCheck.OffRails(Ships.Find(route.TargetId));
                }
                if (burn != null) DoBurn(route, ship, burn);
                else if (route.EndsInOrbit && route.LiftMeetId != 0) SurfaceRails.MeetAfterLiftOff(route, ship);
                else if (route.EndsInOrbit) ArriveInOrbit(route, ship);
                else Arrive(route, ship);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                TrafficScenario.Stop(route, e.Message);
            }
        }

        /// <summary>A burn made on rails for a surface leg (SurfaceRails): as any trip's.</summary>
        internal static void MakeBurn(Route route, Vessel ship, RouteBurn burn) => DoBurn(route, ship, burn);

        private static void DoBurn(Route route, Vessel ship, RouteBurn burn)
        {
            // A probe makes a burn only if a controller uploaded it (docs/TRAFFIC-CONTROLLER.md "Controllers").
            if (!CrewRules.Upload(route, burn, ship, Planetarium.GetUniversalTime(), atBurn: true))
            {
                TrafficScenario.MissBurn(route, burn, ship, CrewRules.UploadProblem(burn, ship.orbitDriver.orbit.referenceBody.bodyName));
                return;
            }
            burn.Done = true;
            var number = route.Burns.IndexOf(burn) + 1;
            var engine = route.SpacingJob.Length > 0 ? Ships.SpacingEngine(ship, burn.DeltaV) : Ships.MainEngine(ship);
            if (engine == null)
            {
                TrafficScenario.Stop(route, "Burn " + number + ": " + ship.vesselName + " has no engine with fuel left.");
                return;
            }

            var orbit = ship.orbitDriver.orbit;
            var body = orbit.referenceBody;
            var pos = orbit.getRelativePositionAtUT(burn.Ut);
            var vel = orbit.getOrbitalVelocityAtUT(burn.Ut);
            Ships.Axes(pos, vel, out var prograde, out var normal, out var radial);

            var planned = burn.DeltaV;
            var got = Ships.Burn(ship, engine, planned, out var used);
            var scale = planned > 0 ? got / planned : 0;
            var dv = (prograde * burn.Prograde + normal * burn.Normal + radial * burn.Radial) * scale;
            Ships.SetOrbit(ship, pos, vel + dv, body, burn.Ut);

            var late = Planetarium.GetUniversalTime() - burn.Ut;
            var line = "Burn " + number + " (" + burn.Title + ") at " + body.bodyName + ": " + got.ToString("0") + " of " + planned.ToString("0") +
                       " m/s with " + engine + ", used " + used + "; " + Ships.Mass(ship).ToString("0.00") + " t left" +
                       (late > 1 ? "; applied " + late.ToString("0") + " s late (time warp), placed where it would be" : "");
            route.Log.Add(line);
            Debug.Log("[KspFlightPlanner] " + route.VesselName + ": " + line);
            ScreenMessages.PostScreenMessage(route.VesselName + ": " + (burn.Title.Length > 0 ? burn.Title : "burn " + number) + ", " + got.ToString("0") + " m/s",
                6f, ScreenMessageStyle.UPPER_CENTER);
            if (got < planned - 0.5)
            {
                TrafficScenario.Stop(route, "Out of fuel at burn " + number + ": got " + got.ToString("0") + " of " + planned.ToString("0") + " m/s.");
                return;
            }
            // A probe's controller checks the course once the burn is made (planned again if it went wrong) and logs it.
            // (It waits for a CommNet link if no controller has one: CrewRules.AfterBurn.)
            if (burn.Uploaded && CrewRules.NeedsController(route))
                CrewRules.AfterBurn(route, burn, ship, Ships.FullThrustSeconds(ship, engine, got), burn.Ut, Planetarium.GetUniversalTime());
        }

        /// <summary>
        /// A trip to an orbit, its last burn made: done. No meeting, no port, no docking. How its orbit came out against the
        /// plan goes on the log (docs/MATH.md §10.4). Called by the physics flyer too, when it made the last burn itself.
        /// </summary>
        internal static void ArriveInOrbit(Route route, Vessel ship)
        {
            var o = ship.orbitDriver.orbit;
            var goal = route.GoalOrbit();
            string how;
            if (goal == null || o.referenceBody != goal.referenceBody)
                how = "round " + o.referenceBody.bodyName + (goal != null ? ", not " + goal.referenceBody.bodyName + " (the plan drifted)" : "");
            else
                how = "periapsis " + Km(o.PeA) + " (planned " + Km(goal.PeA) + "), apoapsis " + (o.eccentricity < 1 ? Km(o.ApA) : "none: escaping") + " (planned " + Km(goal.ApA) +
                      "), inclination " + o.inclination.ToString("0.0") + "° (planned " + goal.inclination.ToString("0.0") + "°) round " + o.referenceBody.bodyName;
            TrafficScenario.InOrbit(route);
            TrafficScenario.Note(route, "Arrived in orbit: " + how + "; " + Ships.Mass(ship).ToString("0.00") + " t left.", false);
            ScreenMessages.PostScreenMessage(route.VesselName + " has arrived in orbit round " + o.referenceBody.bodyName, 8f, ScreenMessageStyle.UPPER_CENTER);
        }

        private static string Km(double m) => (m / 1000).ToString("#,0.0") + " km";

        /// <summary>
        /// The meeting: how near the ship really came (the test's measure of how well KSP followed the plan), then parked
        /// a safe distance behind the target on its orbit, paying fuel for whatever speed was still left to match.
        /// </summary>
        private static void Arrive(Route route, Vessel ship)
        {
            var target = Ships.Find(route.TargetId);
            if (target == null)
            {
                TrafficScenario.Stop(route, route.TargetName + " is gone.");
                return;
            }
            route.TargetName = target.vesselName;
            var ut = route.MeetUt;
            var to = target.orbitDriver.orbit;
            var orbit = ship.orbitDriver.orbit;
            var body = to.referenceBody;
            var tPos = to.getRelativePositionAtUT(ut);
            var tVel = to.getOrbitalVelocityAtUT(ut);

            string miss;
            double closing = 0;
            if (orbit.referenceBody == body)
            {
                var gap = (orbit.getRelativePositionAtUT(ut) - tPos).magnitude;
                closing = (orbit.getOrbitalVelocityAtUT(ut) - tVel).magnitude;
                miss = "came within " + gap.ToString("0") + " m of it at " + closing.ToString("0.0") + " m/s";
            }
            else
            {
                miss = "was round " + orbit.referenceBody.bodyName + ", not " + body.bodyName + " (the plan drifted)";
            }

            var used = "";
            var engine = Ships.MainEngine(ship);
            if (engine != null && closing > 0) Ships.Burn(ship, engine, closing, out used);
            var head = "Arrived: " + miss + (used.Length > 0 ? "; final approach used " + used : "") + "; " + Ships.Mass(ship).ToString("0.00") + " t left";
            // A debris sweep: no port; grabbed with the klaw (docs/DEBRIS-SWEEP.md).
            if (route.Sweep)
            {
                SweepFlyer.Arrive(route, ship, target, head);
                return;
            }
            // No free port to book: it waits behind the station instead.
            if (!PortBooking.Try(route, ship, target))
            {
                PortBooking.Wait(route, ship, target, head);
                return;
            }
            ComeIn(route, ship, target, head);
        }

        /// <summary>
        /// Met the station with a port booked: lined up to come in on it when the player is there, docked on rails when
        /// nobody's near either ship, otherwise parked beside it to dock when the player comes.
        /// </summary>
        internal static void ComeIn(Route route, Vessel ship, Vessel target, string head)
        {
            if (route.Sweep)
            {
                SweepFlyer.Arrive(route, ship, target, head);
                return;
            }
            if (LineUp(route, ship, target, head)) return;
            // Nobody near either ship: docked on rails, on the saved records, as KSP would leave them docked. Cleared to by
            // the station's controller first; a probe with nobody to fly it in waits behind the station instead.
            if (!ship.loaded && !target.loaded)
            {
                if (!CrewRules.MayDockOnRails(route, ship, target))
                {
                    PortBooking.Wait(route, ship, target, head, route.ArrivalHeldNote);
                    return;
                }
                var targetName = target.vesselName;
                if (RailsDocking.Dock(ship, target, out var why, TrafficScenario.PortsNotFor(route, target), route.BookedPortId, PortAccess.KeptFor(target, route.Role)) != null)
                {
                    TrafficScenario.Note(route, head + "; docked at " + targetName + " on rails.", false);
                    TrafficScenario.Docked(route);
                    ScreenMessages.PostScreenMessage(route.VesselName + " has docked at " + targetName, 6f, ScreenMessageStyle.UPPER_CENTER);
                    return;
                }
                head += "; couldn't dock on rails (" + why + ")";
            }
            Park(route, ship, target, head);
        }

        /// <summary>Parked beside the station and nobody near either (the tracking station, or flying elsewhere): it tries to dock on rails this often (real s).</summary>
        private const float AwayDockRetryS = 30f;

        /// <summary>
        /// Every frame for a parked route (Arrived): with neither it nor the station loaded, it docks on rails, on the saved
        /// records, as it would have arriving unwatched, rather than waiting for the player to come and watch (left 30 m
        /// from its port for the tracking station, it sat parked, the test of 2026-11-08). Loaded, the physics flyer or the
        /// stand-in docks it as before.
        /// </summary>
        internal static void DockWhileAway(Route route)
        {
            if (route.Sweep)
            {
                SweepFlyer.WhileAway(route);
                return;
            }
            var ship = Ships.Find(route.VesselId);
            var station = Ships.Find(route.TargetId);
            if (ship == null || station == null || ship.loaded || station.loaded || Time.time < route.AwayDockTry) return;
            route.AwayDockTry = Time.time + AwayDockRetryS;
            if (!CrewRules.MayDockOnRails(route, ship, station)) return; // a probe, and nobody aboard to fly it in: stays parked
            var stationName = station.vesselName;
            if (RailsDocking.Dock(ship, station, out var why, TrafficScenario.PortsNotFor(route, station), route.BookedPortId, PortAccess.KeptFor(station, route.Role)) == null)
            {
                if (route.AwayDockNote != why) TrafficScenario.Note(route, "Couldn't dock on rails while you're away (" + why + "): it stays parked.", false);
                route.AwayDockNote = why;
                return;
            }
            route.DockingSince = -1;
            TrafficScenario.Note(route, "Docked at " + stationName + " on rails while you were away.", false);
            TrafficScenario.Docked(route);
            ScreenMessages.PostScreenMessage(route.VesselName + " has docked at " + stationName, 6f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>
        /// Parks the ship on the target's own orbit, a few seconds behind it, so the gap holds until the player comes to
        /// dock: under 200 m, where KSP turns physics on for a ship near the one being flown, so docking can start; 100 m
        /// at least.
        /// </summary>
        internal static void Park(Route route, Vessel ship, Vessel target, string head)
        {
            var to = target.orbitDriver.orbit;
            var speed = to.getOrbitalVelocityAtUT(Planetarium.GetUniversalTime()).magnitude;
            var behind = Math.Min(MaxParkM, Math.Max(100, 2 * (Ships.Size(target) + Ships.Size(ship)) + 50));
            Ships.FollowOrbit(ship, to, behind / speed);
            route.State = RouteState.Arrived;
            TrafficScenario.Note(route, head + "; parked " + behind.ToString("0") + " m behind " + route.TargetName + ".", false);
            ScreenMessages.PostScreenMessage(route.VesselName + " has arrived at " + route.TargetName +
                                             (route.Sweep ? ": it sweeps it with the klaw (on rails once you're away from both)" : ": it docks on its own (on rails once you're away from both)"),
                8f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>How far out from the port the ship is lined up (m): just outside the 2.25 km at which KSP draws ships.</summary>
        internal const double LineUpM = 2400;

        /// <summary>The spot it comes in to and stops at, this far straight out from the port (m).</summary>
        internal const double StandoffM = 150;

        /// <summary>How fast it comes in along the port's axis (m/s, relative to the target).</summary>
        internal const double ComeInMs = 20;

        /// <summary>
        /// Meeting a station the player is at (it's loaded) with the autopilot on: instead of parking, the ship is put
        /// on the axis of a free port that fits, 2.4 km straight out, coming in at 20 m/s. That's just outside the range
        /// at which KSP draws ships, so it's done out of sight; the ship then comes into view, and the physics flyer
        /// brakes it to a stop 150 m off the port (docs/TRAFFIC-CONTROLLER.md, "The physics flyer: coming in to the station"). Placed relative to the target's own orbit, so
        /// only the 2.4 km offset goes through the world/orbit swap. False (and nothing done) when it can't be.
        /// </summary>
        private static bool LineUp(Route route, Vessel ship, Vessel target, string head)
        {
            if (route.Sweep) return SweepFlyer.LineUp(route, ship, target, head);
            if (!HighLogic.LoadedSceneIsFlight || !route.Autopilot || !target.loaded || ship.loaded) return false;
            // Its booked port if it's still free, else another free one that fits.
            var shut = TrafficScenario.PortsNotFor(route, target);
            var booked = Ships.FindPort(target, route.BookedPortId);
            var port = booked != null && Ships.IsFree(booked) && !shut.Contains(route.BookedPortId) ? booked : Ships.PickStationPort(ship, target, shut, PortAccess.KeptFor(target, route.Role));
            if (port == null) return false;
            route.BookedPortId = port.part.persistentId;

            var now = Planetarium.GetUniversalTime();
            var axis = (Vector3d)port.nodeTransform.forward;
            var spot = (Vector3d)port.nodeTransform.position + axis * (StandoffM + LineUpM);
            var to = target.orbitDriver.orbit;
            var pos = to.getRelativePositionAtUT(now) + (spot - target.GetWorldPos3D()).xzy;
            var vel = to.getOrbitalVelocityAtUT(now) + (-axis * ComeInMs).xzy;
            Ships.SetOrbit(ship, pos, vel, to.referenceBody, now);
            Ships.RaisePhysicsRange(ship, PhysicsFlyer.PhysicsRangeM);

            route.State = RouteState.Approaching;
            route.ApproachStage = -1;
            route.ApproachHoldDir = Vector3d.zero;
            route.ApproachNextCheckUt = double.NaN;
            route.ApproachPortId = port.part.persistentId;
            route.ApproachSince = Time.time;
            route.QueueSince = Time.time;
            CourseCheck.StopWarp();
            TrafficScenario.Note(route, head + "; coming in to " + target.vesselName + "'s " + port.part.partInfo.title + " from " +
                                       ((StandoffM + LineUpM) / 1000).ToString("0.0") + " km out at " + ComeInMs.ToString("0") + " m/s.", false);
            ScreenMessages.PostScreenMessage(route.VesselName + " is coming in to " + route.TargetName + ": watch for it", 8f, ScreenMessageStyle.UPPER_CENTER);
            return true;
        }

        /// <summary>A ship due at a station the player is at is lined up this long before the meeting (game s) at the latest...</summary>
        private const double LineUpEarlyS = 600;

        /// <summary>...or once it's this close (m), whichever comes first: well before KSP loads it at 2.25 km.</summary>
        private const double LineUpEarlyM = 30000;

        /// <summary>
        /// Every frame in flight for a flying route: when the player is at the target (it's loaded) and the ship isn't, and
        /// all that's left is the match at the meeting, the ship is lined up on a port now, while it's still out of sight,
        /// rather than at the meeting time. Otherwise it can come into KSP's range on its intercept, hundreds of m/s fast,
        /// with no room to stop (the crash of 2026-11-05). The match's fuel is paid as the rails flyer would.
        /// </summary>
        internal static void WatchArrival(Route route, double now)
        {
            if (!HighLogic.LoadedSceneIsFlight || !route.Autopilot || route.EndsInOrbit) return;
            var left = route.Burns.Where(b => !b.Done).ToList();
            if (left.Count > 1 || left.Count == 1 && left[0].Ut < route.MeetUt - 1) return;
            var ship = Ships.Find(route.VesselId);
            var target = Ships.Find(route.TargetId);
            if (ship == null || target == null || ship.loaded || !target.loaded) return;
            if (route.MeetUt - now > LineUpEarlyS && (ship.GetWorldPos3D() - target.GetWorldPos3D()).magnitude > LineUpEarlyM) return;

            var used = "";
            var engine = Ships.MainEngine(ship);
            foreach (var b in left)
            {
                if (engine != null) Ships.Burn(ship, engine, b.DeltaV, out used);
                b.Done = true;
            }
            var head = "Due at " + target.vesselName + " (you're there): lined up early" + (used.Length > 0 ? ", the match used " + used : "") + "; " +
                       Ships.Mass(ship).ToString("0.00") + " t left";
            if (!PortBooking.Try(route, ship, target)) PortBooking.Wait(route, ship, target, head);
            else if (!LineUp(route, ship, target, head)) Park(route, ship, target, head);
        }

        /// <summary>Coming in, time warp stops this long before the next checkpoint (game s).</summary>
        internal const double WarpStopS = 20;

        /// <summary>How long a lined-up ship may take to come into physics range before it's parked instead (real s).</summary>
        private const float ComeInGiveUpS = 300;

        /// <summary>
        /// Every frame while a ship is coming in: time warp stays off (on rails it would sail through the station), and
        /// if the player has gone, the ship never came into physics range, or the autopilot can't fly it, it's parked.
        /// </summary>
        internal static void WatchApproach(Route route)
        {
            var ship = Ships.Find(route.VesselId);
            var target = Ships.Find(route.TargetId);
            if (ship == null || target == null)
            {
                TrafficScenario.Stop(route, (ship == null ? route.VesselName : route.TargetName) + " is gone.");
                return;
            }
            string why = null;
            // Time warp packs it on purpose: the "never came into physics range" clock only runs without warp.
            if (TimeWarp.fetch != null && TimeWarp.CurrentRateIndex > 0) route.ApproachSince = Time.time;
            // Gone from both: the player is near neither the station nor the ship (riding along keeps the ship loaded).
            // Packed by time warp isn't gone: warping while riding the ship in (the station not yet loaded) parked it beside
            // the station, a jump, in the test of 2026-11-06. Only when the ship is unloaded too.
            if (!HighLogic.LoadedSceneIsFlight || !target.loaded && !ship.loaded) why = "you left";
            else if (!CourseCheck.OffRails(ship) && Time.time - route.ApproachSince > ComeInGiveUpS) why = "it never came into physics range";
            else if (CourseCheck.OffRails(ship) && !PhysicsFlyer.Flies(route) && route.Autopilot) why = "the autopilot can't fly it";
            if (why != null)
            {
                // Still without a port: it waits behind the station rather than parking beside it.
                // With nobody near either, it docks on rails (ComeIn), as it would arriving unwatched; else it parks.
                if (!PortBooking.Try(route, ship, target)) PortBooking.Wait(route, ship, target, "Coming in stopped (" + why + ")");
                else if (!ship.loaded && !target.loaded) ComeIn(route, ship, target, "Coming in stopped (" + why + ")");
                else Park(route, ship, target, "Coming in stopped (" + why + ")");
                return;
            }
            // Time warp is fine while it coasts between checkpoints far out; it stops 20 s before the next one, and there's
            // none close in (the last minute), where it brakes and steers.
            if (TimeWarp.fetch != null && TimeWarp.CurrentRateIndex > 0 && TimeWarp.WarpMode == TimeWarp.Modes.HIGH)
            {
                var next = route.ApproachNextCheckUt;
                var now = Planetarium.GetUniversalTime();
                if (double.IsNaN(next) || now >= next - WarpStopS - TimeWarp.CurrentRate * 0.1)
                {
                    CourseCheck.StopWarp();
                    ScreenMessages.PostScreenMessage(route.VesselName + " is coming in: " + (double.IsNaN(next) ? "no time warp close in" : "checkpoint coming up"), 3f,
                        ScreenMessageStyle.UPPER_CENTER);
                }
            }
        }
    }
}
