using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace KspFlightPlanner.LandingPad
{
    /// <summary>A craft on the ground, in flight or only in the save's records (at the space centre).</summary>
    internal sealed class Grounded
    {
        internal uint Id;
        internal string Name = "";
        internal VesselType Type;
        internal CelestialBody Body;
        internal double Lat, Lon, Alt;
        internal Vessel Vessel;
        internal ProtoVessel Saved;

        internal Vector3d At => Body.GetWorldSurfacePosition(Lat, Lon, Alt);
    }

    /// <summary>An unfolded landing pad: where its deck is, its number, and the base it's joined to.</summary>
    internal sealed class Pad
    {
        internal Grounded Craft;
        internal int Number;
        internal double Lat, Lon;

        /// <summary>The top of the deck above the datum (m).</summary>
        internal double DeckAlt;
        internal uint BaseId;

        internal string Name => Craft.Name;
        internal CelestialBody Body => Craft.Body;
    }

    /// <summary>
    /// Every unfolded landing pad in the game, near or far: which one is at a spot, who is on it, and the base whose fuel
    /// it's joined to. Read from live parts when a pad is loaded and from saved ones when it isn't. docs/LANDING-PAD.md.
    /// </summary>
    internal static class Pads
    {
        /// <summary>How far a base's fuel lines reach (m), from the pad to the base's own position.</summary>
        internal const double BaseRangeM = 200;

        private const float ReadEveryS = 1;
        private static float _readAt = -10;
        private static List<Pad> _pads = new List<Pad>();
        private static List<Grounded> _ground = new List<Grounded>();

        internal static List<Pad> All()
        {
            Read();
            return _pads;
        }

        /// <summary>Read again at the next call (a pad unfolded, a craft just set down).</summary>
        internal static void Changed() => _readAt = -10;

        private static void Read()
        {
            var now = Time.realtimeSinceStartup;
            if (now - _readAt < ReadEveryS && now >= _readAt) return;
            _readAt = now;
            _ground = new List<Grounded>();
            _pads = new List<Pad>();
            if (FlightGlobals.Vessels != null && FlightGlobals.Vessels.Count > 0)
            {
                foreach (var v in FlightGlobals.Vessels)
                {
                    if (v == null || !v.LandedOrSplashed || v.mainBody == null) continue;
                    var g = new Grounded { Id = v.persistentId, Name = v.vesselName, Type = v.vesselType, Body = v.mainBody, Vessel = v, Saved = v.protoVessel, Lat = v.latitude, Lon = v.longitude, Alt = v.altitude };
                    if (v.loaded) v.mainBody.GetLatLonAlt(v.CoMD, out g.Lat, out g.Lon, out g.Alt);
                    _ground.Add(g);
                }
            }
            else if (HighLogic.CurrentGame?.flightState?.protoVessels is List<ProtoVessel> saved && FlightGlobals.Bodies != null)
                foreach (var pv in saved)
                {
                    if (pv == null || !pv.landed && !pv.splashed || pv.orbitSnapShot == null) continue;
                    var body = pv.orbitSnapShot.ReferenceBodyIndex;
                    if (body < 0 || body >= FlightGlobals.Bodies.Count) continue;
                    _ground.Add(new Grounded { Id = pv.persistentId, Name = pv.vesselName, Type = pv.vesselType, Body = FlightGlobals.Bodies[body], Saved = pv, Lat = pv.latitude, Lon = pv.longitude, Alt = pv.altitude });
                }
            foreach (var g in _ground)
                if (PadOf(g) is Pad pad) _pads.Add(pad);
            foreach (var pad in _pads) pad.BaseId = BaseOf(pad)?.Id ?? 0;
        }

        private static Pad PadOf(Grounded g)
        {
            if (g.Vessel != null && g.Vessel.loaded)
            {
                foreach (var part in g.Vessel.parts)
                {
                    var m = part.FindModuleImplementing<ModuleFoldingLandingPad>();
                    if (m != null && m.unfolded)
                        return new Pad { Craft = g, Number = Mathf.RoundToInt(m.padNumber), Lat = m.padLat, Lon = m.padLon, DeckAlt = m.padAlt + PadGround.Thickness / 2, BaseId = m.baseId };
                }
                return null;
            }
            if (g.Saved == null) return null;
            foreach (var part in g.Saved.protoPartSnapshots)
            foreach (var m in part.modules)
            {
                if (m.moduleName != nameof(ModuleFoldingLandingPad)) continue;
                var v = m.moduleValues;
                if (v.GetValue("unfolded") != "True" || !Num(v, "padLat", out var lat) || !Num(v, "padLon", out var lon) || !Num(v, "padAlt", out var alt)) continue;
                Num(v, "padNumber", out var number);
                uint.TryParse(v.GetValue("baseId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var home);
                return new Pad { Craft = g, Number = (int)Math.Round(number), Lat = lat, Lon = lon, DeckAlt = alt + PadGround.Thickness / 2, BaseId = home };
            }
            return null;
        }

        private static bool Num(ConfigNode node, string name, out double x) => double.TryParse(node.GetValue(name), NumberStyles.Float, CultureInfo.InvariantCulture, out x);

        /// <summary>The base a pad's fuel comes from: the one picked for it while that's in reach, else the nearest.</summary>
        private static Grounded BaseOf(Pad pad)
        {
            var at = pad.Craft.At;
            var near = _ground.Where(g => g.Type == VesselType.Base && g.Body == pad.Body && g != pad.Craft && _pads.All(p => p.Craft != g))
                .Select(g => new KeyValuePair<double, Grounded>((g.At - at).magnitude, g)).Where(x => x.Key <= BaseRangeM).OrderBy(x => x.Key).Select(x => x.Value).ToList();
            return near.FirstOrDefault(g => g.Id == pad.BaseId) ?? near.FirstOrDefault();
        }

        /// <summary>The pad whose deck a spot is on, or null.</summary>
        internal static Pad At(CelestialBody body, double lat, double lon)
        {
            Pad best = null;
            double bestM = PadGround.Radius;
            foreach (var pad in All())
            {
                if (pad.Body != body) continue;
                var m = Across(body, pad.Lat, pad.Lon, lat, lon);
                if (m > bestM) continue;
                best = pad;
                bestM = m;
            }
            return best;
        }

        /// <summary>The height to set down at (m above the datum): the pad's deck when there's one at the spot, else the ground.</summary>
        internal static double SurfaceAt(CelestialBody body, double lat, double lon) => At(body, lat, lon)?.DeckAlt ?? body.TerrainAltitude(lat, lon);

        /// <summary>The craft standing on a pad (the nearest its middle when there are two), or null.</summary>
        internal static Grounded On(Pad pad, uint except = 0)
        {
            Read();
            return _ground.Where(g => g.Id != except && g.Id != pad.Craft.Id && g.Body == pad.Body && g.Type != VesselType.Flag && g.Type != VesselType.EVA
                                      && g.Alt > pad.DeckAlt - 0.5 && g.Alt < pad.DeckAlt + 80 && _pads.All(p => p.Craft != g))
                .Select(g => new KeyValuePair<double, Grounded>(Across(pad.Body, pad.Lat, pad.Lon, g.Lat, g.Lon), g))
                .Where(x => x.Key < PadGround.Radius).OrderBy(x => x.Key).Select(x => x.Value).FirstOrDefault();
        }

        /// <summary>The pads joined to a base's fuel, by number, each with the craft on it (pads with nobody on them left out).</summary>
        internal static List<KeyValuePair<Pad, Grounded>> CraftAt(uint baseId)
        {
            var list = new List<KeyValuePair<Pad, Grounded>>();
            if (baseId == 0) return list;
            foreach (var pad in All().Where(p => p.BaseId == baseId).OrderBy(p => p.Number))
                if (On(pad) is Grounded g && g.Id != baseId) list.Add(new KeyValuePair<Pad, Grounded>(pad, g));
            return list;
        }

        /// <summary>The base whose pad this craft is standing on, or 0.</summary>
        internal static uint BaseUnder(uint craftId)
        {
            foreach (var pad in All())
                if (pad.BaseId != 0 && On(pad)?.Id == craftId) return pad.BaseId;
            return 0;
        }

        /// <summary>
        /// A clear spot beside a pad that's taken: 35 m from its middle, on the side away from the base if that's clear of
        /// other craft by 20 m, else the first way round that is.
        /// </summary>
        internal static void Beside(Pad pad, uint except, out double lat, out double lon)
        {
            Read();
            const double off = 35, clear = 20;
            var home = _ground.FirstOrDefault(g => g.Id == pad.BaseId);
            var perDeg = pad.Body.Radius * Math.PI / 180;
            var narrow = Math.Max(0.05, Math.Cos(pad.Lat * Math.PI / 180));
            var away = home == null ? 0 : Math.Atan2((pad.Lon - home.Lon) * narrow, pad.Lat - home.Lat);
            lat = pad.Lat;
            lon = pad.Lon;
            for (var i = 0; i < 8; i++)
            {
                var turn = away + (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * Math.PI / 4;
                var la = pad.Lat + Math.Cos(turn) * off / perDeg;
                var lo = pad.Lon + Math.Sin(turn) * off / perDeg / narrow;
                if (i == 0)
                {
                    lat = la;
                    lon = lo;
                }
                if (_ground.Any(g => g.Id != except && g.Body == pad.Body && Across(pad.Body, la, lo, g.Lat, g.Lon) < (g == home ? 2 * clear : clear))) continue;
                lat = la;
                lon = lo;
                return;
            }
        }

        /// <summary>Distance over the ground (m).</summary>
        internal static double Across(CelestialBody body, double lat1, double lon1, double lat2, double lon2) =>
            (body.GetRelSurfaceNVector(lat1, lon1) - body.GetRelSurfaceNVector(lat2, lon2)).magnitude * body.Radius;

        /// <summary>Lets a pad load (not come off rails) from further away than KSP would, for a craft landing on it out there.</summary>
        internal static void LoadFrom(Pad pad, float m)
        {
            var v = pad.Craft.Vessel;
            if (v == null || v.vesselRanges.landed.load >= m) return;
            var ranges = new VesselRanges(v.vesselRanges);
            ranges.landed.load = m;
            ranges.landed.unload = Math.Max(ranges.landed.unload, m + 500);
            v.vesselRanges = ranges;
        }
    }

    /// <summary>
    /// A craft that was standing on a pad stays on it when KSP loads it. Taking it off rails KSP may set it on the ground
    /// under it (Vessel.CheckGroundCollision) if the pad hasn't loaded yet: it's put back where it stood.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class PadKeeper : MonoBehaviour
    {
        private void Start() => GameEvents.onVesselGoOffRails.Add(OffRails);

        private void OnDestroy() => GameEvents.onVesselGoOffRails.Remove(OffRails);

        // Not static: KSP's events throw on a static method, and the keeper never started.
        private void OffRails(Vessel v)
        {
            var was = v?.protoVessel;
            if (was == null || !v.Landed || !was.landed || v.FindPartModuleImplementing<ModuleFoldingLandingPad>() != null) return;
            var pad = Pads.At(v.mainBody, was.latitude, was.longitude);
            if (pad == null || was.altitude < pad.DeckAlt) return;
            v.mainBody.GetLatLonAlt((Vector3d)v.vesselTransform.position, out var lat, out var lon, out var alt);
            // Its saved place may be an old one (moved since): only when it's still over the same spot, and has been lowered.
            if (Pads.Across(v.mainBody, lat, lon, was.latitude, was.longitude) > 1 || alt > was.altitude - 0.3) return;
            v.SetRotation(v.mainBody.bodyTransform.rotation * was.rotation);
            v.SetPosition(v.mainBody.GetWorldSurfacePosition(was.latitude, was.longitude, was.altitude));
            Debug.Log("[KspFlightPlanner] " + v.vesselName + " put back on " + pad.Name + " (KSP had set it on the ground, " + (was.altitude - alt).ToString("0.0") + " m lower).");
        }
    }
}
