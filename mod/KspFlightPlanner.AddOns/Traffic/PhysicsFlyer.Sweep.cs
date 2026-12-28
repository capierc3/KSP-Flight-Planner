using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KspFlightPlanner.Traffic
{
    internal static partial class PhysicsFlyer
    {
        /// <summary>
        /// Sweeping debris for real, near the player (docs/DEBRIS-SWEEP.md, the user's way): in to the debris on RCS with the klaw
        /// armed and facing the middle of its open tank end, as docking comes in to a port; klaw on, its fuel taken; a gentle
        /// deorbit burn (its own engine when it has the fuel, else the craft's) until its periapsis is deep in the air; let go,
        /// drift clear, and a gentle climb back until the craft's periapsis is safe again.
        /// </summary>
        private sealed partial class Pilot
        {
            private ModuleGrappleNode _klaw;
            private Part _klawPart, _grabPart, _partner;
            private AttachNode _grabNode;
            private Vector3d _grabPoint, _grabAxis; // world: where the klaw goes, and straight out of the debris there
            private float _stageSince = -1;
            private bool _sweepLimited, _debrisBurns;
            private HashSet<uint> _debrisIds; // the debris's parts in the joined craft, from when the klaw took hold
            private bool _finalIn; // on final approach with the klaw: kept until it touches, or drifts well off

            /// <summary>How far past the grab point (into an open end) the klaw may go on final approach before backing out (m).</summary>
            private const double FinalDepthM = 2.5;

            /// <summary>Where it lines up again when it drops out of final approach close in: this far straight out from the grab point (m).</summary>
            private const double NearStandoffM = 4;

            /// <summary>
            /// Before letting go, the klaw is pointed this way (world), so the debris trails behind the climb; zero otherwise.
            /// Fly turns the klaw's face to it.
            /// </summary>
            private Vector3d _klawPoint;

            private float _releasedAt = -1;

            /// <summary>The pair counts as turned with the debris behind within this (degrees), and lets go anyway after this long (real s).</summary>
            private const float TurnedBehindDeg = 10f, TurnBehindGiveUpS = 90f;

            /// <summary>Burns with the debris on (and the climb after) push at most this (m/s²): slow, so the klaw holds steady.</summary>
            private const double SweepAccel = 1.5;

            /// <summary>Gives up closing in with the klaw after this long (real s).</summary>
            private const float GrabGiveUpS = 900f;

            /// <summary>Lets the joint settle this long after the klaw takes hold, and after letting go, before going on (real s).</summary>
            private const float SettleS = 3f;

            /// <summary>
            /// Backing away from the debris let go at this speed (m/s), till it's this far past both sizes (m), and no longer than
            /// this (real s): the climb back costs more every second it waits (docs/MATH.md §4.8).
            /// </summary>
            private const double ClearMs = 1, ClearOfDebrisM = 5;
            private const float ClearMaxS = 25f;

            /// <summary>The klaw is being pointed at the debris (closing in).</summary>
            private bool KlawAiming => _route.Sweep && _klaw != null && _grabAxis != Vector3d.zero && _route.SweepStage <= SweepFlyer.Closing;

            /// <summary>The klaw's face turned to face the grab point (against the axis out of the debris), roll as it is.</summary>
            private Quaternion KlawAttitude(Transform reference) =>
                Quaternion.FromToRotation(_klaw.nodeTransform.forward, -(Vector3)_grabAxis) * reference.rotation;

            private void SweepStep(double now)
            {
                FollowKlaw();
                switch (_route.SweepStage)
                {
                    case 0:
                    case SweepFlyer.Closing: Grab(); break;
                    case SweepFlyer.Grabbed: TakeFuel(); break;
                    case SweepFlyer.Deorbiting: SweepBurn(down: true); break;
                    case SweepFlyer.Releasing: LetGo(now); break;
                    case SweepFlyer.Clearing: DriftClear(); break;
                    case SweepFlyer.Climbing: SweepBurn(down: false); break;
                }
            }

            private void SetStage(int stage, string note)
            {
                _route.SweepStage = stage;
                _stageSince = Time.time;
                _finalIn = false;
                _klawPoint = Vector3d.zero;
                _releasedAt = -1;
                _throttle = 0;
                _translating = false;
                _aim = Vector3d.zero;
                if (note != null) TrafficScenario.Note(_route, note, true);
            }

            private static Part PartById(uint id)
            {
                var v = id == 0 ? null : Ships.VesselOfPart(id);
                return v?.parts.FirstOrDefault(p => p.persistentId == id);
            }

            /// <summary>
            /// The klaw's vessel is the one flown: when it joins the debris KSP may keep either craft's vessel, and letting go
            /// makes another. The pilot follows it, and the route takes its id (so the next frame finds this pilot again).
            /// </summary>
            private void FollowKlaw()
            {
                if (_klawPart == null && _route.SweepKlawPartId != 0) _klawPart = PartById(_route.SweepKlawPartId);
                if (_klawPart == null || _klawPart.vessel == null || _klawPart.vessel == Vessel) return;
                Adopt(_klawPart.vessel);
            }

            /// <summary>Flies <paramref name="to"/> from now on (the klaw's vessel), under the route's new id.</summary>
            internal void Adopt(Vessel to)
            {
                if (Vessel != null) Vessel.OnFlyByWire -= Fly;
                Pilots.Remove(_route.VesselId);
                Vessel = to;
                Vessel.OnFlyByWire += Fly;
                _route.VesselId = to.persistentId;
                Pilots[to.persistentId] = this;
                if (_klawPart == null && _route.SweepKlawPartId != 0) _klawPart = to.parts.FirstOrDefault(p => p.persistentId == _route.SweepKlawPartId);
                if (_klawPart != null) _klaw = _klawPart.FindModuleImplementing<ModuleGrappleNode>();
            }

            // ---------------- Closing in ----------------

            /// <summary>
            /// The debris part to grab, by its free stack nodes along the debris's long axis (its engines' axis):
            /// 1. The front end, away from its engines: an open tank end, or a stack decoupler left on top. Tanks and the heaviest first.
            /// 2. Else the engine's nozzle end. A side booster's front is a nose cone and its only other free node is a radial
            ///    decoupler on its side (2026-11-20). With the klaw there the debris's engine blows onto the craft, so
            ///    <see cref="BlowsClear"/> keeps it off and the craft's engine makes the deorbit (as the user asked).
            /// 3. Else any other free node along the axis.
            /// Never a radial decoupler (small, on the side), nor a node pointing sideways. With nothing at all, its root
            /// part, from the side the craft is on.
            /// </summary>
            private void PickGrabPoint(Vessel debris)
            {
                _grabPart = null;
                _grabNode = null;
                var exhaust = ExhaustAxis(debris.parts);
                var best = double.MinValue;
                foreach (var p in debris.parts)
                {
                    if (p.FindModuleImplementing<ModuleAnchoredDecoupler>() != null) continue; // radial decoupler
                    var engine = p.FindModuleImplementing<ModuleEngines>() != null;
                    foreach (var n in p.attachNodes)
                    {
                        if (n.nodeType != AttachNode.NodeType.Stack || n.attachedPart != null) continue;
                        NodeWorld(p, n, out _, out var axis);
                        var front = exhaust == Vector3d.zero ? 0 : -Vector3d.Dot(axis, exhaust);
                        if (exhaust != Vector3d.zero && Math.Abs(front) < 0.7) continue; // pointing sideways: not an end
                        double score;
                        // A flat end the klaw can hold: a tank's, or a stack decoupler's. Anything else on the front (a nose cone
                        // with a free tip node) comes after the nozzle: a side booster is a nose cone on one end, the engine
                        // on the other.
                        var flat = p.Resources.Count > 0 || p.FindModuleImplementing<ModuleDecouple>() != null;
                        if (engine) score = front < -0.5 ? 500 : -2000; // its nozzle end; never an engine's top
                        else score = (front > 0.5 && flat ? 1000 : 0) + (p.Resources.Count > 0 ? 100 : 0);
                        score += p.mass + p.GetResourceMass();
                        if (score <= best) continue;
                        best = score;
                        _grabPart = p;
                        _grabNode = n;
                    }
                }
                if (_grabPart == null) _grabPart = debris.rootPart;
                var nozzle = _grabNode != null && _grabPart.FindModuleImplementing<ModuleEngines>() != null;
                TrafficScenario.Note(_route, "Going for " + (nozzle ? "the nozzle end of its " : _grabNode != null ? "the open end of its " : "its ") + _grabPart.partInfo.title +
                                             " with the " + _klaw.part.partInfo.title + (nozzle ? ": " + Vessel.vesselName + "'s own engine will make the deorbit." : "."), false);
            }

            /// <summary>
            /// Which way these parts' engines blow (world, unit): the sum of their nozzles' directions. KSP pushes an engine
            /// along −thrustTransform.forward, so forward is the exhaust. Zero with no engines.
            /// </summary>
            private static Vector3d ExhaustAxis(IEnumerable<Part> parts)
            {
                var sum = Vector3d.zero;
                foreach (var p in parts)
                foreach (var e in p.FindModulesImplementing<ModuleEngines>())
                foreach (var t in e.thrustTransforms)
                    if (t != null) sum += (Vector3d)t.forward;
                return sum.magnitude > 1e-6 ? sum.normalized : Vector3d.zero;
            }

            /// <summary>A stack node in the world: where it is, and the axis straight out of the part there.</summary>
            private static void NodeWorld(Part p, AttachNode n, out Vector3d point, out Vector3d axis)
            {
                var t = p.transform;
                point = t.TransformPoint(n.position);
                axis = ((Vector3d)t.TransformDirection(n.orientation)).normalized;
                if (Vector3d.Dot(point - (Vector3d)t.position, axis) < 0) axis = -axis; // out of the part, not into it
            }

            /// <summary>
            /// Can these engines push the debris without harming the craft? Each nozzle must blow the way the klaw faces (away
            /// from the craft, within about 25°): then the debris is pushed back onto the klaw, along the craft's own thrust,
            /// and the exhaust goes clear. A klaw on the nozzle end, or beside it, fails this.
            /// </summary>
            private bool BlowsClear(IEnumerable<ModuleEngines> engines)
            {
                if (_klaw == null) return false;
                var facing = ((Vector3d)_klaw.nodeTransform.forward).normalized;
                var any = false;
                foreach (var e in engines)
                foreach (var t in e.thrustTransforms)
                {
                    if (t == null) continue;
                    any = true;
                    if (Vector3d.Dot(((Vector3d)t.forward).normalized, facing) < 0.9) return false;
                }
                return any;
            }

            /// <summary>Where the klaw goes now and the axis out of the debris there (it may be turning).</summary>
            private void UpdateGrabPoint()
            {
                var t = _grabPart.transform;
                if (_grabNode != null) NodeWorld(_grabPart, _grabNode, out _grabPoint, out _grabAxis);
                else
                {
                    _grabPoint = t.position;
                    _grabAxis = (Vessel.CoMD - (Vector3d)t.position).normalized;
                }
            }

            private void Grab()
            {
                var debris = Ships.Find(_route.TargetId);
                // Joined already (KSP kept the debris's vessel, or a save made with the klaw on): on to the fuel.
                if (_klaw != null && _klaw.dockedPartUId != 0 && Partner() != null)
                {
                    SetStage(SweepFlyer.Grabbed, "Klaw on " + _route.TargetName + ".");
                    return;
                }
                if (debris == null)
                {
                    GiveUp(_route.TargetName + " is gone");
                    return;
                }
                if (!CourseCheck.OffRails(debris))
                {
                    _translating = false;
                    Status = "waiting for " + debris.vesselName + "'s physics to come on";
                    return;
                }
                if (_klaw == null)
                {
                    _klaw = SweepFlyer.Klaw(Vessel);
                    if (_klaw == null)
                    {
                        GiveUp("it has no klaw");
                        return;
                    }
                    _klawPart = _klaw.part;
                    _route.SweepKlawPartId = _klawPart.persistentId;
                }
                if (_grabPart == null || _grabPart.vessel != debris) PickGrabPoint(debris);
                _route.SweepDebrisPartId = _grabPart.persistentId;
                _station = debris;

                if (_route.SweepStage != SweepFlyer.Closing)
                {
                    SetStage(SweepFlyer.Closing, "Sweeping " + debris.vesselName + " for real: in with the klaw on RCS.");
                    Vessel.ActionGroups.SetGroup(KSPActionGroup.RCS, true);
                }
                if (Time.time - _stageSince > GrabGiveUpS)
                {
                    GiveUp("closing in with the klaw took more than " + (GrabGiveUpS / 60).ToString("0") + " minutes");
                    return;
                }

                // Armed: the klaw only takes hold open.
                var anim = _klaw.deployAnimationController >= 0 && _klaw.deployAnimationController < _klaw.part.Modules.Count
                    ? _klaw.part.Modules[_klaw.deployAnimationController] as ModuleAnimateGeneric
                    : null;
                if (anim != null && anim.animTime < 0.99f && !anim.IsMoving())
                {
                    anim.Toggle();
                    TrafficScenario.Note(_route, "Armed the klaw.", false);
                }

                // As docking comes in to a port: out to a point straight out from the grab point (round the debris if need be),
                // lined up and facing it, then straight in, slowing to 0.15 m/s; the klaw takes hold on touching.
                UpdateGrabPoint();
                var face = (Vector3d)_klaw.nodeTransform.position;
                var along = Vector3d.Dot(face - _grabPoint, _grabAxis);
                var lateral = face - _grabPoint - _grabAxis * along;
                var off = lateral.magnitude;
                var aligned = _attitude.ErrorDeg < AlignedDeg;
                _translating = true;
                // Final approach starts only lined up and in front; once started it keeps going, with looser limits, until
                // the klaw touches. The grab point is the node at the rim of an open end, so the klaw's face passes it
                // (along below 0) as it goes into the opening, and a small wobble near contact goes past the starting
                // limits: checking those every frame turned it back to the lineup point just short of contact (2026-11-20).
                if (_finalIn)
                    _finalIn = along > -FinalDepthM && off < Math.Max(0.75, Math.Abs(along) / 5) && _attitude.ErrorDeg < 3 * AlignedDeg;
                else
                    _finalIn = along > 0 && off < Math.Max(0.3, along / 10) && aligned;
                if (_finalIn)
                {
                    var speed = along > 0 ? Math.Min(FinalMs, Math.Max(ContactMs, along / 20)) : ContactMs;
                    _wantVel = -_grabAxis * speed - lateral / 5;
                    Status = "sweeping: klaw " + along.ToString("0.0") + " m from " + _grabPart.partInfo.title + ", " + off.ToString("0.00") + " m off, closing at " + speed.ToString("0.00") + " m/s";
                    return;
                }
                var clear = Ships.Size(debris) + Ships.Size(Vessel) + ClearM;
                // Already close and roughly in line (it dropped out of final approach): back off only a few metres straight
                // out and line up again there, not all the way to the lineup point.
                var near = along > -FinalDepthM && along < 10 && off < 3;
                var entry = _grabPoint + _grabAxis * (near ? NearStandoffM : Math.Max(clear, 30));
                var here = Vessel.CoMD;
                var centre = debris.CoMD;
                // Close in and in line, the way out is straight back along the axis: no going round the debris.
                var goal = near || SegmentClear(here, entry, centre, clear) ? entry : AroundStep(here, entry, centre, clear);
                var to = goal - here;
                var d = to.magnitude;
                var want = Math.Min(MoveMs, Math.Min(Math.Sqrt(2 * 0.5 * RcsAccel(Vessel) * d), d / 10));
                _wantVel = d > 0.05 ? to / d * want : Vector3d.zero;
                Status = "sweeping: lining the klaw up with " + debris.vesselName + ", " + d.ToString("0") + " m to go" + (aligned ? "" : " (turning: " + _attitude.ErrorDeg.ToString("0") + "° off)");
            }

            // ---------------- Klaw on ----------------

            /// <summary>The debris part the klaw holds (KSP notes its flight id), or null when it holds nothing.</summary>
            private Part Partner()
            {
                if (_klaw == null || _klaw.dockedPartUId == 0) return null;
                return _klaw.part.vessel.parts.FirstOrDefault(p => p.flightID == _klaw.dockedPartUId);
            }

            /// <summary>The debris's parts in the joined vessel: the branch hanging off the klaw's joint (as a docked craft's parts hang off its port).</summary>
            private List<Part> DebrisParts()
            {
                var partner = _partner ?? Partner();
                var list = new List<Part>();
                if (partner == null) return list;
                void Branch(Part p, List<Part> into) { into.Add(p); foreach (var c in p.children) Branch(c, into); }
                if (partner.parent == _klaw.part) Branch(partner, list);
                else
                {
                    var mine = new List<Part>();
                    Branch(_klaw.part, mine);
                    var not = new HashSet<Part>(mine);
                    list.AddRange(Vessel.parts.Where(p => !not.Contains(p)));
                }
                return list;
            }

            private void TakeFuel()
            {
                _aim = Vector3d.zero;
                _translating = false;
                if (Time.time - _stageSince < SettleS)
                {
                    Status = "sweeping: klaw on, letting it settle";
                    return;
                }
                _partner = Partner();
                if (_partner == null)
                {
                    // It let go (or never quite took hold): back to closing in.
                    SetStage(SweepFlyer.Closing, "The klaw isn't holding it: closing in again.");
                    return;
                }
                _airAt = float.MaxValue; // set again when the deorbit burn ends
                var debrisParts = DebrisParts();
                var debrisIds = _debrisIds =new HashSet<uint>(debrisParts.Select(p => p.persistentId));
                var ownParts = Vessel.parts.Where(p => !debrisIds.Contains(p.persistentId)).ToList();
                var all = Ships.Tanks(Vessel);
                Dictionary<string, List<Ships.Tank>> Split(bool debris) => all.ToDictionary(kv => kv.Key, kv => kv.Value.Where(t => debrisIds.Contains(t.PartId) == debris).ToList());
                var debrisTanks = Split(true);
                var ownTanks = Split(false);
                Ships.DeltaVLeft(ownParts, out var ownEngine);
                Ships.DeltaVLeft(debrisParts, out var debrisEngine);
                if (ownEngine == null)
                {
                    GiveUp("it has no engine with fuel of its own");
                    return;
                }
                var now = Planetarium.GetUniversalTime();
                var o = Vessel.orbit;
                var dv = -Math.Min(0, SweepFlyer.DvToPeriapsis(o.getRelativePositionAtUT(now), o.getOrbitalVelocityAtUT(now), o.referenceBody,
                    o.referenceBody.Radius + _route.SweepDeorbitPeM, now));
                _debrisBurns = SweepFlyer.DebrisCanDeorbit(debrisEngine, debrisTanks, Ships.Mass(Vessel), dv * 1.15, out var keep);
                // Its engine only if it blows clear of the craft: never with the klaw on (or beside) its nozzle end.
                var aimedAtUs = false;
                if (_debrisBurns && debrisEngine != null)
                {
                    var theirs = debrisParts.Where(p => p.partInfo != null && p.partInfo.title == debrisEngine.Part).SelectMany(p => p.FindModulesImplementing<ModuleEngines>()).ToList();
                    aimedAtUs = !BlowsClear(theirs);
                    if (aimedAtUs) _debrisBurns = false;
                }
                if (!_debrisBurns) keep = new Dictionary<string, double>();
                var took = SweepFlyer.MoveFuel(debrisTanks, ownTanks, SweepFlyer.Takes(ownEngine, ownTanks), keep);

                // The engine that makes the deorbit: the debris's own, or the craft's; the other kind shut down.
                foreach (var p in Vessel.parts)
                foreach (var e in p.FindModulesImplementing<ModuleEngines>())
                {
                    var isDebris = debrisIds.Contains(p.persistentId);
                    var wanted = isDebris == _debrisBurns && p.partInfo != null && p.partInfo.title == (_debrisBurns ? debrisEngine.Part : ownEngine.Part) &&
                                 Ships.RunningEngines(p).Contains(e);
                    if (wanted && !e.EngineIgnited) e.Activate();
                    else if (!wanted && e.EngineIgnited) e.Shutdown();
                }
                _sweepLimited = false;
                SetStage(SweepFlyer.Deorbiting, "Klaw on: took " + (took.Length > 0 ? took : "nothing (no fuel it burns, or its tanks are full)") + "; deorbiting with " +
                                                (_debrisBurns ? _route.TargetName + "'s own " + debrisEngine.Part : ownEngine.Part) + ", about " + dv.ToString("0") + " m/s, gently." +
                                                (aimedAtUs ? " (Its own " + debrisEngine.Part + " points at the klaw, so it stays off.)" : ""));
            }

            // ---------------- The burns ----------------

            /// <summary>
            /// The deorbit burn, retrograde with the debris on, gently (thrust limited to <see cref="SweepAccel"/>, so the klaw
            /// holds steady) until its periapsis is down at the sweep's height; or the climb back after letting go, at full
            /// thrust along the horizon (the periapsis follows r·v_horizontal, and the path already tilts down) until the
            /// craft's periapsis is back up. It burns only when pointed.
            /// </summary>
            private void SweepBurn(bool down)
            {
                var v = Vessel.obt_velocity;
                var up = (Vessel.CoMD - Vessel.mainBody.position).normalized;
                _aim = down ? -v.normalized : (v - up * Vector3d.Dot(v, up)).normalized;
                _translating = false;
                var pe = Vessel.orbit.PeA;
                var climbPe = SweepFlyer.ClimbRadius(_route, Vessel.mainBody, Vessel.orbit.radius) - Vessel.mainBody.Radius;
                var done = down ? pe <= _route.SweepDeorbitPeM : pe >= climbPe;
                if (done)
                {
                    _throttle = 0;
                    RestoreLimiters();
                    _sweepLimited = false;
                    if (down)
                    {
                        // Its engines off before it goes: once let go, its throttle is its own.
                        foreach (var p in DebrisParts())
                        foreach (var e in p.FindModulesImplementing<ModuleEngines>())
                            if (e.EngineIgnited) e.Shutdown();
                        var topped = _debrisBurns ? TopUp() : "";
                        _airAt = Time.time + (float)SecondsToAir();
                        SetStage(SweepFlyer.Releasing, "Deorbit burn done: periapsis " + (pe / 1000).ToString("0.0") + " km" +
                                                       (topped.Length > 0 ? "; topped up with what " + _route.TargetName + " had left, " + topped : "") + ". Letting go.");
                    }
                    else
                    {
                        TrafficScenario.Note(_route, "Climbed back: periapsis " + (pe / 1000).ToString("0.0") + " km, apoapsis " + (Vessel.orbit.ApA / 1000).ToString("0.0") + " km. Swept.", true);
                        ScreenMessages.PostScreenMessage(_route.VesselName + " has swept " + _route.TargetName, 6f, ScreenMessageStyle.UPPER_CENTER);
                        TrafficScenario.Swept(_route);
                    }
                    return;
                }
                if (down) OneSideBurns();
                if (LitThrust(Vessel, out _) <= 0 && Time.time - _stageSince > 1)
                {
                    if (!down) LightMainEngines();
                    else if (_debrisBurns)
                    {
                        // The debris's engine ran dry: the craft's takes over.
                        _debrisBurns = false;
                        TrafficScenario.Note(_route, "The debris's engine has nothing left: going on with " + Vessel.vesselName + "'s.", true);
                        // Its engines shut down first: the burn is aimed by the lit engines' thrust, and theirs pushes the
                        // other way (the debris faces away from the craft), so left on they'd cancel the craft's in the aim.
                        var theirs = DebrisParts();
                        foreach (var p in theirs)
                        foreach (var e in p.FindModulesImplementing<ModuleEngines>())
                            if (e.EngineIgnited) e.Shutdown();
                        var mine = new HashSet<Part>(Vessel.parts.Except(theirs));
                        foreach (var p in mine)
                        foreach (var e in Ships.RunningEngines(p))
                            if (!e.EngineIgnited) e.Activate();
                    }
                    if (Time.time - _stageSince > 10 && LitThrust(Vessel, out _) <= 0)
                    {
                        GiveUp(down ? "no engine left to make the deorbit burn" : "no fuel left to climb back");
                        return;
                    }
                }
                var mass = Math.Max(1e-3, Ships.Mass(Vessel));
                var full = LitThrust(Vessel, out _, fullLimiter: true) / mass;
                if (!_sweepLimited && full > 0)
                {
                    SetLimiters(down ? (float)Math.Max(1, Math.Min(100, 100 * SweepAccel / full)) : 100f);
                    _sweepLimited = true;
                }
                _throttle = _attitude.ErrorDeg < FireWithinDeg ? 1f : 0f;
                Status = (down ? "sweeping: deorbit burn, periapsis " : "sweeping: climbing back, periapsis ") + (pe / 1000).ToString("0.0") + " km (" +
                         ((down ? _route.SweepDeorbitPeM : climbPe) / 1000).ToString("0") + " wanted)" +
                         (_throttle > 0 ? "" : ", turning: " + _attitude.ErrorDeg.ToString("0") + "° off");
                if (TimeWarp.CurrentRateIndex > 0 && TimeWarp.WarpMode == TimeWarp.Modes.LOW) TimeWarp.SetRate(0, true);
            }

            /// <summary>
            /// With the debris on, only one craft's engines may burn: the debris faces away from the craft, so the two push
            /// against each other (and the debris's would blow onto the craft). Any engine on the other side that's been lit
            /// (staging, an action group) is shut down at once.
            /// </summary>
            private void OneSideBurns()
            {
                if (_debrisIds == null) return;
                foreach (var p in Vessel.parts)
                {
                    if (_debrisIds.Contains(p.persistentId) == _debrisBurns) continue; // the side that's meant to burn
                    foreach (var e in p.FindModulesImplementing<ModuleEngines>())
                        if (e.EngineIgnited) e.Shutdown();
                }
            }

            /// <summary>
            /// After a deorbit with the debris's own engine: what's left in its tanks (the margin kept for the burn) comes
            /// across, as much of what the craft burns as its tanks have room for. Instant, as at the grab. Returns
            /// "12 LiquidFuel, 15 Oxidizer", or "" when nothing came.
            /// </summary>
            private string TopUp()
            {
                if (_debrisIds == null) return "";
                var all = Ships.Tanks(Vessel);
                Dictionary<string, List<Ships.Tank>> Split(bool debris) => all.ToDictionary(kv => kv.Key, kv => kv.Value.Where(t => _debrisIds.Contains(t.PartId) == debris).ToList());
                var ownParts = Vessel.parts.Where(p => !_debrisIds.Contains(p.persistentId)).ToList();
                Ships.DeltaVLeft(ownParts, out var ownEngine);
                return ownEngine == null ? "" : SweepFlyer.MoveFuel(Split(true), Split(false), SweepFlyer.Takes(ownEngine, Split(false)), new Dictionary<string, double>());
            }

            /// <summary>
            /// Seconds until the craft dips into the air on its orbit now, looked for over the next 20 minutes (in 5 s
            /// steps); that long when it doesn't, or the body has none.
            /// </summary>
            private double SecondsToAir()
            {
                var body = Vessel.mainBody;
                const double look = 1200;
                if (!body.atmosphere) return look;
                var now = Planetarium.GetUniversalTime();
                var o = Vessel.orbit;
                for (double t = 0; t <= look; t += 5)
                    if (o.getRelativePositionAtUT(now + t).magnitude - body.Radius < body.atmosphereDepth) return t;
                return look;
            }

            /// <summary>When (Time.time) the pair, then the craft, reaches the air after the deorbit: the turn and the drift clear fit before it.</summary>
            private float _airAt = float.MaxValue;

            /// <summary>Time kept back for the climb itself before the air (real s, at 1× time).</summary>
            private const float ClimbReserveS = 60f;

            /// <summary>How long a step may still take: <paramref name="most"/>, cut short to leave the climb its time before the air.</summary>
            private float Budget(float most) => Math.Max(5f, Math.Min(most, _airAt - ClimbReserveS - _stageSince));

            // ---------------- Letting go ----------------

            /// <summary>
            /// Letting go. First the joined pair turns so the debris trails behind, on the far side from the climb back (the klaw
            /// facing back along the horizon). Then the climb burns away from it, never into it. After a deorbit with the
            /// debris's own engine the craft faces prograde with the debris ahead, so this is a half turn. Then the klaw
            /// opens. If the turn takes too long (little torque for the pair), it lets go anyway, and the drift clear
            /// moves it out of the way sideways before any burn.
            /// </summary>
            private void LetGo(double now)
            {
                _throttle = 0;
                _aim = Vector3d.zero;
                var partner = _partner ?? Partner();
                if (partner != null && partner.vessel == _klaw.part.vessel)
                {
                    _klawPoint = -ClimbDirection();
                    if (_releasedAt < 0)
                    {
                        var turned = Time.time - _stageSince > 1f && _attitude.ErrorDeg < TurnedBehindDeg;
                        if (!turned && Time.time - _stageSince < Budget(TurnBehindGiveUpS))
                        {
                            Status = "sweeping: turning so " + _route.TargetName + " trails behind before letting go, " + _attitude.ErrorDeg.ToString("0") + "° to go";
                            return;
                        }
                        if (!turned) TrafficScenario.Note(_route, "Couldn't turn " + _route.TargetName + " fully behind in time: letting go anyway, and moving out of its way before climbing.", false);
                        _klaw.Release();
                        _releasedAt = Time.time;
                    }
                    else if (Time.time - _releasedAt > 10f) GiveUp("the klaw wouldn't let go");
                    else if (Time.time - _releasedAt > 3f && Time.time - _releasedAt < 3.5f) _klaw.Release(); // once more
                    Status = "sweeping: letting go";
                    return;
                }
                _klawPoint = Vector3d.zero;
                // Let go: the debris is a craft of its own again.
                var debris = partner != null ? partner.vessel : null;
                if (debris != null)
                {
                    _route.SweptDebrisId = debris.persistentId;
                    _route.SweptDebrisPeUt = SweepFlyer.PeriapsisUt(debris.orbit, now);
                    _station = debris;
                }
                _partner = null;
                SetStage(SweepFlyer.Clearing, "Let go of " + _route.TargetName + (debris != null ? " (periapsis " + (debris.orbit.PeA / 1000).ToString("0.0") + " km)" : "") + ": drifting clear.");
            }

            /// <summary>
            /// Moving clear of the debris let go, on RCS, before the climb. It goes on only once the climb's path is clear:
            /// the debris behind (the far side from the climb), or far enough to one side of the line the climb burns along.
            /// Until then it backs straight away if the debris is behind, or sideways off that line if it's ahead.
            /// </summary>
            private void DriftClear()
            {
                var debris = Ships.Find(_route.SweptDebrisId);
                var clear = debris == null ? 0 : Ships.Size(debris) + Ships.Size(Vessel) + ClearOfDebrisM;
                var away = debris == null ? Vector3d.zero : Vessel.CoMD - debris.CoMD;
                var climb = ClimbDirection();
                var rel = -away; // to the debris
                var ahead = Vector3d.Dot(rel, climb);
                var side = rel - climb * ahead;
                var pathClear = debris == null || ahead < 0 || side.magnitude > clear;
                var longWait = Time.time - _stageSince > Budget(pathClear ? ClearMaxS : ClearMaxS * 4);
                if (debris == null || pathClear && away.magnitude > clear || longWait)
                {
                    if (!pathClear) TrafficScenario.Note(_route, "Still couldn't get " + _route.TargetName + " off the climb's path: climbing anyway.", false);
                    LightMainEngines();
                    _sweepLimited = false;
                    SetStage(SweepFlyer.Climbing, "Clear of it: climbing back to a periapsis of " + ((SweepFlyer.ClimbRadius(_route, Vessel.mainBody, Vessel.orbit.radius) - Vessel.mainBody.Radius) / 1000).ToString("0.#") + " km.");
                    return;
                }
                if (Time.time - _stageSince < 1f || !HasRcs(Vessel))
                {
                    _translating = false;
                    Status = "sweeping: drifting clear of " + debris.vesselName + ", " + away.magnitude.ToString("0") + " of " + clear.ToString("0") + " m";
                    return;
                }
                _station = debris;
                _translating = true;
                if (pathClear)
                {
                    _wantVel = away.normalized * ClearMs;
                    Status = "sweeping: backing away from " + debris.vesselName + ", " + away.magnitude.ToString("0") + " of " + clear.ToString("0") + " m";
                    return;
                }
                // Ahead of us, on the climb's path: sideways off that line (straight up if it's dead ahead).
                var off = side.magnitude > 0.1 ? -side.normalized : (Vessel.CoMD - Vessel.mainBody.position).normalized;
                _wantVel = off * ClearMs;
                Status = "sweeping: moving out of the climb's way, " + debris.vesselName + " is " + ahead.ToString("0") + " m ahead and " +
                         side.magnitude.ToString("0") + " of " + clear.ToString("0") + " m to the side";
            }

            /// <summary>Which way the climb back burns: along the horizon, the way the craft is going.</summary>
            private Vector3d ClimbDirection()
            {
                var v = Vessel.obt_velocity;
                var up = (Vessel.CoMD - Vessel.mainBody.position).normalized;
                var h = v - up * Vector3d.Dot(v, up);
                return h.sqrMagnitude > 1e-6 ? h.normalized : v.normalized;
            }
        }
    }
}
