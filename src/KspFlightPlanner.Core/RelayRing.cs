using System.Globalization;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core;

/// <summary>
/// A craft in orbit as the game reports it for the Relay groups pane (PlannerTraffic.RelayCraft): whether it carries a
/// relay antenna, its relay power, its Δv (main engine, RCS, and the two together), and its orbit at <see cref="Ut"/>.
/// </summary>
public sealed record RelayCraftInfo(string Id, string Name, double Ut, bool IsRelay, double RelayPower, double EngineDv, double RcsDv, double TotalDv,
    string BodyName, OrbitalElements Orbit)
{
    /// <summary>One of the add-on's tab-separated lines; null if it can't be read. Body names are as KSP gives them.</summary>
    public static RelayCraftInfo? Parse(string line)
    {
        var f = line.Split('\t');
        if (f.Length < 16) return null;
        try
        {
            double D(int i) => double.Parse(f[i], NumberStyles.Float, CultureInfo.InvariantCulture);
            return new RelayCraftInfo(f[0], f[1], D(2), f[3] == "1", D(4), D(5), D(6), D(7), f[8],
                new OrbitalElements(D(9), D(10), D(11), D(12), D(13), D(14), D(15)));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>One member of a group as it is now (<see cref="RelayRing.Read"/>).</summary>
public sealed record RelayMemberReading
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>Why it can't be read (not in orbit round the body now), or null.</summary>
    public string? Problem { get; init; }

    public bool IsRelay { get; init; }
    public double AltitudeM { get; init; }
    public double PeriodS { get; init; }
    public double Eccentricity { get; init; }

    /// <summary>Its angle round the ring (degrees, 0–360): argument of latitude, or true longitude on an equatorial ring.</summary>
    public double AngleDeg { get; init; }

    /// <summary>How far it is from its even slot (degrees; + ahead, − behind).</summary>
    public double SlotErrorDeg { get; init; }

    /// <summary>Its period minus the group's average (s).</summary>
    public double PeriodErrorS { get; init; }

    /// <summary>How fast that moves it against the group (degrees a day; + gaining).</summary>
    public double DriftDegPerDay { get; init; }

    public double InclinationErrorDeg { get; init; }
    public double LanErrorDeg { get; init; }
    public double EngineDv { get; init; }
    public double RcsDv { get; init; }
    public double TotalDv { get; init; }
}

/// <summary>A group as it is now.</summary>
public sealed record RelayRingReading
{
    public required IReadOnlyList<RelayMemberReading> Members { get; init; }
    public double AltitudeM { get; init; }
    public double PeriodS { get; init; }
    public double InclinationDeg { get; init; }
    public double LanDeg { get; init; }
    public bool Equatorial { get; init; }

    /// <summary>The largest slot error among the members in orbit (degrees); 0 with fewer than two.</summary>
    public double WorstSlotErrorDeg { get; init; }

    public int InOrbit => Members.Count(m => m.Problem is null);
}

/// <summary>
/// Finding and reading relay groups (docs/RELAY-KEEPING.md, "The group"): which craft share a ring, how far each is from
/// an even slot, how fast it drifts, and its fuel. Nothing here plans a burn yet (stage 2).
/// </summary>
public static class RelayRing
{
    /// <summary>Matching limits (docs/RELAY-KEEPING.md, "Decisions"): semi-major axis share, inclination and LAN (degrees), eccentricity.</summary>
    public const double SmaTolerance = 0.02, InclinationToleranceDeg = 1.0, LanToleranceDeg = 2.0, EccentricityMax = 0.01;

    /// <summary>Below this inclination (degrees) a ring is equatorial: LAN means nothing, and angles are true longitudes.</summary>
    public const double EquatorialBelowDeg = 1.0;

    /// <summary>
    /// Suggested groups: relays not in a group yet (<paramref name="grouped"/> holds the ids that are), nearly circular, in
    /// nearly the same orbit (semi-major axis within 2% of the lowest one's, the same plane). Each has two members or more.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<RelayCraftInfo>> Suggest(IEnumerable<RelayCraftInfo> craft, ISet<string> grouped)
    {
        var free = craft.Where(c => c.IsRelay && !grouped.Contains(c.Id) && c.Orbit.Eccentricity < EccentricityMax)
            .OrderBy(c => c.Orbit.SemiMajorAxisM).ToList();
        var found = new List<IReadOnlyList<RelayCraftInfo>>();
        while (free.Count > 0)
        {
            var seed = free[0];
            var match = free.Where(c => Math.Abs(c.Orbit.SemiMajorAxisM - seed.Orbit.SemiMajorAxisM) <= SmaTolerance * seed.Orbit.SemiMajorAxisM &&
                                        SamePlane(seed.Orbit, c.Orbit)).ToList();
            foreach (var c in match) free.Remove(c);
            if (match.Count >= 2) found.Add(match);
        }
        return found;
    }

    /// <summary>Within 1° of inclination and, unless both are equatorial, 2° of LAN.</summary>
    public static bool SamePlane(OrbitalElements a, OrbitalElements b)
    {
        if (Math.Abs(a.InclinationDeg - b.InclinationDeg) > InclinationToleranceDeg) return false;
        if (a.InclinationDeg < EquatorialBelowDeg && b.InclinationDeg < EquatorialBelowDeg) return true;
        return Math.Abs(AngleDiff(a.LongitudeOfAscendingNodeDeg, b.LongitudeOfAscendingNodeDeg)) <= LanToleranceDeg;
    }

    /// <summary>
    /// Why <paramref name="craft"/> can't join a group of <paramref name="others"/> (null when it can): it must share their
    /// plane, since spacing never changes a plane.
    /// </summary>
    public static string? WhyNot(RelayCraftInfo craft, IEnumerable<RelayCraftInfo> others)
    {
        var list = others.Where(o => o.Id != craft.Id).ToList();
        if (list.Count == 0) return null;
        var inc = list.Average(o => o.Orbit.InclinationDeg);
        var lan = CircularMean(list.Select(o => o.Orbit.LongitudeOfAscendingNodeDeg));
        var o = craft.Orbit;
        if (Math.Abs(o.InclinationDeg - inc) > InclinationToleranceDeg)
            return $"inclination {o.InclinationDeg:0.0}°, the group's {inc:0.0}°";
        if ((o.InclinationDeg >= EquatorialBelowDeg || inc >= EquatorialBelowDeg) && Math.Abs(AngleDiff(o.LongitudeOfAscendingNodeDeg, lan)) > LanToleranceDeg)
            return $"LAN {o.LongitudeOfAscendingNodeDeg:0.0}°, the group's {lan:0.0}°";
        return null;
    }

    /// <summary>
    /// The group as it is at <paramref name="ut"/>: each member's angle round the ring and its error from an even slot, its
    /// period against the group's average and the drift that gives, its plane against the group's, and its Δv.
    /// <paramref name="craft"/> is what the game reports round the group's body; members missing from it aren't in orbit there.
    ///
    /// Slots: members keep their order round the ring; slot k sits at θ₀ + k·360°/n, with θ₀ the circular mean of
    /// (angle_k − k·360°/n), which turns the ring of slots to sit as close to everyone as it can. Drift against the group:
    /// 360° × (1/T − 1/T̄) per second.
    /// </summary>
    public static RelayRingReading Read(RelayGroup group, IReadOnlyCollection<RelayCraftInfo> craft, double mu, double radiusM, double ut, double daySeconds)
    {
        var byId = craft.ToDictionary(c => c.Id);
        var live = group.MemberIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
        if (live.Count == 0)
            return new RelayRingReading { Members = group.MemberIds.Select(id => Missing(id, group.BodyName)).ToList() };

        var meanPeriod = live.Average(c => Kepler.OrbitalPeriod(c.Orbit, mu));
        var inc = live.Average(c => c.Orbit.InclinationDeg);
        var lan = CircularMean(live.Select(c => c.Orbit.LongitudeOfAscendingNodeDeg));
        var equatorial = inc < EquatorialBelowDeg;

        var readings = live.Select(c =>
        {
            var o = c.Orbit;
            var period = Kepler.OrbitalPeriod(o, mu);
            return new RelayMemberReading
            {
                Id = c.Id,
                Name = c.Name,
                IsRelay = c.IsRelay,
                AltitudeM = o.SemiMajorAxisM - radiusM,
                PeriodS = period,
                Eccentricity = o.Eccentricity,
                AngleDeg = AngleRound(o, mu, ut, equatorial),
                PeriodErrorS = period - meanPeriod,
                DriftDegPerDay = 360.0 * (1.0 / period - 1.0 / meanPeriod) * daySeconds,
                InclinationErrorDeg = o.InclinationDeg - inc,
                LanErrorDeg = equatorial ? 0 : AngleDiff(o.LongitudeOfAscendingNodeDeg, lan),
                EngineDv = c.EngineDv,
                RcsDv = c.RcsDv,
                TotalDv = c.TotalDv,
            };
        }).OrderBy(m => m.AngleDeg).ToList();

        var n = readings.Count;
        var step = 360.0 / n;
        var theta0 = CircularMean(readings.Select((m, k) => m.AngleDeg - k * step));
        readings = readings.Select((m, k) => m with { SlotErrorDeg = n > 1 ? AngleDiff(m.AngleDeg, theta0 + k * step) : 0 }).ToList();

        var members = group.MemberIds.Select(id => readings.FirstOrDefault(r => r.Id == id) ?? Missing(id, group.BodyName)).ToList();
        return new RelayRingReading
        {
            Members = members,
            AltitudeM = live.Average(c => c.Orbit.SemiMajorAxisM) - radiusM,
            PeriodS = meanPeriod,
            InclinationDeg = inc,
            LanDeg = lan,
            Equatorial = equatorial,
            WorstSlotErrorDeg = n > 1 ? readings.Max(m => Math.Abs(m.SlotErrorDeg)) : 0,
        };
    }

    private static RelayMemberReading Missing(string id, string body) =>
        new() { Id = id, Name = $"craft {id}", Problem = $"not in orbit round {body} now (gone, landed, or elsewhere)" };

    /// <summary>
    /// Where the craft is round its ring at <paramref name="ut"/> (degrees, 0–360): the argument of latitude ω + ν, measured
    /// from the ascending node; on an equatorial ring the true longitude Ω + ω + ν, from the reference direction.
    /// </summary>
    public static double AngleRound(OrbitalElements o, double mu, double ut, bool equatorial)
    {
        var e = o.Eccentricity;
        var E = Kepler.SolveEccentricAnomaly(Kepler.MeanAnomalyAt(o, mu, ut), e);
        var nu = 2 * Math.Atan2(Math.Sqrt(1 + e) * Math.Sin(E / 2), Math.Sqrt(1 - e) * Math.Cos(E / 2)) * 180 / Math.PI;
        var u = o.ArgumentOfPeriapsisDeg + nu;
        return Wrap360(equatorial ? o.LongitudeOfAscendingNodeDeg + u : u);
    }

    public static double Wrap360(double deg) => (deg % 360 + 360) % 360;

    /// <summary>a − b, folded into −180°…180°.</summary>
    public static double AngleDiff(double a, double b)
    {
        var d = Wrap360(a - b);
        return d > 180 ? d - 360 : d;
    }

    public static double CircularMean(IEnumerable<double> degrees)
    {
        double x = 0, y = 0;
        foreach (var d in degrees)
        {
            x += Math.Cos(d * Math.PI / 180);
            y += Math.Sin(d * Math.PI / 180);
        }
        return Wrap360(Math.Atan2(y, x) * 180 / Math.PI);
    }
}
