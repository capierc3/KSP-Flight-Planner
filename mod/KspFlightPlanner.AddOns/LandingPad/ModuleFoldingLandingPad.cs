using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace KspFlightPlanner.LandingPad
{
    /// <summary>
    /// A landing pad that travels as a crate and unfolds on the ground: a level deck on legs cut to the slope, a ramp, and
    /// markings painted for where it is (its number, north, the base's name). Unfolded it's frozen to the ground the way
    /// KSP's own ground anchor is. The deck, legs and ramp are built here, not in the model. docs/LANDING-PAD.md.
    /// </summary>
    public sealed class ModuleFoldingLandingPad : PartModule, IPartMassModifier
    {
        private const string PartPrefix = "fpLandingPad";
        private const float CrateHalfHeight = 0.4f, BaseRange = 200f, UnfoldSeconds = 7f;
        /// <summary>The deck's middle is the part's origin while it's unfolded.</summary>
        private const float DeckTopY = PadGround.Thickness / 2;
        private const int TerrainMask = 1 << 15;

        [KSPField(isPersistant = true)] public bool unfolded;
        /// <summary>Where the pad stands: KSP moves and tilts a lone part to suit the ground when it loads, so it's put back.</summary>
        [KSPField(isPersistant = true)] public double padLat, padLon, padAlt;
        [KSPField(isPersistant = true)] public Quaternion padRotation = Quaternion.identity;
        [KSPField(isPersistant = true)] public string legLengths = "";
        [KSPField(isPersistant = true)] public float rampAngle, rampLength;

        /// <summary>The name painted on it: the base's own (kept up to date), or the player's.</summary>
        [KSPField(isPersistant = true)] public bool ownName;
        [KSPField(isPersistant = true)] public string paintedName = "";
        [KSPField(isPersistant = true)] public uint baseId;
        /// <summary>The craft's name as the pad last set it; a name the player gives it since is left alone.</summary>
        [KSPField(isPersistant = true)] public string setVesselName = "";

        [KSPField(isPersistant = true, guiActive = true, guiActiveUnfocused = true, unfocusedRange = 200f, guiName = "Pad number")]
        [UI_FloatRange(minValue = 1, maxValue = 30, stepIncrement = 1, scene = UI_Scene.Flight)]
        public float padNumber;

        [KSPField(isPersistant = true, guiActive = true, guiActiveUnfocused = true, unfocusedRange = 200f, guiName = "Ramp side")]
        [UI_ChooseOption(options = new[] { "Shortest", "North", "East", "South", "West", "None" }, scene = UI_Scene.Flight)]
        public string rampSide = "Shortest";

        [KSPField(guiActive = true, guiActiveUnfocused = true, unfocusedRange = 200f, guiName = "Ground here")]
        public string groundNote = "";

        [KSPField(guiActive = true, guiActiveUnfocused = true, unfocusedRange = 200f, guiName = "On the pad")]
        public string occupant = "Free";

        private Transform _crate;
        private GameObject _pad, _deckGroup, _legGroup, _rampGroup;
        private Material _paint, _lamp;
        private Texture2D _painted, _lampPaint;
        private float _unfoldingFor = -1, _riseFrom, _nextLook;
        private float _holdUntil = -1;
        private bool _tipLogged;
        private string _rampBlock;
        /// <summary>Room kept (m) round the deck and ramp, and above the deck, when it unfolds.</summary>
        private const float EdgeClear = 0.5f, DeckClear = 2f;
        private const float HoldS = 10;
        private string _shown;
        private bool _naming, _fuel;
        private string _typed = "";
        private Rect _window = new Rect(Screen.width / 2 - 160, Screen.height / 2 - 120, 320, 10);

        public float GetModuleMass(float defaultMass, ModifierStagingSituation sit) => unfolded ? 40f : 0f; // held by the ground: no kerbal carries it off
        public ModifierChangeWhen GetModuleMassChangeWhen() => ModifierChangeWhen.CONSTANTLY;

        public override string GetInfo() => "Unfolds into a 16 m round pad\nLegs reach 3 m (about 10° of slope)\nLocks to the ground\nA craft on it can be fuelled from a base within 200 m";

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            _crate = part.FindModelTransform("crate");
            if (!HighLogic.LoadedSceneIsFlight) return;
            GameEvents.onVesselGoOffRails.Add(OffRails);
            Fields[nameof(padNumber)].uiControlFlight.onFieldChanged = (f, o) => { Repaint(); NameCraft(); };
            if (unfolded) BuildPad();
            Menu();
        }

        public void OnDestroy()
        {
            GameEvents.onVesselGoOffRails.Remove(OffRails);
            CloseNaming();
            if (_painted != null) Destroy(_painted);
            if (_lampPaint != null) Destroy(_lampPaint);
            if (_paint != null) Destroy(_paint);
            if (_lamp != null) Destroy(_lamp);
            foreach (var m in _made) Destroy(m);
        }

        private readonly List<UnityEngine.Object> _made = new List<UnityEngine.Object>();

        private void Menu()
        {
            Events[nameof(Unfold)].active = !unfolded;
            Events[nameof(Fold)].active = unfolded;
            Events[nameof(ChooseName)].active = unfolded;
            Fields[nameof(padNumber)].guiActive = Fields[nameof(padNumber)].guiActiveUnfocused = unfolded;
            Fields[nameof(occupant)].guiActive = Fields[nameof(occupant)].guiActiveUnfocused = unfolded;
            Fields[nameof(rampSide)].guiActive = Fields[nameof(rampSide)].guiActiveUnfocused = !unfolded;
            Fields[nameof(groundNote)].guiActive = Fields[nameof(groundNote)].guiActiveUnfocused = !unfolded;
        }

        private static void Say(string text) => ScreenMessages.PostScreenMessage(text, 7f, ScreenMessageStyle.UPPER_CENTER);

        // ---- unfolding and folding ----

        [KSPEvent(guiActive = true, guiActiveUnfocused = true, externalToEVAOnly = false, unfocusedRange = 200f, guiName = "Unfold landing pad")]
        public void Unfold()
        {
            if (unfolded || vessel == null || vessel.packed) return;
            var why = WhyNotReady();
            PadGround g = null;
            Quaternion level = Quaternion.identity;
            if (why == null)
            {
                g = MeasureHere(out level, true);
                why = g.Problem ?? UnderDeck(g, level) ?? ClearRamp(ref g, level);
            }
            if (why != null)
            {
                Say("Can't unfold the pad: " + why);
                return;
            }

            Vector3 up = FlightGlobals.getUpAxis(vessel.mainBody, part.transform.position);
            Debug.Log("[KspFlightPlanner] Landing pad crate: " + Vector3.Angle(part.transform.up, up).ToString("0.00", CultureInfo.InvariantCulture) + "° off level, remembered angle " + part.orgRot.eulerAngles.ToString("0.0"));
            _tipLogged = false;
            var at = (Vector3d)part.transform.position + (Vector3d)up * (g.DeckTop - PadGround.Thickness / 2);
            _riseFrom = -(g.DeckTop - PadGround.Thickness / 2);
            Stand(level, at);
            vessel.mainBody.GetLatLonAlt(at, out padLat, out padLon, out padAlt);
            padRotation = Quaternion.Inverse(vessel.mainBody.bodyTransform.rotation) * level;
            legLengths = string.Join(" ", g.Legs.Select(l => l.ToString("0.###", CultureInfo.InvariantCulture)).ToArray());
            rampAngle = g.RampAngle;
            rampLength = g.RampLength;
            unfolded = true;
            Lock();

            var home = NearestBase();
            baseId = home != null ? home.persistentId : 0;
            if (!ownName) paintedName = home != null ? NameOf(home) : "";
            padNumber = NextNumber();
            BuildPad();
            _unfoldingFor = 0;
            Pose(0);
            Pads.Changed();
            NameCraft();
            Menu();
            if (rampLength <= 0 && rampSide != "None") Say("Pad unfolding with no ramp: " + (_rampBlock != null ? _rampBlock + " is in its way." : "the ground falls away too far for one there."));
            Debug.Log("[KspFlightPlanner] Landing pad unfolded: slope " + g.SlopeDeg.ToString("0.0") + "°, legs " + legLengths + " m, ramp " + rampLength.ToString("0.0") + " m, at " + padLat.ToString("0.00000") + ", " + padLon.ToString("0.00000"));
        }

        [KSPEvent(guiActive = true, guiActiveUnfocused = true, externalToEVAOnly = false, unfocusedRange = 200f, guiName = "Fold landing pad")]
        public void Fold()
        {
            if (!unfolded || vessel == null || vessel.packed || _unfoldingFor >= 0) return;
            var why = vessel.parts.Count > 1 ? "something is attached to it." : InTheWay();
            if (why != null)
            {
                Say("Can't fold the pad: " + why);
                return;
            }
            Vector3 up = FlightGlobals.getUpAxis(vessel.mainBody, part.transform.position);
            var ground = GroundUnder(part.transform.position, up);
            if (_pad != null) DestroyImmediate(_pad);
            _pad = null;
            if (_crate != null) _crate.gameObject.SetActive(true);
            unfolded = false;
            Pads.Changed();
            CloseNaming();
            part.PermanentGroundContact = false;
            vessel.ResetRBAnchor();
            if (part.rb != null)
            {
                part.rb.constraints = RigidbodyConstraints.None;
                part.rb.isKinematic = false;
            }
            vessel.SetPosition((Vector3d)part.transform.position + (Vector3d)up * (float.IsNaN(ground) ? 0 : ground + CrateHalfHeight + 0.05f));
            Menu();
        }

        private string WhyNotReady()
        {
            if (vessel.parts.Count > 1) return "it's still attached to the ship. Take it off first.";
            if (!vessel.Landed || vessel.srfSpeed > 0.3) return "it has to be resting on the ground.";
            return InTheWay();
        }

        /// <summary>A craft or kerbal within the pad's reach; null when it's clear.</summary>
        private string InTheWay()
        {
            Vector3 up = FlightGlobals.getUpAxis(vessel.mainBody, part.transform.position);
            foreach (var v in FlightGlobals.VesselsLoaded)
            {
                if (v == vessel) continue;
                foreach (var p in v.parts)
                {
                    var d = p.transform.position - part.transform.position;
                    var h = Vector3.Dot(d, up);
                    if (Mathf.Abs(h) < 15 && (d - up * h).magnitude < PadGround.Radius + 1) return NameOf(v) + " is in the way. Keep " + (PadGround.Radius + 1).ToString("0") + " m clear around it.";
                }
            }
            return null;
        }

        /// <summary>The ground's height (m) from a point, along up; NaN where there's none.</summary>
        private static float GroundUnder(Vector3 point, Vector3 up) =>
            Physics.Raycast(point + up * 40, -up, out var hit, 100, TerrainMask, QueryTriggerInteraction.Ignore) ? 40 - hit.distance : float.NaN;

        /// <summary>What's where the deck will open and rise, by the real shape of its parts; null when it's clear.</summary>
        private string UnderDeck(PadGround g, Quaternion level)
        {
            const int strips = 12; // the round deck as crossed strips
            const float reach = PadGround.Radius + EdgeClear;
            var bottom = g.DeckBottom - g.Legs.Max();
            var half = new Vector3(reach * Mathf.Sin(Mathf.PI / strips / 2), (g.DeckTop + DeckClear - bottom) / 2, reach);
            for (var i = 0; i < strips; i++)
            {
                var name = InBox(level * Vector3.up * (bottom + half.y), half, level * Quaternion.AngleAxis(180f * i / strips, Vector3.up));
                if (name != null) return name + " is in the way. Keep it " + EdgeClear.ToString("0.0", CultureInfo.InvariantCulture) + " m clear of the pad's edge (" + reach.ToString("0.0", CultureInfo.InvariantCulture) + " m from the crate).";
            }
            return null;
        }

        /// <summary>Moves the ramp to the shortest side with nothing in its way; none left is no ramp. A side the player picked is refused instead.</summary>
        private string ClearRamp(ref PadGround g, Quaternion level)
        {
            _rampBlock = null;
            var up = level * Vector3.up;
            var left = RampAngles(NorthIn(level, up)).ToList();
            while (g.RampLength > 0)
            {
                var turn = level * Quaternion.AngleAxis(g.RampAngle * Mathf.Rad2Deg, Vector3.up);
                float bottom = g.DeckTop - PadGround.RampFall(g.RampLength), from = PadGround.Radius, to = PadGround.Radius + g.RampLength + EdgeClear;
                var half = new Vector3(PadGround.RampHalfWidth + EdgeClear, (g.DeckTop + DeckClear - bottom) / 2, (to - from) / 2);
                var name = InBox(up * (bottom + half.y) + turn * Vector3.forward * ((from + to) / 2), half, turn);
                if (name == null) return null;
                _rampBlock = _rampBlock ?? name;
                if (rampSide != "Shortest") return name + " is where the ramp would go. Move it, or pick another ramp side.";
                var angle = g.RampAngle;
                left.RemoveAll(a => Mathf.Abs(a - angle) < 0.001f);
                g = MeasureHere(out _, left);
            }
            return null;
        }

        /// <summary>The first craft or kerbal with a part in a box (its middle from the crate's); null when there's none.</summary>
        private string InBox(Vector3 middle, Vector3 half, Quaternion turn)
        {
            foreach (var c in Physics.OverlapBox(part.transform.position + middle, half, turn, ~TerrainMask, QueryTriggerInteraction.Ignore))
            {
                var p = c.GetComponentInParent<Part>();
                if (p == null || p.vessel == null || p.vessel == vessel) continue;
                return p.vessel.isEVA || p.partInfo == null ? NameOf(p.vessel) : NameOf(p.vessel) + "'s " + p.partInfo.title;
            }
            return null;
        }

        private PadGround MeasureHere(out Quaternion level, bool withRamp)
        {
            var g = MeasureHere(out level, new float[0]);
            if (withRamp && g.Problem == null) g = MeasureHere(out level, RampAngles(NorthIn(level, level * Vector3.up)));
            return g;
        }

        private PadGround MeasureHere(out Quaternion level, IEnumerable<float> ramps)
        {
            Vector3 at = part.transform.position, up = FlightGlobals.getUpAxis(vessel.mainBody, at);
            var ahead = Vector3.ProjectOnPlane(part.transform.forward, up);
            if (ahead.magnitude < 0.1f) ahead = Vector3.ProjectOnPlane(part.transform.up, up); // lying on its side
            level = Quaternion.LookRotation(ahead, up);
            Vector3 right = level * Vector3.right, front = level * Vector3.forward;
            return PadGround.Measure((x, z) => GroundUnder(at + right * x + front * z, up), ramps);
        }

        private IEnumerable<float> RampAngles(float north)
        {
            var side = Array.IndexOf(new[] { "North", "East", "South", "West" }, rampSide);
            if (side >= 0) return new[] { north + side * Mathf.PI / 2 };
            return rampSide == "None" ? new float[0] : Enumerable.Range(0, 16).Select(i => north + i * Mathf.PI / 8);
        }

        /// <summary>North's bearing in the pad's own frame (rad clockwise from its +Z).</summary>
        private float NorthIn(Quaternion level, Vector3 up)
        {
            var n = Quaternion.Inverse(level) * Vector3.ProjectOnPlane(vessel.mainBody.bodyTransform.up, up);
            return Mathf.Atan2(n.x, n.z);
        }

        // ---- staying put ----

        private void OffRails(Vessel v)
        {
            if (v != vessel || !unfolded) return;
            // KSP has just moved the pad to suit the ground under its middle, and tilted it to the slope. Back to where it stands.
            Stand(vessel.mainBody.bodyTransform.rotation * padRotation, vessel.mainBody.GetWorldSurfacePosition(padLat, padLon, padAlt));
            Lock();
            if (_pad != null) LogStance();
        }

        /// <summary>
        /// Puts the pad there and at that angle, its physics body included. Vessel.SetRotation alone left a pad 3.3° off
        /// (2026-12-24): it goes through the angle KSP remembers for the part in its ship, and the body can keep its own.
        /// </summary>
        private void Stand(Quaternion rotation, Vector3d at)
        {
            part.orgRot = Quaternion.identity;
            part.orgPos = Vector3.zero;
            vessel.SetRotation(rotation);
            vessel.SetPosition(at);
            part.transform.rotation = rotation;
            if (part.rb != null)
            {
                part.rb.position = part.transform.position;
                part.rb.rotation = rotation;
            }
            Physics.SyncTransforms();
            _holdUntil = Time.time + HoldS;
        }

        /// <summary>
        /// A crate put down partly in the ground (easily done by hand in EVA construction) is lifted onto it. KSP destroys a
        /// loose craft whose middle is below the ground ("crashed through terrain"), a moment after it's let go.
        /// </summary>
        private void LiftOut()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null || vessel.packed || vessel.mainBody == null || vessel.parts.Count > 1 || vessel.Landed) return;
            var up = (Vector3)FlightGlobals.getUpAxis(vessel.mainBody, part.transform.position);
            var ground = GroundUnder(part.transform.position, up);
            if (float.IsNaN(ground) || ground < 0.05f - CrateHalfHeight) return;
            vessel.SetPosition((Vector3d)part.transform.position + (Vector3d)up * (ground + CrateHalfHeight + 0.1f));
            if (part.rb != null && !part.rb.isKinematic) part.rb.velocity = part.rb.angularVelocity = Vector3.zero;
            Debug.Log("[KspFlightPlanner] Landing pad crate was in the ground, lifted " + (ground + CrateHalfHeight + 0.1f).ToString("0.00", CultureInfo.InvariantCulture) + " m.");
        }

        /// <summary>
        /// The deck, legs and ramp stay where the pad was unfolded, whatever the part under them does: something in KSP turns
        /// the part a few degrees toward the slope, frozen or not (2.5° on a 5.2° slope, 2026-12-24).
        /// </summary>
        private void Pin()
        {
            if (vessel == null || vessel.mainBody == null) return;
            if (!vessel.packed && part.rb != null && !part.rb.isKinematic) part.rb.isKinematic = true; // KSP lets it go when it comes off rails
            if (_pad == null) return;
            var rotation = vessel.mainBody.bodyTransform.rotation * padRotation;
            var at = (Vector3)vessel.mainBody.GetWorldSurfacePosition(padLat, padLon, padAlt);
            var t = _pad.transform;
            if (Quaternion.Angle(t.rotation, rotation) < 0.03f && (t.position - at).sqrMagnitude < 0.0001f) return;
            t.position = at;
            t.rotation = rotation;
        }

        /// <summary>After KSP has moved things this frame, so it isn't drawn tipped either.</summary>
        public void LateUpdate()
        {
            if (HighLogic.LoadedSceneIsFlight && unfolded) Pin();
        }

        /// <summary>For a while after it's been stood somewhere, anything that tips the pad is undone (and logged, once each time).</summary>
        public void FixedUpdate()
        {
            if (!unfolded) LiftOut();
            else Pin();
            if (!unfolded || Time.time > _holdUntil || vessel == null || vessel.packed || vessel.mainBody == null) return;
            var want = vessel.mainBody.bodyTransform.rotation * padRotation;
            var off = Quaternion.Angle(want, part.transform.rotation);
            if (off < 0.05f) return;
            if (!_tipLogged)
                Debug.Log("[KspFlightPlanner] Landing pad was tipped " + off.ToString("0.00", CultureInfo.InvariantCulture) + "°, put back: body " + (part.rb == null ? "none" : part.rb.constraints + (part.rb.isKinematic ? " kinematic" : "") + ", " + Quaternion.Angle(want, part.rb.rotation).ToString("0.00", CultureInfo.InvariantCulture) + "° off")
                    + ", remembered angle " + part.orgRot.eulerAngles.ToString("0.0"));
            _tipLogged = true;
            var until = _holdUntil;
            Stand(want, vessel.mainBody.GetWorldSurfacePosition(padLat, padLon, padAlt));
            Lock();
            _holdUntil = until; // not for ever, if something won't have it
        }

        /// <summary>As ModuleGroundPart (KSP's ground anchor) does it.</summary>
        private void Lock()
        {
            part.PermanentGroundContact = true;
            part.crashTolerance = 500;
            part.maxTemp = part.skinMaxTemp = 4000; // engines point straight at it
            vessel.Landed = true;
            vessel.ResetRBAnchor(); // KSP pins resting craft to the spot with a joint: not to the old one
            if (part.rb == null) return;
            if (!part.rb.isKinematic)
            {
                part.rb.velocity = Vector3.zero;
                part.rb.angularVelocity = Vector3.zero;
            }
            part.rb.constraints = RigidbodyConstraints.FreezeAll;
            if (!vessel.packed) part.rb.isKinematic = true; // no force or joint moves it at all
        }

        // ---- shapes ----

        private GameObject Shape(string name, Transform under, PadShape shape, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(under, false);
            var mesh = shape.ToMesh(name);
            _made.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        private static void Solid(GameObject go, PadShape shape)
        {
            var c = go.AddComponent<MeshCollider>();
            c.convex = true;
            c.sharedMesh = shape.ToMesh("solid");
        }

        private static GameObject Group(string name, Transform under, Vector3 at)
        {
            var go = new GameObject(name);
            go.transform.SetParent(under, false);
            go.transform.localPosition = at;
            return go;
        }

        private void BuildPad()
        {
            if (_pad != null) DestroyImmediate(_pad);
            var model = part.FindModelTransform("model") ?? part.transform;
            _pad = Group("pad", model, Vector3.zero);
            const float r = PadGround.Radius, bottom = -PadGround.Thickness / 2;
            var steel = PadArt.Steel;
            if (_paint == null) _paint = new Material(Shader.Find("KSP/Diffuse"));
            if (_lamp == null)
            {
                _lampPaint = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                _lamp = new Material(Shader.Find("KSP/Unlit")) { mainTexture = _lampPaint };
            }

            _deckGroup = Group("deck", _pad.transform, Vector3.zero);
            Shape("top", _deckGroup.transform, new PadShape().Disc(Vector3.up * DeckTopY, r, true, 72, NorthIn(part.transform.rotation, FlightGlobals.getUpAxis(vessel.mainBody, part.transform.position))), _paint);
            Shape("under", _deckGroup.transform, new PadShape().Tube(Vector3.zero, r, bottom, DeckTopY, 72).Disc(Vector3.up * bottom, r, false, 72), steel);
            var lamps = new PadShape();
            for (var i = 0; i < 12; i++)
            {
                var a = (i + 0.5f) * Mathf.PI / 6;
                lamps.Drum(new Vector3(Mathf.Sin(a) * (r - 0.2f), DeckTopY, Mathf.Cos(a) * (r - 0.2f)), 0.13f, 0, 0.04f, 12);
            }
            Shape("lamps", _deckGroup.transform, lamps, _lamp);

            _legGroup = Group("legs", _pad.transform, Vector3.up * bottom);
            var legs = new PadShape();
            var lengths = Lengths();
            for (var i = 0; i < PadGround.LegCount; i++)
            {
                var a = PadGround.LegAngle(i);
                var c = new Vector3(Mathf.Sin(a) * PadGround.LegRadius, 0, Mathf.Cos(a) * PadGround.LegRadius);
                var length = lengths[i];
                legs.Drum(c, 0.26f, -length * 0.55f, 0, 16);
                legs.Drum(c, 0.17f, -length, 0, 16);
                legs.Drum(c, 0.55f, -length - 0.1f, -length + 0.08f, 20);
            }
            Shape("legs", _legGroup.transform, legs, steel);

            _rampGroup = null;
            if (rampLength > 0)
            {
                _rampGroup = Group("ramp", _pad.transform, Vector3.up * DeckTopY);
                _rampGroup.transform.localRotation = Quaternion.AngleAxis(rampAngle * Mathf.Rad2Deg, Vector3.up);
                Shape("ramp", _rampGroup.transform, PadShape.Ramp(rampLength), PadArt.Ramp);
            }

            if (_crate != null) _crate.gameObject.SetActive(false);
            _shown = null;
            _painted = _painted ?? new Texture2D(PadArt.Size, PadArt.Size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, anisoLevel = 8 };
            Repaint();
            Light();
            if (_unfoldingFor < 0) MakeSolid();
            part.RefreshHighlighter();
        }

        /// <summary>For the log: how the unfolded pad really stands against the solid ground, to tell a tilt from ground that's only drawn differently.</summary>
        private void LogStance()
        {
            Pin();
            Vector3 up = FlightGlobals.getUpAxis(vessel.mainBody, _pad.transform.position);
            var lengths = Lengths();
            var gaps = new string[PadGround.LegCount];
            for (var i = 0; i < gaps.Length; i++)
            {
                var a = PadGround.LegAngle(i);
                var foot = _pad.transform.TransformPoint(new Vector3(Mathf.Sin(a) * PadGround.LegRadius, -PadGround.Thickness / 2 - lengths[i], Mathf.Cos(a) * PadGround.LegRadius));
                gaps[i] = (-GroundUnder(foot, up)).ToString("0.00", CultureInfo.InvariantCulture);
            }
            var run = PadGround.Radius + rampLength;
            var toe = _pad.transform.TransformPoint(new Vector3(Mathf.Sin(rampAngle) * run, DeckTopY - PadGround.RampFall(rampLength), Mathf.Cos(rampAngle) * run));
            Debug.Log("[KspFlightPlanner] Landing pad stands " + Vector3.Angle(_pad.transform.up, up).ToString("0.00", CultureInfo.InvariantCulture) + "° off level (the part under it " + Vector3.Angle(part.transform.up, up).ToString("0.00", CultureInfo.InvariantCulture) + "°); feet above the solid ground by "
                + string.Join(" ", gaps) + " m" + (rampLength > 0 ? ", ramp's end by " + (-GroundUnder(toe, up)).ToString("0.00", CultureInfo.InvariantCulture) + " m" : ""));
        }

        private float[] Lengths()
        {
            var o = new float[PadGround.LegCount];
            var v = (legLengths ?? "").Split(' ');
            for (var i = 0; i < o.Length; i++)
                o[i] = i < v.Length && float.TryParse(v[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var l) ? l : 1;
            return o;
        }

        /// <summary>The deck and ramp take weight once they've finished moving. (Convex colliders hold at most 255 faces: 40 sides.)</summary>
        private void MakeSolid()
        {
            Solid(Group("deckSolid", _deckGroup.transform, Vector3.zero), new PadShape().Drum(Vector3.zero, PadGround.Radius, -PadGround.Thickness / 2, DeckTopY, 40));
            if (_rampGroup != null) Solid(Group("rampSolid", _rampGroup.transform, Vector3.zero), PadShape.Ramp(rampLength));
        }

        /// <summary>The unfolding, 0 to 1: the deck opens out while it rises, the legs reach down, then the ramp drops.</summary>
        private void Pose(float t)
        {
            float open = Mathf.SmoothStep(0, 1, t / 0.45f), rise = Mathf.SmoothStep(0, 1, (t - 0.15f) / 0.45f), legs = Mathf.SmoothStep(0, 1, (t - 0.2f) / 0.45f), ramp = Mathf.SmoothStep(0, 1, (t - 0.7f) / 0.3f);
            var y = Mathf.Lerp(_riseFrom + 0.3f, 0, rise);
            _deckGroup.transform.localScale = new Vector3(Mathf.Lerp(0.15f, 1, open), 1, Mathf.Lerp(0.15f, 1, open));
            _deckGroup.transform.localPosition = Vector3.up * y;
            _legGroup.transform.localScale = new Vector3(Mathf.Lerp(0.15f, 1, open), Mathf.Max(0.02f, legs), Mathf.Lerp(0.15f, 1, open));
            _legGroup.transform.localPosition = Vector3.up * (y - PadGround.Thickness / 2);
            if (_rampGroup == null) return;
            _rampGroup.SetActive(ramp > 0.01f);
            _rampGroup.transform.localScale = new Vector3(1, Mathf.Max(0.01f, ramp), Mathf.Lerp(PadGround.RampStart / (PadGround.Radius + rampLength), 1, ramp));
        }

        // ---- paint and lights ----

        private void Repaint()
        {
            if (_pad == null || _painted == null) return;
            var now = padNumber.ToString("0") + "|" + paintedName + "|" + _fuel;
            if (now == _shown) return;
            _shown = now;
            try
            {
                _painted.SetPixels32(PadArt.Painter.Paint(paintedName, Mathf.RoundToInt(padNumber), _fuel));
                _painted.Apply(true, false);
                _paint.mainTexture = _painted;
            }
            catch (Exception e)
            {
                Debug.LogError("[KspFlightPlanner] Landing pad paint: " + e);
                _paint.mainTexture = PadArt.Steel.mainTexture;
            }
        }

        private void Light()
        {
            Vessel on = null;
            foreach (var v in FlightGlobals.VesselsLoaded)
            {
                if (v == vessel || v.isEVA || !v.LandedOrSplashed || v.vesselType == VesselType.Flag) continue;
                var d = _pad.transform.InverseTransformPoint(v.CoM);
                if (d.y > 0 && d.y < 80 && d.x * d.x + d.z * d.z < PadGround.Radius * PadGround.Radius) on = v;
            }
            occupant = on == null ? "Free" : NameOf(on);
            // The picture is recoloured, not swapped: the lamps can end up with a copy of the material (they stayed green under a
            // landed craft, 2026-12-24), and a copy still shows the same picture.
            var colour = on == null ? PadArt.Green : PadArt.Red;
            if (_lampPaint == null || _lampPaint.GetPixels32()[0].Equals(colour)) return;
            _lampPaint.SetPixels32(new[] { colour, colour, colour, colour });
            _lampPaint.Apply();
        }

        // ---- names ----

        private static string NameOf(Vessel v) => KSP.Localization.Localizer.Format(v.vesselName);

        private static bool IsPad(Vessel v) =>
            v.loaded ? v.parts.Any(p => p.partInfo != null && p.partInfo.name.StartsWith(PartPrefix, StringComparison.Ordinal))
                : v.protoVessel != null && v.protoVessel.protoPartSnapshots.Any(p => p.partName.StartsWith(PartPrefix, StringComparison.Ordinal));

        /// <summary>The landed bases within reach, nearest first.</summary>
        private List<Vessel> Bases() =>
            FlightGlobals.Vessels.Where(v => v != null && v != vessel && v.mainBody == vessel.mainBody && v.vesselType == VesselType.Base && v.LandedOrSplashed && Away(v) <= BaseRange && !IsPad(v))
                .OrderBy(Away).ToList();

        private double Away(Vessel v) => (v.GetWorldPos3D() - vessel.GetWorldPos3D()).magnitude;

        private Vessel NearestBase() => Bases().FirstOrDefault();

        /// <summary>The lowest number no other pad within reach has.</summary>
        private int NextNumber()
        {
            var taken = new HashSet<int>();
            foreach (var v in FlightGlobals.Vessels.Where(v => v != null && v != vessel && v.mainBody == vessel.mainBody && v.LandedOrSplashed && Away(v) <= 2 * BaseRange && IsPad(v)))
                if (v.loaded)
                    foreach (var pad in v.FindPartModulesImplementing<ModuleFoldingLandingPad>().Where(p => p.unfolded)) taken.Add(Mathf.RoundToInt(pad.padNumber));
                else
                    foreach (var m in v.protoVessel.protoPartSnapshots.SelectMany(p => p.modules).Where(m => m.moduleName == nameof(ModuleFoldingLandingPad)))
                        if (m.moduleValues.GetValue(nameof(unfolded)) == "True" && float.TryParse(m.moduleValues.GetValue(nameof(padNumber)), NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                            taken.Add(Mathf.RoundToInt(n));
            var number = 1;
            while (taken.Contains(number) && number < 30) number++;
            return number;
        }

        /// <summary>The craft takes the pad's name ("Min Base Pad 1"), unless the player has given it one of their own.</summary>
        private void NameCraft()
        {
            if (!unfolded || vessel.parts.Count > 1 || !string.IsNullOrEmpty(setVesselName) && vessel.vesselName != setVesselName) return;
            var from = vessel.vesselName;
            setVesselName = ((string.IsNullOrEmpty(paintedName) ? "Landing" : paintedName) + " Pad " + padNumber.ToString("0")).Trim();
            vessel.vesselType = VesselType.Base; // debris can be cleared away by KSP
            if (from == setVesselName) return;
            vessel.vesselName = setVesselName;
            GameEvents.onVesselRename.Fire(new GameEvents.HostedFromToAction<Vessel, string>(vessel, from, setVesselName));
        }

        [KSPEvent(guiActive = true, guiActiveUnfocused = true, externalToEVAOnly = false, unfocusedRange = 200f, guiName = "Name on the pad...")]
        public void ChooseName()
        {
            _typed = paintedName;
            _window.height = 10;
            _naming = true;
        }

        private string LockId => "FlightPlannerPad" + part.persistentId;

        private void CloseNaming()
        {
            if (!_naming) return;
            _naming = false;
            InputLockManager.RemoveControlLock(LockId);
        }

        private void SetName(string name, Vessel home)
        {
            ownName = home == null;
            baseId = home != null ? home.persistentId : 0;
            paintedName = name.Trim().Replace("{", "").Replace("}", "").Replace("//", "/");
            Repaint();
            NameCraft();
            Pads.Changed();
            CloseNaming();
        }

        public void OnGUI()
        {
            if (!_naming) return;
            GUI.skin = HighLogic.Skin;
            _window = GUILayout.Window(GetInstanceID(), _window, NameWindow, "Name on pad " + padNumber.ToString("0"), PanelWindow.Dark());
            // Typing mustn't stage the ship or drive the kerbal.
            InputLockManager.SetControlLock(ControlTypes.KEYBOARDINPUT, LockId);
        }

        private void NameWindow(int id)
        {
            foreach (var home in Bases().Take(6))
                if (GUILayout.Button(NameOf(home) + " (kept up to date)"))
                {
                    SetName(NameOf(home), home);
                    return;
                }
            GUILayout.Label("Or your own (leave it empty for no name):");
            _typed = GUILayout.TextField(_typed, 40);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Paint it")) SetName(_typed, null);
            if (GUILayout.Button("Cancel")) CloseNaming();
            GUILayout.EndHorizontal();
            GUI.DragWindow();
        }

        // ---- each frame ----

        public void Update()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null) return;
            if (_unfoldingFor >= 0 && _pad != null)
            {
                _unfoldingFor += Time.deltaTime;
                Pose(Mathf.Min(1, _unfoldingFor / UnfoldSeconds));
                if (_unfoldingFor >= UnfoldSeconds)
                {
                    _unfoldingFor = -1;
                    LogStance();
                    MakeSolid();
                }
            }
            if (Time.unscaledTime < _nextLook) return;
            _nextLook = Time.unscaledTime + 1;
            if (unfolded)
            {
                if (_pad == null) return;
                Light();
                // FUEL is painted while there's a base in reach to pump from.
                var home0 = Pads.All().FirstOrDefault(p => p.Craft.Id == vessel.persistentId)?.BaseId ?? 0;
                if (home0 != 0 != _fuel)
                {
                    _fuel = home0 != 0;
                    Repaint();
                }
                if (ownName || baseId == 0) return;
                var home = FlightGlobals.Vessels.FirstOrDefault(v => v != null && v.persistentId == baseId);
                if (home == null || NameOf(home) == paintedName) return;
                paintedName = NameOf(home);
                Repaint();
                NameCraft();
            }
            else if (part.PartActionWindow != null && part.PartActionWindow.isActiveAndEnabled)
            {
                if (vessel.packed) groundNote = "";
                else if (vessel.parts.Count > 1 || !vessel.Landed) groundNote = "Set it down first";
                else
                {
                    var g = MeasureHere(out var level, false);
                    groundNote = g.Problem == null ? UnderDeck(g, level) != null ? "Something's in the way" : "Slope " + g.SlopeDeg.ToString("0") + "°, OK" : float.IsNaN(g.SlopeDeg) || g.SlopeDeg == 0 ? "No good" : "Slope " + g.SlopeDeg.ToString("0") + "°, too steep";
                }
            }
        }
    }
}
