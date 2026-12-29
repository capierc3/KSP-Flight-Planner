using System;
using System.Linq;
using UnityEngine;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// Lift-offs and landings on bodies without air, flown for real near the player (docs/SURFACE-TRAFFIC.md "How the
    /// numbers are worked out"). Each tick works out the push it wants (up against gravity, plus along the ground), and
    /// <see cref="Pilot.Fly"/> turns the ship to it and sets the throttle, as for burns.
    /// </summary>
    internal static partial class PhysicsFlyer
    {
        /// <summary>A lift-off or landing doesn't start with less than this thrust over local weight.</summary>
        internal const double MinSurfaceTwr = 1.3;

        /// <summary>How long before a landing's braking time the descent takes over from the coast (s, plus the braking's own length).</summary>
        internal const double DescentLeadS = 120;

        /// <summary>
        /// When the descent takes over from the coast after a landing's burns: a margin before the planner's braking time, a
        /// braking burn's length (about the body's low orbital speed) before that.
        /// </summary>
        internal static double DescentStartUt(Route route, Vessel ship)
        {
            var body = ship.mainBody;
            var brakeS = BurnSeconds(ship, Math.Sqrt(body.gravParameter / body.Radius));
            return route.BrakeUt - brakeS - DescentLeadS;
        }

        /// <summary>
        /// How far the lowest point of the ship is below its centre of mass along <paramref name="down"/> (m), from its
        /// parts' colliders (world boxes, so a little more than the truth: it reaches the ground a moment later than it expects).
        /// </summary>
        internal static double BottomBelowCom(Vessel v, Vector3d down)
        {
            double best = 0;
            var com = v.CoMD;
            foreach (var part in v.parts)
            foreach (var c in part.GetComponentsInChildren<Collider>())
            {
                if (c == null || !c.enabled || c.isTrigger) continue;
                var b = c.bounds;
                var ext = Math.Abs(b.extents.x * down.x) + Math.Abs(b.extents.y * down.y) + Math.Abs(b.extents.z * down.z);
                best = Math.Max(best, Vector3d.Dot((Vector3d)b.center - com, down) + ext);
            }
            return best;
        }

        /// <summary>The ground's height above the datum at a world position (m): the body's terrain there.</summary>
        internal static double TerrainAt(CelestialBody body, Vector3d world) =>
            body.TerrainAltitude(body.GetLatitude(world), body.GetLongitude(world));

        private sealed partial class Pilot
        {
            // The climb: the plane it climbs into (normal, inertial), and which way round it goes.
            private Vector3d _liftNormal;
            private double _liftSign;

            // How far the coast up to the apoapsis clears the ground, once the apoapsis is high enough (m), and when that was worked out.
            private double _coastClear;
            private float _coastCheckedAt = -1;

            // The descent: the spot (ground height there), the ship's bottom below its centre, braking started, touchdown.
            private double _spotGround = double.NaN;

            /// <summary>The landing pad it's coming down on (docs/LANDING-PAD.md); null for bare ground.</summary>
            private LandingPad.Pad _pad;
            private double _heldSince = -1;
            private double _bottom;
            private double _bottomAt = -1;
            private bool _landBraking, _gearDown, _terminal, _straightDown, _gearUp;
            private float _descentLogAt = -10;
            private double _downSince = -1, _stillSince = -1;
            private float _touchThrottle;

            // The ground under the path: when the orbit (as it is, coasting) first comes within a margin of it (game time;
            // +∞ when it doesn't within the look-ahead), worked out once a second; and the highest ground between here and
            // the spot, for the height the descent keeps.
            private double _groundHitUt = double.PositiveInfinity;
            private float _groundCheckedAt = -10;
            private double _ridge = double.NaN;
            private float _ridgeAt = -10;

            /// <summary>Lift-offs and landings: true when this tick was theirs.</summary>
            private bool Surface(double now)
            {
                switch (_route.State)
                {
                    case RouteState.Grounded:
                        WaitToLift(now);
                        return true;
                    case RouteState.Climbing:
                        Climb(now);
                        return true;
                    case RouteState.Descending:
                        Descend(now);
                        return true;
                    case RouteState.Flying when _route.Lands && _burn == null && _route.Burns.All(b => b.Done):
                        // The descent starts at the planned time, or sooner if the path coasts into high ground before it
                        // (a hill under the low orbit: the crash of 2026-12-15 on Minmus, 178 m/s into the ground mid-coast).
                        var start = DescentStartUt(_route, Vessel);
                        var hit = GroundHitUt(now);
                        var early = hit - TimeToBrake() - GroundLeadS;
                        if (early < start) start = early;
                        _route.DescentDueUt = start;
                        if (now < start)
                        {
                            _aim = Vector3d.zero;
                            _throttle = 0;
                            Status = "coasting down to the low point: the descent to the spot starts in " + Clock(start - now) +
                                     (early <= start && !double.IsInfinity(hit) ? " (early: high ground under the path in " + Clock(hit - now) + ")" : "");
                            return true;
                        }
                        _route.State = RouteState.Descending;
                        TrafficScenario.Note(_route, "Starting the descent to " + _route.TargetName +
                                                     (!double.IsInfinity(hit) && hit - now < 600 ? " (the path comes within " + GroundMarginM.ToString("0") + " m of the ground in " + Clock(hit - now) + ")" : "") + ".", false);
                        Descend(now);
                        return true;
                    default:
                        return false;
                }
            }

            // ---- Lift-off -------------------------------------------------------------------------------------------

            private void WaitToLift(double now)
            {
                _aim = Vector3d.zero;
                _throttle = 0;
                if (now < _route.LiftUt)
                {
                    Status = "on the ground: lifts off in " + Clock(_route.LiftUt - now) + ", heading " + _route.LiftHeading.ToString("0.0") + "°";
                    return;
                }
                var body = Vessel.mainBody;
                var up = (Vessel.CoMD - body.position).normalized;
                if (LitThrust(Vessel, out _, fullLimiter: true) <= 0) LightMainEngines();
                SetLimiters(100);
                var accel = Accel();
                var g = body.gravParameter / (Vessel.CoMD - body.position).sqrMagnitude;
                if (accel < MinSurfaceTwr * g)
                {
                    GiveUp("its engines lift " + (accel / g).ToString("0.00") + " times its weight here; it needs " + MinSurfaceTwr.ToString("0.0"));
                    TrafficScenario.Stop(_route, "Not lifted off: too little thrust (" + (accel / g).ToString("0.00") + " × its weight, at least " + MinSurfaceTwr.ToString("0.0") + " needed).");
                    return;
                }

                // The plane to climb into: the heading's direction on the ground, with the ground's own turning speed added,
                // is the way the orbit will go (docs/SURFACE-TRAFFIC.md "The climb").
                var spin = body.getRFrmVel(Vessel.CoMD);
                var north = Vector3d.Exclude(up, body.transform.up).normalized;
                var east = spin.sqrMagnitude > 1e-6 ? Vector3d.Exclude(up, spin).normalized : Vector3d.Cross(north, up).normalized;
                var h = _route.LiftHeading * Math.PI / 180;
                var along = north * Math.Cos(h) + east * Math.Sin(h);
                var vCirc = Math.Sqrt(body.gravParameter / (body.Radius + _route.LiftApM));
                var goes = (along * vCirc + spin).normalized;
                _liftNormal = Vector3d.Cross(Vessel.CoMD - body.position, goes).normalized;
                _liftSign = Vector3d.Dot(Vector3d.Cross(_liftNormal, up), goes) >= 0 ? 1 : -1;

                Vessel.ActionGroups.SetGroup(KSPActionGroup.Brakes, false);
                _route.State = RouteState.Climbing;
                TrafficScenario.Note(_route, "Lifting off, heading " + _route.LiftHeading.ToString("0.0") + "°, for an apoapsis of " + (_route.LiftApM / 1000).ToString("0.0") +
                                             " km (" + (accel / g).ToString("0.00") + " × its weight).", true);
                Climb(now);
            }

            private void Climb(double now)
            {
                var body = Vessel.mainBody;
                var rel = Vessel.CoMD - body.position;
                var r = rel.magnitude;
                var up = rel / r;
                var v = Vessel.obt_velocity;
                var vUp = Vector3d.Dot(v, up);
                var vFlat = v - up * vUp;
                var g = body.gravParameter / (r * r);
                var gEff = Math.Max(0.1 * g, g - vFlat.sqrMagnitude / r);
                var accel = Accel();
                if (accel <= 0)
                {
                    GiveUp("out of fuel climbing");
                    TrafficScenario.Stop(_route, "Ran out of thrust while climbing: take it over by hand.");
                    return;
                }
                var orbit = Vessel.orbit;
                var ap = orbit.eccentricity < 1 ? orbit.ApA : double.PositiveInfinity;
                if (ap >= _route.LiftApM - 20)
                {
                    // Not into a hill on the way up to the apoapsis: it goes on climbing, straight up, till the coast clears it.
                    if (_coastCheckedAt < 0 || Time.time - _coastCheckedAt > 0.25f)
                    {
                        _coastCheckedAt = Time.time;
                        _coastClear = ClimbPath.CoastClearance(body.Radius, body.gravParameter, r, vUp, vFlat.magnitude, 0,
                            SurfaceRails.GroundAlong(body, up, vFlat.sqrMagnitude > 1e-6 ? vFlat.normalized : _liftSign * Vector3d.Cross(_liftNormal, up).normalized));
                    }
                    if (_coastClear >= ClimbPath.ClearM)
                    {
                        EndClimb(now);
                        return;
                    }
                    _aim = up;
                    _throttle = _attitude.ErrorDeg > 30 ? 0.1f : 1f;
                    Status = "climbing on over high ground: coasting from here would come within " + _coastClear.ToString("0") + " m of it";
                    return;
                }
                var overGround = Vessel.altitude - Math.Max(Vessel.terrainAltitude, ClimbTerrainAhead(body, up, vFlat));
                // Legs and wheel brakes up once it's well clear of the ground (left down, the test of 2026-12-15 flew and
                // docked with them out).
                if (!_gearUp && Vessel.altitude - Vessel.terrainAltitude > GearUpM)
                {
                    _gearUp = true;
                    SurfaceRails.SetLegs(Vessel, false);
                    Vessel.ActionGroups.SetGroup(KSPActionGroup.Brakes, false);
                }

                // Straight up off the ground first; then the vertical speed that coasts it up to the apoapsis wanted, kept
                // low (the rest of the push goes sideways, into orbital speed), and more when the ground is close below.
                Vector3d push;
                if (Vessel.altitude - Vessel.terrainAltitude < RiseM)
                    push = up * accel;
                else
                {
                    var vCirc = Math.Sqrt(body.gravParameter / (body.Radius + _route.LiftApM));
                    var vUpWant = Math.Min(Math.Sqrt(2 * gEff * Math.Max(0, _route.LiftApM - Vessel.altitude)), Math.Max(ClimbMinUpMs, ClimbUpShare * vCirc));
                    if (overGround < ClimbClearM) vUpWant = Math.Max(vUpWant, ClimbMinUpMs + (ClimbClearM - overGround) / 20);
                    var aUp = Clamp(gEff + (vUpWant - vUp) / SteerS, 0, accel);
                    var sideways = Math.Sqrt(Math.Max(0, accel * accel - aUp * aUp));
                    var along = _liftSign * Vector3d.Cross(_liftNormal, up).normalized;
                    // Out of the plane: pushed back into it, up to a third of the sideways push.
                    var outOfPlane = Vector3d.Dot(v, _liftNormal);
                    var back = -_liftNormal * Clamp(outOfPlane / SteerS, -sideways / 3, sideways / 3);
                    var flat = along * sideways + back;
                    if (flat.sqrMagnitude > 1e-9) flat = flat.normalized * sideways;
                    push = up * aUp + flat;
                }
                _aim = push.normalized;
                var throttle = 1.0;
                var left = _route.LiftApM - ap;
                if (left < ClimbEaseM) throttle = Math.Max(0.05, left / ClimbEaseM);
                if (_attitude.ErrorDeg > 30) throttle *= 0.2;
                _throttle = (float)throttle;
                Status = "climbing: apoapsis " + (orbit.eccentricity < 1 ? (orbit.ApA / 1000).ToString("0.0") + " km" : "escaping") + " of " + (_route.LiftApM / 1000).ToString("0.0") +
                         " km, " + vUp.ToString("0") + " m/s up, " + vFlat.magnitude.ToString("0") + " m/s across, " + overGround.ToString("0") + " m over the ground ahead";
            }

            /// <summary>The highest ground under the next few seconds of the climb's path (m above the datum).</summary>
            private double ClimbTerrainAhead(CelestialBody body, Vector3d up, Vector3d vFlat)
            {
                var spin = body.getRFrmVel(Vessel.CoMD);
                var overGround = vFlat - Vector3d.Exclude(up, spin);
                var high = double.MinValue;
                foreach (var s in AheadS) high = Math.Max(high, TerrainAt(body, Vessel.CoMD + overGround * s));
                return high;
            }

            /// <summary>The apoapsis is high enough: engines off, and the circularising burn at the apoapsis added as an ordinary burn.</summary>
            private void EndClimb(double now)
            {
                _aim = Vector3d.zero;
                _throttle = 0;
                SurfaceRails.Circularise(_route, Vessel, now, "Climb done");
            }

            /// <summary>Round after lifting off to meet a craft: the planner plans the meeting from this orbit (as for a trip gone off course).</summary>
            private void MeetAfterLiftOff() => SurfaceRails.MeetAfterLiftOff(_route, Vessel);

            // ---- Landing --------------------------------------------------------------------------------------------

            private void Descend(double now)
            {
                var body = Vessel.mainBody;
                var rel = Vessel.CoMD - body.position;
                var r = rel.magnitude;
                var up = rel / r;
                if (double.IsNaN(_spotGround))
                {
                    _pad = SurfaceRails.PadFor(_route, Vessel);
                    _spotGround = _pad?.DeckAlt ?? body.TerrainAltitude(_route.LandLat, _route.LandLon);
                }
                // Watched from further off than KSP loads things: the pad must be there to land on.
                if (_pad != null) LandingPad.Pads.LoadFrom(_pad, SurfaceRails.LoadNearSpotM);
                var spot = body.GetWorldSurfacePosition(_route.LandLat, _route.LandLon, _spotGround);
                if (_bottomAt < 0 || Time.time - _bottomAt > 1)
                {
                    _bottom = BottomBelowCom(Vessel, -up);
                    _bottomAt = Time.time;
                }
                var vs = Vessel.srf_velocity;
                var vUp = Vector3d.Dot(vs, up);
                var vFlat = vs - up * vUp;
                var speedFlat = vFlat.magnitude;
                var toSpot = Vector3d.Exclude(up, spot - Vessel.CoMD);
                var dist = Vector3d.Angle(rel, spot - body.position) * Math.PI / 180 * body.Radius;
                var toward = toSpot.sqrMagnitude > 1e-6 ? toSpot.normalized : Vector3d.zero;
                // Over a pad (or near enough to catch its edge) the ground is its deck.
                var overPad = _pad != null && dist < LandingPad.PadGround.Radius + PadEdgeM;
                var overGround = Vessel.altitude - (overPad ? Math.Max(_spotGround, Vessel.terrainAltitude) : Vessel.terrainAltitude) - _bottom;
                var overSpot = Vessel.altitude - _spotGround - _bottom;
                var overAhead = Vessel.altitude - _bottom - DescentTerrainAhead(body, vFlat);

                if (LitThrust(Vessel, out _, fullLimiter: true) <= 0 && Ships.MainEngine(Vessel) != null) LightMainEngines();
                SetLimiters(100);
                var accel = Accel();
                var g = body.gravParameter / (r * r);
                var vOrbFlat = Vector3d.Exclude(up, Vessel.obt_velocity).magnitude;
                var gEff = Math.Max(0, g - vOrbFlat * vOrbFlat / r);
                if (accel <= 0)
                {
                    GiveUp("out of fuel coming down");
                    TrafficScenario.Stop(_route, "Ran out of thrust coming down.");
                    return;
                }

                // Down: the engine eased off rather than cut (a cut drops it onto one leg first: the test of 2026-12-15 nearly
                // tipped over), wheel brakes on, and held square to the ground's slope till it's still on all its legs.
                if (Vessel.Landed || overGround < 0.3 && vs.magnitude < 1)
                {
                    _rcsBurn = false;
                    if (_downSince < 0)
                    {
                        _downSince = now;
                        _touchThrottle = _throttle;
                        _stillSince = -1;
                        Vessel.ActionGroups.SetGroup(KSPActionGroup.Brakes, true);
                    }
                    var t = now - _downSince;
                    _throttle = (float)(_touchThrottle * Math.Max(0, 1 - t / EaseOffS));
                    var normal = overPad ? up : GroundNormal(body, Vessel.latitude, Vessel.longitude, up);
                    _aim = Vector3d.Angle(normal, ThrustAxis()) < SquareMaxDeg ? normal : Vector3d.zero; // tipped further than that: no fighting it
                    var still = t > EaseOffS && vs.magnitude < StillMs && Vessel.angularVelocity.magnitude < StillRadS;
                    if (!still) _stillSince = -1;
                    else if (_stillSince < 0) _stillSince = now;
                    Status = "touching down: settling on its legs";
                    if (still && now - _stillSince > TouchdownS || t > SettleGiveUpS)
                    {
                        _aim = Vector3d.zero;
                        _throttle = 0;
                        TrafficScenario.Landed(_route);
                        TrafficScenario.Note(_route, "Landed " + dist.ToString("0") + " m from the spot, " + Vector3d.Angle(normal, ThrustAxis()).ToString("0") + "° off the ground's slope; " +
                                                     Ships.Mass(Vessel).ToString("0.00") + " t left.", true);
                    }
                    return;
                }
                _downSince = -1;
                // Legs down once braking starts (no air to mind them), or low down whatever happens.
                if (!_gearDown && (_landBraking || overGround < GearDownM))
                {
                    _gearDown = true;
                    SurfaceRails.SetLegs(Vessel, true);
                }

                // The gate: a height just over the spot, over the highest ground on the way with room for the speed. Braking
                // follows speeds, not a path (a path fixed in time overshot by 430 m and fell at 40 m/s, the test of 2026-12-15):
                // across, the speed that still stops it at the spot; down, losing the height over the gate in the time left
                // to get there, never faster than it could stop above the ground.
                var ridge = Ridge(body, up, spot, dist, speedFlat, vFlat);
                var gateH = Math.Max(GateM, ridge + HoverM + RidgeClearS * speedFlat - _spotGround);
                var aboveGate = overSpot - gateH;
                var brake = BrakeShare * Math.Sqrt(Math.Max(0.01, accel * accel - g * g));
                var tLeft = Math.Sqrt(2 * dist / brake) + ArriveS;
                Vector3d BrakingPush()
                {
                    var flatWant = toward * Math.Min(Math.Min(Math.Sqrt(2 * brake * dist), dist / ArriveS), Math.Max(speedFlat, DropFlatMs)); // never faster across than it is
                    var upWant = aboveGate > 0 ? -aboveGate / tLeft : Math.Min(ClimbOutMs, -aboveGate / 5);
                    var canStop = Math.Sqrt(2 * StopShare * Math.Max(0.1, accel - gEff) * Math.Max(0, Math.Min(overGround, overAhead) - HoverM));
                    upWant = Math.Max(upWant, -Math.Min(canStop, MaxBrakeDownMs));
                    var upPush = Clamp(gEff + (upWant - vUp) / SteerS, 0, accel);
                    var sideways = (flatWant - vFlat) / SteerS;
                    var room = Math.Sqrt(Math.Max(0, accel * accel - upPush * upPush));
                    if (sideways.magnitude > room) sideways = sideways.normalized * room;
                    return up * upPush + sideways;
                }

                if (!_landBraking)
                {
                    var stopDist = speedFlat * speedFlat / (2 * brake);
                    var hit = GroundHitUt(now);
                    if (dist > stopDist + BrakeMarginM && overAhead > CoastFloorM && hit - now > TimeToBrake() + GroundLeadS && vUp < RisingMs)
                    {
                        // Pointed already the way it will push, so braking starts without a turn.
                        _aim = BrakingPush().normalized;
                        _throttle = 0;
                        Status = "coasting to the spot: braking in " + ((dist - stopDist - BrakeMarginM) / Math.Max(1, speedFlat)).ToString("0") + " s, " + (dist / 1000).ToString("0.0") +
                                 " km to go, " + overSpot.ToString("0") + " m up";
                        return;
                    }
                    _landBraking = true;
                    TrafficScenario.Note(_route, "Braking: " + speedFlat.ToString("0") + " m/s across, " + (dist / 1000).ToString("0.0") + " km from the spot, " + overSpot.ToString("0") + " m up; " +
                                                 Ships.DeltaVLeft(Vessel, out _).ToString("0") + " m/s in the tanks.", false);
                }

                // Low on fuel: what's left must stop it where it is. Then it sets down there, not at the spot (the test of
                // 2026-12-15 reached the spot dry and fell on the base).
                if (!_straightDown)
                {
                    var left = Ships.DeltaVLeft(Vessel, out _);
                    var stopHere = speedFlat + Math.Abs(Math.Min(0, vUp)) + 1.3 * Math.Sqrt(2 * gEff * Math.Max(0, overGround)) + FuelReserveMs;
                    var toSpot2 = Math.Sqrt(2 * gEff * Math.Max(0, overSpot)) * 1.3 + FuelReserveMs + (dist > TerminalM ? speedFlat + Math.Sqrt(2 * brake * dist) * 0.5 : 0);
                    if (left < Math.Max(stopHere, Math.Min(toSpot2, stopHere + 2 * FuelReserveMs)))
                    {
                        _straightDown = true;
                        TrafficScenario.Note(_route, "Low on fuel (" + left.ToString("0") + " m/s): setting down where it is, " + dist.ToString("0") + " m from the spot.", true);
                    }
                }

                // The drop takes over near the spot, or once it's down at the gate's height or out of time near it: from
                // there it only goes down (the test of 2026-12-15 got there 30-odd m off and climbed back to the gate).
                if (!_terminal && (_straightDown || dist < TerminalM && speedFlat < TerminalMs || dist < NearM && aboveGate <= 0))
                {
                    _terminal = true;
                    TrafficScenario.Note(_route, "Over the spot: dropping from " + overGround.ToString("0") + " m, " + dist.ToString("0") + " m off, " + speedFlat.ToString("0.0") + " m/s across.", false);
                }
                Vector3d push;
                if (!_terminal)
                {
                    push = BrakingPush();
                    _rcsBurn = false;
                }
                else
                {
                    // Down from the gate: falling as fast as it can still stop from (a share of the push), slowing to a
                    // soft touchdown; the last metres across on RCS where it has some, else leaning a little.
                    var aDown = TerminalShare * Math.Max(0.1, accel - gEff);
                    // Faster high up (less time held up), slowing to SlowDownMs by SlowM, then easing to the touchdown speed.
                    var fallWant = overGround > SlowM
                        ? Clamp(Math.Sqrt(2 * aDown * (overGround - SlowM)), SlowDownMs, overGround > HighDropM ? MaxBrakeDownMs : MaxDownMs)
                        : TouchdownMs + (SlowDownMs - TouchdownMs) * Clamp((overGround - FinalM) / (SlowM - FinalM), 0, 1);
                    // Still some way off: down no faster than gets it there first, so it comes down on the spot, not short.
                    // Onto a pad: held over it till it's near the middle and still, for so long at most.
                    if (_pad != null && !_straightDown && overGround < PadHoldM && (dist > PadAimM || speedFlat > PadAimMs))
                    {
                        if (_heldSince < 0) _heldSince = now;
                        if (now - _heldSince < PadHoldS) fallWant = (overGround - PadHoldM) / TerminalS; // under it: back up
                    }
                    if (!_straightDown && dist > TerminalM) fallWant = Math.Min(fallWant, Math.Max(FallOffMs, (overGround - FinalM) / (dist / DropFlatMs)));
                    var aUp = Clamp(gEff + (-fallWant - vUp) / TerminalS, 0, accel);
                    var flatWant2 = _straightDown ? Vector3d.zero : toward * Math.Min(dist / SettleS, DropFlatMs);
                    var across = flatWant2 - vFlat;
                    var rcs = HasRcs(Vessel) && RcsDeltaV(Vessel) > LandRcsMs;
                    // One or the other, never both: RCS for the small last moves, the engine leaning for bigger ones (both at once
                    // pushed opposite ways for a moment, the test of 2026-12-15).
                    _rcsBurn = rcs && across.magnitude > 0.05 && across.magnitude < RcsOnlyMs;
                    _rcsDv = _rcsBurn ? across : Vector3d.zero;
                    var side = rcs && across.magnitude < RcsOnlyMs ? Vector3d.zero : across / SteerS;
                    // Leaning under 15° only low down: higher up it may push sideways with a share of the engine (on Minmus,
                    // 15° from holding itself up is barely 0.13 m/s², too little to move it across).
                    var sideMax = overGround < UprightM ? aUp * Math.Tan(UprightTiltDeg * Math.PI / 180) : Math.Max(aUp * Math.Tan(UprightTiltDeg * Math.PI / 180), DropSideShare * accel);
                    if (side.magnitude > sideMax) side = side.normalized * sideMax;
                    push = up * aUp + side;
                }
                var size = push.magnitude;
                if (_terminal)
                {
                    // In the drop its engines always point down, leaning at most DropLeanDeg toward its sideways push, so it's
                    // ready to brake and adjusts with small leans. Pointing along the push alone turned it on its side while it
                    // fell with the engine off (only the sideways part left), and it couldn't turn back and stop in time (the
                    // test of 2026-12-15, from 780 m).
                    var flat = Vector3d.Exclude(up, push);
                    var lean = Math.Min(DropLeanDeg * Math.PI / 180, Math.Atan2(flat.magnitude, Math.Max(Vector3d.Dot(push, up), 0.2 * accel)));
                    _aim = flat.magnitude > 1e-6 ? up * Math.Cos(lean) + flat.normalized * Math.Sin(lean) : up;
                }
                // A small push keeps the way it's pointing: no turning round for nothing.
                else if (size > 0.05 * accel) _aim = push / size;
                else if (_aim == Vector3d.zero) _aim = up;
                var throttle = size / accel;
                if (_attitude.ErrorDeg > 30) throttle = 0;
                else if (_attitude.ErrorDeg > 10) throttle *= 0.3;
                _throttle = (float)Clamp(throttle, 0, 1);
                Status = (_straightDown ? "low on fuel, setting down here: " : _terminal ? "setting down: " : "braking to the spot: ") +
                         (dist < 1000 ? dist.ToString("0") + " m" : (dist / 1000).ToString("0.0") + " km") + " to the spot, " +
                         overGround.ToString("0") + " m up, " + speedFlat.ToString("0.0") + " m/s across, " + vUp.ToString("0.0") + " m/s up" + (_rcsBurn ? " (RCS)" : "");
                // A line in KSP.log every 5 s, to see afterwards how it came down.
                if (Time.time - _descentLogAt > 5)
                {
                    _descentLogAt = Time.time;
                    Debug.Log("[KspFlightPlanner] " + _route.VesselName + " descent: " + Status + "; gate " + gateH.ToString("0") + " m (" + aboveGate.ToString("0") + " m above it), " +
                              tLeft.ToString("0") + " s to the spot, throttle " + _throttle.ToString("0.00") + ", " + _attitude.ErrorDeg.ToString("0") + "° off, " + Ships.DeltaVLeft(Vessel, out _).ToString("0") + " m/s left");
                }
            }

            /// <summary>
            /// When the path, coasting as it is, first comes within <see cref="GroundMarginM"/> of the ground (game time), over
            /// the next <see cref="GroundLookS"/>: the orbit sampled every 2 s, each point's ground found where the body will
            /// have turned to by then. +∞ when it stays clear. Worked out once a second.
            /// </summary>
            private double GroundHitUt(double now)
            {
                if (Time.time - _groundCheckedAt < 1) return _groundHitUt;
                _groundCheckedAt = Time.time;
                var body = Vessel.mainBody;
                var orbit = Vessel.orbit;
                var turn = body.rotates && body.rotationPeriod > 0 ? 360.0 / body.rotationPeriod : 0;
                _groundHitUt = double.PositiveInfinity;
                for (var t = 0.0; t <= GroundLookS; t += 2)
                {
                    var at = orbit.getPositionAtUT(now + t);
                    var height = (at - body.position).magnitude - body.Radius;
                    var ground = body.TerrainAltitude(body.GetLatitude(at), body.GetLongitude(at) - turn * t);
                    if (height - ground < GroundMarginM)
                    {
                        _groundHitUt = now + t;
                        break;
                    }
                }
                return _groundHitUt;
            }

            /// <summary>How long braking off the speed across takes at the push the descent plans on (s).</summary>
            private double TimeToBrake()
            {
                var body = Vessel.mainBody;
                var r = (Vessel.CoMD - body.position).magnitude;
                var g = body.gravParameter / (r * r);
                var accel = Accel();
                if (accel <= 0 && Ships.MainEngine(Vessel) is Ships.Engine main) accel = main.ThrustKn / Math.Max(1e-3, Ships.Mass(Vessel));
                var brake = BrakeShare * Math.Sqrt(Math.Max(0.01, accel * accel - g * g));
                return Vessel.horizontalSrfSpeed / brake;
            }

            /// <summary>
            /// The highest ground (m above the datum) on the way to the spot, out to a little past the stopping distance, and
            /// under the next half minute of the path. Worked out once a second.
            /// </summary>
            private double Ridge(CelestialBody body, Vector3d up, Vector3d spot, double dist, double speedFlat, Vector3d vFlat)
            {
                if (!double.IsNaN(_ridge) && Time.time - _ridgeAt < 1) return _ridge;
                _ridgeAt = Time.time;
                var high = Vessel.terrainAltitude;
                var toSpot = (spot - body.position).normalized;
                var reach = Math.Min(dist, speedFlat * TimeToBrake() / 2 + RidgeBeyondM); // the stopping distance, and a bit
                var steps = (int)Math.Min(RidgeSamples, Math.Ceiling(reach / RidgeStepM));
                for (var i = 1; i <= steps; i++)
                {
                    var dir = (Vector3d)Vector3.Slerp((Vector3)up, (Vector3)toSpot, (float)(reach * i / steps / Math.Max(1, dist)));
                    var at = body.position + dir * body.Radius;
                    high = Math.Max(high, body.TerrainAltitude(body.GetLatitude(at), body.GetLongitude(at)));
                }
                foreach (var s in RidgeAheadS) high = Math.Max(high, TerrainAt(body, Vessel.CoMD + vFlat * s));
                _ridge = high;
                return high;
            }

            /// <summary>Which way is square to the ground under a spot: the slope from the ground 3 m north and east of it.</summary>
            private static Vector3d GroundNormal(CelestialBody body, double lat, double lon, Vector3d up)
            {
                var step = 3 / (body.Radius * Math.PI / 180);
                Vector3d At(double la, double lo) => body.GetWorldSurfacePosition(la, lo, body.TerrainAltitude(la, lo));
                var here = At(lat, lon);
                var n = Vector3d.Cross(At(lat, lon + step / Math.Max(0.05, Math.Cos(lat * Math.PI / 180))) - here, At(lat + step, lon) - here).normalized;
                if (Vector3d.Dot(n, up) < 0) n = -n;
                return Vector3d.Angle(n, up) < 40 ? n : up;
            }

            /// <summary>The highest ground under the next few seconds of the descent's path (m above the datum).</summary>
            private double DescentTerrainAhead(CelestialBody body, Vector3d vFlat)
            {
                var high = Vessel.terrainAltitude;
                foreach (var s in AheadS) high = Math.Max(high, TerrainAt(body, Vessel.CoMD + vFlat * s));
                return high;
            }

            /// <summary>The push its lit engines give at full throttle, limiters as set (m/s²).</summary>
            private double Accel() => LitThrust(Vessel, out _) / Math.Max(1e-3, Ships.Mass(Vessel));
        }

        private static double Clamp(double x, double lo, double hi) => x < lo ? lo : x > hi ? hi : x;

        // The climb (docs/SURFACE-TRAFFIC.md "The climb").
        private const double RiseM = 60, ClimbMinUpMs = 15, ClimbUpShare = 0.08, ClimbClearM = 500, ClimbEaseM = 1000, SteerS = 1.5;
        private static readonly double[] AheadS = { 2, 5, 10, 20 };

        // The descent (docs/SURFACE-TRAFFIC.md "The descent").
        private const double BrakeShare = 0.75, BrakeMarginM = 300, CoastFloorM = 200, ArriveS = 6, SlopeShare = 0.1, HoverM = 40, HoldMaxM = 1000,
            MaxUpMs = 10, MaxDownMs = 12, OverSpotM = 8, OverSpotMs = 1.5, FinalS = 6, TouchdownMs = 1.0, UprightM = 30, UprightTiltDeg = 15, GearDownM = 400, GearUpM = 100,
            TouchdownS = 2;

        // Landing on a pad (docs/LANDING-PAD.md "Landing on it"): how near the middle and how still before the last metres.
        private const double PadEdgeM = 4, PadHoldM = 6, PadAimM = 2, PadAimMs = 0.5, PadHoldS = 40;

        // The braking to the gate and the way down from it (docs/SURFACE-TRAFFIC.md "The descent").
        private const double GateM = 60, TerminalM = 25, TerminalMs = 3, TerminalShare = 0.6, TerminalS = 1,
            FinalM = 4, SettleS = 4, LandRcsMs = 2, RcsOnlyMs = 1.5, FuelReserveMs = 10, StopShare = 0.5, MaxBrakeDownMs = 30, RisingMs = 1, HighDropM = 150, SlowM = 12, SlowDownMs = 3,
            EaseOffS = 2, SquareMaxDeg = 25, StillMs = 0.15, StillRadS = 0.02, SettleGiveUpS = 20, NearM = 300, DropFlatMs = 8, FallOffMs = 2, DropSideShare = 0.3, DropLeanDeg = 30;

        // The ground under the coast and the descent (docs/SURFACE-TRAFFIC.md "The descent").
        private const double GroundMarginM = 300, GroundLookS = 900, GroundLeadS = 60, RidgeClearS = 0.5, RidgeExtraM = 60, RidgeBeyondM = 2000, RidgeStepM = 250,
            RidgeSamples = 80, ClimbOutMs = 40;
        private static readonly double[] RidgeAheadS = { 5, 10, 20, 30 };
    }
}
