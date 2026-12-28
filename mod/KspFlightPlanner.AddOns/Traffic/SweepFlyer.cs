using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// Debris sweeps (docs/DEBRIS-SWEEP.md), the user's way: meet the debris, klaw on near the middle of its open tank end,
    /// take its fuel through the klaw, drop its periapsis deep into the air (with its own engine when it has one with fuel
    /// enough, else the sweeper's, pushing both), let go and climb back to a safe orbit. Away from the player it's done on
    /// rails, all at once (<see cref="OnRails"/>); near the player the physics flyer flies it with the klaw for real
    /// (PhysicsFlyer.Sweep.cs), and this holds what both share.
    /// </summary>
    internal static class SweepFlyer
    {
        // The physics flyer's stages (Route.SweepStage). 0 = not started.
        internal const int Closing = 1, Grabbed = 2, Deorbiting = 3, Releasing = 4, Clearing = 5, Climbing = 6;

        internal static string StageText(int stage)
        {
            switch (stage)
            {
                case Closing: return "closing in with the klaw";
                case Grabbed: return "klaw on, taking its fuel";
                case Deorbiting: return "deorbit burn";
                case Releasing: return "letting go";
                case Clearing: return "drifting clear";
                case Climbing: return "climbing back";
                default: return "lining up";
            }
        }

        /// <summary>A sweep saved part way through, loaded again: closing in starts over; past that the pilot checks how things are and carries on.</summary>
        internal static int Resume(int stage) => stage <= Closing ? 0 : stage;

        /// <summary>The craft has a klaw (ModuleGrappleNode) it can grab with.</summary>
        internal static ModuleGrappleNode Klaw(Vessel v) =>
            v == null || !v.loaded ? null : v.FindPartModulesImplementing<ModuleGrappleNode>().FirstOrDefault();

        /// <summary>The craft has a klaw, loaded or not (from its saved parts).</summary>
        internal static bool HasKlaw(Vessel v)
        {
            if (v == null) return false;
            if (v.loaded) return Klaw(v) != null;
            return v.protoVessel.protoPartSnapshots.Any(p => p.modules.Any(m => m.moduleName == "ModuleGrappleNode"));
        }

        static readonly HashSet<string> GraspableProfiles = new HashSet<string> { "size1", "size1p5", "size2", "size3", "size4", "size5", "mk2", "mk3" };

        /// <summary>
        /// Whether a klaw has something to hold: a tank, engine or pod/probe core of 1.25 m or more (as DebrisSweep.Graspable
        /// in the app). A lone decoupler or nose cone is too small (2026-11-20).
        /// </summary>
        internal static bool Graspable(Vessel v)
        {
            if (v == null) return false;
            var infos = v.loaded ? v.parts.Select(p => p.partInfo) : v.protoVessel.protoPartSnapshots.Select(p => p.partInfo);
            foreach (var info in infos)
            {
                var prefab = info?.partPrefab;
                if (prefab == null) return true;
                var body = prefab.Modules.OfType<ModuleEngines>().Any() || prefab.CrewCapacity > 0 || prefab.Modules.OfType<ModuleCommand>().Any()
                           || prefab.Resources.Cast<PartResource>().Any(r => r.maxAmount > 0 && r.resourceName != "ElectricCharge" && r.resourceName != "Ablator");
                var profiles = (info.bulkheadProfiles ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
                if (body && (profiles.Count == 0 || profiles.Any(GraspableProfiles.Contains))) return true;
            }
            return false;
        }

        // ---------------- Shared sums ----------------

        /// <summary>
        /// The prograde (+) or retrograde (−) Δv, along the velocity at <paramref name="pos"/>, that puts the periapsis at
        /// <paramref name="periapsisRadius"/>: found by bisection (the periapsis rises steadily with speed along the
        /// velocity, below escape). docs/MATH.md §4.8.
        /// </summary>
        /// <summary>
        /// The periapsis radius to climb back to from <paramref name="radius"/>: the route's, or half a km under where it lets
        /// go when that's lower (debris met in a 72 km orbit), since no burn lifts the periapsis above where it's made.
        /// </summary>
        internal static double ClimbRadius(Route route, CelestialBody body, double radius) => Math.Min(body.Radius + route.SweepClimbPeM, radius - 500);

        internal static double DvToPeriapsis(Vector3d pos, Vector3d vel, CelestialBody body, double periapsisRadius, double ut)
        {
            var speed = vel.magnitude;
            var dir = vel / speed;
            double Pe(double dv)
            {
                var o = new Orbit();
                o.UpdateFromStateVectors(pos, vel + dir * dv, body, ut);
                return o.PeR;
            }
            double lo = -0.95 * speed, hi = 0.4 * speed;
            if (Pe(hi) < periapsisRadius) return hi;
            if (Pe(lo) > periapsisRadius) return lo;
            for (var i = 0; i < 60; i++)
            {
                var mid = 0.5 * (lo + hi);
                if (Pe(mid) < periapsisRadius) lo = mid; else hi = mid;
            }
            return hi;
        }

        /// <summary>
        /// Fuel for <paramref name="deltaV"/> pushing <paramref name="massT"/> with <paramref name="engine"/>, per propellant in units:
        /// m_fuel = m₀·(1 − e^(−Δv/(Isp·g₀))), split by the engine's ratio (units) times each one's density.
        /// </summary>
        internal static Dictionary<string, double> FuelFor(Ships.Engine engine, double massT, double deltaV)
        {
            var units = new Dictionary<string, double>();
            if (engine == null || deltaV <= 0) return units;
            var fuelT = massT * (1 - Math.Exp(-deltaV / (engine.IspVacuum * Ships.G0)));
            var perRatio = engine.Propellants.Sum(p => p.Value * (PartResourceLibrary.Instance.GetDefinition(p.Key)?.density ?? 0));
            if (perRatio <= 0) return units;
            foreach (var p in engine.Propellants) units[p.Key] = fuelT / perRatio * p.Value;
            return units;
        }

        private static double Sum(Dictionary<string, List<Ships.Tank>> tanks, string name) =>
            tanks.TryGetValue(name, out var list) ? list.Sum(t => t.Amount) : 0;

        /// <summary>
        /// Moves what <paramref name="resources"/> the debris's tanks hold into the craft's, up to the room it has, leaving
        /// <paramref name="keep"/> behind (what the debris's own engine needs for the deorbit). Returns "12 LiquidFuel, 15 Oxidizer".
        /// </summary>
        internal static string MoveFuel(Dictionary<string, List<Ships.Tank>> from, Dictionary<string, List<Ships.Tank>> to, IEnumerable<string> resources,
            Dictionary<string, double> keep)
        {
            var moved = new List<string>();
            foreach (var name in resources.Distinct())
            {
                if (!from.TryGetValue(name, out var source) || !to.TryGetValue(name, out var into)) continue;
                var there = source.Sum(t => t.Amount) - (keep.TryGetValue(name, out var k) ? k : 0);
                var room = into.Sum(t => Math.Max(0, t.MaxAmount - t.Amount));
                var units = Math.Min(there, room);
                if (units < 0.01) continue;
                var have = source.Sum(t => t.Amount);
                foreach (var t in source) t.Amount = Math.Max(0, t.Amount - units * t.Amount / have);
                var left = units;
                // Its engine tanks first, then the cargo tanks.
                foreach (var t in into.OrderBy(t => Dispatcher.DispatcherScenario.IsCargoTank(t.PartId)))
                {
                    var add = Math.Min(left, Math.Max(0, t.MaxAmount - t.Amount));
                    t.Amount += add;
                    left -= add;
                    if (left <= 1e-9) break;
                }
                moved.Add(units.ToString("0") + " " + name);
            }
            return moved.Count == 0 ? "" : string.Join(", ", moved.ToArray());
        }

        /// <summary>What a craft takes through the klaw: what its engine burns, monopropellant for its RCS, and whatever fuel its cargo tanks hold.</summary>
        internal static List<string> Takes(Ships.Engine engine, Dictionary<string, List<Ships.Tank>> tanks)
        {
            var list = engine == null ? new List<string>() : engine.Propellants.Select(p => p.Key).ToList();
            list.Add("MonoPropellant");
            list.AddRange(Refueler.FuelTransfer.Resources.Where(r => !list.Contains(r) && tanks.TryGetValue(r, out var held)
                                                                     && held.Any(t => Dispatcher.DispatcherScenario.IsCargoTank(t.PartId))).ToList());
            return list;
        }

        /// <summary>
        /// The debris's own engine can make the deorbit burn for both: it has one, and the fuel for it (the units each
        /// propellant needs, returned in <paramref name="needs"/>).
        /// </summary>
        internal static bool DebrisCanDeorbit(Ships.Engine debrisEngine, Dictionary<string, List<Ships.Tank>> debrisTanks, double joinedT, double deltaV,
            out Dictionary<string, double> needs)
        {
            needs = FuelFor(debrisEngine, joinedT, deltaV);
            if (debrisEngine == null || needs.Count == 0) return false;
            foreach (var n in needs)
                if (Sum(debrisTanks, n.Key) < n.Value * 1.02) return false;
            return true;
        }

        /// <summary>Fuel the craft has of what its engine burns, as a mass (t): as many full sets of its propellants as the scarcest allows.</summary>
        private static double PropellantT(Ships.Engine engine, Dictionary<string, List<Ships.Tank>> tanks)
        {
            if (engine == null) return 0;
            var sets = engine.Propellants.Min(p => p.Value > 0 ? Sum(tanks, p.Key) / p.Value : double.MaxValue);
            return sets * engine.Propellants.Sum(p => p.Value * (PartResourceLibrary.Instance.GetDefinition(p.Key)?.density ?? 0));
        }

        // ---------------- On rails ----------------

        /// <summary>
        /// The whole sweep at once, while nobody is near either craft: fuel taken, the deorbit burn (both craft's mass, from
        /// whichever's tanks make it), the debris put on its new orbit, then the craft's own climb back from the same spot. It
        /// checks first that the craft can climb back; if it couldn't, nothing is done and the route stops, parked beside it.
        /// </summary>
        internal static void OnRails(Route route, Vessel ship, Vessel debris, string head)
        {
            var now = Planetarium.GetUniversalTime();
            var o = debris.orbitDriver.orbit;
            var body = o.referenceBody;
            var pos = o.getRelativePositionAtUT(now);
            var vel = o.getOrbitalVelocityAtUT(now);
            var prograde = vel.normalized;

            var deorbitDv = -Math.Min(0, DvToPeriapsis(pos, vel, body, body.Radius + route.SweepDeorbitPeM, now));
            var afterDeorbit = vel - prograde * deorbitDv;
            var climbDv = Math.Max(0, DvToPeriapsis(pos, afterDeorbit, body, ClimbRadius(route, body, pos.magnitude), now));

            var shipTanks = Ships.Tanks(ship);
            var debrisTanks = Ships.Tanks(debris);
            var shipEngine = Ships.MainEngine(ship);
            var debrisEngine = Ships.MainEngine(debris);
            var shipMass = Ships.Mass(ship);
            var joined = shipMass + Ships.Mass(debris);
            var debrisDeorbits = DebrisCanDeorbit(debrisEngine, debrisTanks, joined, deorbitDv, out var keep);
            if (!debrisDeorbits) keep = new Dictionary<string, double>();

            // Can it climb back? Its fuel after taking the debris's (roughly: what the debris holds that it burns, up to the room).
            if (shipEngine == null)
            {
                Park(route, ship, debris, head + "; " + ship.vesselName + " has no engine with fuel: can't sweep it");
                return;
            }
            var gain = 0.0;
            foreach (var p in shipEngine.Propellants)
            {
                var room = shipTanks.TryGetValue(p.Key, out var mine) ? mine.Sum(t => Math.Max(0, t.MaxAmount - t.Amount)) : 0;
                var there = Math.Max(0, Sum(debrisTanks, p.Key) - (keep.TryGetValue(p.Key, out var k) ? k : 0));
                gain += Math.Min(room, there) * (PartResourceLibrary.Instance.GetDefinition(p.Key)?.density ?? 0);
            }
            var have = PropellantT(shipEngine, shipTanks) + gain;
            var ve = shipEngine.IspVacuum * Ships.G0;
            var deorbitFuel = debrisDeorbits ? 0 : joined * (1 - Math.Exp(-deorbitDv / ve));
            // Cargo it carries up without burning it (oxidizer, for a nuclear engine) makes it heavier: left behind when that's too much.
            var takes = Takes(shipEngine, shipTanks);
            var extra = 0.0;
            foreach (var r in takes.Where(r => shipEngine.Propellants.All(p => p.Key != r)))
                extra += Math.Min(Sum(debrisTanks, r) - (keep.TryGetValue(r, out var k) ? k : 0), shipTanks.TryGetValue(r, out var mine) ? mine.Sum(t => Math.Max(0, t.MaxAmount - t.Amount)) : 0)
                         * (PartResourceLibrary.Instance.GetDefinition(r)?.density ?? 0);
            double ClimbFuel(double with) => (shipMass + gain + with - deorbitFuel) * (1 - Math.Exp(-climbDv / ve));
            if (deorbitFuel + ClimbFuel(extra) > have * 0.97)
            {
                takes = shipEngine.Propellants.Select(p => p.Key).Concat(new[] { "MonoPropellant" }).Distinct().ToList();
                extra = 0;
            }
            var climbFuel = ClimbFuel(extra);
            if (deorbitFuel + climbFuel > have * 0.97)
            {
                Park(route, ship, debris, head + "; not enough fuel to deorbit " + debris.vesselName + " and climb back (" + (deorbitFuel + climbFuel).ToString("0.000") +
                                          " t needed, " + have.ToString("0.000") + " t with its fuel)");
                return;
            }

            // Klaw on: its fuel comes across (what the debris's engine needs for the deorbit stays in it).
            var took = MoveFuel(debrisTanks, shipTanks, takes, keep);

            // The deorbit burn, pushing both.
            string used;
            var got = debrisDeorbits
                ? Ships.Burn(debrisTanks, joined, debrisEngine, deorbitDv, out used)
                : Ships.Burn(shipTanks, joined, shipEngine, deorbitDv, out used);
            var debrisVel = vel - prograde * got;
            Ships.SetOrbit(debris, pos, debrisVel, body, now);
            // Its own engine made the burn: what's left in it (the margin kept for the burn) comes across too, before letting go.
            var topped = debrisDeorbits ? MoveFuel(debrisTanks, shipTanks, takes, new Dictionary<string, double>()) : "";

            // Let go, and climb back from the same spot (a few metres behind it).
            var climbFrom = afterDeorbit; // the planned orbit after the deorbit (a short burn leaves the craft on the debris's new orbit)
            if (got < deorbitDv - 0.5) climbFrom = debrisVel;
            climbDv = Math.Max(0, DvToPeriapsis(pos, climbFrom, body, ClimbRadius(route, body, pos.magnitude), now));
            var climbed = Ships.Burn(ship, shipEngine, climbDv, out var climbUsed);
            Ships.SetOrbit(ship, pos - prograde * 30, climbFrom + climbFrom.normalized * climbed, body, now);

            var newOrbit = new Orbit();
            newOrbit.UpdateFromStateVectors(pos, debrisVel, body, now);
            route.SweptDebrisId = debris.persistentId;
            route.SweptDebrisPeUt = PeriapsisUt(newOrbit, now);
            var line = head + "; swept on rails: klaw on" + (took.Length > 0 ? ", took " + took : ", nothing to take") + "; deorbit " + got.ToString("0") + " of " +
                       deorbitDv.ToString("0") + " m/s with " + (debrisDeorbits ? debris.vesselName + "'s own " + debrisEngine.Part : shipEngine.Part) + " (" + used +
                       "), its periapsis now " + (newOrbit.PeA / 1000).ToString("0.0") + " km" + (topped.Length > 0 ? "; topped up with what it had left, " + topped : "") + "; let go and climbed back " + climbed.ToString("0") + " m/s (" + climbUsed + "), periapsis " +
                       (ship.orbitDriver.orbit.PeA / 1000).ToString("0.0") + " km; " + Ships.Mass(ship).ToString("0.00") + " t";
            TrafficScenario.Note(route, line + ".", false);
            TrafficScenario.Swept(route);
            ScreenMessages.PostScreenMessage(route.VesselName + " has swept " + debris.vesselName + ": it comes down over " + body.bodyName, 8f, ScreenMessageStyle.UPPER_CENTER);
            if (climbed < climbDv - 0.5)
                TrafficScenario.Note(route, "Ran short climbing back: " + climbed.ToString("0") + " of " + climbDv.ToString("0") + " m/s. Check its orbit!", true);
        }

        /// <summary>The time of the next periapsis on a closed orbit whose epoch is <paramref name="now"/>.</summary>
        internal static double PeriapsisUt(Orbit o, double now)
        {
            if (o.eccentricity >= 1 || o.meanMotion <= 0) return now;
            var m = o.getObtAtUT(now) * o.meanMotion; // mean anomaly since periapsis
            var twoPi = 2 * Math.PI;
            m = (m % twoPi + twoPi) % twoPi;
            return now + (twoPi - m) / o.meanMotion;
        }

        /// <summary>Parks beside the debris and stops the route, saying why it couldn't sweep it.</summary>
        private static void Park(Route route, Vessel ship, Vessel debris, string why)
        {
            RailsFlyer.Park(route, ship, debris, why);
            TrafficScenario.Stop(route, why + ".");
        }

        /// <summary>
        /// Every frame for a swept route: the debris let go is gone (KSP removed it in the air): done. Still there once it's
        /// past its periapsis, unloaded, it's removed (on rails nothing would slow it, and nobody wants a ghost on a 22 km orbit).
        /// </summary>
        internal static void WatchDebris(Route route, double now)
        {
            var debris = Ships.Find(route.SweptDebrisId);
            if (debris == null)
            {
                route.SweptDebrisId = 0;
                TrafficScenario.Note(route, "The debris it swept has come down.", false);
                return;
            }
            if (debris.loaded || now < route.SweptDebrisPeUt + 60) return;
            if (debris.orbitDriver.orbit.PeA > route.SweepDeorbitPeM + 5000)
            {
                route.SweptDebrisId = 0; // something moved it back up: leave it be
                return;
            }
            var name = debris.vesselName;
            route.SweptDebrisId = 0;
            debris.Die();
            TrafficScenario.Note(route, name + " burnt up in the air (removed past its periapsis).", false);
        }

        // ---------------- Meeting it with the player there ----------------

        /// <summary>How far out a sweep craft is lined up behind loaded debris (m), and how fast it comes in (m/s): as for a station.</summary>
        internal static bool LineUp(Route route, Vessel ship, Vessel debris, string head)
        {
            if (!HighLogic.LoadedSceneIsFlight || !route.Autopilot || !debris.loaded || ship.loaded) return false;
            var now = Planetarium.GetUniversalTime();
            var to = debris.orbitDriver.orbit;
            var back = -to.getOrbitalVelocityAtUT(now).normalized; // behind it, on its own track (orbit frame)
            var pos = to.getRelativePositionAtUT(now) + back * (RailsFlyer.StandoffM + RailsFlyer.LineUpM);
            var vel = to.getOrbitalVelocityAtUT(now) - back * RailsFlyer.ComeInMs;
            Ships.SetOrbit(ship, pos, vel, to.referenceBody, now);
            Ships.RaisePhysicsRange(ship, PhysicsFlyer.PhysicsRangeM);
            route.State = RouteState.Approaching;
            route.ApproachStage = -1;
            route.ApproachHoldDir = Vector3d.zero;
            route.ApproachNextCheckUt = double.NaN;
            route.ApproachPortId = 0;
            route.ApproachSince = Time.time;
            route.QueueSince = Time.time;
            CourseCheck.StopWarp();
            TrafficScenario.Note(route, head + "; coming in behind " + debris.vesselName + " from " + ((RailsFlyer.StandoffM + RailsFlyer.LineUpM) / 1000).ToString("0.0") +
                                       " km out at " + RailsFlyer.ComeInMs.ToString("0") + " m/s to sweep it.", false);
            ScreenMessages.PostScreenMessage(route.VesselName + " is coming in to sweep " + debris.vesselName + ": watch for it", 8f, ScreenMessageStyle.UPPER_CENTER);
            return true;
        }

        /// <summary>
        /// Met the debris: lined up to come in with the klaw when the player is there; swept on rails when nobody is near
        /// either; otherwise parked beside it, to be swept with the klaw once the physics flyer has it (or on rails once the
        /// player has gone).
        /// </summary>
        internal static void Arrive(Route route, Vessel ship, Vessel debris, string head)
        {
            if (LineUp(route, ship, debris, head)) return;
            if (!ship.loaded && !debris.loaded)
            {
                OnRails(route, ship, debris, head);
                return;
            }
            RailsFlyer.Park(route, ship, debris, head);
        }

        /// <summary>Parked beside the debris, and now nobody's near either: swept on rails (tried every 30 s), unless the klaw is already on it.</summary>
        internal static void WhileAway(Route route)
        {
            var ship = Ships.Find(route.VesselId);
            var debris = Ships.Find(route.TargetId);
            if (ship == null || ship.loaded || Time.time < route.AwayDockTry) return;
            route.AwayDockTry = Time.time + 30f;
            if (debris == null || debris == ship)
            {
                // The klaw still has it (the player left part way): it can't be let go on rails.
                if (route.AwayDockNote != "joined") TrafficScenario.Note(route, "Left with the klaw still on the debris: come back near it to finish the sweep.", true);
                route.AwayDockNote = "joined";
                return;
            }
            if (debris.loaded) return;
            route.SweepStage = 0;
            OnRails(route, ship, debris, "Swept while you were away");
        }
    }
}
