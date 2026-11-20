using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core;

/// <summary>A burn in KSP's maneuver-node axes: prograde (along velocity), normal (along the orbit's angular momentum) and radial (outward).</summary>
public readonly record struct NodeBurn(double Prograde, double Normal, double Radial)
{
    public double Total => Math.Sqrt(Prograde * Prograde + Normal * Normal + Radial * Radial);

    /// <summary>The Δv vector <paramref name="dv"/> split into node axes for a craft at <paramref name="state"/>. See docs/MATH.md §1.8.</summary>
    public static NodeBurn From(StateVector state, Vector3d dv)
    {
        var prograde = state.Velocity.Normalized;
        var normal = Vector3d.Cross(state.Position, state.Velocity).Normalized;
        var radial = Vector3d.Cross(prograde, normal); // in the orbit plane, perpendicular to prograde, pointing away from the body
        return new NodeBurn(Vector3d.Dot(dv, prograde), Vector3d.Dot(dv, normal), Vector3d.Dot(dv, radial));
    }
}

public enum ManeuverKind
{
    /// <summary>Tilt the orbit into the target's plane where the two planes cross.</summary>
    PlaneChange,
    /// <summary>Raise or lower the far side of the orbit so the target comes round to the right spot.</summary>
    Phasing,
    /// <summary>Leave for the intercept.</summary>
    Transfer,
    /// <summary>Kill the speed relative to the target at the meeting point.</summary>
    MatchVelocity,
    /// <summary>Lower the periapsis into the atmosphere (or the ground).</summary>
    Deorbit,
    /// <summary>Debris sweep: let go of the debris after its deorbit burn and raise your own periapsis back to a safe orbit.</summary>
    ClimbBack,
}

/// <summary>
/// One burn of a rendezvous plan, with its time and node values, plus what a pilot flying by eye needs:
/// where it happens (AN/DN, phase angle) and the orbit it leaves you in.
/// </summary>
public sealed record Maneuver(ManeuverKind Kind, double Ut, NodeBurn Burn, double PeriapsisAltitudeM, double ApoapsisAltitudeM)
{
    public double DeltaV => Burn.Total;

    /// <summary>Plane change: burning at the ascending node relative to the target (else the descending node).</summary>
    public bool AtAscendingNode { get; init; }

    /// <summary>Plane change: the angle between the two orbits' planes before the burn.</summary>
    public double RelativeInclinationDeg { get; init; }

    /// <summary>Phasing: the option flown.</summary>
    public PhasingOption? Phasing { get; init; }

    /// <summary>Transfer: how far the target is ahead of you, along your orbit, at the burn (0–360°).</summary>
    public double TargetAheadDeg { get; init; }

    /// <summary>Transfer: time from the burn to the meeting.</summary>
    public double FlightTimeS { get; init; }

    /// <summary>Match velocity: the distance to the target at the meeting (0 for an exact intercept).</summary>
    public double MissDistanceM { get; init; }
}

/// <summary>A craft or orbit to meet: its name and its orbit around the body everything happens at.</summary>
public sealed record RendezvousTarget(string Name, OrbitalElements Orbit);

/// <summary>Raise or lower the far side of your orbit for <paramref name="Orbits"/> laps. Orbits = 0 means "just wait".</summary>
public readonly record struct PhasingChoice(int Orbits, bool Higher)
{
    public static readonly PhasingChoice None = new(0, false);
}

/// <summary>
/// A phasing orbit: burn at the start, fly <see cref="Orbits"/> laps (each <see cref="PeriodS"/> long) and you're back at
/// the start point when the target is where the transfer needs it. See docs/MATH.md §4.3.
/// </summary>
/// <param name="BurnDv">Prograde (+) or retrograde (−) Δv of the burn into the phasing orbit.</param>
/// <param name="ExtraDv">Rough extra cost: the burn in, and the same again to undo it (folded into the transfer burn).</param>
public sealed record PhasingOption(int Orbits, bool Higher, double PeriodS, double PeriapsisAltitudeM, double ApoapsisAltitudeM,
    double BurnDv, double ExtraDv, double DepartureUt)
{
    public PhasingChoice Choice => new(Orbits, Higher);
}

/// <summary>
/// The textbook view of a leg, for flying by feel: circular, coplanar orbits and a Hohmann transfer.
/// <see cref="RequiredLeadDeg"/> is where the target must be (ahead of you) when you burn.
/// </summary>
public sealed record RendezvousGuide(
    double ChaserPeriodS,
    double TargetPeriodS,
    double TransferTimeS,
    double RequiredLeadDeg,
    double CurrentLeadDeg,
    double WaitS,
    double SynodicPeriodS,
    double TransferDv,
    double MatchDv,
    bool SameOrbit);

/// <summary>A transfer picked on the porkchop plot.</summary>
public sealed record InterceptPoint(double DepartureUt, double FlightTimeS) : IPorkchopPoint;

/// <summary>Everything about one leg: the burns in order, the rule-of-thumb guide and the choices that shaped it.</summary>
/// <param name="StartOrbit">The orbit you fly at <see cref="StartUt"/>, before the leg's first burn.</param>
public sealed record LegPlan(
    RendezvousTarget Target,
    OrbitalElements StartOrbit,
    double StartUt,
    double ArrivalUt,
    IReadOnlyList<Maneuver> Maneuvers,
    RendezvousGuide Guide,
    IReadOnlyList<PhasingOption> PhasingOptions,
    PhasingOption? Phasing,
    PorkchopPlot? Porkchop,
    InterceptPoint? Intercept,
    InterceptPoint? BestIntercept)
{
    public double TotalDv => Maneuvers.Sum(m => m.DeltaV);
    public bool IsCustomIntercept => Intercept is not null && BestIntercept is not null && Intercept != BestIntercept;
}

/// <summary>A launch site on a rotating body. Stock KSP's Kerbin starts rotated 90° at UT 0.</summary>
public sealed record LaunchSite(string Name, string BodyName, double LatitudeDeg, double LongitudeDeg, double BodyInitialRotationDeg)
{
    public static readonly LaunchSite Ksc = new("Kerbal Space Center", "Kerbin", -0.0972, -74.5575, 90);

    /// <summary>
    /// Where the site is in the fixed (inertial) frame orbits are measured in, as a longitude comparable with an orbit's
    /// LAN: λ = longitude + initial rotation + 360°·UT / sidereal day. See docs/MATH.md §4.5.
    /// </summary>
    public double InertialLongitudeDeg(CelestialBody body, double ut) =>
        Rendezvous.Wrap360(LongitudeDeg + BodyInitialRotationDeg + 360 * ut / body.RotationPeriodS);
}

/// <summary>
/// How the rocket gets to orbit: the circular parking orbit, how long after lift-off you're in it, and how far around
/// the planet (from the pad) that is. Tune the last two to your own ascents.
/// </summary>
public sealed record AscentProfile(double ParkingAltitudeM, double AscentTimeS = 360, double DownrangeDeg = 30)
{
    /// <summary>The average speed gained per second of a climb to orbit, from a typical Kerbin ascent (2,279 m/s in 6 minutes).</summary>
    public const double ClimbAccel = 6.33;

    /// <summary>The average ground speed over a climb, as a share of the orbital speed (Kerbin: 30° of 600 km in 6 minutes).</summary>
    public const double DownrangeShare = 0.38;

    /// <summary>
    /// A starting point for a climb from <paramref name="body"/>'s surface, to tune to your own: Kerbin's usual 80 km in 6
    /// minutes, 30° downrange; elsewhere the body's safe parking height, reached in v / <see cref="ClimbAccel"/> (2 to 15
    /// minutes), <see cref="DownrangeShare"/> of the orbital speed over that time downrange. docs/MATH.md §4.5.
    /// </summary>
    public static AscentProfile Typical(CelestialBody body)
    {
        if (body.Name == LaunchSite.Ksc.BodyName) return new AscentProfile(80_000);
        var h = body.DefaultParkingAltitudeM;
        var r = body.EquatorialRadiusM + h;
        var v = Math.Sqrt(body.Mu / r);
        var t = Math.Clamp(v / ClimbAccel, 120, 900);
        return new AscentProfile(h, t, DownrangeShare * v * t / r * 180 / Math.PI);
    }
}

public enum LaunchKind
{
    /// <summary>Lift off as the pad passes under the target's orbit going north: straight into its plane.</summary>
    AscendingPass,
    /// <summary>Lift off as the pad passes under the target's orbit going south: straight into its plane.</summary>
    DescendingPass,
    /// <summary>Lift off due east into an equatorial orbit at the best moment for phasing, and fix the plane in orbit.</summary>
    DueEast,
}

/// <summary>A lift-off time and heading, and the parking orbit it gives.</summary>
/// <param name="HeadingDeg">Compass heading to fly from the pad (Kerbin's spin already taken off).</param>
public sealed record LaunchOption(LaunchKind Kind, double LiftoffUt, double InsertionUt, double HeadingDeg, OrbitalElements ParkingOrbit);

public sealed record RendezvousRequest(
    CelestialBody Body,
    IReadOnlyList<RendezvousTarget> Targets,
    double EarliestUt,
    double StayS,
    RendezvousTarget? Chaser = null,
    LaunchSite? Site = null,
    AscentProfile? Ascent = null,
    double? DeorbitPeriapsisAltitudeM = null)
{
    public bool IsLaunch => Chaser is null;

    /// <summary>
    /// Debris sweep: after the deorbit burn the chaser lets go of the last target and climbs back to this periapsis
    /// (<see cref="DebrisSweep.ClimbBack"/>). Null: it stays docked and comes down with it.
    /// </summary>
    public double? ClimbPeriapsisAltitudeM { get; init; }

    /// <summary>
    /// The <see cref="Chaser"/> is around another body: a trip to <see cref="Body"/> comes first, arriving in the first
    /// target's plane (§4.6). Null when the chaser is already around <see cref="Body"/>.
    /// </summary>
    public TripStart? From { get; init; }
}

/// <summary>Where a rendezvous starts when the chaser is around another body than the targets: that body, and every body (for the route).</summary>
public sealed record TripStart(CelestialBody Body, IReadOnlyCollection<CelestialBody> Bodies);

/// <summary>The user's picks: which launch, which phasing orbit and which porkchop point per leg (null = the planner's choice).</summary>
public sealed record RendezvousChoices(int? Launch = null, IReadOnlyList<PhasingChoice?>? Phasing = null, IReadOnlyList<InterceptPoint?>? Intercepts = null)
{
    /// <summary>Which way of making the trip to the targets' body (an index into <see cref="RendezvousPlan.TripOptions"/>); null for the cheapest in all.</summary>
    public int? Trip { get; init; }

    public PhasingChoice? PhasingFor(int leg) => Phasing is { } p && leg < p.Count ? p[leg] : null;
    public InterceptPoint? InterceptFor(int leg) => Intercepts is { } p && leg < p.Count ? p[leg] : null;
}

public sealed record RendezvousPlan(IReadOnlyList<LaunchOption> LaunchOptions, int LaunchIndex, IReadOnlyList<LegPlan> Legs, Maneuver? Deorbit)
{
    public LaunchOption? Launch => LaunchIndex >= 0 && LaunchIndex < LaunchOptions.Count ? LaunchOptions[LaunchIndex] : null;

    /// <summary>The ways of making the trip to the targets' body, each with what meeting the first target costs after it (§4.6). Empty without a trip.</summary>
    public IReadOnlyList<TripToTarget> TripOptions { get; init; } = [];

    public int TripIndex { get; init; } = -1;

    /// <summary>The trip flown first, from the chaser's body; null when it starts around the targets' body.</summary>
    public TripOption? Trip => TripIndex >= 0 && TripIndex < TripOptions.Count ? TripOptions[TripIndex].Trip : null;

    /// <summary>Debris sweep: the chaser's own burn back up after letting go of the deorbited target; null otherwise.</summary>
    public Maneuver? Climb { get; init; }

    /// <summary>Every burn in orbit: the trip's, the legs', the deorbit and the climb back.</summary>
    public double OrbitalDv => (Trip?.DeltaV ?? 0) + Legs.Sum(l => l.TotalDv) + (Deorbit?.DeltaV ?? 0) + (Climb?.DeltaV ?? 0);
}

/// <summary>
/// One way of making the trip to the targets' body: the trip, the orbit its capture leaves the craft in, and the first
/// meeting from there. <see cref="Label"/> says what it's best at. When the meeting starts with a phasing orbit, the
/// capture goes straight onto it (§4.6), so <see cref="Captured"/> is the phasing orbit and <see cref="Leg"/> has no
/// phasing burn of its own.
/// </summary>
/// <param name="Parked">The round orbit a plain capture would give, just under the target: what the meeting is planned from.</param>
public sealed record TripToTarget(string Label, TripOption Trip, OrbitalElements Captured, LegPlan Leg, OrbitalElements Parked)
{
    public double MeetDv => Leg.TotalDv;
    public double MeetUt => Leg.ArrivalUt;
    public double TotalDv => Trip.DeltaV + MeetDv;

    /// <summary>The capture goes straight onto the meeting's phasing orbit.</summary>
    public bool CapturesIntoPhasing => Leg.Phasing is not null && Leg.Maneuvers.All(m => m.Phasing is null);
}

/// <summary>
/// Plans meeting craft in orbit around one body: match planes, phase (or wait), transfer, match velocity — for each
/// target in turn — then optionally deorbit the last one. The transfer is a Lambert intercept searched around the
/// Hohmann window, so it works for real (slightly eccentric, slightly tilted) orbits. See docs/MATH.md §4.1.
/// </summary>
public static class Rendezvous
{
    /// <summary>Planes closer than this are treated as matched.</summary>
    public const double PlaneToleranceDeg = 0.02;

    /// <summary>
    /// A plane change cheaper than this isn't flown on its own: the transfer burn's normal part and the match-velocity
    /// burn take up so small a tilt. See docs/MATH.md §4.2.
    /// </summary>
    public const double SmallPlaneChangeDv = 5;

    /// <summary>Orbits whose sizes differ by less than this fraction count as the same orbit (no Hohmann window: phase by laps).</summary>
    public const double SameOrbitFraction = 0.005;

    /// <summary>
    /// Earliest a burn is planned after the previous one (node time to node time): time to finish that burn, turn to the
    /// next node and set it up. See docs/MATH.md §4.1.
    /// </summary>
    public const double BurnGapS = 300;

    /// <summary>Waiting longer than this many of your orbits for a window makes the planner look at phasing orbits.</summary>
    public const double PhasingWaitOrbits = 3;

    /// <summary>How many departure times, spread over half the moon's orbit, a trip to meet a craft round another body tries (§4.6).</summary>
    public const int DepartureTries = 8;

    /// <summary>A "balanced" trip to meet a craft may cost this much more (a fraction) than the cheapest, to meet sooner.</summary>
    public const double BalancedExtra = 0.10;

    /// <summary>Phasing orbits are offered for 1 to this many laps (more laps: a smaller change, so cheaper, but slower).</summary>
    public const int MaxPhasingLaps = 6;

    private const double DegToRad = Math.PI / 180;
    private const double RadToDeg = 180 / Math.PI;
    private const double TwoPi = 2 * Math.PI;

    // ---------------- Whole route ----------------

    public static RendezvousPlan Plan(RendezvousRequest request, RendezvousChoices? choices = null)
    {
        choices ??= new RendezvousChoices();
        Validate(request);
        var body = request.Body;
        var first = request.Targets[0];

        IReadOnlyList<LaunchOption> launches = [];
        var launchIndex = -1;
        OrbitalElements chaser;
        double start;
        if (request.IsLaunch)
        {
            launches = LaunchOptions(request.Site!, body, request.Ascent!, first.Orbit, request.EarliestUt);
            if (launches.Count == 0) throw new ArgumentException("No launch opportunity found.");
            launchIndex = choices.Launch is { } pick && pick >= 0 && pick < launches.Count ? pick : BestLaunch(body, launches, first, choices);
            chaser = launches[launchIndex].ParkingOrbit;
            start = launches[launchIndex].InsertionUt + BurnGapS;
        }
        else
        {
            chaser = request.Chaser!.Orbit;
            start = request.EarliestUt;
        }

        // From around another body: the trip there first, into the first target's plane.
        IReadOnlyList<TripToTarget> trips = [];
        var tripIndex = -1;
        LegPlan? afterTrip = null;
        if (request.From is { } from)
        {
            var found = TripsToTarget(from, request.Chaser!, body, first, request.EarliestUt, choices.PhasingFor(0)).ToList();
            tripIndex = choices.Trip is { } t && t >= 0 && t < found.Count ? t : 0;
            // A transfer picked on the porkchop plot: the meeting (and so maybe the capture) planned again with it.
            if (choices.InterceptFor(0) is { } picked)
                found[tripIndex] = MeetAfterCapture(body, found[tripIndex].Trip, found[tripIndex].Parked, first, choices.PhasingFor(0), picked,
                    found[tripIndex].Label);
            trips = found;
            afterTrip = found[tripIndex].Leg;
        }

        var legs = new List<LegPlan>();
        for (var i = 0; i < request.Targets.Count; i++)
        {
            var leg = i == 0 && afterTrip is not null
                ? afterTrip
                : PlanLeg(body, chaser, request.Targets[i], start, choices.PhasingFor(i), choices.InterceptFor(i));
            legs.Add(leg);
            chaser = request.Targets[i].Orbit; // docked: you now fly the target's orbit
            start = leg.ArrivalUt + Math.Max(request.StayS, BurnGapS);
        }

        var deorbit = request.DeorbitPeriapsisAltitudeM is { } pe ? Deorbit(body, chaser, start, pe) : null;
        // Debris sweep: let go after the deorbit burn and climb back from the orbit it left both craft on.
        var climb = deorbit is not null && request.ClimbPeriapsisAltitudeM is { } climbPe
            ? DebrisSweep.ClimbBack(body, OrbitAfter(deorbit, chaser, body.Mu), deorbit.Ut + DebrisSweep.ReleaseS, climbPe)
            : null;
        return new RendezvousPlan(launches, launchIndex, legs, deorbit) { TripOptions = trips, TripIndex = tripIndex, Climb = climb };
    }

    /// <summary>
    /// The height to arrive at for meeting a craft: a little under it (a lower orbit catches up, §4.3), or over it when
    /// under would be too low to orbit safely. The gap is 5% of the target's height, 3 to 30 km.
    /// </summary>
    public static double MeetingAltitudeM(CelestialBody body, OrbitalElements target)
    {
        var height = Kepler.PeriapsisRadius(target) - body.EquatorialRadiusM;
        var gap = Math.Clamp(0.05 * height, 3_000, 30_000);
        var safe = body.DefaultParkingAltitudeM;
        return height - gap >= safe ? height - gap : Math.Max(safe, height + gap);
    }

    /// <summary>
    /// The ways of going from <paramref name="chaser"/> (around <paramref name="from"/>'s body) to <paramref name="body"/>
    /// for meeting <paramref name="target"/> there: each trip arrives in the target's plane at
    /// <see cref="MeetingAltitudeM"/> (or, when that can't be planned, at its inclination, then however it arrives), and
    /// the meeting is planned from the orbit its capture leaves. Cheapest in all first; then the one that meets soonest,
    /// when that's another. docs/MATH.md §4.6.
    /// </summary>
    public static IReadOnlyList<TripToTarget> TripsToTarget(TripStart from, RendezvousTarget chaser, CelestialBody body, RendezvousTarget target,
        double earliestUt, PhasingChoice? phasing = null)
    {
        if (from.Body.Id == body.Id) throw new ArgumentException($"{chaser.Name} is already around {body.Name}.");
        var altitude = MeetingAltitudeM(body, target.Orbit);
        string? problem = null;

        // Where the trip comes in from swings round with the moon it's to or from, and only a plane through that line of
        // approach can be had cheaply. So leaving at times spread over half the moon's orbit finds the one whose arrival
        // lines up with the target's plane. A trip across, between planets, keeps to its launch windows instead.
        var hops = TripPlanner.Route(from.Body, body, from.Bodies);
        var moon = hops.Any(h => h.Kind == HopKind.Across) ? null : from.Body.ParentId == body.Id ? from.Body : body;
        var starts = moon?.Orbit is { } moonOrbit && moon.ParentId is { } parentId && from.Bodies.FirstOrDefault(b => b.Id == parentId) is { } parent
            ? Enumerable.Range(0, DepartureTries).Select(i => earliestUt + i * Kepler.OrbitalPeriod(moonOrbit, parent.Mu) / 2 / DepartureTries).ToList()
            : [earliestUt];

        IReadOnlyList<TripOption> TripsFrom(double start)
        {
            foreach (var aim in new[] { ArrivalAim.InPlaneOf(target.Name, target.Orbit), ArrivalAim.Inclined(target.Orbit.InclinationDeg), null })
            {
                try { return TripPlanner.Options(from.Body, body, chaser.Orbit, start, altitude, from.Bodies, aim: aim); }
                catch (ArgumentException ex) { lock (starts) problem ??= ex.Message; }
            }
            return [];
        }

        TripToTarget? Meeting(TripOption option)
        {
            if (option.Legs[^1].Plan is not { Capture: not null } last || Hops.Captured(last, body) is not { } parked) return null;
            try { return MeetAfterCapture(body, option, parked, target, phasing); }
            catch (ArgumentException ex) { lock (starts) problem ??= ex.Message; return null; }
        }

        var found = starts.AsParallel().Select(start => (Start: start, Trips: TripsFrom(start).Select(Meeting).OfType<TripToTarget>().ToList())).ToList();
        // Then closer in round the cheapest start: a quarter and an eighth of the spacing either side.
        if (starts.Count > 1 && found.Where(f => f.Trips.Count > 0).MinBy(f => f.Trips.Min(t => t.TotalDv)) is { } bestStart)
        {
            var spacing = starts[1] - starts[0];
            found.AddRange(new[] { -0.25, -0.125, 0.125, 0.25 }.Select(f => bestStart.Start + f * spacing).Where(t => t >= earliestUt)
                .AsParallel().Select(start => (Start: start, Trips: TripsFrom(start).Select(Meeting).OfType<TripToTarget>().ToList())));
        }
        var trips = found.SelectMany(f => f.Trips).ToList();
        if (trips.Count == 0) throw new ArgumentException(problem ?? $"No way to meet {target.Name} found.");

        var cheapest = trips.MinBy(t => t.TotalDv)!;
        // Meetings within ten minutes of each other are as soon: the cheaper of them.
        var soonest = trips.OrderBy(t => Math.Floor(t.MeetUt / 600)).ThenBy(t => t.TotalDv).First();
        if (trips.Count == 1 || soonest == cheapest) return [cheapest with { Label = trips.Count == 1 ? "" : "Cheapest · meets soonest" }];
        // Between the two: the soonest meeting that costs at most BalancedExtra more than the cheapest.
        var balanced = trips.Where(t => t.TotalDv <= cheapest.TotalDv * (1 + BalancedExtra) && t.MeetUt < cheapest.MeetUt - 3_600)
            .MinBy(t => t.MeetUt);
        List<TripToTarget> named = [cheapest with { Label = "Cheapest" }];
        if (balanced is not null && balanced != soonest) named.Add(balanced with { Label = "Balanced" });
        named.Add(soonest with { Label = balanced == soonest ? "Balanced · meets soonest" : "Meets soonest" });
        return named;
    }

    /// <summary>
    /// The meeting with <paramref name="target"/> after <paramref name="option"/>'s capture, planned from
    /// <paramref name="parked"/> (the round orbit a plain capture gives). When it would start with a phasing burn right at
    /// the capture, the two are one burn: the capture slows the craft from its arriving path straight onto the phasing
    /// orbit, instead of onto the round orbit and then off it again. Otherwise the meeting starts a little after a plain
    /// capture, as before. docs/MATH.md §4.6.
    /// </summary>
    public static TripToTarget MeetAfterCapture(CelestialBody body, TripOption option, OrbitalElements parked, RendezvousTarget target,
        PhasingChoice? phasing = null, InterceptPoint? intercept = null, string label = "")
    {
        var mu = body.Mu;
        var last = option.Legs[^1].Plan;
        var capture = last.Capture ?? throw new ArgumentException($"The trip has no capture at {body.Name}.");

        var leg = PlanLeg(body, parked, target, capture.Ut, phasing, intercept);
        if (leg.Maneuvers.Count > 0 && leg.Maneuvers[0] is { Kind: ManeuverKind.Phasing } first && Math.Abs(first.Ut - capture.Ut) < 1)
        {
            var phasingOrbit = OrbitAfter(first, parked, mu);
            var trip = WithCapture(option, capture, last.Arrival.Path, phasingOrbit, mu,
                $"Capture onto a phasing orbit at {body.Name} ({Km(first.PeriapsisAltitudeM)} × {Km(first.ApoapsisAltitudeM)})",
                $"Captures straight onto the phasing orbit for meeting {target.Name}: {first.Phasing!.Orbits} lap{(first.Phasing.Orbits == 1 ? "" : "s")}, then the transfer.");
            return new TripToTarget(label, trip, phasingOrbit, leg with { StartOrbit = phasingOrbit, Maneuvers = leg.Maneuvers.Skip(1).ToList() }, parked);
        }

        // No phasing orbit to fold in: a plain capture, then the meeting a little after it.
        var plain = WithCapture(option, capture, last.Arrival.Path, parked, mu, capture.Title, capture.Note);
        leg = PlanLeg(body, parked, target, capture.Ut + BurnGapS, phasing, intercept);
        return new TripToTarget(label, plain, parked, leg, parked);
    }

    /// <summary><paramref name="option"/> with its last capture taking the craft from <paramref name="arriving"/> onto <paramref name="onto"/>.</summary>
    private static TripOption WithCapture(TripOption option, FlightBurn capture, OrbitalElements arriving, OrbitalElements onto, double mu,
        string title, string? note)
    {
        var before = Kepler.StateAt(arriving, mu, capture.Ut);
        var after = Kepler.StateAt(onto, mu, capture.Ut);
        var burn = capture with { Title = title, Note = note, Burn = NodeBurn.From(before, after.Velocity - before.Velocity) };
        var lastLeg = option.Legs[^1];
        return option with { Legs = [.. option.Legs.Take(option.Legs.Count - 1), lastLeg with { Plan = lastLeg.Plan with { Capture = burn } }] };
    }

    private static string Km(double m) => $"{m / 1000:0.#} km";

    /// <summary>The cheapest launch in orbital Δv; within 10 m/s of it, the one that arrives first.</summary>
    private static int BestLaunch(CelestialBody body, IReadOnlyList<LaunchOption> launches, RendezvousTarget first, RendezvousChoices choices)
    {
        var plans = launches.Select(l =>
        {
            try { return PlanLeg(body, l.ParkingOrbit, first, l.InsertionUt + BurnGapS, choices.PhasingFor(0)); }
            catch (ArgumentException) { return null; }
        }).ToList();
        var cheapest = plans.Where(p => p is not null).Select(p => p!.TotalDv).DefaultIfEmpty(double.NaN).Min();
        if (double.IsNaN(cheapest)) return 0;
        return plans.Select((p, i) => (p, i))
            .Where(x => x.p is not null && x.p.TotalDv <= cheapest + 10)
            .OrderBy(x => x.p!.ArrivalUt).First().i;
    }

    private static void Validate(RendezvousRequest r)
    {
        if (r.Targets.Count == 0) throw new ArgumentException("Pick a target to meet.");
        if (r.IsLaunch)
        {
            if (r.Site is null || r.Ascent is null) throw new ArgumentException("A launch needs a launch site and an ascent profile.");
            if (r.Site.BodyName != r.Body.Name)
                throw new ArgumentException($"{r.Site.Name} is on {r.Site.BodyName}; the targets orbit {r.Body.Name}. Start from a craft in orbit there.");
            if (r.Ascent.ParkingAltitudeM <= Math.Max(r.Body.AtmosphereHeightM, r.Body.HighestElevationM ?? 0))
                throw new ArgumentException("The parking orbit must be above the atmosphere.");
            if (r.Body.RotationPeriodS == 0) throw new ArgumentException($"{r.Body.Name} has no rotation period.");
        }
        foreach (var t in r.Targets.Append(r.Chaser).OfType<RendezvousTarget>())
            if (t.Orbit.Eccentricity is < 0 or >= 1 || t.Orbit.SemiMajorAxisM <= 0)
                throw new ArgumentException($"{t.Name} isn't in a closed orbit.");
    }

    // ---------------- One leg ----------------

    /// <summary>
    /// From <paramref name="chaser"/>'s orbit at <paramref name="startUt"/> to a standstill next to <paramref name="target"/>.
    /// </summary>
    /// <param name="phasing">null: the planner decides; <see cref="PhasingChoice.None"/>: wait in the current orbit.</param>
    /// <param name="intercept">A transfer picked on the porkchop plot; null for the cheapest.</param>
    public static LegPlan PlanLeg(CelestialBody body, OrbitalElements chaser, RendezvousTarget target, double startUt,
        PhasingChoice? phasing = null, InterceptPoint? intercept = null)
    {
        var mu = body.Mu;
        var maneuvers = new List<Maneuver>();
        var orbit = chaser;
        var t = startUt;

        // 1. Match planes at the cheaper of the next two crossings (unless it's so small the transfer takes it up).
        Maneuver? plane = null;
        if (RelativeInclinationDeg(orbit, target.Orbit, mu) > PlaneToleranceDeg
            && MatchPlane(body, orbit, target.Orbit, t) is var (tilt, tilted) && tilt.DeltaV >= SmallPlaneChangeDv)
        {
            plane = tilt;
            orbit = tilted;
        }

        // 2. Phase: wait for the window, or fly a phasing orbit to bring it sooner. After a plane change the phasing is
        // part of the same burn: one burn turns the craft into the target's plane at the phasing orbit's speed.
        var phaseAt = plane?.Ut ?? t;
        var guide = Guide(orbit, target.Orbit, mu, phaseAt);
        var options = PhasingOptions(body, orbit, target.Orbit, guide, phaseAt);
        var chosen = phasing switch
        {
            null => AutoPhasing(guide, options, phaseAt),
            { Orbits: 0 } => null,
            { } c => options.FirstOrDefault(o => o.Choice == c) ?? AutoPhasing(guide, options, phaseAt),
        };
        if (chosen is null && !double.IsFinite(guide.WaitS))
            chosen = options.OrderBy(o => o.ExtraDv).FirstOrDefault()
                ?? throw new ArgumentException($"You and {target.Name} fly in step, and no phasing orbit fits. Change orbit first.");

        double predicted, halfWindow, earliest;
        if (chosen is not null)
        {
            var state = Kepler.StateAt(orbit, mu, phaseAt);
            var dv = state.Velocity.Normalized * chosen.BurnDv;
            var after = new StateVector(state.Position, state.Velocity + dv);
            var phasingOrbit = Kepler.ElementsFrom(after, mu, phaseAt);
            if (plane is not null)
            {
                var before = Kepler.StateAt(chaser, mu, phaseAt);
                maneuvers.Add(Burn(ManeuverKind.PlaneChange, phaseAt, before, after.Velocity - before.Velocity, phasingOrbit, body) with
                {
                    AtAscendingNode = plane.AtAscendingNode,
                    RelativeInclinationDeg = plane.RelativeInclinationDeg,
                    Phasing = chosen,
                });
            }
            else maneuvers.Add(Burn(ManeuverKind.Phasing, phaseAt, state, dv, phasingOrbit, body) with { Phasing = chosen });
            orbit = phasingOrbit;
            predicted = chosen.DepartureUt;
            halfWindow = 0.5 * chosen.PeriodS;
            earliest = phaseAt + BurnGapS;
        }
        else
        {
            if (plane is not null) maneuvers.Add(plane);
            predicted = phaseAt + guide.WaitS;
            halfWindow = Math.Min(0.5 * guide.SynodicPeriodS, Math.Max(guide.ChaserPeriodS, guide.TargetPeriodS));
            earliest = plane is null ? t : plane.Ut + BurnGapS;
        }

        // 3. Transfer: Lambert intercepts around the predicted window; the cheapest (or the one picked) is flown. Sharing the
        // target's orbit, the phasing lap has already brought you to it: a short hop of a quarter to under half an orbit
        // closes what's left (a half-orbit hop would be a 180° transfer, which Lambert can't solve).
        var depStart = Math.Max(earliest, predicted - halfWindow);
        var depEnd = Math.Max(depStart + 60, predicted + halfWindow);
        var (tofMin, tofMax) = guide.SameOrbit
            ? (0.15 * guide.TargetPeriodS, 0.45 * guide.TargetPeriodS)
            : (0.5 * guide.TransferTimeS, 1.5 * guide.TransferTimeS);
        var floor = LowestPassRadiusM(body);
        var plot = Porkchop(orbit, target.Orbit, mu, depStart, depEnd, tofMin, tofMax, floor);
        var best = Refine(orbit, target.Orbit, mu, plot, earliest, floor);
        var flown = intercept is not null && Cost(orbit, target.Orbit, mu, intercept.DepartureUt, intercept.FlightTimeS, floor) is { } c2 && double.IsFinite(c2)
            ? intercept : best;

        var (transfer, arrival) = Intercept(body, orbit, target.Orbit, flown.DepartureUt, flown.FlightTimeS);
        if (transfer.DeltaV >= 0.05) maneuvers.Add(transfer); // a phasing orbit can already lead straight to the target
        maneuvers.Add(arrival);
        return new LegPlan(target, chaser, startUt, arrival.Ut, maneuvers, guide, options, chosen, plot, flown, best);
    }

    /// <summary>The orbit you're on after flying <paramref name="burn"/> from <paramref name="before"/> (node axes as in <see cref="NodeBurn.From"/>).</summary>
    public static OrbitalElements OrbitAfter(Maneuver burn, OrbitalElements before, double mu) => OrbitAfter(burn.Ut, burn.Burn, before, mu);

    /// <summary>The orbit you're on after burning <paramref name="burn"/> at <paramref name="ut"/>.</summary>
    public static OrbitalElements OrbitAfter(double ut, NodeBurn burn, OrbitalElements before, double mu)
    {
        var s = Kepler.StateAt(before, mu, ut);
        var prograde = s.Velocity.Normalized;
        var normal = Vector3d.Cross(s.Position, s.Velocity).Normalized;
        var radial = Vector3d.Cross(prograde, normal);
        var v = s.Velocity + prograde * burn.Prograde + normal * burn.Normal + radial * burn.Radial;
        return Kepler.ElementsFrom(new StateVector(s.Position, v), mu, ut);
    }

    /// <summary>Angle between the two orbits' planes (angle between their angular-momentum vectors).</summary>
    public static double RelativeInclinationDeg(OrbitalElements a, OrbitalElements b, double mu) =>
        Vector3d.Angle(Normal(a, mu), Normal(b, mu)) * RadToDeg;

    private static Vector3d Normal(OrbitalElements orbit, double mu) => OrbitNormal(orbit, mu);

    /// <summary>
    /// The direction of an orbit's angular momentum: the normal of its plane, on the side it goes round anticlockwise
    /// from. The body's gravity only scales the speed, so any positive <paramref name="mu"/> gives the same direction.
    /// </summary>
    public static Vector3d OrbitNormal(OrbitalElements orbit, double mu = 1)
    {
        var s = Kepler.StateAt(orbit, mu, orbit.EpochS);
        return Vector3d.Cross(s.Position, s.Velocity).Normalized;
    }

    /// <summary>
    /// The burn at a crossing of the two planes that turns your velocity into the target's plane, keeping its speed and
    /// climb angle: Δv = 2·v_h·sin(Δi/2) for the horizontal part v_h. The cheaper of the next two crossings. docs/MATH.md §4.2.
    /// </summary>
    public static (Maneuver Burn, OrbitalElements After) MatchPlane(CelestialBody body, OrbitalElements chaser, OrbitalElements target, double afterUt)
    {
        var mu = body.Mu;
        var targetNormal = Normal(target, mu);
        var relInc = RelativeInclinationDeg(chaser, target, mu);

        (Maneuver Burn, OrbitalElements After)? best = null;
        foreach (var ut in PlaneCrossings(chaser, targetNormal, mu, afterUt).Take(2))
        {
            var s = Kepler.StateAt(chaser, mu, ut);
            var rHat = s.Position.Normalized;
            var vr = Vector3d.Dot(s.Velocity, rHat);
            var vh = (s.Velocity - rHat * vr).Length;
            var along = Vector3d.Cross(targetNormal, rHat);
            var newVelocity = rHat * vr + along * vh;
            var after = Kepler.ElementsFrom(new StateVector(s.Position, newVelocity), mu, ut);
            var burn = Burn(ManeuverKind.PlaneChange, ut, s, newVelocity - s.Velocity, after, body) with
            {
                AtAscendingNode = Vector3d.Dot(s.Velocity, targetNormal) > 0,
                RelativeInclinationDeg = relInc,
            };
            if (best is null || burn.DeltaV < best.Value.Burn.DeltaV - 0.01) best = (burn, after);
        }
        return best ?? throw new ArgumentException("Couldn't find where the orbits' planes cross.");
    }

    /// <summary>The first time after <paramref name="afterUt"/> that <paramref name="chaser"/> crosses <paramref name="target"/>'s plane, or null if it doesn't within an orbit.</summary>
    public static double? NextPlaneCrossingUt(CelestialBody body, OrbitalElements chaser, OrbitalElements target, double afterUt) =>
        PlaneCrossings(chaser, Normal(target, body.Mu), body.Mu, afterUt).Select(ut => (double?)ut).FirstOrDefault();

    /// <summary>Times within one orbit after <paramref name="afterUt"/> that the chaser passes through the plane with normal <paramref name="planeNormal"/>, in order.</summary>
    private static IEnumerable<double> PlaneCrossings(OrbitalElements chaser, Vector3d planeNormal, double mu, double afterUt)
    {
        var period = Kepler.OrbitalPeriod(chaser, mu);
        double Side(double ut) => Vector3d.Dot(Kepler.StateAt(chaser, mu, ut).Position, planeNormal);

        const int samples = 360;
        for (var k = 0; k < samples; k++)
        {
            double t0 = afterUt + period * k / samples, t1 = afterUt + period * (k + 1) / samples;
            double s0 = Side(t0), s1 = Side(t1);
            if (Math.Sign(s0) == Math.Sign(s1) || s1 == 0) continue;
            for (var i = 0; i < 60; i++)
            {
                var mid = (t0 + t1) / 2;
                if (Math.Sign(Side(mid)) == Math.Sign(s0)) t0 = mid; else t1 = mid;
            }
            yield return (t0 + t1) / 2;
        }
    }

    /// <summary>
    /// Hohmann rule of thumb from your orbit's size a₁ to the target's a₂: transfer time t_H = π√(((a₁+a₂)/2)³/μ),
    /// lead angle φ = 180° − n₂·t_H, and the wait until the target is φ ahead. See docs/MATH.md §4.3.
    /// </summary>
    public static RendezvousGuide Guide(OrbitalElements chaser, OrbitalElements target, double mu, double ut)
    {
        var a1 = chaser.SemiMajorAxisM;
        var a2 = target.SemiMajorAxisM;
        var n1 = Math.Sqrt(mu / (a1 * a1 * a1));
        var n2 = Math.Sqrt(mu / (a2 * a2 * a2));
        var hohmann = OrbitMath.Hohmann(mu, a1, a2);
        var sameOrbit = Math.Abs(a2 - a1) < SameOrbitFraction * a2;

        var lead = sameOrbit ? 0 : WrapPi(Math.PI - n2 * hohmann.TransferTimeS);
        var current = LeadAngle(Kepler.StateAt(chaser, mu, ut), Kepler.StateAt(target, mu, ut).Position);
        var rate = n2 - n1; // how fast the lead angle changes
        var wait = Math.Abs(rate) < 1e-12 ? double.PositiveInfinity
            : rate < 0 ? Wrap2Pi(current - lead) / -rate
            : Wrap2Pi(lead - current) / rate;
        var synodic = Math.Abs(rate) < 1e-12 ? double.PositiveInfinity : TwoPi / Math.Abs(rate);
        if (synodic > 1e3 * TwoPi / Math.Min(n1, n2)) (wait, synodic) = (double.PositiveInfinity, double.PositiveInfinity);

        return new RendezvousGuide(TwoPi / n1, TwoPi / n2, hohmann.TransferTimeS, Wrap360(lead * RadToDeg), current * RadToDeg,
            wait, synodic, hohmann.Dv1, hohmann.Dv2, sameOrbit);
    }

    /// <summary>
    /// Phasing orbits that bring the target to the lead angle after k laps (k = 1…6), one a little lower (faster) and one
    /// a little higher (slower) than your orbit: T_p = (Δ + 2π·m)/(n₂·k) with Δ = (φ − θ₀) mod 2π. docs/MATH.md §4.3.
    /// Options that dip into the atmosphere or leave the sphere of influence are left out.
    /// </summary>
    public static IReadOnlyList<PhasingOption> PhasingOptions(CelestialBody body, OrbitalElements chaser, OrbitalElements target,
        RendezvousGuide guide, double ut)
    {
        var mu = body.Mu;
        var state = Kepler.StateAt(chaser, mu, ut);
        var r = state.Position.Length;
        var speed = state.Velocity.Length;
        var n2 = TwoPi / guide.TargetPeriodS;
        var delta = Wrap2Pi((guide.RequiredLeadDeg - guide.CurrentLeadDeg) * DegToRad);
        var floor = LowestPassRadiusM(body) - body.EquatorialRadiusM;

        var options = new List<PhasingOption>();
        for (var k = 1; k <= MaxPhasingLaps; k++)
        {
            var x = k * guide.ChaserPeriodS / guide.TargetPeriodS - delta / TwoPi;
            var m = Math.Floor(x);
            foreach (var (laps, higher) in new[] { (m, false), (m + 1, true) })
            {
                if (laps < 0) continue;
                var period = (delta + TwoPi * laps) / (n2 * k);
                if (period <= 0) continue;
                var a = OrbitMath.SemiMajorAxisFromPeriod(mu, period);
                if (2 / r - 1 / a <= 0) continue;
                var newSpeed = Math.Sqrt(mu * (2 / r - 1 / a));
                var after = Kepler.ElementsFrom(new StateVector(state.Position, state.Velocity.Normalized * newSpeed), mu, ut);
                var pe = after.SemiMajorAxisM * (1 - after.Eccentricity) - body.EquatorialRadiusM;
                var ap = after.SemiMajorAxisM * (1 + after.Eccentricity) - body.EquatorialRadiusM;
                if (pe < floor || ap + body.EquatorialRadiusM >= body.SoiRadiusM) continue;
                var burn = newSpeed - speed;
                options.Add(new PhasingOption(k, higher, period, pe, ap, burn, 2 * Math.Abs(burn), ut + k * period));
            }
        }
        return options;
    }

    /// <summary>
    /// Wait when the window comes within a few orbits; otherwise the cheapest phasing orbit that still gets there sooner
    /// than waiting (null if none does).
    /// </summary>
    private static PhasingOption? AutoPhasing(RendezvousGuide guide, IReadOnlyList<PhasingOption> options, double ut)
    {
        if (guide.WaitS <= PhasingWaitOrbits * guide.ChaserPeriodS) return null;
        return options.Where(o => o.DepartureUt < ut + guide.WaitS).OrderBy(o => o.ExtraDv).FirstOrDefault();
    }

    // ---------------- Lambert intercept ----------------

    /// <summary>
    /// The lowest a path may pass round <paramref name="body"/>: 1 km over its atmosphere, or over its highest peak on a body
    /// without air. A transfer that dips lower would be slowed by the air (or hit a mountain) and miss. docs/MATH.md §4.4.
    /// </summary>
    public static double LowestPassRadiusM(CelestialBody body) =>
        body.EquatorialRadiusM + Math.Max(body.AtmosphereHeightM, body.HighestElevationM ?? 0) + 1_000;

    /// <summary>Δv of leaving the chaser's orbit at <paramref name="dep"/> and matching the target after <paramref name="tof"/>; NaN when unsolvable.</summary>
    private static double Cost(OrbitalElements chaser, OrbitalElements target, double mu, double dep, double tof, double floorRadiusM)
    {
        var c = Kepler.StateAt(chaser, mu, dep);
        var tgt = Kepler.StateAt(target, mu, dep + tof);
        if (Solve(c, tgt.Position, dep, tof, mu, floorRadiusM) is not { } s) return double.NaN;
        return (s.DepartureVelocity - c.Velocity).Length + (tgt.Velocity - s.ArrivalVelocity).Length;
    }

    /// <summary>
    /// Lambert's problem, prograde about the chaser's orbit, keeping only answers that really arrive: next to a 180° transfer
    /// the transfer plane is undefined and the formulas divide by almost zero, so the result is flown (propagated) and
    /// rejected if it ends more than 10 m from where it should. A path that passes its periapsis below
    /// <paramref name="floorRadiusM"/> on the way (into the air, or the ground) is rejected too.
    /// </summary>
    private static Lambert.Solution? Solve(StateVector chaser, Vector3d arrival, double dep, double tof, double mu, double floorRadiusM)
    {
        var h = Vector3d.Cross(chaser.Position, chaser.Velocity);
        if (Lambert.Solve(chaser.Position, arrival, tof, mu, h) is not { } s) return null;
        var departing = new StateVector(chaser.Position, s.DepartureVelocity);
        if (!double.IsFinite(s.DepartureVelocity.Length) || 2 / chaser.Position.Length - s.DepartureVelocity.Length * s.DepartureVelocity.Length / mu <= 0)
            return null; // not a closed orbit
        var path = Kepler.ElementsFrom(departing, mu, dep);
        var flown = Kepler.StateAt(path, mu, dep + tof).Position;
        if ((flown - arrival).Length > 10) return null;
        return DipsBelow(path, mu, dep, dep + tof, floorRadiusM) ? null : s;
    }

    /// <summary>
    /// The path comes lower than <paramref name="floorRadiusM"/> between <paramref name="fromUt"/> and <paramref name="toUt"/>.
    /// Between its ends the height only dips below both by passing periapsis, so that's the one point to check. When an end
    /// is itself under the floor (a craft already that low), the floor is that end's height instead.
    /// </summary>
    public static bool DipsBelow(OrbitalElements path, double mu, double fromUt, double toUt, double floorRadiusM)
    {
        var rp = Kepler.PeriapsisRadius(path);
        var lowestEnd = Math.Min(Kepler.StateAt(path, mu, fromUt).Position.Length, Kepler.StateAt(path, mu, toUt).Position.Length);
        if (rp >= Math.Min(floorRadiusM, lowestEnd) - 1) return false;
        return Kepler.NextPeriapsisUt(path, mu, fromUt) is { } pe && pe < toUt;
    }

    private static PorkchopPlot Porkchop(OrbitalElements chaser, OrbitalElements target, double mu, double depStart, double depEnd,
        double tofMin, double tofMax, double floorRadiusM, int columns = 100, int rows = 60)
    {
        var grid = new double[columns * rows];
        Parallel.For(0, columns, col =>
        {
            var dep = depStart + (depEnd - depStart) * col / (columns - 1);
            for (var row = 0; row < rows; row++)
                grid[row * columns + col] = Cost(chaser, target, mu, dep, tofMin + (tofMax - tofMin) * row / (rows - 1), floorRadiusM);
        });
        return new PorkchopPlot(depStart, depEnd, tofMin, tofMax, columns, rows, grid);
    }

    /// <summary>
    /// The cheapest intercept (transfer + match-velocity Δv) leaving between <paramref name="depStart"/> and
    /// <paramref name="depEnd"/> with a flight time in the given range. Searching, not fixing the times, steers clear of
    /// the 180° transfer, where a tiny tilt between the orbits makes Lambert's answer enormous. docs/MATH.md §8.2.
    /// Paths passing below <paramref name="floorRadiusM"/> (see <see cref="LowestPassRadiusM"/>) are left out.
    /// </summary>
    public static InterceptPoint CheapestIntercept(OrbitalElements chaser, OrbitalElements target, double mu, double depStart, double depEnd,
        double tofMin, double tofMax, double floorRadiusM) =>
        Refine(chaser, target, mu, Porkchop(chaser, target, mu, depStart, Math.Max(depEnd, depStart + 1), Math.Max(60, tofMin), Math.Max(tofMin + 1, tofMax),
            floorRadiusM, 40, 30), depStart, floorRadiusM);

    /// <summary>The cheapest grid cell, then a few rounds of zooming in around it (as in the Transfer Planner).</summary>
    private static InterceptPoint Refine(OrbitalElements chaser, OrbitalElements target, double mu, PorkchopPlot plot, double earliest, double floorRadiusM)
    {
        var bestCost = double.PositiveInfinity;
        double bestDep = 0, bestTof = 0;
        for (var r = 0; r < plot.Rows; r++)
        for (var c = 0; c < plot.Columns; c++)
            if (plot[c, r] < bestCost) (bestCost, bestDep, bestTof) = (plot[c, r], plot.DepartureAt(c), plot.FlightTimeAt(r));
        if (double.IsPositiveInfinity(bestCost)) throw new ArgumentException("No intercept found in this window.");

        double depStep = (plot.DepartureEndUt - plot.DepartureStartUt) / (plot.Columns - 1);
        double tofStep = (plot.FlightTimeMaxS - plot.FlightTimeMinS) / (plot.Rows - 1);
        for (var iteration = 0; iteration < 8; iteration++)
        {
            double centreDep = bestDep, centreTof = bestTof;
            for (var i = -5; i <= 5; i++)
            for (var j = -5; j <= 5; j++)
            {
                var dep = Math.Max(earliest, centreDep + i * depStep / 5);
                var tof = Math.Max(60, centreTof + j * tofStep / 5);
                var cost = Cost(chaser, target, mu, dep, tof, floorRadiusM);
                if (cost < bestCost) (bestCost, bestDep, bestTof) = (cost, dep, tof);
            }
            depStep /= 3;
            tofStep /= 3;
        }
        return new InterceptPoint(bestDep, bestTof);
    }

    /// <summary>The transfer burn and the match-velocity burn of a Lambert intercept. docs/MATH.md §4.4.</summary>
    public static (Maneuver Transfer, Maneuver Match) Intercept(CelestialBody body, OrbitalElements chaser, OrbitalElements target,
        double departureUt, double flightTimeS)
    {
        var mu = body.Mu;
        var c = Kepler.StateAt(chaser, mu, departureUt);
        var arrivalUt = departureUt + flightTimeS;
        var tgt = Kepler.StateAt(target, mu, arrivalUt);
        var s = Solve(c, tgt.Position, departureUt, flightTimeS, mu, LowestPassRadiusM(body))
                ?? throw new ArgumentException($"No intercept for that departure and flight time that stays clear of {body.Name}'s " +
                                               (body.AtmosphereHeightM > 0 ? "atmosphere." : "surface."));

        var transferOrbit = Kepler.ElementsFrom(new StateVector(c.Position, s.DepartureVelocity), mu, departureUt);
        var lead = LeadAngle(c, Kepler.StateAt(target, mu, departureUt).Position) * RadToDeg;
        var transfer = Burn(ManeuverKind.Transfer, departureUt, c, s.DepartureVelocity - c.Velocity, transferOrbit, body) with
        {
            TargetAheadDeg = lead,
            FlightTimeS = flightTimeS,
        };
        var arriving = new StateVector(tgt.Position, s.ArrivalVelocity);
        var match = Burn(ManeuverKind.MatchVelocity, arrivalUt, arriving, tgt.Velocity - s.ArrivalVelocity, target, body);
        return (transfer, match);
    }

    // ---------------- Launch ----------------

    /// <summary>
    /// Lift-off opportunities in the next two sidereal days: each time the pad passes under the target's plane (straight into
    /// it — heading from sin β = cos i), plus a due-east launch timed for the shortest wait in orbit. docs/MATH.md §4.5.
    /// </summary>
    public static IReadOnlyList<LaunchOption> LaunchOptions(LaunchSite site, CelestialBody body, AscentProfile ascent,
        OrbitalElements target, double earliestUt)
    {
        var mu = body.Mu;
        var radius = body.EquatorialRadiusM + ascent.ParkingAltitudeM;
        var orbitSpeed = Math.Sqrt(mu / radius);
        var day = body.RotationPeriodS;
        var spin = TwoPi * body.EquatorialRadiusM * Math.Cos(site.LatitudeDeg * DegToRad) / day; // surface speed, signed with rotation
        var degPerSecond = 360 / day;
        var options = new List<LaunchOption>();

        OrbitalElements Parking(double inclinationDeg, double lanDeg, double argumentOfLatitudeDeg, double insertionUt) =>
            new(radius, 0, inclinationDeg, Wrap360(lanDeg), 0, Wrap360(argumentOfLatitudeDeg) * DegToRad, insertionUt);

        double SurfaceHeading(double inertialAzimuthDeg)
        {
            var east = orbitSpeed * Math.Sin(inertialAzimuthDeg * DegToRad) - spin;
            var north = orbitSpeed * Math.Cos(inertialAzimuthDeg * DegToRad);
            return Wrap360(Math.Atan2(east, north) * RadToDeg);
        }

        var inclination = target.InclinationDeg;
        if (inclination is > 0.2 and < 179.8)
        {
            foreach (var ascending in new[] { true, false })
            {
                var nodeLongitude = target.LongitudeOfAscendingNodeDeg + (ascending ? 0 : 180);
                var gap = Wrap360((nodeLongitude - site.InertialLongitudeDeg(body, earliestUt)) * Math.Sign(degPerSecond));
                for (var n = 0; n < 2; n++)
                {
                    var liftoff = earliestUt + (gap + 360 * n) / Math.Abs(degPerSecond);
                    var insertion = liftoff + ascent.AscentTimeS;
                    var azimuth = ascending ? 90 - inclination : 90 + inclination;
                    options.Add(new LaunchOption(ascending ? LaunchKind.AscendingPass : LaunchKind.DescendingPass, liftoff, insertion,
                        SurfaceHeading(azimuth), Parking(inclination, target.LongitudeOfAscendingNodeDeg, (ascending ? 0 : 180) + ascent.DownrangeDeg, insertion)));
                }
            }
        }

        // Due east: any time works for the plane, so time it for the shortest wait once in orbit.
        double bestArrival = double.PositiveInfinity, bestLiftoff = earliestUt;
        for (var liftoff = earliestUt; liftoff <= earliestUt + Math.Abs(day); liftoff += 30)
        {
            var insertion = liftoff + ascent.AscentTimeS;
            var parking = Parking(0, 0, site.InertialLongitudeDeg(body, liftoff) + ascent.DownrangeDeg, insertion);
            var guide = Guide(parking, target, mu, insertion);
            var arrival = insertion + (double.IsFinite(guide.WaitS) ? guide.WaitS : 1e12) + guide.TransferTimeS;
            if (arrival < bestArrival) (bestArrival, bestLiftoff) = (arrival, liftoff);
        }
        var eastInsertion = bestLiftoff + ascent.AscentTimeS;
        options.Add(new LaunchOption(LaunchKind.DueEast, bestLiftoff, eastInsertion, SurfaceHeading(90),
            Parking(0, 0, site.InertialLongitudeDeg(body, bestLiftoff) + ascent.DownrangeDeg, eastInsertion)));

        return options.OrderBy(o => o.LiftoffUt).ToList();
    }

    // ---------------- Deorbit ----------------

    /// <summary>
    /// A retrograde burn at the next apoapsis (right away for a circular orbit) that drops the periapsis to
    /// <paramref name="periapsisAltitudeM"/>: Δv = v_a − √(2μ·r_p / (r_a·(r_a + r_p))). docs/MATH.md §2.5.
    /// </summary>
    public static Maneuver Deorbit(CelestialBody body, OrbitalElements orbit, double afterUt, double periapsisAltitudeM)
    {
        var mu = body.Mu;
        var ut = orbit.Eccentricity < 0.002 ? afterUt : Kepler.NextTimeAtMeanAnomaly(orbit, mu, afterUt, Math.PI);
        var s = Kepler.StateAt(orbit, mu, ut);
        var ra = s.Position.Length;
        var rp = body.EquatorialRadiusM + periapsisAltitudeM;
        if (rp >= ra) throw new ArgumentException("The deorbit periapsis must be below the orbit.");
        var newSpeed = Math.Sqrt(2 * mu * rp / (ra * (ra + rp)));
        var dv = s.Velocity.Normalized * (newSpeed - s.Velocity.Length);
        var after = Kepler.ElementsFrom(new StateVector(s.Position, s.Velocity + dv), mu, ut);
        return Burn(ManeuverKind.Deorbit, ut, s, dv, after, body);
    }

    // ---------------- Helpers ----------------

    /// <summary>
    /// How far the target is ahead of the chaser along the chaser's orbit, radians in [0, 2π): the angle from the
    /// chaser's position to the target's, measured in the direction of motion.
    /// </summary>
    public static double LeadAngle(StateVector chaser, Vector3d targetPosition)
    {
        var radial = chaser.Position.Normalized;
        var normal = Vector3d.Cross(chaser.Position, chaser.Velocity).Normalized;
        var ahead = Vector3d.Cross(normal, radial);
        return Wrap2Pi(Math.Atan2(Vector3d.Dot(targetPosition, ahead), Vector3d.Dot(targetPosition, radial)));
    }

    private static Maneuver Burn(ManeuverKind kind, double ut, StateVector before, Vector3d dv, OrbitalElements after, CelestialBody body) =>
        new(kind, ut, NodeBurn.From(before, dv),
            after.SemiMajorAxisM * (1 - after.Eccentricity) - body.EquatorialRadiusM,
            after.SemiMajorAxisM * (1 + after.Eccentricity) - body.EquatorialRadiusM);

    internal static double Wrap360(double deg) => (deg % 360 + 360) % 360;
    private static double Wrap2Pi(double rad) => (rad % TwoPi + TwoPi) % TwoPi;
    private static double WrapPi(double rad) => Wrap2Pi(rad + Math.PI) - Math.PI;
}
