using KRPC.Client;
using KRPC.Client.Services.KRPC;
using KRPC.Client.Services.SpaceCenter;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.App.Services;

/// <summary>Background trips: the planner's kRPC add-on ("PlannerTraffic", mod/) flies a ship along planned burns while the player is elsewhere.</summary>
public sealed partial class KspLink
{
    private const string TrafficService = "PlannerTraffic";

    /// <summary>
    /// Hands <paramref name="vessel"/> the burns to fly on its own, then parks it beside <paramref name="target"/> at
    /// <paramref name="meetUt"/>. Returns the add-on's one-line summary. Throws RPCException with the add-on's reason
    /// (a ship not found, no fuel, a burn already passed), or when the add-on isn't installed.
    /// </summary>
    public Task<string> StartBackgroundTripAsync(string vessel, string target, IReadOnlyList<(double Ut, NodeBurn Burn, string Title)> burns, double meetUt, string way = "") =>
        CallAsync(c =>
        {
            var numbers = burns.OrderBy(b => b.Ut).SelectMany(b => new[] { b.Ut, b.Burn.Prograde, b.Burn.Normal, b.Burn.Radial }).ToList();
            var titles = burns.OrderBy(b => b.Ut).Select(b => b.Title).ToList();
            return Traffic<string>(c, "StartRoute", vessel, target, (IList<double>)numbers, (IList<string>)titles, meetUt, way ?? "");
        });

    /// <summary>
    /// Hands <paramref name="vessel"/> the burns of a trip that ends in <paramref name="orbit"/> round <paramref name="body"/>
    /// (no craft to meet): once the last burn is made, it's there. Throws as <see cref="StartBackgroundTripAsync"/> does.
    /// </summary>
    public Task<string> StartBackgroundOrbitTripAsync(string vessel, string body, IReadOnlyList<(double Ut, NodeBurn Burn, string Title)> burns, OrbitalElements orbit, string way = "") =>
        CallAsync(c =>
        {
            var numbers = burns.OrderBy(b => b.Ut).SelectMany(b => new[] { b.Ut, b.Burn.Prograde, b.Burn.Normal, b.Burn.Radial }).ToList();
            var titles = burns.OrderBy(b => b.Ut).Select(b => b.Title).ToList();
            var elements = new List<double>
            {
                orbit.SemiMajorAxisM, orbit.Eccentricity, orbit.InclinationDeg, orbit.LongitudeOfAscendingNodeDeg, orbit.ArgumentOfPeriapsisDeg,
                orbit.MeanAnomalyAtEpochRad, orbit.EpochS,
            };
            return Traffic<string>(c, "StartOrbitRoute", vessel, body, (IList<double>)numbers, (IList<string>)titles, (IList<double>)elements, way ?? "");
        });

    /// <summary>
    /// Hands <paramref name="vessel"/>, in orbit round a body without air, a landing at <paramref name="latitudeDeg"/>,
    /// <paramref name="longitudeDeg"/>: the burns down (not the braking), then the add-on brakes and sets it down near the
    /// player (docs/SURFACE-TRAFFIC.md). Throws as <see cref="StartBackgroundTripAsync"/> does.
    /// </summary>
    public Task<string> StartLandingAsync(string vessel, IReadOnlyList<(double Ut, NodeBurn Burn, string Title)> burns, double brakeUt, double brakeDv,
        double latitudeDeg, double longitudeDeg, string way = "") =>
        CallAsync(c =>
        {
            var numbers = burns.OrderBy(b => b.Ut).SelectMany(b => new[] { b.Ut, b.Burn.Prograde, b.Burn.Normal, b.Burn.Radial }).ToList();
            var titles = burns.OrderBy(b => b.Ut).Select(b => b.Title).ToList();
            return Traffic<string>(c, "StartLanding", vessel, (IList<double>)numbers, (IList<string>)titles, brakeUt, brakeDv, latitudeDeg, longitudeDeg, way ?? "");
        });

    /// <summary>
    /// Hands <paramref name="vessel"/>, landed on a body without air, a lift-off at <paramref name="liftUt"/> toward
    /// <paramref name="headingDeg"/> into an orbit with its apoapsis at <paramref name="apoapsisM"/>; with
    /// <paramref name="meet"/> set, the planner then plans the meeting with that craft (docs/SURFACE-TRAFFIC.md).
    /// </summary>
    public Task<string> StartLiftOffAsync(string vessel, double liftUt, double headingDeg, double apoapsisM, string? meet, string way = "") =>
        CallAsync(c => Traffic<string>(c, "StartLiftOff", vessel, liftUt, headingDeg, apoapsisM, meet ?? "", way ?? ""));

    /// <summary>
    /// Sends an off-course trip to an orbit its new burns (planned by <see cref="RouteWatch"/>), to the same planned orbit:
    /// the craft by its persistent id, as relays share names. Throws as <see cref="StartBackgroundTripAsync"/> does.
    /// </summary>
    public Task<string> ReplanOrbitTripAsync(string vesselId, IReadOnlyList<(double Ut, NodeBurn Burn, string Title)> burns) =>
        CallAsync(c =>
        {
            var numbers = burns.OrderBy(b => b.Ut).SelectMany(b => new[] { b.Ut, b.Burn.Prograde, b.Burn.Normal, b.Burn.Radial }).ToList();
            var titles = burns.OrderBy(b => b.Ut).Select(b => b.Title).ToList();
            return Traffic<string>(c, "ReplanOrbitTrip", vesselId, (IList<double>)numbers, (IList<string>)titles);
        });

    /// <summary>
    /// Hands <paramref name="vessel"/> the burns to meet a piece of debris (found by its save id, <paramref name="debrisId"/>:
    /// debris often share a name), then has it sweep it: grab it with the klaw, take its fuel, drop its periapsis to
    /// <paramref name="deorbitPeriapsisM"/>, let go and climb back to <paramref name="climbPeriapsisM"/> (docs/DEBRIS-SWEEP.md).
    /// Throws as <see cref="StartBackgroundTripAsync"/> does.
    /// </summary>
    public Task<string> StartBackgroundSweepAsync(string vessel, string debrisId, IReadOnlyList<(double Ut, NodeBurn Burn, string Title)> burns, double meetUt,
        double deorbitPeriapsisM, double climbPeriapsisM, string way = "") =>
        CallAsync(c =>
        {
            var numbers = burns.OrderBy(b => b.Ut).SelectMany(b => new[] { b.Ut, b.Burn.Prograde, b.Burn.Normal, b.Burn.Radial }).ToList();
            var titles = burns.OrderBy(b => b.Ut).Select(b => b.Title).ToList();
            return Traffic<string>(c, "StartSweep", vessel, debrisId, (IList<double>)numbers, (IList<string>)titles, meetUt, deorbitPeriapsisM, climbPeriapsisM, way ?? "");
        });

    /// <summary>One line per background trip in the loaded save.</summary>
    /// <summary>
    /// The craft in orbit round <paramref name="bodyName"/> as the add-on sees them (docs/RELAY-KEEPING.md): relay antenna,
    /// relay power, Δv on rails, orbit. Throws RPCException when the add-on isn't installed or is older than the call.
    /// </summary>
    public Task<IReadOnlyList<RelayCraftInfo>> RelayCraftAsync(string bodyName) =>
        CallAsync<IReadOnlyList<RelayCraftInfo>>(c => Traffic<IList<string>>(c, "RelayCraft", bodyName == "Kerbol" ? "Sun" : bodyName)
            .Select(RelayCraftInfo.Parse).OfType<RelayCraftInfo>()
            .Select(r => r with { BodyName = PlannerBodyName(r.BodyName) }).ToList());

    /// <summary>
    /// Hands the game a relay spacing plan (docs/RELAY-KEEPING.md): each member's trip to its slot under a Traffic Controller
    /// covering the body, then the lock. Returns the add-on's summary; throws RPCException with its reason.
    /// </summary>
    public Task<string> StartSpacingAsync(string jobId, string name, string bodyName, IReadOnlyList<string> lines) =>
        CallAsync(c => Traffic<string>(c, "StartSpacing", jobId, name, bodyName == "Kerbol" ? "Sun" : bodyName, (IList<string>)lines.ToList()));

    /// <summary>The spacing jobs in the game, with each relay's state.</summary>
    public Task<IReadOnlyList<RelaySpacingJob>> SpacingJobsAsync() =>
        CallAsync(c => RelaySpacingJob.Parse(Traffic<IList<string>>(c, "SpacingJobs")));

    /// <summary>Stops a spacing job in the game (trips stop, relays no longer locked).</summary>
    public Task<bool> CancelSpacingAsync(string jobId) => CallAsync(c => Traffic<bool>(c, "CancelSpacing", jobId));

    /// <summary>The Traffic Controller a spacing job round the body would go to; "" with none on duty there, "-" with controller rules off.</summary>
    public Task<string> SpacingControllerAsync(string bodyName) =>
        CallAsync(c => Traffic<string>(c, "SpacingController", bodyName == "Kerbol" ? "Sun" : bodyName));

    public Task<IList<string>> BackgroundTripsAsync() => CallAsync(c => Traffic<IList<string>>(c, "Routes"));

    /// <summary>
    /// A ship's background trip found by its save id (pid), so a rename doesn't lose it: the add-on's summary line and
    /// its burns; null when the ship has no trip. Throws (as kRPC does) with an add-on too old to have PlannerTraffic.RouteOf.
    /// </summary>
    public Task<(string Summary, IReadOnlyList<(FlightBurn Burn, bool Done)> Burns)?> TripOfAsync(string saveVesselId) => CallAsync(c =>
    {
        var lines = Traffic<IList<string>>(c, "RouteOf", saveVesselId);
        if (lines.Count == 0) return ((string, IReadOnlyList<(FlightBurn, bool)>)?)null;
        var burns = new List<(FlightBurn, bool)>();
        foreach (var line in lines.Skip(1))
        {
            var f = line.Split('\t', 6);
            if (f.Length < 6) continue;
            double D(int i) => double.Parse(f[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);
            burns.Add((new FlightBurn(f[5], D(0), new NodeBurn(D(1), D(2), D(3))), f[4] == "1"));
        }
        return (lines[0], (IReadOnlyList<(FlightBurn, bool)>)burns);
    });

    /// <summary>
    /// The Δv a ship can burn now (by its save id): KSP's own figure for its burning stage when it's loaded ("stage"), else
    /// the add-on's count from its engine and tanks ("tanks"); null when it isn't in the game. Throws with an older add-on.
    /// </summary>
    public Task<(double DeltaV, string Source)?> BurnableDeltaVAsync(string saveVesselId) => CallAsync(c =>
    {
        var f = Traffic<string>(c, "BurnableDeltaV", saveVesselId).Split('\t');
        return f.Length >= 2 && double.TryParse(f[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dv)
            ? (dv, f[1]) : ((double, string)?)null;
    });

    /// <summary>What has happened on a ship's background trip, one line per event.</summary>
    public Task<IList<string>> BackgroundTripLogAsync(string vessel) => CallAsync(c => Traffic<IList<string>>(c, "RouteLog", vessel));

    /// <summary>Takes every finished and stopped trip off the add-on's list (the Traffic panel's Clear button); returns how many.</summary>
    public Task<int> ClearFinishedTripsAsync() => CallAsync(c => Traffic<int>(c, "ClearFinished"));

    /// <summary>
    /// Balances a loaded ship's RCS (thrust limiters so a push doesn't turn it), by its save id. Returns what happened, or
    /// why not, as a sentence. Throws RPCException when the add-on is older than the call.
    /// </summary>
    public Task<string> BalanceRcsAsync(string vesselId) => CallAsync(c => Traffic<string>(c, "BalanceRcs", vesselId));

    /// <summary>Thrust limiters on a loaded ship's engines so their thrust passes through its centre of mass; what happened, as a sentence.</summary>
    public Task<string> BalanceEnginesAsync(string vesselId) => CallAsync(c => Traffic<string>(c, "BalanceEngines", vesselId));

    /// <summary>
    /// Sets KSP's target to this vessel (by kRPC id), as clicking it in map view does, then reads the vessels again so the
    /// planner sees the new target straight away. Needs the flight scene.
    /// </summary>
    public async Task SetTargetVesselAsync(ulong krpcId)
    {
        await CallAsync(c =>
        {
            var space = c.SpaceCenter();
            space.TargetVessel = space.Vessels.FirstOrDefault(v => v.id == krpcId)
                                 ?? throw new System.ArgumentException("That craft isn't in the game any more.");
            return true;
        });
        await RefreshAsync();
    }

    /// <summary>
    /// Makes KSP fly another vessel (the same as "Switch to" in the map view). Only in the flight scene; KSP may refuse a
    /// vessel it can't switch to from here, and the game then says why.
    /// </summary>
    public async Task SetActiveVesselAsync(ulong krpcId)
    {
        await CallAsync(c =>
        {
            if (c.KRPC().GameScene != GameScene.Flight) throw new System.InvalidOperationException("Go to the flight view in KSP first.");
            var space = c.SpaceCenter();
            space.ActiveVessel = space.Vessels.FirstOrDefault(v => v.id == krpcId)
                                 ?? throw new System.ArgumentException("That craft isn't in the game any more.");
            return true;
        });
        await RefreshAsync();
    }

    /// <summary>Stops time warp (on rails and physics), as KSP does before a maneuver node.</summary>
    public async Task StopWarpAsync()
    {
        await CallAsync(c =>
        {
            var space = c.SpaceCenter();
            if (space.RailsWarpFactor > 0) space.RailsWarpFactor = 0;
            if (space.PhysicsWarpFactor > 0) space.PhysicsWarpFactor = 0;
            return true;
        });
    }

    /// <summary>The background trips the add-on found off course, waiting to be planned again from where each ship is.</summary>
    public Task<IReadOnlyList<RouteReplanRequest>> RouteReplanRequestsAsync() =>
        CallAsync<IReadOnlyList<RouteReplanRequest>>(c => Traffic<IList<string>>(c, "ReplanRequests").Select(RouteReplanRequest.Parse).OfType<RouteReplanRequest>().ToList());

    /// <summary>A line about a ship's trip, shown in the game and kept on its log.</summary>
    public Task RouteNoteAsync(string vessel, string text) => CallAsync(c =>
    {
        c.Invoke(TrafficService, "RouteNote", [Encoder.Encode(vessel, typeof(string)), Encoder.Encode(text, typeof(string))]);
        return true;
    });

    /// <summary>Which way each docking port on a vessel faces right now against its orbit (one call for the whole stack).</summary>
    public async Task<PortDirections?> PortDirectionsAsync(string stackId) =>
        PortDirections.Parse(await CallAsync(c => Traffic<IList<string>>(c, "PortDirections", stackId)));

    /// <summary>Names a station's ports in the game (shown on each port's right-click menu). Returns how many were named.</summary>
    public Task<int> SetPortNamesAsync(string stackId, IReadOnlyList<(string PartId, string Name)> names) =>
        CallAsync(c => Traffic<int>(c, "SetPortNames", stackId, (IList<string>)names.Select(n => n.PartId).ToList(), (IList<string>)names.Select(n => n.Name).ToList()));

    /// <summary>Sets which route craft may dock at a station's port (Any, CrewSupplies, Tankers, Closed). Returns "" when set, else why not.</summary>
    public Task<string> SetPortAccessAsync(string stackId, string partPersistentId, string access) =>
        CallAsync(c => Traffic<string>(c, "SetPortAccess", stackId, partPersistentId, access));

    /// <summary>Stops a ship's background trip where it is (it stays on its current orbit). False when it had none.</summary>
    public Task<bool> CancelTripAsync(string vessel) => CallAsync(c => Traffic<bool>(c, "CancelRoute", vessel));

    /// <summary>KSP's own alarm clock: each alarm's title (with its vessel) and game time.</summary>
    public Task<IReadOnlyList<(string Title, double Ut)>> AlarmsAsync() => CallAsync(c =>
    {
        var list = new List<(string, double)>();
        foreach (var alarm in c.SpaceCenter().AlarmManager.Alarms)
        {
            string? vessel = null;
            try { vessel = alarm.Vessel?.Name; } catch (Exception) { }
            list.Add((alarm.Title + (vessel is { Length: > 0 } v && !alarm.Title.Contains(v, StringComparison.Ordinal) ? $" ({v})" : ""), alarm.Time));
        }
        return (IReadOnlyList<(string, double)>)list;
    });

    /// <summary>Tells the game why an off-course trip couldn't be planned again yet (shown there once per reason).</summary>
    public Task RouteReplanProblemAsync(string vessel, string why) => CallAsync(c =>
    {
        c.Invoke(TrafficService, "ReplanProblem", [Encoder.Encode(vessel, typeof(string)), Encoder.Encode(why, typeof(string))]);
        return true;
    });

    private static T Traffic<T>(Connection c, string procedure, params object[] args)
    {
        var encoded = args.Select(a => Encoder.Encode(a, a switch { IList<double> => typeof(IList<double>), IList<string> => typeof(IList<string>), _ => a.GetType() })).ToList();
        return (T)Encoder.Decode(c.Invoke(TrafficService, procedure, encoded), typeof(T), c);
    }
}
