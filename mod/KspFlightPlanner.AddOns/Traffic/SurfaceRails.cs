using System;
using System.Linq;
using UnityEngine;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// Lift-offs and landings with nobody near (docs/SURFACE-TRAFFIC.md "On rails"), as trips in orbit are flown on rails:
    /// the fuel taken by the rocket equation and the craft put where the flying would leave it. A landing makes its burns
    /// down as any trip does, then at the braking time pays for braking and touchdown and is set down upright at the spot;
    /// a lift-off pays for the climb and is put straight into its round orbit along its heading. Cheats where the physics
    /// flyer flies (the path down and up isn't flown, the ground isn't watched): the planner and the start checks have
    /// already made sure it clears the ground and has the fuel.
    /// </summary>
    internal static class SurfaceRails
    {
        /// <summary>Braking and touchdown cost what the craft is moving at over the ground, plus falling from the height, plus this share and margin (as the physics flyer's flying margin).</summary>
        private const double LandShare = 0.15, LandMarginMs = 20;

        /// <summary>A climb costs the orbit's speed plus this share for gravity and steering.</summary>
        private const double ClimbShare = 0.1;

        /// <summary>
        /// Set down with its lowest point this far over the ground (m), and KSP settles it onto its legs when it loads. Its
        /// height is measured with the legs up (in orbit, when the landing starts), and deployed legs reach a metre or so lower:
        /// a short drop (2.5 m falls at 1.6 m/s on Minmus, 2.9 on the Mun) is safe, feet set into the ground aren't.
        /// </summary>
        private const double SetDownGapM = 2.5;

        /// <summary>
        /// A landing nobody is near: its burns down when they're due, then the touchdown at the braking time. True when it
        /// did something.
        /// </summary>
        internal static void Land(Route route, Vessel ship, double now)
        {
            // The player near the spot (at the base): it's loaded from far out and the physics flyer brings it down, so it
            // isn't set down here, unless it hasn't loaded by the braking time (then on rails).
            // Not past the braking time, though: waiting longer let it coast on past the spot (the test of 2026-12-15 never
            // loaded, coasted 8 km past, and was braked from there when the player switched to it).
            if (WatchedFromSpot(route, ship) && route.Burns.All(b => b.Done))
            {
                // KSP loads nothing under time warp on rails (the test of 2026-12-15 warped through and it never came into
                // view): warp stops in time for it to come within range and load.
                if (TimeWarp.fetch != null && TimeWarp.CurrentRateIndex > 0 && TimeWarp.WarpMode == TimeWarp.Modes.HIGH
                    && now + TimeWarp.CurrentRate * 0.1 + 1 >= route.BrakeUt - WatchLeadS)
                {
                    CourseCheck.StopWarp();
                    ScreenMessages.PostScreenMessage(route.VesselName + " is coming in to land: no time warp", 4f, ScreenMessageStyle.UPPER_CENTER);
                }
                if (Time.time - _watchLogAt > 15)
                {
                    _watchLogAt = Time.time;
                    var me = FlightGlobals.ActiveVessel;
                    var r = ship.vesselRanges.GetSituationRanges(ship.situation);
                    Debug.Log("[KspFlightPlanner] " + route.VesselName + " watched from the spot: " + ((ship.GetWorldPos3D() - me.GetWorldPos3D()).magnitude / 1000).ToString("0.0") +
                              " km from " + me.vesselName + ", " + ship.situation + ", load " + (r.load / 1000).ToString("0") + " km, unpack " + (r.unpack / 1000).ToString("0") +
                              " km; braking in " + (route.BrakeUt - now).ToString("0") + " s.");
                }
                if (now < route.BrakeUt) return;
                TrafficScenario.Note(route, "It didn't come into view in time to be flown down: set down on rails.", true);
            }
            for (var i = 0; i < 4 && route.Burns.FirstOrDefault(b => !b.Done) is RouteBurn burn && burn.Ut <= now && route.State == RouteState.Flying; i++)
                RailsFlyer.MakeBurn(route, ship, burn);
            if (route.State != RouteState.Flying || route.Burns.Any(b => !b.Done)) return;
            var at = route.State == RouteState.Descending ? now : route.BrakeUt;
            if (now < at)
            {
                // On rails KSP destroys a craft whose path goes through the ground: set down now if it would before the
                // braking time (the test of 2026-12-15: the tanker "crashed through terrain" on rails).
                if (!PathHitsGround(ship, now)) return;
                TrafficScenario.Note(route, "Its path met the ground " + (at - now).ToString("0") + " s before the braking time: set down now.", true);
                at = now;
            }
            SetDown(route, ship, at);
        }

        // ---- Course check ------------------------------------------------------------------------------------------

        /// <summary>Moved only when it's further off than this (s), and only when the match is at least this close (m).</summary>
        private const double RetimeMinS = 1, RetimeMatchM = 3000, RetimeSearchS = 600;

        /// <summary>
        /// Notes where the plan has the craft when braking starts, on the ground's own frame (latitude, longitude, height),
        /// from its orbit now and the burns down: what <see cref="CheckCourse"/> brings it back to.
        /// </summary>
        internal static void RecordBrakePoint(Route route, Orbit from, double now)
        {
            var o = AfterBurns(from, route, 0, now);
            if (o == null) return;
            var p = GroundFrame(from.referenceBody, o, route.BrakeUt, now);
            if (double.IsNaN(p.Lat) || double.IsNaN(p.Lon) || double.IsNaN(p.Alt)) return;
            route.BrakeLat = p.Lat;
            route.BrakeLon = p.Lon;
            route.BrakeAlt = p.Alt;
        }

        /// <summary>
        /// The course check for a landing (docs/SURFACE-TRAFFIC.md "Course check"). A push clear of the station, or time in
        /// physics, leaves it a little ahead of or behind the plan: half an orbit on, a few m/s put the Min Bus 90 s ahead and
        /// it crossed the spot before its braking time (the test of 2026-12-15). The burns down are the same, so the path is
        /// the same shape, only earlier or later: its burns still to come and its braking are moved by the time that puts it
        /// back at the plan's braking point.
        /// </summary>
        internal static void CheckCourse(Route route, Vessel ship, double now)
        {
            if (double.IsNaN(route.BrakeLat) || double.IsNaN(route.BrakeLon) || double.IsNaN(route.BrakeAlt)) return;
            var body = ship.mainBody;
            var orbit = ship.orbitDriver.orbit;
            var want = GroundVector(body, route.BrakeLat, route.BrakeLon, route.BrakeAlt);
            double Miss(double shift)
            {
                var o = AfterBurns(orbit, route, shift, now);
                if (o == null) return double.PositiveInfinity;
                var p = GroundFrame(body, o, route.BrakeUt + shift, now);
                return (GroundVector(body, p.Lat, p.Lon, p.Alt) - want).magnitude;
            }
            var before = Miss(0);
            if (double.IsNaN(before)) return;
            double best = 0, bestMiss = before;
            for (var s = -RetimeSearchS; s <= RetimeSearchS; s += 2)
            {
                var m = Miss(s);
                if (m < bestMiss) { bestMiss = m; best = s; }
            }
            for (var s = best - 2; s <= best + 2; s += 0.1)
            {
                var m = Miss(s);
                if (m < bestMiss) { bestMiss = m; best = s; }
            }
            if (Math.Abs(best) < RetimeMinS || before - bestMiss < 100)
            {
                TrafficScenario.Note(route, "Course check: on its landing path (braking point within " + Distance(before) + ").", false);
                return;
            }
            if (bestMiss > RetimeMatchM)
            {
                TrafficScenario.Note(route, "Course check: off its landing path, " + Distance(bestMiss) + " from the planned braking point at best; it may come down off the spot. Plan it again to fix it.", true);
                return;
            }
            foreach (var b in route.Burns.Where(b => !b.Done)) b.Ut += best;
            route.BrakeUt += best;
            route.MeetUt = route.BrakeUt;
            TrafficScenario.Note(route, "Course check: it was " + Math.Abs(best).ToString("0") + " s " + (best < 0 ? "ahead of" : "behind") + " its landing path; " +
                                        (route.Burns.Any(b => !b.Done) ? "its burns and braking" : "its braking") + " moved " + (best < 0 ? "earlier" : "later") +
                                        " to match (braking point now within " + Distance(bestMiss) + ", was " + Distance(before) + ").", true);
        }

        /// <summary>Its orbit after the burns still to come, each <paramref name="shift"/> s later; null when one would come before now.</summary>
        private static Orbit AfterBurns(Orbit start, Route route, double shift, double now)
        {
            var body = start.referenceBody;
            var o = new Orbit(start.inclination, start.eccentricity, start.semiMajorAxis, start.LAN, start.argumentOfPeriapsis, start.meanAnomalyAtEpoch, start.epoch, body);
            foreach (var b in route.Burns.Where(b => !b.Done).OrderBy(b => b.Ut))
            {
                var t = b.Ut + shift;
                if (t < now + 5) return null;
                var pos = o.getRelativePositionAtUT(t);
                var vel = o.getOrbitalVelocityAtUT(t);
                Ships.Axes(pos, vel, out var prograde, out var normal, out var radial);
                var next = new Orbit();
                next.UpdateFromStateVectors(pos, vel + prograde * b.Prograde + normal * b.Normal + radial * b.Radial, body, t);
                o = next;
            }
            return o;
        }

        /// <summary>Where an orbit has the craft at <paramref name="ut"/>, on the ground's own frame (the body turns meanwhile).</summary>
        private static (double Lat, double Lon, double Alt) GroundFrame(CelestialBody body, Orbit o, double ut, double now)
        {
            var turn = body.rotates && body.rotationPeriod > 0 ? 360.0 / body.rotationPeriod : 0;
            var at = o.getPositionAtUT(ut);
            return (body.GetLatitude(at), body.GetLongitude(at) - turn * (ut - now), (at - body.position).magnitude - body.Radius);
        }

        private static Vector3d GroundVector(CelestialBody body, double lat, double lon, double alt)
        {
            var la = lat * Math.PI / 180;
            var lo = lon * Math.PI / 180;
            var r = body.Radius + alt;
            return new Vector3d(r * Math.Cos(la) * Math.Cos(lo), r * Math.Cos(la) * Math.Sin(lo), r * Math.Sin(la));
        }

        private static string Distance(double m) => m < 10_000 ? m.ToString("0") + " m" : (m / 1000).ToString("0.0") + " km";

        /// <summary>A landing whose spot is near the craft the player is flying: loaded from this far away.</summary>
        internal const float LoadNearSpotM = 60_000;

        /// <summary>The spot counts as watched when the player's craft is within this of it (m).</summary>
        private const double WatchedSpotM = 20_000;

        private static float _watchLogAt = -100;

        /// <summary>Watched from the spot, time warp stops this long before the braking time (s): time to come within range and load.</summary>
        private const double WatchLeadS = 420;

        /// <summary>
        /// The player is flying a craft landed near the landing spot (at the base, in the flight scene): the ship is let load and come off rails
        /// from <see cref="LoadNearSpotM"/>, so it comes into view and the physics flyer lands it. True when so.
        /// </summary>
        internal static bool WatchedFromSpot(Route route, Vessel ship)
        {
            // Only from the ground: a station in a low orbit passes within 20 km of the spot too, and was taken for watching
            // (the test of 2026-12-15: the player at Min Station, the landing held back for physics, and it coasted past).
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel is not Vessel me || me == ship || me.mainBody != ship.mainBody || !me.LandedOrSplashed) return false;
            var spot = me.mainBody.GetWorldSurfacePosition(route.LandLat, route.LandLon, me.mainBody.TerrainAltitude(route.LandLat, route.LandLon));
            if ((me.GetWorldPos3D() - spot).magnitude > WatchedSpotM) return false;
            Ships.RaiseLoadRange(ship, LoadNearSpotM);
            return true;
        }

        /// <summary>How close over the ground (m) its path may come on rails before it's set down early.</summary>
        private const double RailsGroundM = 100;

        /// <summary>
        /// Its path comes within <see cref="RailsGroundM"/> of the ground before the next look (a few seconds ahead, more
        /// under time warp, as KSP moves it further each frame), the ground turning under it meanwhile.
        /// </summary>
        private static bool PathHitsGround(Vessel ship, double now)
        {
            var body = ship.mainBody;
            var orbit = ship.orbitDriver.orbit;
            if (orbit.PeA > 15_000 + (body.pqsController != null ? body.pqsController.radiusMax - body.Radius : 0)) return false;
            var turn = body.rotates && body.rotationPeriod > 0 ? 360.0 / body.rotationPeriod : 0;
            var rate = TimeWarp.fetch != null ? TimeWarp.CurrentRate : 1;
            var ahead = Math.Max(10, rate * 3);
            var step = Math.Max(0.5, ahead / 60);
            for (var t = 0.0; t <= ahead; t += step)
            {
                var at = orbit.getPositionAtUT(now + t);
                var height = (at - body.position).magnitude - body.Radius;
                var ground = body.TerrainAltitude(body.GetLatitude(at), body.GetLongitude(at) - turn * t);
                if (height - Math.Max(0, ground) < RailsGroundM) return true;
            }
            return false;
        }

        /// <summary>Come down mid-descent, nobody near any more: set down from where it is now.</summary>
        internal static void FinishDescent(Route route, Vessel ship, double now) => SetDown(route, ship, now);

        /// <summary>
        /// The pad a landing comes down on, or null for bare ground. With another craft standing on it, the landing is moved
        /// to clear ground beside it. Settled once, as the descent (or the setting down) starts.
        /// </summary>
        internal static LandingPad.Pad PadFor(Route route, Vessel ship)
        {
            LandingPad.Pads.Changed();
            var pad = LandingPad.Pads.At(ship.mainBody, route.LandLat, route.LandLon);
            if (pad == null) return null;
            var on = LandingPad.Pads.On(pad, ship.persistentId);
            if (on == null)
            {
                route.LandLat = pad.Lat;
                route.LandLon = pad.Lon;
                return pad;
            }
            LandingPad.Pads.Beside(pad, ship.persistentId, out route.LandLat, out route.LandLon);
            TrafficScenario.Note(route, pad.Name + " is taken by " + on.Name + ": landing on the ground beside it.", true);
            return null;
        }

        private static void SetDown(Route route, Vessel ship, double ut)
        {
            var orbit = ship.orbitDriver.orbit;
            var body = orbit.referenceBody;
            // What it has to lose: its speed (in space; the ground turns slowly on the airless moons, so a little over), and
            // falling from its height to the ground at the spot.
            var r = orbit.getRelativePositionAtUT(ut).magnitude;
            var speed = orbit.getOrbitalVelocityAtUT(ut).magnitude;
            // Onto a pad's deck when there's one at the spot (docs/LANDING-PAD.md "Landing on it").
            var pad = PadFor(route, ship);
            var ground = pad?.DeckAlt ?? body.TerrainAltitude(route.LandLat, route.LandLon);
            var height = Math.Max(0, r - body.Radius - ground);
            var g = body.gravParameter / (r * r);
            var need = (speed + Math.Sqrt(2 * g * height)) * (1 + LandShare) + LandMarginMs;
            var engine = Ships.MainEngine(ship);
            if (engine == null)
            {
                TrafficScenario.Stop(route, ship.vesselName + " has no engine with fuel left to land with: it's left where it is.");
                return;
            }
            var got = Ships.Burn(ship, engine, need, out var used);
            if (got < need - 0.5)
                TrafficScenario.Note(route, "Landed on its last drops: braking and touchdown took " + need.ToString("0") + " m/s and it had " + got.ToString("0") + ".", true);
            PlaceLanded(ship, body, route.LandLat, route.LandLon, ground, route.LandHeightM > 0 ? route.LandHeightM : Math.Max(2, Ships.Size(ship) * 0.6));
            LandingPad.Pads.Changed();
            TrafficScenario.Landed(route);
            TrafficScenario.Note(route, "Landed at " + ApproachRules.Place(body.bodyName, route.TargetName) + " (on rails: braking and touchdown " + got.ToString("0") + " m/s, used " + used + "); " +
                                        Ships.Mass(ship).ToString("0.00") + " t left.", true);
            ScreenMessages.PostScreenMessage(route.VesselName + " has landed on " + body.bodyName, 6f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>
        /// A lift-off nobody is near, at its time: as the physics flyer flies it. The climb is paid for and the craft put where
        /// the engines cut, a little way downrange along its heading, coasting up to an apoapsis at the planned height; the
        /// circularising burn there is then made as any trip's burn (on rails, or flown if the player comes near), and after
        /// it the meeting is planned, or it's done when it only went to orbit.
        /// </summary>
        internal static void LiftOff(Route route, Vessel ship, double now)
        {
            var body = ship.mainBody;
            var engine = Ships.MainEngine(ship);
            if (engine == null)
            {
                TrafficScenario.Stop(route, ship.vesselName + " has no engine with fuel: it stays on the ground.");
                return;
            }
            var mu = body.gravParameter;

            // Where it is and which way the heading points, now (the spot hardly turns in the minute or two a climb takes).
            var lat = ship.latitude;
            var lon = ship.longitude;
            var here = body.GetWorldSurfacePosition(lat, lon, 0) - body.position;
            var up = here.normalized;
            var north = Vector3d.Exclude(up, body.GetWorldSurfacePosition(lat + 0.01, lon, 0) - body.position - here).normalized;
            var east = Vector3d.Cross(up, north);
            if (Vector3d.Dot(east, body.GetWorldSurfacePosition(lat, lon + 0.01, 0) - body.position - here) < 0) east = -east;
            var heading = route.LiftHeading * Math.PI / 180;
            var along = north * Math.Cos(heading) + east * Math.Sin(heading);

            // Where the engines cut: the usual height, or steeper and higher till the way up clears the ground (a lander put
            // at 5.0 km east of the Mun's East Crater was inside the hill there, 2026-12-28).
            var accel = engine.ThrustKn / Math.Max(1e-3, Ships.Mass(ship));
            var cut = ClimbPath.Find(body.Radius, mu, Math.Max(0, ship.altitude), route.LiftApM, accel, GroundAlong(body, up, along));
            if (cut == null)
            {
                TrafficScenario.Stop(route, "No way up over the ground ahead on heading " + route.LiftHeading.ToString("0") + "°: it stays on the ground.");
                return;
            }
            // The ground's own turning helps going east (about 9 m/s on Minmus).
            var spin = body.rotates && body.rotationPeriod > 0 ? 2 * Math.PI * body.Radius * Math.Cos(lat * Math.PI / 180) / body.rotationPeriod : 0;
            var need = cut.Speed * (1 + ClimbShare) + cut.ExtraDv - spin * Math.Sin(heading);
            var ra = body.Radius + cut.ApM;
            var round = Math.Max(0, Math.Sqrt(mu / ra) - cut.Across * (body.Radius + cut.AltM) / ra);
            var have = Ships.DeltaVLeft(ship, out _);
            if (have < need + round)
            {
                TrafficScenario.Stop(route, ship.vesselName + " has " + have.ToString("0") + " m/s; reaching orbit takes about " + (need + round).ToString("0") +
                                            (cut.ExtraDv > 0 ? ", with a steeper climb over the high ground ahead" : "") + ": it stays on the ground.");
                return;
            }
            var got = Ships.Burn(ship, engine, need, out var used);
            route.LiftApM = cut.ApM;

            var rb = body.Radius + cut.AltM;
            var dir = up * Math.Cos(cut.Angle) + along * Math.Sin(cut.Angle);
            var flight = -up * Math.Sin(cut.Angle) + along * Math.Cos(cut.Angle);
            var pos = (dir * rb).xzy;
            var vel = (flight * cut.Across + dir * cut.Up).xzy;

            Unland(ship);
            Ships.SetOrbit(ship, pos, vel, body, now);
            SetLegs(ship, false);
            TrafficScenario.Note(route, "Lifted off on rails: heading " + route.LiftHeading.ToString("0") + "°, engines cut " + ((rb - body.Radius) / 1000).ToString("0.0") +
                                        " km up, coasting to " + (route.LiftApM / 1000).ToString("0.0") + " km" +
                                        (cut.ExtraDv > 0 ? " (steeper, over high ground)" : "") + ", at least " + cut.ClearanceM.ToString("0") + " m over the ground; climb " + got.ToString("0") + " m/s, used " + used + "; " +
                                        Ships.Mass(ship).ToString("0.00") + " t left.", true);
            ScreenMessages.PostScreenMessage(route.VesselName + " has lifted off from " + body.bodyName, 6f, ScreenMessageStyle.UPPER_CENTER);
            Circularise(route, ship, now, "Climb done");
        }

        /// <summary>
        /// The ground's height along a great circle from <paramref name="up"/> toward <paramref name="along"/> (unit vectors
        /// now, not turning with the body), for <see cref="ClimbPath"/>: by angle round (radians) and time from now (s).
        /// </summary>
        internal static Func<double, double, double> GroundAlong(CelestialBody body, Vector3d up, Vector3d along) => (angle, t) =>
        {
            var at = body.position + (up * Math.Cos(angle) + along * Math.Sin(angle)) * body.Radius;
            var turned = body.rotates && Math.Abs(body.rotationPeriod) > 0 ? 360 * t / body.rotationPeriod : 0;
            return body.TerrainAltitude(body.GetLatitude(at), body.GetLongitude(at) - turned);
        };

        /// <summary>
        /// The climb's engines are off and its apoapsis is high enough: the circularising burn there is added to the route and
        /// it goes on as a trip to that orbit (flown, or made on rails). Shared by the physics flyer and the rails lift-off.
        /// </summary>
        internal static void Circularise(Route route, Vessel ship, double now, string what)
        {
            var orbit = ship.orbitDriver.orbit;
            var body = orbit.referenceBody;
            orbit.UpdateFromUT(now);
            var ut = now + orbit.timeToAp;
            var pos = orbit.getRelativePositionAtUT(ut);
            var vel = orbit.getOrbitalVelocityAtUT(ut);
            var flat = Vector3d.Exclude(pos, vel).normalized;
            var want = flat * Math.Sqrt(body.gravParameter / pos.magnitude);
            var dv = want - vel;
            Ships.Axes(pos, vel, out var prograde, out var normal, out var radial);
            route.Burns.Add(new RouteBurn
            {
                Ut = ut,
                Prograde = Vector3d.Dot(dv, prograde),
                Normal = Vector3d.Dot(dv, normal),
                Radial = Vector3d.Dot(dv, radial),
                Title = "Circularise at " + (orbit.ApA / 1000).ToString("0.0") + " km",
            });
            var goal = new Orbit();
            goal.UpdateFromStateVectors(pos, want, body, ut);
            route.GoalBody = body.bodyName;
            route.GoalSma = goal.semiMajorAxis;
            route.GoalEcc = goal.eccentricity;
            route.GoalInc = goal.inclination;
            route.GoalLan = goal.LAN;
            route.GoalArgPe = goal.argumentOfPeriapsis;
            route.GoalMeanAnomaly = goal.meanAnomalyAtEpoch;
            route.GoalEpoch = goal.epoch;
            route.MeetUt = ut;
            route.LiftsOff = false;
            route.State = RouteState.Flying;
            TrafficScenario.Note(route, what + ": apoapsis " + (orbit.ApA / 1000).ToString("0.0") + " km, periapsis " + (orbit.PeA / 1000).ToString("0.0") +
                                        " km; circularising there in " + KSPUtil.PrintTimeCompact(ut - now, false) + " (" + dv.magnitude.ToString("0") + " m/s).", true);
        }

        /// <summary>Round after lifting off to meet a craft: the planner plans the meeting from this orbit (as for a trip gone off course).</summary>
        internal static void MeetAfterLiftOff(Route route, Vessel ship)
        {
            route.GoalBody = "";
            route.TargetId = route.LiftMeetId;
            route.TargetName = route.LiftMeetName;
            route.LiftMeetId = 0;
            route.NoControllers = false;
            CourseCheck.PlanFromHere(route, ship, "in orbit after lifting off: the meeting with " + route.TargetName + " is planned from here");
        }

        /// <summary>
        /// Legs (and wheels) down or up on a craft, loaded or not: KSP's Gear group does it for a loaded one; for one on
        /// rails its parts' saved deploy state and the saved group are set, so it loads standing on them (the test of
        /// 2026-12-15 loaded with its legs up and settled onto its engine).
        /// </summary>
        internal static void SetLegs(Vessel ship, bool down)
        {
            ship.ActionGroups.SetGroup(KSPActionGroup.Gear, down);
            if (ship.loaded)
            {
                // Each leg told directly too: the Gear group does nothing when KSP already has it in that state while the
                // legs aren't (a craft set down on rails, or legs moved by hand), and the legs stayed down all the way up
                // to the station (the test of 2026-12-16).
                var param = new KSPActionParam(KSPActionGroup.Gear, down ? KSPActionType.Activate : KSPActionType.Deactivate);
                foreach (var part in ship.parts)
                foreach (var leg in part.FindModulesImplementing<ModuleWheels.ModuleWheelDeployment>())
                    leg.ActionToggle(param);
                return;
            }
            var pv = ship.protoVessel;
            if (pv == null) return;
            foreach (var part in pv.protoPartSnapshots)
            foreach (var module in part.modules)
            {
                if (module.moduleName != "ModuleWheelDeployment" || module.moduleValues == null) continue;
                module.moduleValues.SetValue("stateString", down ? "Deployed" : "Retracted", true);
                module.moduleValues.SetValue("position", down ? "1" : "0", true);
            }
            pv.actionGroups?.SetValue("Gear", (down ? "True" : "False") + ", 0", true);
        }

        /// <summary>Mid-climb, nobody near any more: put into its orbit from here, paying what's left of the orbit's speed.</summary>
        internal static void FinishClimb(Route route, Vessel ship, double now)
        {
            var body = ship.mainBody;
            var orbitSpeed = Math.Sqrt(body.gravParameter / (body.Radius + route.LiftApM));
            var left = Math.Max(0, orbitSpeed * (1 + ClimbShare) - ship.orbitDriver.orbit.getOrbitalVelocityAtUT(now).magnitude);
            var engine = Ships.MainEngine(ship);
            if (engine != null && left > 0) Ships.Burn(ship, engine, left, out _);
            var o = ship.orbitDriver.orbit;
            var pos = o.getRelativePositionAtUT(now);
            var r = body.Radius + route.LiftApM;
            var vel = Vector3d.Exclude(pos, o.getOrbitalVelocityAtUT(now)).normalized * Math.Sqrt(body.gravParameter / r);
            Ships.SetOrbit(ship, pos.normalized * r, vel, body, now);
            SetLegs(ship, false);
            route.LiftsOff = false;
            route.State = RouteState.Flying;
            TrafficScenario.Note(route, "Physics went off mid-climb: put into its " + (route.LiftApM / 1000).ToString("0.0") + " km orbit on rails (" + left.ToString("0") + " m/s more).", true);
            if (route.LiftMeetId != 0)
            {
                route.GoalBody = "";
                route.TargetId = route.LiftMeetId;
                route.TargetName = route.LiftMeetName;
                route.LiftMeetId = 0;
                route.NoControllers = false;
                CourseCheck.PlanFromHere(route, ship, "in orbit after lifting off: the meeting with " + route.TargetName + " is planned from here");
                return;
            }
            o = ship.orbitDriver.orbit;
            route.GoalBody = body.bodyName;
            route.GoalSma = o.semiMajorAxis;
            route.GoalEcc = o.eccentricity;
            route.GoalInc = o.inclination;
            route.GoalLan = o.LAN;
            route.GoalArgPe = o.argumentOfPeriapsis;
            route.GoalMeanAnomaly = o.meanAnomalyAtEpoch;
            route.GoalEpoch = o.epoch;
            RailsFlyer.ArriveInOrbit(route, ship);
        }

        /// <summary>
        /// Puts a craft nobody is near down on the ground at a spot: landed, upright (its long axis along the local up),
        /// its root <paramref name="height"/> over <paramref name="ground"/> (the ground's height there, or a pad's deck), legs down and wheel brakes on; the save's copy too.
        /// </summary>
        internal static void PlaceLanded(Vessel ship, CelestialBody body, double lat, double lon, double ground, double height)
        {
            if (ship.loaded && !ship.packed) ship.GoOnRails();
            var alt = ground + height + SetDownGapM;
            var overTerrain = (float)(alt - body.TerrainAltitude(lat, lon)); // on a pad, more than its own height
            var up = (body.GetWorldSurfacePosition(lat, lon, alt) - body.position).normalized;
            var world = Quaternion.FromToRotation(Vector3.up, (Vector3)up);
            var srf = Quaternion.Inverse(body.bodyTransform.rotation) * world;
            ship.Landed = true;
            ship.Splashed = false;
            ship.landedAt = "";
            ship.situation = Vessel.Situations.LANDED;
            ship.latitude = lat;
            ship.longitude = lon;
            ship.altitude = alt;
            ship.heightFromTerrain = overTerrain;
            ship.srfRelRotation = srf;
            ship.orbitDriver.updateMode = OrbitDriver.UpdateMode.IDLE;
            ship.SetPosition(body.GetWorldSurfacePosition(lat, lon, alt));
            SetLegs(ship, true);
            ship.ActionGroups.SetGroup(KSPActionGroup.Brakes, true);
            var pv = ship.protoVessel;
            if (pv != null)
            {
                pv.landed = true;
                pv.splashed = false;
                pv.landedAt = "";
                pv.situation = Vessel.Situations.LANDED;
                pv.latitude = lat;
                pv.longitude = lon;
                pv.altitude = alt;
                pv.height = overTerrain;
                pv.rotation = srf;
            }
        }

        /// <summary>A landed craft made free to fly (the orbit is set after).</summary>
        private static void Unland(Vessel ship)
        {
            if (ship.loaded && !ship.packed) ship.GoOnRails();
            ship.Landed = false;
            ship.Splashed = false;
            ship.landedAt = "";
            ship.situation = Vessel.Situations.ORBITING;
            ship.orbitDriver.updateMode = OrbitDriver.UpdateMode.UPDATE;
            ship.ActionGroups.SetGroup(KSPActionGroup.Brakes, false);
            var pv = ship.protoVessel;
            if (pv != null)
            {
                pv.landed = false;
                pv.splashed = false;
                pv.landedAt = "";
                pv.situation = Vessel.Situations.ORBITING;
            }
        }

        /// <summary>How far the craft's root sits above its lowest point, along its long axis (m): measured while it's loaded, for setting it down on rails later.</summary>
        internal static double RootHeight(Vessel v)
        {
            if (!v.loaded)
            {
                // On rails: from the saved parts' places along the craft's long axis, a metre for the lowest part's own size.
                var parts = v.protoVessel?.protoPartSnapshots;
                if (parts == null || parts.Count == 0) return 0;
                return Math.Max(0, parts.Max(p => -(double)p.position.y)) + 1;
            }
            var down = -(Vector3d)v.transform.up;
            var origin = (Vector3d)v.transform.position;
            double best = 0;
            foreach (var part in v.parts)
            foreach (var c in part.GetComponentsInChildren<Collider>())
            {
                if (c == null || !c.enabled || c.isTrigger) continue;
                var b = c.bounds;
                var ext = Math.Abs(b.extents.x * down.x) + Math.Abs(b.extents.y * down.y) + Math.Abs(b.extents.z * down.z);
                best = Math.Max(best, Vector3d.Dot((Vector3d)b.center - origin, down) + ext);
            }
            return best;
        }
    }
}
