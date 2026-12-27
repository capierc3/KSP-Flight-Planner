using System.Globalization;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core.Dispatch;

public enum TripKind { LiftOff, Meet, Land }

/// <summary>
/// A trip an automation needs, as the add-on asks for it (PlannerDispatcher.Requests): whose, from where, to what, and the
/// Δv the craft has. <see cref="Token"/> goes back with the plan, so one made for an older step is refused.
/// </summary>
/// <param name="Go">Fly it; false: only say what it would be, for the player's yes.</param>
/// <param name="Twr">Thrust over its weight on the body's surface; 0 with no engine.</param>
public sealed record TripRequest(string AutomationId, int Token, bool Go, TripKind Kind, double Now, string Craft, string Target, double DeltaV, double Twr,
    string FromBody, string ToBody)
{
    /// <summary>The craft's orbit (null on the ground), and the target's (null for a pad).</summary>
    public OrbitalElements? FromOrbit { get; init; }
    public OrbitalElements? ToOrbit { get; init; }

    /// <summary>Where it stands, or the pad: latitude and longitude (degrees) and height (m).</summary>
    public (double LatitudeDeg, double LongitudeDeg, double HeightM) Ground { get; init; }

    /// <summary>One of the add-on's tab-separated lines; null if it can't be read.</summary>
    public static TripRequest? Parse(string line)
    {
        var f = line.Split('\t');
        if (f.Length < 25) return null;
        try
        {
            double D(int i) => double.Parse(f[i], NumberStyles.Float, CultureInfo.InvariantCulture);
            OrbitalElements Orbit(int i) => new SavedOrbit(D(i), D(i + 1), D(i + 2), D(i + 3), D(i + 4), D(i + 5), D(i + 6), -1, null).ToElements();
            (double, double, double) Spot(int i) => (D(i), D(i + 1), D(i + 2));
            string Body(int i) => f[i] == "Sun" ? "Kerbol" : f[i];
            TripKind? kind = f[3] switch { "liftoff" => TripKind.LiftOff, "meet" => TripKind.Meet, "land" => TripKind.Land, _ => null };
            if (kind is not { } k) return null;
            return new TripRequest(f[0], int.Parse(f[1], CultureInfo.InvariantCulture), f[2] == "1", k, D(4), f[5], f[6], D(7), D(8), Body(9), Body(17))
            {
                FromOrbit = k == TripKind.LiftOff ? null : Orbit(10),
                ToOrbit = k == TripKind.Land ? null : Orbit(18),
                Ground = k == TripKind.LiftOff ? Spot(10) : k == TripKind.Land ? Spot(18) : default,
            };
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>A planned trip: in words, when it starts, and the one of the three it is.</summary>
public sealed record TripPlan(string Text, double StartUt)
{
    public LiftOffOption? LiftOff { get; init; }
    public LandingOption? Landing { get; init; }
    public RouteTrip? Meeting { get; init; }

    /// <summary>When it meets its target or lands (game time).</summary>
    public double EndUt => LiftOff?.MeetUt ?? Landing?.LandingUt ?? Meeting?.MeetUt ?? StartUt;
}

/// <summary>
/// Plans an automation's trips (docs/DISPATCHER.md "Trips"): the cheapest that fits the craft's fuel, with the same planning
/// and margins as From here. Throws <see cref="ArgumentException"/>, saying why, when there's none.
/// </summary>
public static class TripDesk
{
    /// <summary>A lift-off this little dearer than the cheapest (m/s) but sooner is taken instead.</summary>
    public const double SoonerDv = 10;

    /// <summary>The Δv the climb takes over the map's figure, for steering and gravity.</summary>
    public const double ClimbMargin = 0.15;

    public static TripPlan Plan(TripRequest r, IReadOnlyDictionary<string, CelestialBody> bodies, double leadS, double? initialRotationDeg, SurfaceBake? bake = null)
    {
        if (!bodies.TryGetValue(r.FromBody, out var from) || !bodies.TryGetValue(r.ToBody, out var to))
            throw new ArgumentException($"The planner doesn't know {r.FromBody} or {r.ToBody}.");
        return r.Kind switch
        {
            TripKind.LiftOff => LiftOff(r, from, to, leadS, initialRotationDeg),
            TripKind.Land => Land(r, from, to, leadS, initialRotationDeg, bake),
            _ => Meet(r, from, to, bodies, leadS),
        };
    }

    private static string N(double x) => x.ToString("N0", CultureInfo.InvariantCulture);

    private static string In(double seconds) => GameCalendar.Kerbin.FormatDuration(Math.Max(0, seconds));

    private static string When(double ut) => GameCalendar.Kerbin.FormatDate(ut);

    private static double Rotation(double? deg, CelestialBody body) =>
        deg ?? throw new ArgumentException($"{body.Name}'s rotation isn't known: connect to KSP, or bake {body.Name} with KSP › Bake Surface Data.");

    private static TripPlan LiftOff(TripRequest r, CelestialBody from, CelestialBody to, double leadS, double? rotation)
    {
        if (from.Id != to.Id) throw new ArgumentException($"{r.Craft} is on {from.Name} and {r.Target} is round {to.Name}: an automation only lifts off to a craft round the same body for now.");
        var ways = LiftOffs.ToMeet(from, r.Craft, r.Ground.LatitudeDeg, r.Ground.LongitudeDeg, Rotation(rotation, from), new RendezvousTarget(r.Target, r.ToOrbit!), r.Now + leadS)
            .Where(o => o.TotalDv is not null).ToList();
        if (ways.Count == 0) throw new ArgumentException($"No lift-off to meet {r.Target} could be worked out.");
        static double Need(LiftOffOption o) => o.ClimbDv * (1 + ClimbMargin) + RouteReplan.WithMargin(o.MeetDv!.Value);
        var least = ways.Min(Need);
        if (least > r.DeltaV) throw new ArgumentException($"{r.Craft} has {N(r.DeltaV)} m/s of fuel; the cheapest way up to {r.Target} needs {N(least)} m/s with the margin.");
        var best = ways.Where(o => Need(o) <= Math.Min(least + SoonerDv, r.DeltaV)).MinBy(o => o.Launch.LiftoffUt)!;
        return new TripPlan($"Lift off in {In(best.Launch.LiftoffUt - r.Now)} ({When(best.Launch.LiftoffUt)}) and meet {r.Target} about {When(best.MeetUt!.Value)}: {N(best.TotalDv!.Value)} m/s of its {N(r.DeltaV)}.",
            best.Launch.LiftoffUt) { LiftOff = best };
    }

    private static TripPlan Land(TripRequest r, CelestialBody from, CelestialBody to, double leadS, double? rotation, SurfaceBake? bake)
    {
        if (from.Id != to.Id) throw new ArgumentException($"{r.Craft} is round {from.Name}, not {to.Name}: fly it there first.");
        var (lat, lon, height) = r.Ground;
        var leg = new LandingLeg(new LandingTarget(r.Target, Landing.PadSource, lat, lon, height), BrakingTwr(r.Twr));
        var ways = LandingFlights.Options(from, leg, r.FromOrbit!, r.Now, leadS, Rotation(rotation, from), bake);
        static double Need(LandingOption o) => o.DeltaV + LandingFlights.FlyingMargin(o);
        var best = ways.MinBy(Need) ?? throw new ArgumentException($"No way down to {r.Target} could be worked out.");
        if (Need(best) > r.DeltaV)
            throw new ArgumentException($"{r.Craft} has {N(r.DeltaV)} m/s of fuel; landing at {r.Target} needs {N(Need(best))} m/s with the margin.");
        return new TripPlan($"Leave in {In(best.Burns[0].Ut - r.Now)} and land at {r.Target} about {When(best.LandingUt)}: {N(best.DeltaV)} m/s, {N(Need(best))} with the margin, of its {N(r.DeltaV)}.",
            best.Burns[0].Ut) { Landing = best };
    }

    private static TripPlan Meet(TripRequest r, CelestialBody from, CelestialBody to, IReadOnlyDictionary<string, CelestialBody> bodies, double leadS)
    {
        var trip = RouteReplan.Plan(from, r.FromOrbit!, r.Craft, to, new RendezvousTarget(r.Target, r.ToOrbit!), bodies.Values.ToList(), r.Now, leadS, out var wait, null, r.DeltaV)
                   ?? throw new ArgumentException(wait ?? "It can't be planned from here yet.");
        var start = trip.Burns.Count > 0 ? trip.Burns[0].Ut : trip.MeetUt;
        return new TripPlan($"First burn in {In(start - r.Now)}, docking at {r.Target} about {When(trip.MeetUt)}: {N(trip.DeltaV)} m/s of its {N(r.DeltaV)}.", start) { Meeting = trip };
    }

    /// <summary>The thrust-to-weight a landing is planned with: the engine at three quarters, as Traffic Control brakes (docs/SURFACE-TRAFFIC.md).</summary>
    private static double BrakingTwr(double twr)
    {
        if (twr <= 1.05) return Landing.DefaultTwr;
        var brake = 0.75 * Math.Sqrt(twr * twr - 1);
        return Math.Sqrt(brake * brake + 1);
    }
}
