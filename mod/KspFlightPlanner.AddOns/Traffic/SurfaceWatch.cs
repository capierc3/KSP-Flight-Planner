using System;
using System.Linq;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// Lift-offs and landings outside the physics flyer (docs/SURFACE-TRAFFIC.md): time warp stopped ahead of them, and a
    /// leg nobody is near flown on rails (SurfaceRails).
    /// </summary>
    internal static class SurfaceWatch
    {
        /// <summary>Time warp stops this long before a lift-off (s), so the ship is off rails and ready.</summary>
        private const double LiftLeadS = 30;

        /// <summary>A lift-off not started this long after its time (s) is called off.</summary>
        private const double MissedLiftS = 60;

        internal static void Watch(Route route, double now)
        {
            // Just undocked: KSP may have given the craft a new id; found again by its port.
            if (route.ShipPortPartId != 0 && Ships.Find(route.VesselId) == null && HighLogic.LoadedSceneIsFlight && Ships.VesselOfPart(route.ShipPortPartId) is Vessel again)
                route.VesselId = again.persistentId;
            var ship = Ships.Find(route.VesselId);
            if (ship == null)
            {
                TrafficScenario.Stop(route, route.VesselName + " is gone (recovered or destroyed).");
                return;
            }
            route.VesselName = ship.vesselName;
            var flown = PhysicsFlyer.Flies(route);
            switch (route.State)
            {
                case RouteState.Grounded:
                    if (ship.loaded) StopWarpBy(route.LiftUt - LiftLeadS, now, route.VesselName + " lifts off soon");
                    // Nobody near: lifted off on rails at its time. Near but not flown (physics never came on): called off.
                    if ((!ship.loaded || ship.packed) && !flown && now >= route.LiftUt) SurfaceRails.LiftOff(route, ship, now);
                    else if (now > route.LiftUt + MissedLiftS && !flown)
                        TrafficScenario.Stop(route, "Missed its lift-off: it was loaded but its physics never came on. Send it again.");
                    break;
                case RouteState.Climbing:
                case RouteState.Descending:
                    if (ship.loaded) StopWarpBy(now, now, route.VesselName + (route.State == RouteState.Climbing ? " is climbing" : " is landing"));
                    // Watched from elsewhere (the player at the base or the station): kept in physics from further out, so it's
                    // seen climbing or coming down. The player gone off, or out of that range: finished on rails from where it is.
                    if (ship.loaded && ship != FlightGlobals.ActiveVessel) Ships.RaiseLoadRange(ship, SurfaceRails.LoadNearSpotM);
                    if (!flown && (!ship.loaded || ship.packed))
                    {
                        if (route.State == RouteState.Climbing) SurfaceRails.FinishClimb(route, ship, now);
                        else SurfaceRails.FinishDescent(route, ship, now);
                    }
                    break;
                case RouteState.Flying when route.Lands:
                    if (ship.loaded && route.Burns.All(b => b.Done))
                        StopWarpBy((double.IsNaN(route.DescentDueUt) ? PhysicsFlyer.DescentStartUt(route, ship) : Math.Min(route.DescentDueUt, PhysicsFlyer.DescentStartUt(route, ship))) - LiftLeadS, now, route.VesselName + " is coming down to land");
                    // Near the player its burns and descent are flown by the physics flyer (which stops warp for them); with
                    // nobody near, on rails: the burns as any trip's, then set down at the braking time.
                    // Been in physics (pushed clear of the station, flown near the player): its path checked once it's back on
                    // rails, and its burns and braking moved to bring it back onto the plan's (as a trip's course check).
                    if (route.Disturbed && !flown && (!ship.loaded || ship.packed))
                    {
                        route.Disturbed = false;
                        SurfaceRails.CheckCourse(route, ship, now);
                    }
                    if (!flown && (!ship.loaded || ship.packed)) SurfaceRails.Land(route, ship, now);
                    break;
            }
        }

        /// <summary>Stops any time warp that would carry past <paramref name="ut"/> (a frame's worth at the rate, plus a second).</summary>
        private static void StopWarpBy(double ut, double now, string why)
        {
            if (TimeWarp.fetch == null || TimeWarp.CurrentRateIndex == 0) return;
            if (now + TimeWarp.CurrentRate * 0.1 + 1 < ut) return;
            CourseCheck.StopWarp();
            ScreenMessages.PostScreenMessage(why + ": no time warp", 3f, ScreenMessageStyle.UPPER_CENTER);
        }
    }
}
