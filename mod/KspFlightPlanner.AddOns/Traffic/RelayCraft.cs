using System;
using System.Collections.Generic;
using System.Linq;
using CommNet;
using UnityEngine;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// What the planner's Relay groups pane needs to know about the craft round a body (docs/RELAY-KEEPING.md): whether each
    /// carries a relay antenna and how strong, and its Δv, read loaded or on rails. The planner groups and plans; this only reports.
    /// </summary>
    internal static class RelayCraft
    {
        /// <summary>Craft that can be in a relay group round <paramref name="body"/>: in orbit there, not debris, flags, asteroids or kerbals.</summary>
        internal static List<Vessel> Round(string body) =>
            (FlightGlobals.Vessels ?? new List<Vessel>())
            .Where(v => v != null && v.orbit != null && v.orbit.referenceBody != null && v.orbit.referenceBody.bodyName == body &&
                        v.situation == Vessel.Situations.ORBITING &&
                        v.vesselType != VesselType.Debris && v.vesselType != VesselType.Flag && v.vesselType != VesselType.SpaceObject &&
                        v.vesselType != VesselType.EVA && v.vesselType != VesselType.Unknown)
            .ToList();

        private static IEnumerable<ModuleDataTransmitter> Antennas(Vessel v) =>
            v.loaded
                ? v.FindPartModulesImplementing<ModuleDataTransmitter>()
                : (v.protoVessel?.protoPartSnapshots ?? new List<ProtoPartSnapshot>())
                    .SelectMany(pp => pp.partInfo?.partPrefab?.Modules.OfType<ModuleDataTransmitter>() ?? Enumerable.Empty<ModuleDataTransmitter>());

        /// <summary>Does the craft carry a relay antenna (stock CommNet: a ModuleDataTransmitter of type RELAY)?</summary>
        internal static bool IsRelay(Vessel v) => Antennas(v).Any(a => a.antennaType == AntennaType.RELAY);

        /// <summary>
        /// The craft's relay power as CommNet has it (its relay antennas combined), or, with CommNet's node not built yet, its
        /// strongest relay antenna. 0 without one. Range between two relays is √(power₁·power₂).
        /// </summary>
        internal static double RelayPower(Vessel v)
        {
            try
            {
                var node = v.connection?.Comm;
                if (node != null && node.antennaRelay.power > 0) return node.antennaRelay.power;
            }
            catch (Exception) { /* no CommNet node: fall back to the parts */ }
            return Antennas(v).Where(a => a.antennaType == AntennaType.RELAY).Select(a => a.antennaPower).DefaultIfEmpty(0).Max();
        }

        /// <summary>
        /// Δv from what's aboard, loaded or on rails: its main engine (<see cref="Ships.DeltaVLeft(Vessel, out Ships.Engine)"/>) and
        /// its RCS on monopropellant. The total adds them unless the engine burns monopropellant too (then it's the larger).
        /// </summary>
        internal static void DeltaV(Vessel v, out double engineDv, out double rcsDv, out double totalDv)
        {
            engineDv = rcsDv = totalDv = 0;
            try
            {
                engineDv = Ships.DeltaVLeft(v, out var engine);
                rcsDv = RcsDeltaV(v);
                var shared = engine != null && engine.Propellants.Any(p => p.Key == "MonoPropellant");
                totalDv = shared ? Math.Max(engineDv, rcsDv) : engineDv + rcsDv;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[KspFlightPlanner] Relay craft: couldn't read " + v.vesselName + "'s fuel: " + e.Message);
            }
        }

        /// <summary>The craft's total Δv as <see cref="DeltaV"/> counts it.</summary>
        internal static double TotalDeltaV(Vessel v)
        {
            DeltaV(v, out _, out _, out var total);
            return total;
        }

        /// <summary>RCS Δv from the monopropellant aboard (rocket equation, the thrusters' best vacuum Isp), loaded or on rails.</summary>
        internal static double RcsDeltaV(Vessel v)
        {
            IEnumerable<ModuleRCS> thrusters = v.loaded
                ? v.FindPartModulesImplementing<ModuleRCS>()
                : (v.protoVessel?.protoPartSnapshots ?? new List<ProtoPartSnapshot>())
                    .SelectMany(pp => pp.partInfo?.partPrefab?.Modules.OfType<ModuleRCS>() ?? Enumerable.Empty<ModuleRCS>());
            var isp = thrusters.Where(t => t.propellants.Any(p => p.name == "MonoPropellant"))
                .Select(t => (double)t.atmosphereCurve.Evaluate(0f)).DefaultIfEmpty(0).Max();
            if (isp <= 0) return 0;
            var tanks = Ships.Tanks(v);
            var units = tanks.TryGetValue("MonoPropellant", out var list) ? list.Sum(t => t.Amount) : 0;
            var mono = units * (PartResourceLibrary.Instance?.GetDefinition("MonoPropellant")?.density ?? 0.004);
            var mass = Ships.Mass(v);
            return mono <= 0 || mono >= mass ? 0 : isp * Ships.G0 * Math.Log(mass / (mass - mono));
        }
    }
}
