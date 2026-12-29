using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KRPC.Service;
using KRPC.Service.Attributes;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// kRPC service "PlannerTraffic": hand a ship a planned trip and let the game fly it in the background
    /// (<see cref="TrafficScenario"/> does the flying). The planner plans; this only follows the plan.
    /// </summary>
    [KRPCService(Name = "PlannerTraffic", GameScene = GameScene.All)]
    public static class TrafficService
    {
        /// <summary>
        /// Starts <paramref name="vessel"/> on a trip to meet <paramref name="target"/>. <paramref name="burns"/> holds
        /// four numbers per burn, in time order: game time, then prograde, normal and radial Δv in m/s (KSP's node axes);
        /// <paramref name="titles"/> names each burn for the log and screen. At <paramref name="meetUt"/> the ship is parked
        /// beside the target. Ships are named exactly as in the game. Replaces any route the ship already had.
        /// </summary>
        [KRPCProcedure]
        public static string StartRoute(string vessel, string target, IList<double> burns, IList<string> titles, double meetUt, string way) =>
            Start(vessel, target, burns, titles, meetUt, way, null, null);

        /// <summary>
        /// Starts <paramref name="vessel"/> on a trip that ends in an orbit round <paramref name="body"/> rather than at a
        /// craft: no meeting, no port, no docking; once the last burn (the capture) is made, it's there. <paramref name="burns"/>
        /// and <paramref name="titles"/> as for <see cref="StartRoute"/>. <paramref name="orbit"/> is the planned orbit after the
        /// last burn as seven numbers, KSP's own elements: semi-major axis (m), eccentricity, inclination, LAN and argument of
        /// periapsis (degrees), mean anomaly at epoch (radians), epoch (s). docs/MATH.md §10.4.
        /// </summary>
        [KRPCProcedure]
        public static string StartOrbitRoute(string vessel, string body, IList<double> burns, IList<string> titles, IList<double> orbit, string way) =>
            Start(vessel, null, burns, titles, double.NaN, way, body, orbit);

        /// <summary>
        /// Starts <paramref name="vessel"/> on a debris sweep (docs/DEBRIS-SWEEP.md): the burns to meet the debris whose vessel id
        /// (the save's pid) is <paramref name="debrisId"/> (debris often share a name), as for <see cref="StartRoute"/>; then at
        /// the meeting it grabs it with its klaw, takes its fuel, drops its periapsis to <paramref name="deorbitPeriapsis"/> m
        /// (with the debris's own engine when it can), lets go and climbs back to a periapsis of <paramref name="climbPeriapsis"/> m.
        /// </summary>
        [KRPCProcedure]
        public static string StartSweep(string vessel, string debrisId, IList<double> burns, IList<string> titles, double meetUt, double deorbitPeriapsis,
            double climbPeriapsis, string way)
        {
            Guid id;
            try { id = new Guid(debrisId ?? ""); }
            catch (FormatException) { throw new ArgumentException("\"" + debrisId + "\" isn't a vessel id."); }
            var debris = FlightGlobals.Vessels.FirstOrDefault(v => v != null && v.id == id)
                         ?? throw new ArgumentException("That debris isn't in the game any more (it may have come down already).");
            if (!SweepFlyer.Graspable(debris))
                throw new ArgumentException(debris.vesselName + " is too small for the klaw to hold (no tank, engine or pod of 1.25 m or more).");
            if (!(climbPeriapsis > deorbitPeriapsis)) throw new ArgumentException("The climb-back periapsis must be above the deorbit periapsis.");
            return Start(vessel, debris.vesselName, burns, titles, meetUt, way, null, null, meet: debris, sweep: new[] { deorbitPeriapsis, climbPeriapsis });
        }

        /// <summary>
        /// Starts <paramref name="vessel"/>, in orbit round a body without air, on a landing at <paramref name="latitude"/>,
        /// <paramref name="longitude"/> (degrees, east +): the planner's burns down (deorbit, and the one swinging the track over
        /// the spot), as <see cref="StartRoute"/> takes them, then the add-on brakes and sets it down (docs/SURFACE-TRAFFIC.md).
        /// <paramref name="brakeUt"/> and <paramref name="brakeDv"/> are the planner's braking burn, its time and Δv: not flown
        /// as a burn, but its time stops time warp ahead and its Δv counts in the fuel check. Flown only near the player for now.
        /// </summary>
        [KRPCProcedure]
        public static string StartLanding(string vessel, IList<double> burns, IList<string> titles, double brakeUt, double brakeDv, double latitude, double longitude, string way)
        {
            var scenario = RequireScenario();
            // A ship on its own, or a craft docked in the stack being flown (a tanker at its station), found by its own
            // name: that one is undocked once everything is checked, and backs off before its first burn.
            Vessel ship;
            Vessel stack = null;
            Vessel railsFrom = null;
            uint railsPort = 0;
            ModuleDockingNode dockedPort = null;
            try
            {
                ship = Ships.FindByName(vessel);
            }
            catch (ArgumentException) when ((dockedPort = Ships.FindDockedCraftPort(vessel, out stack)) != null)
            {
                ship = stack;
            }
            catch (ArgumentException) when (RailsDocking.FindDockedIn(vessel) is Vessel away)
            {
                // Docked at a station nobody is near (the player at the base, or in the tracking station): undocked on
                // rails, 60 m ahead of it on its orbit, as a trip is; then checked as a craft of its own.
                if (!Ships.InSpace(away)) throw new ArgumentException(away.vesselName + " isn't in space (" + away.situation + ").");
                ship = RailsDocking.Undock(away, vessel, out var problem, out railsPort);
                if (ship == null) throw new ArgumentException("Couldn't undock " + vessel + " on rails: " + problem);
                railsFrom = away;
            }
            if (!Ships.InSpace(ship)) throw new ArgumentException(vessel + " isn't in space (" + ship.situation + ").");
            var body = ship.mainBody;
            if (body.atmosphere) throw new ArgumentException("Landings are flown only on bodies without air for now; " + body.bodyName + " has air.");
            if (Math.Abs(latitude) > 90 || Math.Abs(longitude) > 360) throw new ArgumentException("That isn't a latitude and longitude.");
            if (burns.Count % 4 != 0) throw new ArgumentException("Burns come as four numbers each: time, prograde, normal, radial.");
            var parts = dockedPort != null ? Ships.DockedCraftParts(dockedPort) : ship.parts;
            if (!(dockedPort != null ? SurfaceMayFly(parts, out var why) : SurfaceMayFly(ship, out why))) throw new ArgumentException(vessel + " can't be flown by Traffic Control: " + why);
            var have = dockedPort != null || ship.loaded ? Ships.DeltaVLeft(parts, out var engine) : Ships.DeltaVLeft(ship, out engine);
            if (engine == null) throw new ArgumentException(vessel + " has no engine with fuel on board.");
            var now = Planetarium.GetUniversalTime();
            if (brakeUt < now) throw new ArgumentException("The braking time has passed: plan again.");
            var burnList = new List<RouteBurn>();
            for (var i = 0; i < burns.Count; i += 4)
                burnList.Add(new RouteBurn
                {
                    Ut = burns[i], Prograde = burns[i + 1], Normal = burns[i + 2], Radial = burns[i + 3],
                    Title = titles != null && i / 4 < titles.Count ? titles[i / 4] : "",
                });
            burnList.Sort((a, b) => a.Ut.CompareTo(b.Ut));
            if (burnList.Count > 0 && burnList[0].Ut < now - 5) throw new ArgumentException("The first burn's time has passed: plan again.");
            var need = burnList.Sum(b => b.DeltaV) + Math.Max(0, brakeDv);
            // (The planner shows the same margin: LandingFlights.FlyingMargin.)
            // The braking is flown, not made as a node: steering onto the spot and the drop from the gate cost more than the
            // plan's braking burn, so a landing keeps a bigger margin than a trip (the test of 2026-12-15 used 50 m/s over).
            var landingNeed = need * (1 + FuelMarginShare) + FuelMarginMs + LandingMarginShare * Math.Max(0, brakeDv) + LandingMarginMs;
            if (have < landingNeed)
                throw new ArgumentException(vessel + " has " + have.ToString("0") + " m/s of fuel; this landing plans on " + need.ToString("0") + " m/s and needs " +
                                            landingNeed.ToString("0") + " m/s with the margin for flying the braking and the touchdown.");

            // Docked: undocked now (the plan was made from the stack's orbit, which is the craft's until it moves off).
            var undocked = "";
            Vessel station = null;
            ModuleDockingNode stationPort = null;
            if (dockedPort != null)
            {
                stationPort = dockedPort.otherNode;
                station = stationPort != null ? stationPort.part.vessel : stack;
                dockedPort.Undock();
                ship = dockedPort.part.vessel;
                undocked = " Undocked from " + station.vesselName + "." + Ships.ReadyToFly(ship);
                // (The player stays where they are: once it drifts out of range its burns and landing are made on rails.)
            }
            // Taken over as it is: whatever docking switched off (engines, RCS, reaction wheels) goes back on, undocked by
            // the add-on or by hand (a craft docked before the add-on kept track of what it shut down isn't woken on undocking).
            else undocked = (railsFrom != null ? " Undocked on rails from " + railsFrom.vesselName + "." : "") + Ships.ReadyToFly(ship);
            var route = NewSurfaceRoute(ship, body.bodyName + " " + Coords(latitude, longitude), way, now);
            route.Lands = true;
            route.LandLat = latitude;
            route.LandLon = longitude;
            // A pad at the spot: its middle, and its deck's height when it gets there (docs/LANDING-PAD.md "Landing on it").
            LandingPad.Pads.Changed();
            var pad = LandingPad.Pads.At(body, latitude, longitude);
            var onPad = "";
            if (pad != null)
            {
                route.LandLat = pad.Lat;
                route.LandLon = pad.Lon;
                route.TargetName = body.bodyName + " " + pad.Name;
                onPad = " On " + pad.Name + ", its deck " + (pad.DeckAlt - body.TerrainAltitude(pad.Lat, pad.Lon)).ToString("0.0") + " m over the ground.";
                if (LandingPad.Pads.On(pad, ship.persistentId) is LandingPad.Grounded there) onPad += " " + there.Name + " is on it now: if it still is, this lands beside it.";
            }
            route.BrakeUt = brakeUt;
            route.MeetUt = brakeUt;
            route.LandHeightM = SurfaceRails.RootHeight(ship);
            route.Burns.AddRange(burnList);
            // From the orbit the plan was made on: the stack's when it was docked (the craft just split off has no orbit yet
            // this frame: the tanker's came out NaN, 2026-12-15).
            SurfaceRails.RecordBrakePoint(route, (station ?? ship).orbitDriver.orbit, now);
            if (railsFrom != null)
            {
                route.FromId = railsFrom.persistentId;
                route.FromName = railsFrom.vesselName;
                route.BackOffPortId = railsPort;
                route.LaneWhenNear = railsPort != 0;
            }
            if (dockedPort != null)
            {
                route.ShipPortPartId = dockedPort.part.persistentId;
                route.BackOffPortId = stationPort != null ? stationPort.part.persistentId : 0;
                route.BackingOff = route.BackOffPortId != 0;
                route.ShutPortWhenClear = true;
                route.FromId = station.persistentId;
                route.FromName = station.vesselName;
            }
            AddSurfaceRoute(scenario, route, ship, "Landing at " + Coords(latitude, longitude) + ": " + route.Burns.Count + " burns down (" + route.Burns.Sum(b => b.DeltaV).ToString("0") +
                                                   " m/s), braking about " + brakeDv.ToString("0") + " m/s, with " + engine + "; " + have.ToString("0") + " m/s in the tanks." + onPad + undocked);
            ScreenMessages.PostScreenMessage(ship.vesselName + " will land at " + (pad != null ? pad.Name : Coords(latitude, longitude)) + " on its own", 8f, ScreenMessageStyle.UPPER_CENTER);
            return route.Summary();
        }

        /// <summary>
        /// Starts <paramref name="vessel"/>, landed on a body without air, on a lift-off at <paramref name="liftUt"/> (game
        /// time; now or later): it climbs toward compass heading <paramref name="headingDeg"/> till its apoapsis is
        /// <paramref name="apoapsisM"/> above the datum, then circularises there (docs/SURFACE-TRAFFIC.md). With
        /// <paramref name="meet"/> naming a craft round that body, the planner then plans the meeting with it and it flies
        /// on to dock as any trip does; with it empty, it ends in that orbit. Flown only near the player for now.
        /// </summary>
        [KRPCProcedure]
        public static string StartLiftOff(string vessel, double liftUt, double headingDeg, double apoapsisM, string meet, string way)
        {
            var scenario = RequireScenario();
            var ship = Ships.FindByName(vessel);
            if (!ship.LandedOrSplashed) throw new ArgumentException(vessel + " isn't on the ground (" + ship.situation + ").");
            var body = ship.mainBody;
            if (body.atmosphere) throw new ArgumentException("Lift-offs are flown only from bodies without air for now; " + body.bodyName + " has air.");
            if (!SurfaceMayFly(ship, out var why)) throw new ArgumentException(vessel + " can't be flown by Traffic Control: " + why);
            var engine = Ships.MainEngine(ship) ?? throw new ArgumentException(vessel + " has no engine with fuel on board.");
            var now = Planetarium.GetUniversalTime();
            if (liftUt < now - 5) throw new ArgumentException("The lift-off time has passed: plan again.");
            if (apoapsisM < ship.altitude + 1000)
                throw new ArgumentException("An apoapsis of " + (apoapsisM / 1000).ToString("0.0") + " km is too low: " + vessel + " is at " + (ship.altitude / 1000).ToString("0.0") + " km already.");
            var peaks = body.pqsController != null ? body.pqsController.radiusMax - body.Radius : 0;
            if (apoapsisM < peaks + 500)
                throw new ArgumentException("An orbit at " + (apoapsisM / 1000).ToString("0.0") + " km would hit " + body.bodyName + "'s mountains (up to " + (peaks / 1000).ToString("0.0") + " km): aim higher.");
            Vessel target = null;
            if (!string.IsNullOrEmpty(meet))
            {
                target = Ships.FindByName(meet);
                if (target.mainBody != body || !Ships.InSpace(target)) throw new ArgumentException(meet + " isn't in orbit round " + body.bodyName + ".");
                if (Ships.DockingRcsShort(ship, vessel) is string noMono) throw new ArgumentException(noMono);
            }
            var g = body.gravParameter / (body.Radius + ship.altitude) / (body.Radius + ship.altitude);
            var twr = engine.ThrustKn / Math.Max(1e-3, Ships.Mass(ship)) / g;
            if (twr < PhysicsFlyer.MinSurfaceTwr)
                throw new ArgumentException(vessel + "'s " + engine.Part + " lifts only " + twr.ToString("0.00") + " times its weight here; it needs " + PhysicsFlyer.MinSurfaceTwr.ToString("0.0") + ".");
            var have = Ships.DeltaVLeft(ship, out _);
            var orbitSpeed = Math.Sqrt(body.gravParameter / (body.Radius + apoapsisM));
            if (have < orbitSpeed * 1.15)
                throw new ArgumentException(vessel + " has " + have.ToString("0") + " m/s of fuel; reaching orbit here takes about " + (orbitSpeed * 1.15).ToString("0") + " m/s.");
            var route = NewSurfaceRoute(ship, target != null ? target.vesselName : body.bodyName + " orbit", way, now);
            var ready = Ships.ReadyToFly(ship);
            route.LiftsOff = true;
            route.LiftUt = Math.Max(liftUt, now);
            route.LiftHeading = ((headingDeg % 360) + 360) % 360;
            route.LiftApM = apoapsisM;
            route.MeetUt = route.LiftUt;
            route.State = RouteState.Grounded;
            if (target != null)
            {
                route.LiftMeetId = target.persistentId;
                route.LiftMeetName = target.vesselName;
            }
            AddSurfaceRoute(scenario, route, ship, "Lift-off at " + KSPUtil.dateTimeFormatter.PrintDateCompact(route.LiftUt, true, true) + ", heading " + route.LiftHeading.ToString("0.0") +
                                                   "°, apoapsis " + (apoapsisM / 1000).ToString("0.0") + " km" + (target != null ? ", then to meet " + target.vesselName : "") + "; " + twr.ToString("0.00") +
                                                   " × its weight with " + engine + ", " + have.ToString("0") + " m/s in the tanks." + ready);
            ScreenMessages.PostScreenMessage(ship.vesselName + " lifts off on its own in " + KSPUtil.PrintTimeCompact(route.LiftUt - now, false), 6f, ScreenMessageStyle.UPPER_CENTER);
            return route.Summary();
        }

        /// <summary>
        /// Who Traffic Control flies down and up for now: a probe (a probe core that can control it), or a crewed craft with a
        /// pilot in a command part (pod or cockpit). The controller rules for surface legs come later (docs/SURFACE-TRAFFIC.md).
        /// </summary>
        /// <summary>The same for a whole craft, loaded or not (on rails: from its saved parts and crew).</summary>
        private static bool SurfaceMayFly(Vessel v, out string why)
        {
            if (v.loaded) return SurfaceMayFly(v.parts, out why);
            why = "";
            foreach (var pp in v.protoVessel?.protoPartSnapshots ?? new List<ProtoPartSnapshot>())
            {
                var command = pp.partInfo?.partPrefab?.FindModuleImplementing<ModuleCommand>();
                if (command == null) continue;
                if (command.minimumCrew == 0) return true;
                if (pp.protoModuleCrew.Any(c => c.trait == "Pilot")) return true;
            }
            why = "it needs a probe core, or a pilot in its pod or cockpit";
            return false;
        }

        private static bool SurfaceMayFly(IEnumerable<Part> parts, out string why)
        {
            why = "";
            foreach (var part in parts)
            {
                var command = part.FindModuleImplementing<ModuleCommand>();
                if (command == null) continue;
                if (command.minimumCrew == 0) return true;
                if (part.protoModuleCrew.Any(c => c.experienceTrait != null && c.experienceTrait.TypeName == "Pilot")) return true;
            }
            why = "it needs a probe core, or a pilot in its pod or cockpit";
            return false;
        }

        private static Route NewSurfaceRoute(Vessel ship, string to, string way, double now)
        {
            var route = new Route
            {
                VesselId = ship.persistentId,
                VesselName = ship.vesselName,
                TargetName = to,
                Way = way ?? "",
                NoControllers = true,
                FromName = ship.mainBody.bodyName,
                StartedUt = now,
                Role = PortAccess.RoleOf(ship),
            };
            route.Crew.AddRange(ship.GetVesselCrew().Where(c => c != null).Select(c => c.name));
            return route;
        }

        private static void AddSurfaceRoute(TrafficScenario scenario, Route route, Vessel ship, string started)
        {
            var old = scenario.Routes.LastOrDefault(r => r.VesselId == ship.persistentId || r.VesselName == ship.vesselName);
            if (old != null) route.Log.AddRange(old.Log);
            scenario.Routes.RemoveAll(r => r.VesselId == ship.persistentId || r.VesselName == ship.vesselName);
            route.Log.Add("Started: " + started);
            scenario.Routes.Add(route);
        }

        private static string Coords(double lat, double lon) =>
            Math.Abs(lat).ToString("0.000", CultureInfo.InvariantCulture) + "°" + (lat >= 0 ? "N" : "S") + " " +
            Math.Abs(lon).ToString("0.000", CultureInfo.InvariantCulture) + "°" + (lon >= 0 ? "E" : "W");

        /// <summary>
        /// The craft a trip meets, by name. Debris (left out of the name search, and often sharing a name) is found again by
        /// the ship's last route to it: that's how a sweep planned again on the way (off course) finds its debris.
        /// </summary>
        private static Vessel FindMeet(TrafficScenario scenario, string vessel, string target)
        {
            try
            {
                return Ships.FindByName(target);
            }
            catch (ArgumentException)
            {
                var earlier = scenario.Routes.LastOrDefault(r => r.VesselName == vessel && r.TargetName == target && !r.Finished);
                var found = earlier != null ? Ships.Find(earlier.TargetId) : null;
                if (found != null) return found;
                throw;
            }
        }

        /// <summary>
        /// The two kinds of trip: to meet <paramref name="target"/> at <paramref name="meetUt"/>, or (target null) to the
        /// orbit <paramref name="goal"/> round <paramref name="goalBody"/>, reached at the last burn.
        /// </summary>
        /// <param name="meet">The craft to meet when it's already known (debris, found by its id).</param>
        /// <param name="sweep">A debris sweep: its deorbit and climb-back periapses (m); null for any other trip.</param>
        /// <param name="resumed">A held departure leaving now it's cleared (<see cref="Resume"/>): its plan may have gone
        /// stale while it waited, and it leaves anyway, to be planned again once it's clear.</param>
        private static string Start(string vessel, string target, IList<double> burns, IList<string> titles, double meetUt, string way, string goalBody, IList<double> goal,
            bool resumed = false, Vessel meet = null, double[] sweep = null, Vessel shipById = null, string spacingJob = null)
        {
            var scenario = RequireScenario();
            var toOrbit = target == null;
            // A relay spacing trip (docs/RELAY-KEEPING.md): the craft is given by id (relays often share a name), may burn on
            // RCS, needs only the fuel the planner counted (it kept its own reserve), and isn't asked about again.
            var spacing = !string.IsNullOrEmpty(spacingJob);
            var byId = shipById != null;
            // A ship on its own, or one docked in another vessel (a shuttle at its station), found by its own name; that
            // one is undocked once the plan has been checked, and backs off before its first burn.
            Vessel ship;
            Vessel stack = null;
            Vessel railsStack = null; // docked in a stack that isn't loaded: undocked on rails (RailsDocking)
            ModuleDockingNode dockedPort = null;
            if (byId) ship = shipById;
            else
                try
                {
                    ship = Ships.FindByName(vessel);
                }
                catch (ArgumentException) when ((dockedPort = Ships.FindDockedCraftPort(vessel, out stack)) != null
                                                || (railsStack = RailsDocking.FindDockedIn(vessel)) != null)
                {
                    ship = stack ?? railsStack;
                }
            if (!toOrbit && meet == null) meet = FindMeet(scenario, vessel, target);
            // Planned again on the way (off course): a sweep stays a sweep.
            var sweepBefore = sweep == null && !toOrbit
                ? scenario.Routes.LastOrDefault(r => r.VesselName == vessel && r.Sweep && !r.Finished && r.TargetId == meet.persistentId)
                : null;
            if (sweepBefore != null) sweep = new[] { sweepBefore.SweepDeorbitPeM, sweepBefore.SweepClimbPeM };
            if (!toOrbit && ship == meet && dockedPort == null) throw new ArgumentException("A ship can't fly to meet itself.");
            if (!toOrbit && stack == meet) throw new ArgumentException(vessel + " is docked at " + target + " already.");
            if (!Ships.InSpace(ship)) throw new ArgumentException(vessel + " isn't in space (" + ship.situation + ").");
            if (burns.Count == 0 || burns.Count % 4 != 0) throw new ArgumentException("Burns come as four numbers each: time, prograde, normal, radial.");
            var docked = dockedPort != null || railsStack != null;
            var engine = docked ? null : spacing ? Ships.SpacingEngine(ship, 0) : Ships.MainEngine(ship);
            if (!docked && engine == null) throw new ArgumentException(vessel + " has no engine with fuel on board.");
            if (sweep != null && !docked && !SweepFlyer.HasKlaw(ship)) throw new ArgumentException(vessel + " has no klaw (Advanced Grabbing Unit) to sweep with.");
            // Flying to a craft ends in docking (or the klaw) on RCS: not without the monopropellant for it. (A craft docked in a
            // stack nobody is near can't be weighed part by part. One nobody is near has no loaded parts: asked as a craft, it goes by its saved ones. A trip planned again on the way isn't stopped by it: it's flying already.)
            if (!toOrbit && railsStack == null && !scenario.Routes.Any(r => r.VesselName == vessel && !r.Finished) 
                && (dockedPort != null ? Ships.DockingRcsShort(Ships.DockedCraftParts(dockedPort), vessel) : Ships.DockingRcsShort(ship, vessel)) is string noMono)
                throw new ArgumentException(noMono);

            var route = new Route
            {
                VesselId = ship.persistentId,
                VesselName = ship.vesselName,
                TargetId = toOrbit ? 0 : meet.persistentId,
                TargetName = toOrbit ? goalBody + " orbit" : meet.vesselName,
                MeetUt = meetUt,
                Way = way ?? "",
                SpacingJob = spacingJob ?? "",
            };
            if (sweep != null)
            {
                route.Sweep = true;
                route.SweepDeorbitPeM = sweep[0];
                route.SweepClimbPeM = sweep[1];
            }
            for (var i = 0; i < burns.Count; i += 4)
                route.Burns.Add(new RouteBurn
                {
                    Ut = burns[i],
                    Prograde = burns[i + 1],
                    Normal = burns[i + 2],
                    Radial = burns[i + 3],
                    Title = titles != null && i / 4 < titles.Count ? titles[i / 4] : "",
                });
            route.Burns.Sort((a, b) => a.Ut.CompareTo(b.Ut));

            // A trip to an orbit: the planned orbit stands in for the target, reached at the last burn (docs/MATH.md §10.4).
            Orbit to;
            if (toOrbit)
            {
                if (goal == null || goal.Count != 7)
                    throw new ArgumentException("The orbit comes as seven numbers: semi-major axis, eccentricity, inclination, LAN, argument of periapsis, mean anomaly at epoch, epoch.");
                route.GoalBody = goalBody ?? "";
                route.GoalSma = goal[0];
                route.GoalEcc = goal[1];
                route.GoalInc = goal[2];
                route.GoalLan = goal[3];
                route.GoalArgPe = goal[4];
                route.GoalMeanAnomaly = goal[5];
                route.GoalEpoch = goal[6];
                route.MeetUt = meetUt = route.Burns[route.Burns.Count - 1].Ut;
                if (!(route.GoalEcc < 1) || !(route.GoalSma > 0))
                    throw new ArgumentException("The planned orbit round " + goalBody + " isn't closed (it escapes): background trips end in a closed orbit.");
                to = route.GoalOrbit();
                if (to == null) throw new ArgumentException("There's no body called " + goalBody + " in this game.");
                // On rails nothing slows a ship in the air (KSP removes it instead), so the trip can't end in it or below the ground.
                var body = to.referenceBody;
                var lowest = body.atmosphere ? body.atmosphereDepth : 0;
                if (to.PeA < lowest)
                    throw new ArgumentException("The planned orbit's periapsis (" + (to.PeA / 1000).ToString("0.0") + " km) is " +
                                                (body.atmosphere ? "in " + body.bodyName + "'s air" : "below the ground") +
                                                ": a background trip can't aerobrake or land. Plan a higher orbit.");
            }
            else to = meet.orbitDriver.orbit;

            // The crew rules, checked before anything is undocked: the trip it would make (from its station, or the body it's
            // round) and the craft's own crew (a docked craft's, not its station's). Planned again on the way (off course),
            // it's the same trip, cleared when it started.
            var earlier = scenario.Routes.LastOrDefault(r => (!byId && r.VesselName == vessel) || (!docked && r.VesselId == ship.persistentId));
            if (earlier != null && !earlier.Finished && earlier.State != RouteState.Stopped && earlier.TargetId == route.TargetId &&
                earlier.GoalBody == route.GoalBody && earlier.StartedUt > 0)
                route.StartedUt = earlier.StartedUt;
            route.FromId = docked ? (stack ?? railsStack).persistentId : 0;
            route.FromName = docked ? (stack ?? railsStack).vesselName : ship.mainBody.bodyName;
            var craftCrew = dockedPort != null ? Ships.DockedCraftParts(dockedPort).SelectMany(p => p.protoModuleCrew).Select(c => c.name).ToList()
                : railsStack != null ? RailsDocking.CraftCrew(railsStack, vessel)
                : ship.GetVesselCrew().Select(c => c.name).ToList();
            var probeCore = dockedPort != null ? CrewRules.HasProbeCore(Ships.DockedCraftParts(dockedPort))
                : railsStack != null ? RailsDocking.CraftHasProbeCore(railsStack, vessel)
                : CrewRules.HasProbeCore(ship);
            if (!CrewRules.CanFly(route, craftCrew, probeCore, out var notAllowed))
            {
                // Said in game too, so it's seen from the flight scene, not only in the planner.
                UnityEngine.Debug.Log("[KspFlightPlanner] " + vessel + ": route not started: " + notAllowed);
                ScreenMessages.PostScreenMessage(vessel + " can't fly this route: " + notAllowed, 10f, ScreenMessageStyle.UPPER_CENTER);
                throw new ArgumentException(vessel + " can't fly this route: " + notAllowed);
            }

            var now = Planetarium.GetUniversalTime();
            // Held at its station past its first burn (or too close to it to back off first): the plan is stale. It leaves
            // anyway; the burns due in the next two minutes are dropped, and once it's clear of the station the course check
            // has the planner plan the trip again from where it is.
            var stale = false;
            if (resumed && route.Burns[0].Ut < now + StaleLeadS)
            {
                foreach (var b in route.Burns)
                    if (b.Ut < now + StaleLeadS) b.Done = true;
                stale = true;
            }
            else if (route.Burns[0].Ut < now - 5) throw new ArgumentException("The first burn's time has passed: plan again.");
            if (meetUt < route.Burns[route.Burns.Count - 1].Ut) throw new ArgumentException("The meeting can't come before the last burn.");

            // Flown as planned in KSP's own prediction, does it meet the target (or reach its orbit)? A plan that already
            // misses isn't started.
            var meeting = Ships.PredictMeeting(ship, to, route.Burns.Where(b => !b.Done).ToList(), now, meetUt);
            // A miss of a few km over days of flying (the planner's maths and KSP's drift apart across a change of sphere of
            // influence) is what the course corrections on the way are for: started, and corrected at the first check
            // (after backing off, after undocking on rails, or next frame). Only a plan that misses badly isn't started.
            if (!stale && (meeting.Problem != null || meeting.GapM > StartMissM))
                throw new ArgumentException("Flown as planned, KSP's own prediction " + (meeting.Problem ?? "has it " + (toOrbit ? "reach the planned " + goalBody + " orbit " : "meet " + meet.vesselName + " ") + meeting + " off") +
                                            ": not started.");
            var correctOnTheWay = stale || meeting.GapM > CourseCheck.Tolerance(meetUt - now) || meeting.SpeedMs > CourseCheck.OffCourseMs;

            // Enough fuel for the whole trip, with a margin for real burns' losses and the braking in? A ship that can't get
            // there isn't sent (nor, when a replan is the one asking, replanned onto a trip it can't finish).
            var need = route.Burns.Sum(b => b.DeltaV);
            var have = dockedPort != null ? Ships.DeltaVLeft(Ships.DockedCraftParts(dockedPort), out _)
                : railsStack != null ? double.PositiveInfinity // known once it's undocked, below
                : spacing ? Traffic.RelayCraft.TotalDeltaV(ship)
                : Ships.DeltaVLeft(ship, out _);
            var needWithMargin = spacing ? need : need * (1 + FuelMarginShare) + FuelMarginMs;
            if (have < needWithMargin)
                throw new ArgumentException(vessel + " has " + have.ToString("0") + " m/s of fuel; this trip needs " + need.ToString("0") + " m/s (" +
                                            needWithMargin.ToString("0") + " with the margin for real burns): refuel it or plan a cheaper trip.");

            // What it carries, from its own command parts (a docked craft's, not its stack's): the ports it may use (docs/TRAFFIC-CONTROLLER.md, "Which route craft may use a port").
            route.Role = dockedPort != null ? PortAccess.RoleOf(Ships.DockedCraftParts(dockedPort))
                : railsStack != null ? RailsDocking.CraftRole(railsStack, vessel)
                : PortAccess.RoleOf(ship);

            // A short trip (meeting within the hour) books its port before it undocks, and stays docked without one: the
            // station it's going to will look much the same when it gets there (docs/TRAFFIC-CONTROLLER.md, "Booking a port, and waiting for one"). A long trip books on
            // the way in.
            if (!toOrbit && sweep == null && docked && meetUt - now <= PortBooking.BookLeadS)
            {
                var ports = dockedPort != null ? new List<string> { dockedPort.part.partInfo.name } : new List<string> { RailsDocking.CraftPortPart(railsStack, vessel) };
                if (ports[0] == null || !PortBooking.Try(route, ship, meet, ports))
                    throw new ArgumentException("No port for when it gets there (in " + KSPUtil.PrintTimeCompact(meetUt - now, false) + "): " +
                                                (ports[0] == null ? "couldn't read which port " + vessel + " is docked by" : PortBooking.WhyNone(route, ship, meet, ports)) + ". " + vessel + " stays docked. Send it again once a port there is free.");
            }

            // Departure approval (stage D): a probe trip whose burns won't all have a controller (none on duty in that SOI,
            // or its controllers fully booked then) waits for the player to say whether to fly it uncontrolled. A trip
            // planned again on the way isn't asked again.
            if (!resumed && !spacing && route.StartedUt <= 0 && TrafficSettings.Current.DepartureApproval && CrewRules.NeedsController(craftCrew))
            {
                CrewRules.PlanControl(route, ship, now, isCraft: !docked);
                var gaps = CrewRules.Uncovered(route, now);
                if (gaps.Count > 0)
                    return Hold(scenario, route, vessel, docked ? stack ?? railsStack : null,
                        "waiting for your approval: " + gaps.Count + " burn" + (gaps.Count == 1 ? "" : "s") + " without a controller", now, string.Join("\n", gaps.ToArray()));
            }

            // Departure clearance (docs/TRAFFIC-CONTROLLER.md "Controllers"): a station with a Traffic Controller on duty
            // clears the craft through one of them; without one it's uncontrolled airspace, and it leaves on its own.
            KerbinResources.DutyShift clearedBy = null;
            var clearance = "";
            // With every controller there busy with another craft in the keep-out zone, it stays docked and waits its turn.
            if (docked && !CrewRules.ClearDeparture(stack ?? railsStack, now, out clearedBy, out clearance))
            {
                if (resumed) throw new ArgumentException("no controller free after all (" + clearance + ")");
                return Hold(scenario, route, vessel, stack ?? railsStack, clearance, now);
            }

            // Docked: undock it now (it's loaded, the player is flying the stack); the plan was checked on the stack's orbit,
            // which is the ship's until it moves off.
            var ready = "";
            if (dockedPort != null)
            {
                var stationPort = dockedPort.otherNode;
                dockedPort.Undock();
                ship = dockedPort.part.vessel;
                ready = Ships.ReadyToFly(ship);
                engine = Ships.MainEngine(ship);
                if (engine == null) throw new ArgumentException(vessel + " is undocked, but has no engine with fuel on board: not started.");
                route.VesselId = ship.persistentId;
                route.VesselName = vessel;
                route.ShipPortPartId = dockedPort.part.persistentId;
                route.BackOffPortId = stationPort != null ? stationPort.part.persistentId : 0;
                route.BackingOff = route.BackOffPortId != 0;
                route.ShutPortWhenClear = true;
                var station = stationPort != null ? stationPort.part.vessel : stack;
                route.FromId = station.persistentId;
                route.FromName = station.vesselName;
            }

            // Docked in a stack nobody's near: undocked on rails, 60 m ahead of the station on its orbit.
            if (railsStack != null)
            {
                var stationName = railsStack.vesselName;
                route.FromId = railsStack.persistentId; // the station keeps its id; the craft split off gets a new one
                route.FromName = stationName;
                ship = RailsDocking.Undock(railsStack, vessel, out var why, out var railsPortId);
                if (ship == null) throw new ArgumentException("Couldn't undock " + vessel + " on rails: " + why);
                route.BackOffPortId = railsPortId;
                route.LaneWhenNear = railsPortId != 0;
                if (meet != null) meet = Ships.Find(meet.persistentId) ?? meet;
                engine = Ships.MainEngine(ship);
                have = Ships.DeltaVLeft(ship, out _);
                if (engine == null) throw new ArgumentException(vessel + " is undocked, but has no engine with fuel on board: not started.");
                if (have < needWithMargin)
                    throw new ArgumentException(vessel + " is undocked, but has " + have.ToString("0") + " m/s of fuel; this trip needs " + needWithMargin.ToString("0") +
                                                " with the margin: not started.");
                route.VesselId = ship.persistentId;
                route.VesselName = vessel;
                // Put 60 m ahead on the station's orbit, it is where the station would be a moment later. Flown at the
                // planned times, every burn would come a little further round the body than planned, turning the whole
                // path a hair; over a days-long trip that missed by km (6.5 km Mun → Kerbin, 87 km Minmus → Mun, 2026-11-07)
                // and called it off course. Its burns come that moment sooner instead, so it flies the planned path
                // itself (docs/TRAFFIC-CONTROLLER.md, "Docking and undocking on rails").
                var lead = RailsDocking.UndockLeadS(ship.orbitDriver.orbit);
                foreach (var b in route.Burns) b.Ut -= lead;
                route.Log.Add("Undocked from " + stationName + " on rails; engines lit, RCS on; burns brought " + lead.ToString("0.00") + " s forward for the " +
                              RailsDocking.UndockAheadM.ToString("0") + " m it's ahead.");
            }

            // The station it's leaving (0 when it was free-flying), for its controller's watch over it in the zone.
            var departId = docked ? route.FromId : 0;

            // Free-flying when it started: it left from the body it's round.
            if (!docked) route.FromName = ship.mainBody.bodyName;
            route.Crew.AddRange(ship.GetVesselCrew().Where(c => c != null).Select(c => c.name));
            route.StartedUt = now;

            // Usually started while the player is flying the ship: off rails already, so it's checked again once it's left.
            route.Disturbed = CourseCheck.OffRails(ship) || CourseCheck.OffRails(meet);

            // A probe's burns: the SOI each happens in, its kind, priority and slot, for the controllers' load (stage C).
            if (CrewRules.NeedsController(route)) CrewRules.PlanControl(route, ship, now, isCraft: true);
            // Cleared out by a station's controller: they have the flight, and hand it to the next SOI's (stage B).
            if (clearedBy != null)
            {
                route.KnownTo = ship.mainBody.bodyName;
                route.HandledBy = clearedBy.Kerbal;
                route.HandledByPost = clearedBy.AtKsc ? KerbinResources.DutyShift.Ksc : clearedBy.PostName;
            }

            // A ship planned again keeps what happened before on its log (found by name too: undocking gives a new id).
            var old = scenario.Routes.LastOrDefault(r => r.VesselId == ship.persistentId || (!byId && r.VesselName == vessel));
            if (old != null) route.Log.AddRange(old.Log);
            // Planned again on the way (off course): still the same trip, from where it first left.
            var sameTrip = old != null && !old.Finished && old.TargetId == route.TargetId && old.GoalBody == route.GoalBody;
            if (sameTrip && (old.FromId != 0 || old.FromName.Length > 0))
            {
                route.FromId = old.FromId;
                route.FromName = old.FromName;
            }
            if (sameTrip && old.StartedUt > 0) route.StartedUt = old.StartedUt;
            // Planned again on the way: its controllers still know of it.
            if (sameTrip && route.KnownTo.Length == 0)
            {
                route.KnownTo = old.KnownTo;
                route.HandledBy = old.HandledBy;
                route.HandledByPost = old.HandledByPost;
            }
            // Planned again to the same station: it keeps the port it booked.
            if (sameTrip && !toOrbit && route.BookedPortId == 0) route.BookedPortId = old.BookedPortId;
            scenario.Routes.RemoveAll(r => r.VesselId == ship.persistentId || (!byId && r.VesselName == vessel));
            if (dockedPort != null) route.Log.Add("Undocked from " + stack.vesselName + "." + ready);
            route.Log.Add((old != null && old.State == RouteState.OffCourse ? "Planned again: " : "Started: ") + route.Burns.Count + " burns, " +
                          route.Burns.Sum(b => b.DeltaV).ToString("0") + " m/s planned of " + have.ToString("0") + " m/s in the tanks, with " + engine + "; " + Ships.Mass(ship).ToString("0.00") +
                          " t; KSP's prediction " + CourseCheck.Meets(route) + " within " + meeting + (route.Way.Length > 0 ? "; way: " + route.Way : ""));
            scenario.Routes.Add(route);
            if (clearance.Length > 0)
            {
                TrafficScenario.Note(route, clearance, true);
                CrewRules.LogClearance(clearedBy, vessel, ship.persistentId, now);
            }
            // Its controller watches it out of the zone, and takes no other craft there till it's out.
            if (clearedBy != null)
            {
                route.ZoneController = clearedBy.Kerbal;
                route.ZoneStationId = departId;
            }
            if (stale) route.Log.Add("Its plan went stale while it held for clearance: it's planned again once it's clear of " + route.FromName + ".");
            // Undocked on rails 60 m ahead of where the plan started (its burns brought forward to match): checked now.
            if (railsStack != null) CourseCheck.Check(route, ship, now, "After undocking on rails", expected: true);
            // Free-flying and already off by more than the course check allows: corrected now (docked ones are checked
            // once they've backed off).
            else if (correctOnTheWay && !docked) route.CheckSoon = ship.mainBody.bodyName;
            if (correctOnTheWay) route.Log.Add("KSP's prediction " + CourseCheck.Meets(route) + " " + meeting + " off: a course correction puts it right on the way.");
            ScreenMessages.PostScreenMessage(ship.vesselName + (old != null && old.State == RouteState.OffCourse ? " was planned again and is" : " is") +
                                             " flying to " + (toOrbit ? "an orbit round " + goalBody : meet.vesselName) + " on its own", 6f, ScreenMessageStyle.UPPER_CENTER);
            return route.Summary();
        }

        /// <summary>
        /// Which way each docking port on a vessel faces right now, against its orbit (docs/VESSELS.md "Live approach
        /// direction"). One cheap answer for the whole stack, so the planner asks once every few seconds, only while a
        /// station's page is open. The vessel by its save id (pid, a Guid). Lines:
        /// "ORBIT", loaded|rails, the SAS hold (off, or KSP's autopilot mode name; "" on rails);
        /// then per port "PORT", the part's persistent id, and the port's facing along prograde, normal and radial out
        /// (unit-vector parts, −1 to 1), then its route-craft setting as the game has it now ("" without the add-on's module). Nothing when the vessel isn't in the game or has no orbit.
        /// Directions are KSP world vectors: prograde the orbital velocity, radial out from the body's centre, normal
        /// their cross product (radial × prograde, KSP's normal on the navball). A port faces along its part's +Y.
        /// </summary>
        [KRPCProcedure]
        public static IList<string> PortDirections(string vesselId)
        {
            var lines = new List<string>();
            Guid id;
            try { id = new Guid(vesselId ?? ""); }
            catch (FormatException) { return lines; }
            var v = FlightGlobals.Vessels?.FirstOrDefault(x => x != null && x.id == id);
            if (v == null || v.mainBody == null || v.orbit == null) return lines;

            var velocity = v.obt_velocity;
            if (velocity.sqrMagnitude < 1e-6) velocity = v.orbit.GetRelativeVel();
            var prograde = velocity.normalized;
            var radial = Vector3d.Exclude(prograde, v.GetWorldPos3D() - v.mainBody.position).normalized;
            var normal = Vector3d.Cross(radial, prograde).normalized;
            if (prograde.sqrMagnitude < 0.5 || radial.sqrMagnitude < 0.5) return lines;

            var sas = !v.loaded ? "" : !v.ActionGroups[KSPActionGroup.SAS] ? "off" : v.Autopilot?.Mode.ToString() ?? "StabilityAssist";
            lines.Add("ORBIT\t" + (v.loaded ? "loaded" : "rails") + "\t" + sas);
            if (v.loaded)
            {
                foreach (var part in v.parts)
                    if (part.FindModuleImplementing<ModuleDockingNode>() != null)
                        lines.Add(PortLine(part.persistentId, (Vector3d)part.transform.up, prograde, normal, radial) +
                                  "\t" + (part.FindModuleImplementing<ModuleTrafficPort>()?.access ?? ""));
            }
            else if (v.protoVessel != null)
            {
                // On rails the vessel's turn is kept against its body (srfRelRotation); each part's against the vessel.
                var turn = v.mainBody.bodyTransform.rotation * v.srfRelRotation;
                foreach (var pp in v.protoVessel.protoPartSnapshots)
                    if (pp.modules.Any(m => m.moduleName == "ModuleDockingNode"))
                        lines.Add(PortLine(pp.persistentId, (Vector3d)(turn * pp.rotation * UnityEngine.Vector3.up), prograde, normal, radial) + "\t" +
                                  (pp.modules.FirstOrDefault(m => m.moduleName == nameof(ModuleTrafficPort))?.moduleValues?.GetValue("access") ?? ""));
            }
            return lines;
        }

        private static string PortLine(uint partId, Vector3d facing, Vector3d prograde, Vector3d normal, Vector3d radial)
        {
            var f = facing.normalized;
            return "PORT\t" + partId.ToString(CultureInfo.InvariantCulture) + "\t" +
                   Vector3d.Dot(f, prograde).ToString("0.000", CultureInfo.InvariantCulture) + "\t" +
                   Vector3d.Dot(f, normal).ToString("0.000", CultureInfo.InvariantCulture) + "\t" +
                   Vector3d.Dot(f, radial).ToString("0.000", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Names a station's ports (docs/VESSELS.md "Station ports"): the stack by its save id (pid, a Guid), then the
        /// ports' part persistent ids and their names, in step ("" clears one). Loaded or on rails; on rails the names
        /// reach the save the next time KSP writes it (no save is forced). Returns how many ports were named.
        /// </summary>
        [KRPCProcedure]
        public static int SetPortNames(string vesselId, IList<string> partIds, IList<string> names)
        {
            if (partIds == null || names == null || partIds.Count != names.Count) return 0;
            Guid id;
            try { id = new Guid(vesselId ?? ""); }
            catch (FormatException) { return 0; }
            var v = FlightGlobals.Vessels?.FirstOrDefault(x => x != null && x.id == id);
            var want = new Dictionary<uint, string>();
            for (var i = 0; i < partIds.Count; i++)
                if (uint.TryParse(partIds[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid)) want[pid] = names[i] ?? "";
            var done = 0;
            if (v != null && v.loaded)
            {
                foreach (var part in v.parts)
                    if (want.TryGetValue(part.persistentId, out var name) && part.FindModuleImplementing<ModuleTrafficPort>() is ModuleTrafficPort m)
                    {
                        m.SetName(name);
                        done++;
                    }
                return done;
            }
            var pv = v?.protoVessel ?? HighLogic.CurrentGame?.flightState?.protoVessels?.FirstOrDefault(p => p != null && p.vesselID == id);
            if (pv == null) return 0;
            foreach (var pp in pv.protoPartSnapshots)
            {
                if (!want.TryGetValue(pp.persistentId, out var name)) continue;
                var values = pp.modules.FirstOrDefault(m => m.moduleName == nameof(ModuleTrafficPort))?.moduleValues;
                if (values == null) continue;
                values.SetValue("portName", name, true);
                done++;
            }
            return done;
        }

        /// <summary>
        /// Sets which route craft may dock at a station's port (docs/VESSELS.md "Station ports"): the stack by its save id
        /// (pid, a Guid), the port by its part's persistent id, <paramref name="access"/> one of Any, CrewSupplies, Tankers,
        /// Closed. Works loaded or on rails (the save is written when not in flight). Returns "" when set, else why not.
        /// </summary>
        [KRPCProcedure]
        public static string SetPortAccess(string vesselId, string partPersistentId, string access)
        {
            if (access != ModuleTrafficPort.Any && access != ModuleTrafficPort.CrewSupplies && access != ModuleTrafficPort.Tankers && access != ModuleTrafficPort.Closed)
                return "\"" + access + "\" isn't a port setting.";
            Guid id;
            try { id = new Guid(vesselId ?? ""); }
            catch (FormatException) { return "\"" + vesselId + "\" isn't a vessel id."; }
            if (!uint.TryParse(partPersistentId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var partId)) return "No such port.";
            var stack = FlightGlobals.Vessels?.FirstOrDefault(v => v != null && v.id == id)?.persistentId
                        ?? HighLogic.CurrentGame?.flightState?.protoVessels?.FirstOrDefault(p => p != null && p.vesselID == id)?.persistentId ?? 0;
            if (stack == 0) return "The station isn't in the game.";
            return StationView.SetAccess(stack, partId, access) ? "" : "That port has no traffic setting (is the add-on's ModuleManager patch installed?).";
        }

        /// <summary>
        /// Balance RCS, as the Traffic panel's button does: thrust limiters on the ship's RCS blocks so a push moves it
        /// without turning it. The ship has to be loaded (KSP needs its thrusters' positions). Returns what happened, or
        /// why not, as a sentence.
        /// </summary>
        [KRPCProcedure]
        public static string BalanceRcs(string vesselId)
        {
            var id = Ships.PersistentIdOf(vesselId);
            if (id == 0) return "That craft isn't in the game.";
            var ship = Ships.Find(id);
            if (ship == null || !ship.loaded)
                return "It isn't loaded: switch to it in flight (or come within a couple of kilometres of it), then balance its RCS.";
            if (!RcsBalance.Balance(ship, out var before, out var after)) return ship.vesselName + " has no RCS.";
            return after < before
                ? ship.vesselName + ": turning per push " + (100 * before).ToString("0.#", CultureInfo.InvariantCulture) + "% → " +
                  (100 * after).ToString("0.#", CultureInfo.InvariantCulture) + "% (0% is perfect). The limiters are set on its RCS blocks."
                : ship.vesselName + " is already balanced as well as it can be (" + (100 * before).ToString("0.#", CultureInfo.InvariantCulture) + "% turning per push).";
        }

        /// <summary>
        /// Balance engines, as the Traffic panel's button does: thrust limiters on the ship's engines (the running ones, or
        /// all with none running) so their thrust passes through the centre of mass. The ship has to be loaded. Returns what
        /// happened, or why not, as a sentence.
        /// </summary>
        [KRPCProcedure]
        public static string BalanceEngines(string vesselId)
        {
            var id = Ships.PersistentIdOf(vesselId);
            if (id == 0) return "That craft isn't in the game.";
            var ship = Ships.Find(id);
            if (ship == null || !ship.loaded)
                return "It isn't loaded: switch to it in flight (or come within a couple of kilometres of it), then balance its engines.";
            var ok = EngineBalance.Balance(ship, out var before, out var after, out var n, out var running, out var least);
            return EngineBalance.Say(ship, ok, before, after, n, running, least);
        }

        /// <summary>One line per route: who's going where and how far along.</summary>
        [KRPCProcedure]
        public static IList<string> Routes()
        {
            var scenario = TrafficScenario.Instance;
            return scenario == null ? new List<string>() : scenario.Routes.Select(r => r.Summary()).ToList();
        }

        /// <summary>
        /// A ship's route found by the ship itself rather than its name (it may have been renamed since it was handed over):
        /// <paramref name="vesselId"/> is the vessel's id as the save writes it (pid, a Guid). Empty when it has none. Else
        /// the first line is the route's summary (as <see cref="Routes"/>), then one line per burn, tab-separated: game
        /// time, prograde, normal and radial Δv (m/s), 1 if made (else 0), and its title. The ship's name now is the
        /// summary's start, up to " → ".
        /// </summary>
        [KRPCProcedure]
        public static IList<string> RouteOf(string vesselId)
        {
            var list = new List<string>();
            var scenario = TrafficScenario.Instance;
            if (scenario == null) return list;
            Guid id;
            try { id = new Guid(vesselId ?? ""); }
            catch (FormatException) { throw new ArgumentException("\"" + vesselId + "\" isn't a vessel id."); }
            var ship = FlightGlobals.Vessels.FirstOrDefault(v => v != null && v.id == id);
            if (ship == null) return list;
            var route = scenario.Routes.LastOrDefault(r => r.VesselId == ship.persistentId);
            if (route == null) return list;
            list.Add(route.Summary());
            foreach (var b in route.Burns)
                list.Add(string.Join(Tab, new[] { R(b.Ut), R(b.Prograde), R(b.Normal), R(b.Radial), b.Done ? "1" : "0", b.Title ?? "" }));
            return list;
        }

        /// <summary>
        /// The Δv a ship can burn now, found by its save id (pid): for a loaded ship, KSP's own figure for the stage it
        /// burns on (the operating stage, else the next one with Δv, vacuum), as the staging list shows it; otherwise the
        /// add-on's own count from its main engine and tanks. Two tab-separated fields: the Δv (m/s) and "stage" or "tanks".
        /// Empty when the ship isn't in the game.
        /// </summary>
        [KRPCProcedure]
        public static string BurnableDeltaV(string vesselId)
        {
            Guid id;
            try { id = new Guid(vesselId ?? ""); }
            catch (FormatException) { throw new ArgumentException("\"" + vesselId + "\" isn't a vessel id."); }
            var ship = FlightGlobals.Vessels.FirstOrDefault(v => v != null && v.id == id);
            if (ship == null) return "";
            var dv = ship.loaded ? ship.VesselDeltaV : null;
            if (dv != null && dv.IsReady)
            {
                var operating = dv.OperatingStageInfo;
                var stage = operating != null && operating.Count > 0 ? operating.OrderByDescending(s => s.deltaVinVac).First() : null;
                // Nothing burning yet: the next stage down (staging counts down) that has Δv.
                for (var i = ship.currentStage; stage == null && i >= 0; i--)
                    if (dv.GetStage(i) is DeltaVStageInfo next && next.deltaVinVac > 0) stage = next;
                if (stage != null) return R(stage.deltaVinVac) + Tab + "stage";
            }
            return R(Ships.DeltaVLeft(ship, out _)) + Tab + "tanks";
        }

        /// <summary>What happened on a ship's route so far, one line per event.</summary>
        [KRPCProcedure]
        public static IList<string> RouteLog(string vessel)
        {
            var route = FindRoute(vessel);
            return route == null ? new List<string>() : new List<string>(route.Log);
        }

        /// <summary>Stops a ship's route where it is (the ship stays on its current orbit). False if it had none.</summary>
        [KRPCProcedure]
        public static bool CancelRoute(string vessel)
        {
            var scenario = TrafficScenario.Instance;
            var route = FindRoute(vessel);
            if (scenario == null || route == null) return false;
            PhysicsFlyer.Release(route);
            scenario.Routes.Remove(route);
            return true;
        }

        /// <summary>
        /// A held departure: no controller at the station is free to clear it, so it stays docked. Its route is kept as
        /// Held (the plan, the trip, the booked port), and it undocks by itself once one is free (<see cref="Resume"/>).
        /// </summary>
        private static string Hold(TrafficScenario scenario, Route route, string vessel, Vessel station, string busy, double now, string approval = null)
        {
            route.State = RouteState.Held;
            route.VesselId = 0;
            route.VesselName = vessel;
            if (station != null)
            {
                route.FromId = station.persistentId;
                route.FromName = station.vesselName;
            }
            route.WaitSince = now;
            route.ReplanNote = busy;
            route.AwaitingApproval = approval != null;
            route.ApprovalNote = approval ?? "";
            var old = scenario.Routes.LastOrDefault(r => r.VesselName == vessel);
            if (old != null) route.Log.AddRange(old.Log);
            scenario.Routes.RemoveAll(r => r.VesselName == vessel);
            scenario.Routes.Add(route);
            TrafficScenario.Note(route, approval != null
                ? "Holding" + (station != null ? " at " + station.vesselName : "") + ": " + busy + ". Answer in the game: fly it uncontrolled, or keep it here."
                : "Holding at " + station.vesselName + ": " + busy + ". It undocks by itself once it's cleared.", true);
            return route.Summary();
        }

        /// <summary>A held departure, now cleared: started as it was sent, undocking now. Its plan may have gone stale meanwhile.</summary>
        internal static string Resume(Route held)
        {
            var burns = new List<double>();
            var titles = new List<string>();
            foreach (var b in held.Burns)
            {
                burns.Add(b.Ut);
                burns.Add(b.Prograde);
                burns.Add(b.Normal);
                burns.Add(b.Radial);
                titles.Add(b.Title);
            }
            if (held.EndsInOrbit)
                return Start(held.VesselName, null, burns, titles, double.NaN, held.Way, held.GoalBody,
                    new List<double> { held.GoalSma, held.GoalEcc, held.GoalInc, held.GoalLan, held.GoalArgPe, held.GoalMeanAnomaly, held.GoalEpoch }, resumed: true);
            return Start(held.VesselName, held.TargetName, burns, titles, held.MeetUt, held.Way, null, null, resumed: true);
        }

        /// <summary>A held departure leaving with its first burn closer than this (s) is treated as stale: no time to back off first.</summary>
        private const double StaleLeadS = 120;

        /// <summary>
        /// The off-course routes waiting to be planned again, one line each, tab-separated: ship, target, game time now,
        /// then for the ship and then the target: body, semi-major axis (m), eccentricity, inclination, LAN and argument of
        /// periapsis (degrees), mean anomaly at epoch (radians), epoch (s). KSP's own orbit elements, as the save has them.
        /// Then the way it was planned, the Δv in its tanks, the ship's persistent id, and what kind of trip: "craft" (a
        /// meeting), "orbit" (a trip to an orbit: the target is the planned orbit, met at the point the plan reached it) or
        /// "spacing" (a relay's spacing trip: the same, its Δv with no margin). A trip to an orbit is sent back with
        /// <see cref="ReplanOrbitTrip"/>.
        /// </summary>
        [KRPCProcedure]
        public static IList<string> ReplanRequests()
        {
            var list = new List<string>();
            var scenario = TrafficScenario.Instance;
            if (scenario == null) return list;
            var now = Planetarium.GetUniversalTime();
            foreach (var r in scenario.Routes.Where(r => r.State == RouteState.OffCourse))
            {
                var ship = Ships.Find(r.VesselId);
                if (ship == null) continue;
                if (r.EndsInOrbit)
                {
                    var goal = r.GoalOrbit();
                    if (goal == null) continue;
                    if (CrewRules.HoldsReplan(r, ship, out var waits))
                    {
                        CourseCheck.ReplanProblem(r, waits);
                        continue;
                    }
                    var spacing = r.SpacingJob.Length > 0;
                    list.Add(string.Join(Tab, new[] { ship.vesselName, "the planned " + r.GoalBody + " orbit", R(now), Elements(ship.orbitDriver.orbit), Elements(goal),
                        r.Way, R(spacing ? Traffic.RelayCraft.TotalDeltaV(ship) : Ships.DeltaVLeft(ship, out _)),
                        ship.persistentId.ToString(CultureInfo.InvariantCulture), spacing ? "spacing" : "orbit" }));
                    continue;
                }
                var target = Ships.Find(r.TargetId);
                if (target == null) continue;
                // A probe with nobody covering its SOI waits: its new plan's next burn would be missed too.
                if (CrewRules.HoldsReplan(r, ship, out var held))
                {
                    CourseCheck.ReplanProblem(r, held);
                    continue;
                }
                // Then the way it was planned ("Meets soonest"…) and the Δv in its tanks, so the planner keeps the way if the fuel allows.
                list.Add(string.Join(Tab, new[] { ship.vesselName, target.vesselName, R(now), Elements(ship.orbitDriver.orbit), Elements(target.orbitDriver.orbit),
                    r.Way, R(Ships.DeltaVLeft(ship, out _)), ship.persistentId.ToString(CultureInfo.InvariantCulture), "craft" }));
            }
            return list;
        }

        /// <summary>
        /// An off-course trip to an orbit planned again by the planner (<see cref="ReplanRequests"/>): its new burns, as
        /// <see cref="StartRoute"/> takes them, flown to the same planned orbit. Found by the ship's persistent id
        /// (relays share names); a relay's spacing trip stays in its job. Returns the route's one-line summary.
        /// </summary>
        [KRPCProcedure]
        public static string ReplanOrbitTrip(string vesselId, IList<double> burns, IList<string> titles)
        {
            var scenario = TrafficScenario.Instance ?? throw new InvalidOperationException("The Traffic add-on isn't running in this scene.");
            if (!uint.TryParse(vesselId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) throw new ArgumentException("Not a craft id: " + vesselId);
            var old = scenario.Routes.LastOrDefault(r => r.VesselId == id && r.EndsInOrbit && r.State == RouteState.OffCourse)
                      ?? throw new ArgumentException("No off-course trip to an orbit for craft " + vesselId + ".");
            var ship = Ships.Find(id) ?? throw new ArgumentException(old.VesselName + " isn't in the game any more.");
            var goal = new List<double> { old.GoalSma, old.GoalEcc, old.GoalInc, old.GoalLan, old.GoalArgPe, old.GoalMeanAnomaly, old.GoalEpoch };
            return Start(ship.vesselName, null, burns, titles, double.NaN, old.Way, old.GoalBody, goal, shipById: ship,
                spacingJob: old.SpacingJob.Length > 0 ? old.SpacingJob : null);
        }

        /// <summary>
        /// The craft in orbit round <paramref name="body"/>, for the planner's Relay groups pane (docs/RELAY-KEEPING.md), one
        /// line each, tab-separated: persistent id, name, game time now, 1 if it carries a relay antenna (else 0), its relay
        /// power, its engine Δv, RCS Δv and total Δv (m/s, on rails as well as loaded), then its orbit: body, semi-major axis
        /// (m), eccentricity, inclination, LAN and argument of periapsis (degrees), mean anomaly at epoch (radians), epoch (s).
        /// </summary>
        [KRPCProcedure]
        public static IList<string> RelayCraft(string body)
        {
            var now = Planetarium.GetUniversalTime();
            var list = new List<string>();
            foreach (var v in Traffic.RelayCraft.Round(body))
            {
                Traffic.RelayCraft.DeltaV(v, out var engineDv, out var rcsDv, out var totalDv);
                list.Add(string.Join(Tab, new[]
                {
                    v.persistentId.ToString(CultureInfo.InvariantCulture), v.vesselName, R(now), Traffic.RelayCraft.IsRelay(v) ? "1" : "0",
                    R(Traffic.RelayCraft.RelayPower(v)), R(engineDv), R(rcsDv), R(totalDv), Elements(v.orbitDriver.orbit),
                }));
            }
            return list;
        }

        /// <summary>
        /// Starts spacing a relay group (docs/RELAY-KEEPING.md, "Flying it and locking"), planned in the planner's Relay groups
        /// pane. <paramref name="members"/> has a tab-separated line per relay: persistent id; the orbit it's locked on once in
        /// its slot (semi-major axis m, eccentricity, inclination, LAN, argument of periapsis in degrees, mean anomaly at epoch in
        /// radians, epoch s); then each burn as game time, prograde Δv (m/s), title. The trips go under a Traffic Controller
        /// covering <paramref name="body"/>. Replaces the group's earlier job. Returns a one-line summary.
        /// </summary>
        [KRPCProcedure]
        public static string StartSpacing(string jobId, string name, string body, IList<string> members) => Spacing.Start(jobId, name, body, members);

        /// <summary>The spacing jobs and their relays, one tab-separated line each ("J" for a job, "M" for a member): see <see cref="Spacing.Report"/>.</summary>
        [KRPCProcedure]
        public static IList<string> SpacingJobs() => Spacing.Report();

        /// <summary>Stops a spacing job: its trips stop where they are and its relays are no longer locked. False if there's none.</summary>
        [KRPCProcedure]
        public static bool CancelSpacing(string jobId) => Spacing.Cancel(jobId);

        /// <summary>The Traffic Controller a spacing job round <paramref name="body"/> would go to, or "" with none on duty there (or controller rules off: "-").</summary>
        [KRPCProcedure]
        public static string SpacingController(string body)
        {
            if (!TrafficSettings.Current.ControllerRules) return "-";
            return CrewRules.ControllersFor(body).Select(c => c.Kerbal).FirstOrDefault() ?? "";
        }

        /// <summary>One relay's spacing trip: by vessel (relays share names), ending in its slot's orbit.</summary>
        internal static string StartSpacingTrip(Vessel ship, string body, IList<double> burns, IList<string> titles, IList<double> orbit, string way, string jobId) =>
            Start(ship.vesselName, null, burns, titles, double.NaN, way, body, orbit, shipById: ship, spacingJob: jobId);

        /// <summary>A line from the planner about a ship's route (why it was planned the way it was), shown in the game and logged.</summary>
        [KRPCProcedure]
        public static void RouteNote(string vessel, string text)
        {
            var route = FindRoute(vessel);
            if (route != null) TrafficScenario.Note(route, text, true);
        }

        /// <summary>The planner couldn't plan an off-course route again (yet): shown in the game, once per reason.</summary>
        [KRPCProcedure]
        public static void ReplanProblem(string vessel, string why)
        {
            var route = FindRoute(vessel);
            if (route != null && route.State == RouteState.OffCourse) CourseCheck.ReplanProblem(route, why);
        }

        private const string Tab = "\t";

        /// <summary>A plan whose meeting KSP predicts further off than this (m) isn't started; under it, it's corrected on the way.</summary>
        private const double StartMissM = 50000;

        /// <summary>The fuel margin a trip must have on top of its planned Δv: this share of it, plus this many m/s.</summary>
        private const double FuelMarginShare = 0.05, FuelMarginMs = 30, LandingMarginShare = 0.15, LandingMarginMs = 20;

        private static string R(double x) => x.ToString("R", CultureInfo.InvariantCulture);

        internal static string Elements(Orbit o) =>
            string.Join(Tab, new[] { o.referenceBody.bodyName, R(o.semiMajorAxis), R(o.eccentricity), R(o.inclination), R(o.LAN), R(o.argumentOfPeriapsis),
                R(o.meanAnomalyAtEpoch), R(o.epoch) });

        /// <summary>Forgets finished and stopped routes.</summary>
        [KRPCProcedure]
        public static int ClearFinished()
        {
            var scenario = TrafficScenario.Instance;
            return scenario == null ? 0 : scenario.Routes.RemoveAll(r => r.Finished || r.State == RouteState.Stopped);
        }

        private static Route FindRoute(string vessel)
        {
            var scenario = TrafficScenario.Instance;
            return scenario?.Routes.LastOrDefault(r => r.VesselName == vessel);
        }

        private static TrafficScenario RequireScenario()
        {
            var scenario = TrafficScenario.Instance;
            if (scenario == null) throw new InvalidOperationException("Load a save first (in flight, the tracking station or the space centre).");
            return scenario;
        }
    }
}
