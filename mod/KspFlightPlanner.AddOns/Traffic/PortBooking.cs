using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// Booking a port at the station a route craft is going to (docs/TRAFFIC-CONTROLLER.md, "Booking a port, and waiting for one"). A port is booked about an hour before the
    /// meeting: a short trip books before it undocks, and doesn't leave without one; a long trip leaves on time and books
    /// on the way in. With no free port when it arrives, it waits on the station's orbit 3 km behind it, on rails, and
    /// comes in once one frees up. A booked port counts as claimed (<see cref="TrafficScenario.ClaimedPorts"/>), so no other
    /// route craft takes it.
    /// </summary>
    internal static class PortBooking
    {
        /// <summary>A port is booked this long before the meeting (game s).</summary>
        internal const double BookLeadS = 3600;

        /// <summary>With no free port, it waits this far behind the station on its orbit (m): out of physics range, so on rails.</summary>
        internal const double TrailM = 3000;

        /// <summary>Not booked yet, or waiting, it looks for a free port this often (real s).</summary>
        private const float RetryS = 5f;

        /// <summary>Waiting longer than this (game s: a day), it says so in the game and on the planner's trip list.</summary>
        internal static double LongWaitS => KSPUtil.dateTimeFormatter.Day;

        /// <summary>It's time to book (an hour or less to the meeting) and it hasn't yet; throttled to every 5 s.</summary>
        internal static bool Due(Route route, double now) =>
            !route.EndsInOrbit && !route.Sweep && route.BookedPortId == 0 && now >= route.MeetUt - BookLeadS && Time.time >= route.NextBookTry;

        /// <summary>
        /// Books a free port on <paramref name="station"/> that one of the ship's free ports fits (or, given
        /// <paramref name="shipPorts"/>, one of those port designs), leaving out ports other route craft have claimed. Ports
        /// kept for its role come first, then those open to any craft. A port already booked is kept while it's still free,
        /// unless it's one for any craft and one kept for its role is free now. True when it has one.
        /// </summary>
        internal static bool Try(Route route, Vessel ship, Vessel station, IList<string> shipPorts = null)
        {
            route.NextBookTry = Time.time + RetryS;
            if (route.Sweep) return true; // debris has no ports: the klaw takes hold anywhere
            if (station == null || ship == null) return false;
            var claimed = TrafficScenario.PortsNotFor(route, station);
            var free = FreePorts(station, ship);
            var kept = PortAccess.KeptFor(station, route.Role);
            var mine = shipPorts ?? Ships.FreePortParts(ship);
            // (OrderBy keeps the order they came in within each kind.)
            var open = free.Where(p => !claimed.Contains(p.Key) && mine.Any(m => RailsDocking.Fits(m, p.Value))).OrderBy(p => kept.Contains(p.Key) ? 0 : 1).ToList();
            if (route.BookedPortId != 0 && !claimed.Contains(route.BookedPortId) && free.Any(p => p.Key == route.BookedPortId))
            {
                if (kept.Contains(route.BookedPortId) || open.Count == 0 || !kept.Contains(open[0].Key)) return true;
                route.BookedPortId = open[0].Key;
                TrafficScenario.Note(route, "Moved its booking at " + station.vesselName + " to a free port kept for " + PortAccess.RolePlural(route.Role) + ".", false);
                return true;
            }
            if (route.BookedPortId != 0) TrafficScenario.Note(route, "Its booked port at " + station.vesselName + " isn't free to it any more.", false);
            route.BookedPortId = 0;
            if (open.Count == 0) return false;
            route.BookedPortId = open[0].Key;
            TrafficScenario.Note(route, "Booked a port at " + station.vesselName + (kept.Contains(open[0].Key) ? ", one kept for " + PortAccess.RolePlural(route.Role) : ", one for any craft") + ".", false);
            return true;
        }

        /// <summary>
        /// Why it has no port at <paramref name="station"/>: the only free ones that fit it are kept for other craft (said by
        /// kind), or there's none free at all.
        /// </summary>
        internal static string WhyNone(Route route, Vessel ship, Vessel station, IList<string> shipPorts = null)
        {
            var claimed = TrafficScenario.ClaimedPorts(route);
            var mine = shipPorts ?? Ships.FreePortParts(ship);
            var settings = PortAccess.Settings(station);
            var others = FreePorts(station, ship).Where(p => !claimed.Contains(p.Key) && mine.Any(m => RailsDocking.Fits(m, p.Value)))
                .Select(p => settings.TryGetValue(p.Key, out var access) ? access : ModuleTrafficPort.Any)
                .Where(a => !PortAccess.Allows(a, route.Role)).Distinct().ToList();
            if (others.Count == 0) return "no free port open to " + PortAccess.RolePlural(route.Role) + " at " + station.vesselName;
            return "can't dock at " + station.vesselName + ": the only free ports that fit are " + string.Join(" or ", others.Select(a =>
                a == ModuleTrafficPort.Closed ? "closed to route craft" : "for " + PortAccess.RolePlural(a == ModuleTrafficPort.Tankers ? ModuleTrafficRole.Tanker : ModuleTrafficRole.CrewSupplies)).ToArray()) +
                ", and it's one of the " + PortAccess.RolePlural(route.Role);
        }

        /// <summary>
        /// The station's free ports (part id, part name). Loaded, its live ports, the one facing the ship most first (it
        /// comes in from its own side); unloaded, from its saved parts.
        /// </summary>
        private static List<KeyValuePair<uint, string>> FreePorts(Vessel station, Vessel ship)
        {
            if (!station.loaded) return RailsDocking.FreePorts(station);
            var toShip = (Vector3)(ship.GetWorldPos3D() - station.GetWorldPos3D()).normalized;
            return station.FindPartModulesImplementing<ModuleDockingNode>().Where(Ships.IsFree)
                .OrderByDescending(n => Vector3.Dot(n.nodeTransform.forward, toShip))
                .Select(n => new KeyValuePair<uint, string>(n.part.persistentId, n.part.partInfo.name)).ToList();
        }

        /// <summary>
        /// No free port at the meeting: parked on the station's own orbit 3 km behind it (out of physics range, so on
        /// rails, and on the same orbit, so it holds its place without fuel), waiting.
        /// </summary>
        internal static void Wait(Route route, Vessel ship, Vessel station, string head, string reason = null)
        {
            reason = reason ?? WhyNone(route, ship, station);
            var to = station.orbitDriver.orbit;
            var speed = to.getOrbitalVelocityAtUT(Planetarium.GetUniversalTime()).magnitude;
            Ships.FollowOrbit(ship, to, TrailM / speed);
            route.State = RouteState.Waiting;
            route.WaitSince = Planetarium.GetUniversalTime();
            route.ToldLongWait = false;
            TrafficScenario.Note(route, head + "; " + reason + ": waiting " + (TrailM / 1000).ToString("0") + " km behind it.", false);
            ScreenMessages.PostScreenMessage(route.VesselName + " is waiting " + (TrailM / 1000).ToString("0") + " km behind " + station.vesselName + " (" + reason + ")", 8f,
                ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>Every frame for a waiting route: a free port, and it comes in; a day's wait, and it says so (once).</summary>
        internal static void WatchWaiting(Route route, double now)
        {
            if (Time.time < route.NextBookTry) return;
            var ship = Ships.Find(route.VesselId);
            var station = Ships.Find(route.TargetId);
            if (ship == null || station == null)
            {
                TrafficScenario.Stop(route, (ship == null ? route.VesselName : route.TargetName) + " is gone.");
                return;
            }
            // A probe needs a Traffic Controller aboard to fly it in: it waits for one as for a port.
            if (!route.ArrivalCleared && !CrewRules.ClearArrival(route, station, now, out _, out var held))
            {
                if (route.ArrivalHeldNote != held) TrafficScenario.Note(route, "Still waiting: " + held + ".", true);
                route.ArrivalHeldNote = held;
                route.NextBookTry = Time.time + 5f;
                return;
            }
            if (Try(route, ship, station))
            {
                RailsFlyer.ComeIn(route, ship, station, "A port is free at " + station.vesselName + " after waiting " + KSPUtil.PrintTimeCompact(now - route.WaitSince, false));
                return;
            }
            if (!route.ToldLongWait && now - route.WaitSince > LongWaitS)
            {
                route.ToldLongWait = true;
                TrafficScenario.Note(route, "No free port at " + station.vesselName + " for a day: still waiting 3 km behind it.", true);
            }
        }
    }
}
