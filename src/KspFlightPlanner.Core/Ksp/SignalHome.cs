using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core.Ksp;

/// <summary>How near and far something can get from something else, over every position of their orbits (m).</summary>
public readonly record struct DistanceSpan(double Nearest, double Farthest);

/// <summary>A relay that can carry a vessel's signal home when it can't reach on its own.</summary>
/// <param name="ToRelayM">Range between the vessel and the relay: √(P_vessel · P_relay as a relay).</param>
/// <param name="ToRelay">How near and far the two get.</param>
/// <param name="RelayHomeM">The relay's own range home.</param>
/// <param name="RelayToHome">How near and far the relay gets from home.</param>
public sealed record RelayRoute(string Relay, double ToRelayM, DistanceSpan ToRelay, double RelayHomeM, DistanceSpan RelayToHome)
{
    /// <summary>Both links hold wherever the two are in their orbits.</summary>
    public bool Always => ToRelayM >= ToRelay.Farthest && RelayHomeM >= RelayToHome.Farthest;

    /// <summary>Both links hold at least when the two are near.</summary>
    public bool Sometimes => ToRelayM >= ToRelay.Nearest && RelayHomeM >= RelayToHome.Nearest;

    /// <summary>The weaker link's signal at its farthest (0 to 1).</summary>
    public double WorstStrength => Math.Min(CommNet.Strength(ToRelay.Farthest, ToRelayM), CommNet.Strength(RelayToHome.Farthest, RelayHomeM));
}

/// <summary>
/// Whether a vessel's antennas reach the tracking station from where it is (docs/VESSELS.md "Signal home"): its range home
/// against how near and far its orbit takes it from Kerbin's surface, and the best relay in the save if it can't.
/// </summary>
/// <param name="PowerM">The vessel's antennas together (CommNet's combined power, with the save's range setting).</param>
/// <param name="RangeM">To the tracking station: √(P_vessel · P_DSN).</param>
/// <param name="Span">How near and far it gets from the tracking station; null when it's leaving (escaping).</param>
public sealed record SignalHome(double PowerM, double StationM, double RangeM, DistanceSpan? Span, RelayRoute? Relay)
{
    public bool Always => Span is { } s && RangeM >= s.Farthest;
    public bool Sometimes => Span is { } s && RangeM >= s.Nearest;

    /// <summary>Signal at its farthest (0 to 1).</summary>
    public double WorstStrength => Span is { } s ? CommNet.Strength(s.Farthest, RangeM) : 0;

    /// <param name="vessel">The vessel, with its parts as they are now.</param>
    /// <param name="others">The rest of the save, for relays.</param>
    /// <param name="bodies">The planetary system, by name.</param>
    public static SignalHome? Of(SavedVessel vessel, IEnumerable<SavedVessel> others, PartCatalog catalog,
        IReadOnlyDictionary<string, CelestialBody> bodies, SavedCommNet settings)
    {
        if (bodies.Values.FirstOrDefault(b => b.IsDefault) is not { } home) return null;
        var system = bodies.Values.ToList();
        var station = CommNet.TrackingStation(settings.TrackingStationLevel, settings.DsnModifier);
        var power = CommNet.CombinedPower(Antennas(vessel, catalog), settings.RangeModifier);
        if (power <= 0) return null;
        var range = CommNet.Range(power, station);
        var where = Where(vessel, bodies);
        var homeSpot = (home, new DistanceSpan(home.EquatorialRadiusM, home.EquatorialRadiusM));
        var span = where is { } w ? Between(w, homeSpot, system) : null;

        RelayRoute? best = null;
        if (where is { } at && !(span is { } s0 && range >= s0.Farthest))
            foreach (var relay in others.Where(o => o.Id != vessel.Id))
            {
                var antennas = Antennas(relay, catalog);
                var relayPower = CommNet.RelayPower(antennas, settings.RangeModifier);
                if (relayPower <= 0 || Where(relay, bodies) is not { } relayAt) continue;
                if (Between(at, relayAt, system) is not { } toRelay || Between(relayAt, homeSpot, system) is not { } relayHome) continue;
                var route = new RelayRoute(relay.Name, CommNet.Range(power, relayPower), toRelay,
                    CommNet.Range(CommNet.CombinedPower(antennas, settings.RangeModifier), station), relayHome);
                if (!route.Sometimes) continue;
                if (best is null || (route.Always, route.WorstStrength).CompareTo((best.Always, best.WorstStrength)) > 0) best = route;
            }
        return new SignalHome(power, station, range, span, best);
    }

    private static IEnumerable<PartAntenna> Antennas(SavedVessel vessel, PartCatalog catalog) =>
        vessel.Parts.SelectMany(p => catalog.Part(p.Name)?.Antennas ?? []);

    /// <summary>The body it's at and how near and far from that body's centre its orbit (or the ground) keeps it.</summary>
    private static (CelestialBody Body, DistanceSpan Span)? Where(SavedVessel vessel, IReadOnlyDictionary<string, CelestialBody> bodies)
    {
        if (vessel.Orbit is not { } o || o.BodyName is not { } name || !bodies.TryGetValue(name, out var body)) return null;
        if (vessel.Situation is "LANDED" or "SPLASHED" or "PRELAUNCH")
            return (body, new DistanceSpan(body.EquatorialRadiusM, body.EquatorialRadiusM));
        if (o.Eccentricity >= 1 || o.SemiMajorAxisM <= 0) return null;
        return (body, new DistanceSpan(o.SemiMajorAxisM * (1 - o.Eccentricity), o.SemiMajorAxisM * (1 + o.Eccentricity)));
    }

    /// <summary>
    /// How near and far two things get, each somewhere between its nearest and farthest from the centre of a body. Each is
    /// moved up to the body both are in (a moon adds its planet's orbit, a planet the Sun's), and at every step the distance
    /// from the new centre lies between |r_body − r| at its smallest and r_body + r at its largest (the triangle inequality).
    /// Orbits are taken as in one plane and at any phase, so it's the widest the gap can be.
    /// </summary>
    public static DistanceSpan? Between((CelestialBody Body, DistanceSpan Span) a, (CelestialBody Body, DistanceSpan Span) b,
        IReadOnlyCollection<CelestialBody> system)
    {
        var byId = system.ToDictionary(x => x.Id);
        var chainA = Chain(a.Body, byId);
        var chainB = Chain(b.Body, byId);
        if (chainA is null || chainB is null) return null;
        var shared = chainA.FirstOrDefault(x => chainB.Any(y => y.Id == x.Id));
        if (shared is null) return null;
        var sa = Up(a.Span, chainA, shared);
        var sb = Up(b.Span, chainB, shared);
        return Apart(sa, sb);
    }

    // Moves a span around a body to one around `to`, adding each body's own orbit on the way.
    private static DistanceSpan Up(DistanceSpan span, List<CelestialBody> chain, CelestialBody to)
    {
        foreach (var body in chain)
        {
            if (body.Id == to.Id) break;
            if (body.Orbit is not { } o) break;
            span = Apart(new DistanceSpan(o.SemiMajorAxisM * (1 - o.Eccentricity), o.SemiMajorAxisM * (1 + o.Eccentricity)), span);
        }
        return span;
    }

    // Two points at distances in [a.Nearest, a.Farthest] and [b.Nearest, b.Farthest] from one centre, in any direction.
    private static DistanceSpan Apart(DistanceSpan a, DistanceSpan b) =>
        new(Math.Max(0, Math.Max(a.Nearest - b.Farthest, b.Nearest - a.Farthest)), a.Farthest + b.Farthest);

    private static List<CelestialBody>? Chain(CelestialBody body, Dictionary<long, CelestialBody> byId)
    {
        var chain = new List<CelestialBody>();
        for (var b = body; b is not null; b = b.ParentId is { } p ? byId.GetValueOrDefault(p) : null)
        {
            chain.Add(b);
            if (chain.Count > 10) return null;
        }
        return chain;
    }
}
