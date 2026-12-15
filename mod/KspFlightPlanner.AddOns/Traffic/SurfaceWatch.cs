using System;
using System.Linq;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// Lift-offs and landings outside the physics flyer (docs/SURFACE-TRAFFIC.md): time warp stopped ahead of them, and a
    /// leg nobody can fly called off. They're flown only near the player for now: on rails nothing is made.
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
                    if (now > route.LiftUt + MissedLiftS && !flown)
                        TrafficScenario.Stop(route, "Missed its lift-off: for now a lift-off is flown only with you near it (loaded, not on rails). Send it again.");
                    break;
                case RouteState.Climbing:
                case RouteState.Descending:
                    if (ship.loaded) StopWarpBy(now, now, route.VesselName + (route.State == RouteState.Climbing ? " is climbing" : " is landing"));
                    if (!flown && (!ship.loaded || ship.packed))
                        TrafficScenario.Stop(route, "Physics went off " + (route.State == RouteState.Climbing ? "mid-climb" : "mid-descent") + ": it's left as it is. Take it over by hand.");
                    break;
                case RouteState.Flying when route.Lands:
                    if (ship.loaded && route.Burns.All(b => b.Done))
                        StopWarpBy((double.IsNaN(route.DescentDueUt) ? PhysicsFlyer.DescentStartUt(route, ship) : Math.Min(route.DescentDueUt, PhysicsFlyer.DescentStartUt(route, ship))) - LiftLeadS, now, route.VesselName + " is coming down to land");
                    // Its burns are flown by the physics flyer (which stops warp for them); one due with nobody flying it isn't made.
                    if (route.NextUt <= now && !flown)
                        TrafficScenario.Stop(route, "For now a landing is flown only with you near it (loaded, not on rails): " +
                                                    (route.Burns.Any(b => !b.Done) ? "its next burn wasn't made." : "it wasn't brought down."));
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
