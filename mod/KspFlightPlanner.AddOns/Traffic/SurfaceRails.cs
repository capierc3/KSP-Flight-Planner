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
            // isn't set down here, unless it never loads (then on rails two minutes after the braking time).
            if (WatchedFromSpot(route, ship) && now < route.BrakeUt + WatchedGraceS && route.Burns.All(b => b.Done)) return;
            for (var i = 0; i < 4 && route.Burns.FirstOrDefault(b => !b.Done) is RouteBurn burn && burn.Ut <= now && route.State == RouteState.Flying; i++)
                RailsFlyer.MakeBurn(route, ship, burn);
            if (route.State != RouteState.Flying || route.Burns.Any(b => !b.Done)) return;
            var at = route.State == RouteState.Descending ? now : route.BrakeUt;
            if (now < at) return;
            SetDown(route, ship, at);
        }

        /// <summary>A landing whose spot is near the craft the player is flying: loaded from this far away.</summary>
        internal const float LoadNearSpotM = 60_000;

        /// <summary>The spot counts as watched when the player's craft is within this of it (m).</summary>
        private const double WatchedSpotM = 20_000;

        /// <summary>Watched, it waits this long past the braking time for physics before it's set down on rails anyway (s).</summary>
        private const double WatchedGraceS = 120;

        /// <summary>
        /// The player is flying a craft near the landing spot (in the flight scene): the ship is let load and come off rails
        /// from <see cref="LoadNearSpotM"/>, so it comes into view and the physics flyer lands it. True when so.
        /// </summary>
        internal static bool WatchedFromSpot(Route route, Vessel ship)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel is not Vessel me || me == ship || me.mainBody != ship.mainBody) return false;
            var spot = me.mainBody.GetWorldSurfacePosition(route.LandLat, route.LandLon, me.mainBody.TerrainAltitude(route.LandLat, route.LandLon));
            if ((me.GetWorldPos3D() - spot).magnitude > WatchedSpotM) return false;
            Ships.RaiseLoadRange(ship, LoadNearSpotM);
            return true;
        }

        /// <summary>Come down mid-descent, nobody near any more: set down from where it is now.</summary>
        internal static void FinishDescent(Route route, Vessel ship, double now) => SetDown(route, ship, now);

        private static void SetDown(Route route, Vessel ship, double ut)
        {
            var orbit = ship.orbitDriver.orbit;
            var body = orbit.referenceBody;
            // What it has to lose: its speed (in space; the ground turns slowly on the airless moons, so a little over), and
            // falling from its height to the ground at the spot.
            var r = orbit.getRelativePositionAtUT(ut).magnitude;
            var speed = orbit.getOrbitalVelocityAtUT(ut).magnitude;
            var ground = body.TerrainAltitude(route.LandLat, route.LandLon);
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
            PlaceLanded(ship, body, route.LandLat, route.LandLon, route.LandHeightM > 0 ? route.LandHeightM : Math.Max(2, Ships.Size(ship) * 0.6));
            TrafficScenario.Landed(route);
            TrafficScenario.Note(route, "Landed at " + body.bodyName + " " + route.TargetName + " (on rails: braking and touchdown " + got.ToString("0") + " m/s, used " + used + "); " +
                                        Ships.Mass(ship).ToString("0.00") + " t left.", true);
            ScreenMessages.PostScreenMessage(route.VesselName + " has landed on " + body.bodyName, 6f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>
        /// A lift-off nobody is near, at its time: the climb paid for, and the craft put on a round orbit at the planned
        /// height, in the plane its heading gives, a little way downrange. Then on as the physics flyer goes on: the meeting
        /// planned from there, or done when it was only going to orbit.
        /// </summary>
        internal static void LiftOff(Route route, Vessel ship, double now)
        {
            var body = ship.mainBody;
            var engine = Ships.MainEngine(ship);
            var r = body.Radius + route.LiftApM;
            var orbitSpeed = Math.Sqrt(body.gravParameter / r);
            // The ground's own turning helps going east (about 9 m/s on Minmus).
            var spin = body.rotates && body.rotationPeriod > 0 ? 2 * Math.PI * body.Radius * Math.Cos(ship.latitude * Math.PI / 180) / body.rotationPeriod : 0;
            var need = orbitSpeed * (1 + ClimbShare) - spin * Math.Sin(route.LiftHeading * Math.PI / 180);
            if (engine == null)
            {
                TrafficScenario.Stop(route, ship.vesselName + " has no engine with fuel: it stays on the ground.");
                return;
            }
            var have = Ships.DeltaVLeft(ship, out _);
            if (have < need)
            {
                TrafficScenario.Stop(route, ship.vesselName + " has " + have.ToString("0") + " m/s; the climb takes about " + need.ToString("0") + ": it stays on the ground.");
                return;
            }
            var got = Ships.Burn(ship, engine, need, out var used);

            // Where it is and which way the heading points, now (the spot hardly turns in the minutes a climb takes).
            var lat = ship.latitude;
            var lon = ship.longitude;
            var here = body.GetWorldSurfacePosition(lat, lon, 0) - body.position;
            var up = here.normalized;
            var north = (body.GetWorldSurfacePosition(lat + 0.01, lon, 0) - body.position - here).normalized;
            north = Vector3d.Exclude(up, north).normalized;
            var east = Vector3d.Cross(up, north);
            if (Vector3d.Dot(east, (body.GetWorldSurfacePosition(lat, lon + 0.01, 0) - body.position - here)) < 0) east = -east;
            var heading = route.LiftHeading * Math.PI / 180;
            var along = north * Math.Cos(heading) + east * Math.Sin(heading);
            // Downrange by the ground covered on the climb: about half the orbit's speed for as long as reaching it takes.
            var accel = engine.ThrustKn / Math.Max(1e-3, Ships.Mass(ship));
            var climbS = Math.Max(30, Math.Min(600, orbitSpeed / Math.Max(0.5, accel * 0.7)));
            var angle = 0.5 * orbitSpeed * climbS / r;
            var dir = up * Math.Cos(angle) + along * Math.Sin(angle);
            var flight = -up * Math.Sin(angle) + along * Math.Cos(angle);
            var pos = (dir * r).xzy;
            var vel = (flight * orbitSpeed).xzy;

            Unland(ship);
            Ships.SetOrbit(ship, pos, vel, body, now);
            ship.ActionGroups.SetGroup(KSPActionGroup.Gear, false);
            route.LiftsOff = false;
            route.State = RouteState.Flying;
            TrafficScenario.Note(route, "Lifted off on rails: heading " + route.LiftHeading.ToString("0") + "°, into a " + (route.LiftApM / 1000).ToString("0.0") + " km orbit; climb " +
                                        got.ToString("0") + " m/s, used " + used + "; " + Ships.Mass(ship).ToString("0.00") + " t left.", true);
            ScreenMessages.PostScreenMessage(route.VesselName + " has lifted off into orbit round " + body.bodyName, 6f, ScreenMessageStyle.UPPER_CENTER);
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
            var o = ship.orbitDriver.orbit;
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
            ship.ActionGroups.SetGroup(KSPActionGroup.Gear, false);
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
        /// its root <paramref name="height"/> over the ground, legs down and wheel brakes on; the save's copy too.
        /// </summary>
        internal static void PlaceLanded(Vessel ship, CelestialBody body, double lat, double lon, double height)
        {
            if (ship.loaded && !ship.packed) ship.GoOnRails();
            var alt = body.TerrainAltitude(lat, lon) + height + SetDownGapM;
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
            ship.heightFromTerrain = (float)(height + SetDownGapM);
            ship.srfRelRotation = srf;
            ship.orbitDriver.updateMode = OrbitDriver.UpdateMode.IDLE;
            ship.SetPosition(body.GetWorldSurfacePosition(lat, lon, alt));
            ship.ActionGroups.SetGroup(KSPActionGroup.Gear, true);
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
                pv.height = (float)(height + SetDownGapM);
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
