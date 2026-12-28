#nullable disable
using System;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// The small decisions of coming in to a station: when to call for clearance, where to head meanwhile, and what each
    /// correction is made on. No KSP here, so the tests build it too. docs/TRAFFIC-CONTROLLER.md "The physics flyer: coming in to the station".
    /// </summary>
    internal static class ApproachRules
    {
        /// <summary>It calls the station for docking clearance from this far out (m): as soon as it's in physics on an ordinary arrival.</summary>
        internal const double CallM = 2500;

        /// <summary>While its first call is being answered it heads straight in, as if cleared, down to this many zone radii.</summary>
        private const double StraightInZones = 2;

        /// <summary>Corrections smaller than this (m/s) start on RCS; bigger ones on the main engine.</summary>
        internal const double RcsFixMs = 1;

        /// <summary>Once on the main engine, it finishes the correction there down to this (m/s)...</summary>
        private const double EngineFinishMs = 0.15;

        /// <summary>...as long as what's left is within this of where the engine points (degrees): no turning for the last of it.</summary>
        private const double EngineFinishDeg = 15;

        /// <summary>Under this much Δv left (m/s), the RCS counts as empty.</summary>
        internal const double RcsEmptyMs = 0.5;

        /// <summary>Coming in with less RCS than this (m/s), it says it's low: about 3 for coming in, and the rest for going round to the port and docking.</summary>
        internal const double RcsLowMs = 12;

        /// <summary>
        /// Heads for the hold point close in: cleared (nothing to wait for), or its first call still unanswered and well
        /// outside the zone. Anything else, it heads for its waiting place at the zone's edge.
        /// </summary>
        internal static bool HeadsStraightIn(bool mustWait, bool awaitingFirstAnswer, double distanceM, double zoneM) =>
            !mustWait || awaitingFirstAnswer && distanceM > StraightInZones * zoneM;

        /// <summary>
        /// Is this correction made on the main engine? Big ones are; and one started there is finished there while the engine
        /// still points along it, instead of handing its last 1 m/s to RCS every time (most of a shuttle's monopropellant, 2026-12-27).
        /// </summary>
        internal static bool OnEngine(double deltaV, bool wasOnEngine, double offDeg) =>
            deltaV >= RcsFixMs || wasOnEngine && deltaV > EngineFinishMs && offDeg < EngineFinishDeg;

        /// <summary>
        /// How fast a point <paramref name="holdM"/> below a station moves against it, as a share of the station's speed
        /// round the body (backwards): it goes round with the station, on a smaller circle.
        /// </summary>
        internal static double LaneShare(double holdM, double stationRadiusM) => stationRadiusM > 0 ? holdM / stationRadiusM : 0;

        /// <summary>The place a landing says: the body's name once, whether or not the spot's name has it already.</summary>
        internal static string Place(string body, string spot) =>
            (spot ?? "").StartsWith(body + " ", StringComparison.Ordinal) ? spot : (body + " " + spot).Trim();
    }
}
