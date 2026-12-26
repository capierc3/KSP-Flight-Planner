using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core;

/// <summary>
/// One lift-off from the ground to meet a craft: when and which way, the orbit it climbs to (<paramref name="ApoapsisM"/>),
/// what the climb costs, and the meeting from there (null when it can't be planned).
/// </summary>
public sealed record LiftOffOption(LaunchOption Launch, double ApoapsisM, double ClimbDv, double? MeetDv, double? MeetUt)
{
    public double? TotalDv => MeetDv is { } m ? ClimbDv + m : null;
}

/// <summary>
/// Lifting off from where a craft sits to meet another (docs/MATH.md §4.5): what From here lists, and the Dispatcher picks
/// the cheapest of. Traffic Control flies the climb; the meeting is planned again from the orbit it really reaches.
/// </summary>
public static class LiftOffs
{
    /// <summary>The orbit climbed to sits this far under the target's low point (m), and over the highest ground by <see cref="ClearM"/>.</summary>
    public const double BelowTargetM = 3_000, ClearM = 1_000;

    /// <summary>Each time the spot passes under the target's orbit in the next two turns of the body, and due east timed for the shortest wait.</summary>
    public static IReadOnlyList<LiftOffOption> ToMeet(CelestialBody body, string craft, double latitudeDeg, double longitudeDeg, double initialRotationDeg,
        RendezvousTarget target, double earliestUt)
    {
        var ascent = AscentProfile.Typical(body);
        // Parked below the target, so it catches up from underneath.
        var under = target.Orbit.SemiMajorAxisM * (1 - target.Orbit.Eccentricity) - body.EquatorialRadiusM - BelowTargetM;
        if (ascent.ParkingAltitudeM > under && Math.Max(body.HighestElevationM ?? 0, 0) + ClearM < under) ascent = ascent with { ParkingAltitudeM = under };
        var site = new LaunchSite(craft, body.Name, latitudeDeg, longitudeDeg, initialRotationDeg);
        var climb = body.SurfaceToLowOrbitDv ?? Math.Sqrt(body.Mu / (body.EquatorialRadiusM + ascent.ParkingAltitudeM));
        return Rendezvous.LaunchOptions(site, body, ascent, target.Orbit, earliestUt).Select(o =>
        {
            try
            {
                var meet = Rendezvous.Plan(new RendezvousRequest(body, [target], o.InsertionUt, 0, new RendezvousTarget(craft, o.ParkingOrbit)));
                return new LiftOffOption(o, ascent.ParkingAltitudeM, climb, meet.OrbitalDv, meet.Legs[^1].ArrivalUt);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return new LiftOffOption(o, ascent.ParkingAltitudeM, climb, null, null);
            }
        }).ToList();
    }
}
