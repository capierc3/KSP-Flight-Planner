using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core;

/// <summary>Where a relay group's ring goes (docs/RELAY-KEEPING.md, "The formation").</summary>
public enum RelayOrbitChoice { WhereTheyAre, Synchronous, SemiSynchronous, SetAltitude, Constellation }

/// <summary>What happens to one member (docs/RELAY-KEEPING.md, "Fuel"): it moves to a slot, stays where it is with its period fixed, or is left out.</summary>
public enum RelayDecision { Move, LockInPlace, LeaveOut }

/// <summary>One burn of a relay's move, along its path (prograde + / retrograde −), at game time <see cref="Ut"/>.</summary>
public sealed record RelayBurn(double Ut, double ProgradeMs, string Title);

/// <summary>A check on the formation: line of sight, range, the orbit inside the body's SOI and above its air.</summary>
public sealed record RelayCheck(string Text, bool Ok, string Detail = "");

/// <summary>What spacing asks of <paramref name="Members"/> round one body.</summary>
public sealed record RelayPlanRequest(IReadOnlyList<RelayCraftInfo> Members, double TargetAltitudeM, double Ut)
{
    /// <summary>The player's decisions by craft id; a member with none moves.</summary>
    public IReadOnlyDictionary<string, RelayDecision> Decisions { get; init; } = new Dictionary<string, RelayDecision>();

    /// <summary>The job must be done within this (game s): proposed default 30 Kerbin days.</summary>
    public double TimeLimitS { get; init; } = RelayPlanner.DefaultTimeLimitS;

    /// <summary>No burn sooner than this after <see cref="Ut"/> (s), so a controller can upload it.</summary>
    public double LeadS { get; init; } = RelayPlanner.DefaultLeadS;

    /// <summary>The slot ring turned by hand (degrees, slot 0's angle at <see cref="Ut"/>); null to choose it for the fuel.</summary>
    public double? RingTurnDeg { get; init; }

    public OcclusionSettings Occlusion { get; init; } = OcclusionSettings.Disabled;
}

/// <summary>One member's part of the plan.</summary>
public sealed record RelayMemberPlan
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public RelayDecision Decision { get; init; }

    /// <summary>Its slot's angle round the ring at the plan's start (degrees); for a member locked in place, where it is.</summary>
    public double SlotDeg { get; init; }

    /// <summary>How far it moves round the ring to get there (degrees; + forward, − back). For a locked member, how far it sits from an even slot.</summary>
    public double MoveDeg { get; init; }

    public IReadOnlyList<RelayBurn> Burns { get; init; } = [];

    /// <summary>The Δv its burns add up to (m/s).</summary>
    public double DeltaV => Burns.Sum(b => Math.Abs(b.ProgradeMs));

    /// <summary>The Δv it has (m/s), as the game reported.</summary>
    public double AvailableDv { get; init; }

    /// <summary>Can't afford its burns (with the reserve kept back): needs the player's decision.</summary>
    public bool IsShort { get; init; }

    /// <summary>Whether "lock it where it sits" can be offered: near the target orbit, nearly circular, and the period fix affordable.</summary>
    public bool CanLockInPlace { get; init; }

    /// <summary>Phasing laps before the transfer (0: it waits in its own orbit, then transfers).</summary>
    public int Laps { get; init; }

    /// <summary>When it's parked in its slot (game s).</summary>
    public double DoneUt { get; init; }

    /// <summary>Its orbit once parked: circular at the target, its own plane, in its slot (epoch <see cref="DoneUt"/>). Null when left out.</summary>
    public OrbitalElements? FinalOrbit { get; init; }

    /// <summary>A line about the plan for this member ("waits 2 h 10 m, then transfers"; why it's short).</summary>
    public string Note { get; init; } = "";
}

/// <summary>The plan for a group: the target ring, each member's burns, and the checks.</summary>
public sealed record RelayPlan
{
    public double TargetAltitudeM { get; init; }
    public double TargetRadiusM { get; init; }
    public double PeriodS { get; init; }
    public int SlotCount { get; init; }

    /// <summary>Slot 0's angle at the start (degrees): the ring of slots as turned.</summary>
    public double RingTurnDeg { get; init; }

    public required IReadOnlyList<RelayMemberPlan> Members { get; init; }
    public IReadOnlyList<RelayCheck> Checks { get; init; } = [];

    /// <summary>When the last member is parked (game s).</summary>
    public double DoneUt { get; init; }

    /// <summary>Members still short with no decision: <i>Space in background</i> waits for them.</summary>
    public IReadOnlyList<RelayMemberPlan> Undecided => Members.Where(m => m.IsShort && m.Decision == RelayDecision.Move).ToList();

    /// <summary>Every check passes and nobody is short.</summary>
    public bool IsReady => Checks.All(c => c.Ok) && Members.Where(m => m.Decision != RelayDecision.LeaveOut).All(m => !m.IsShort) && SlotCount > 0;
}

/// <summary>
/// Plans spacing a relay group (docs/RELAY-KEEPING.md, "The burns"): the target ring, the slot each member goes to, chosen
/// for the members' fuel, and each one's burns. All burns are along the path (the plane is never changed):
///
/// <list type="bullet">
/// <item><b>Wait, then transfer:</b> it waits in its own orbit until a Hohmann transfer from where it is lands it in its
/// slot, then circularises. Free phasing, but the wait can be long when the two periods are close.</item>
/// <item><b>Phase, then transfer:</b> at its next periapsis it burns into a phasing orbit for k laps, then into the transfer
/// and circularises. The phasing period is picked so that it arrives in its slot: T_ph = T*·(m + D/360°)/k.</item>
/// </list>
///
/// Of the ways that fit the time limit, a member flies the cheapest, or the soonest of those within 10% (+0.2 m/s) of it:
/// relays carry little fuel and nothing refills it.
/// Burns are worked out as if each starts at an apsis of a circular orbit; relays are nearly circular, and what's left
/// over is tidied by the lock (stage 4).
/// </summary>
public static class RelayPlanner
{
    public const double KerbinDayS = 21_600;
    public const double DefaultTimeLimitS = 30 * KerbinDayS;
    public const double DefaultLeadS = 900;

    /// <summary>Δv kept back on each relay: this share of what it has.</summary>
    public const double ReserveShare = 0.10;

    /// <summary>"Lock it where it sits" is offered within this share of the target radius, and below this eccentricity.</summary>
    public const double LockRadiusShare = 0.005, LockEccentricityMax = 0.01;

    /// <summary>A way counts as nearly as cheap as the cheapest within this share of it plus this many m/s: the soonest of those is flown.</summary>
    public const double NearlyAsCheapShare = 0.10, NearlyAsCheapMs = 0.2;

    /// <summary>Burns smaller than this (m/s) are left out of a plan.</summary>
    private const double TinyBurnMs = 0.001;

    // ---------------- The target orbit ----------------

    /// <summary>
    /// The altitude a choice gives, or why it can't be used: synchronous and semi-synchronous need the body to turn and the
    /// orbit inside its SOI (MATH.md §2.4); a set or constellation altitude is taken as given.
    /// </summary>
    public static (double? AltitudeM, string? Why) TargetAltitude(RelayOrbitChoice choice, CelestialBody body, IEnumerable<RelayCraftInfo> members, double? givenAltitudeM = null)
    {
        switch (choice)
        {
            case RelayOrbitChoice.WhereTheyAre:
                var list = members.ToList();
                return list.Count == 0 ? (null, "no members in orbit") : (list.Average(m => m.Orbit.SemiMajorAxisM) - body.EquatorialRadiusM, null);
            case RelayOrbitChoice.Synchronous:
            case RelayOrbitChoice.SemiSynchronous:
                if (body.RotationPeriodS == 0) return (null, $"{body.Name} doesn't turn");
                var period = Math.Abs(body.RotationPeriodS) / (choice == RelayOrbitChoice.SemiSynchronous ? 2 : 1);
                var r = OrbitMath.SemiMajorAxisFromPeriod(body.Mu, period);
                if (r >= body.SoiRadiusM) return (null, $"it would be {Km(r - body.EquatorialRadiusM)} up, outside {body.Name}'s sphere of influence");
                if (r <= body.EquatorialRadiusM + body.AtmosphereHeightM) return (null, $"it would be below {body.Name}'s surface or air");
                return (r - body.EquatorialRadiusM, null);
            default:
                return givenAltitudeM is { } alt ? (alt, null) : (null, "no altitude given");
        }
    }

    // ---------------- The plan ----------------

    public static RelayPlan Plan(RelayPlanRequest request, CelestialBody body)
    {
        var mu = body.Mu;
        var aStar = body.EquatorialRadiusM + request.TargetAltitudeM;
        var tStar = OrbitMath.Period(mu, aStar);
        var decision = (RelayCraftInfo c) => request.Decisions.TryGetValue(c.Id, out var d) ? d : RelayDecision.Move;
        var included = request.Members.Where(c => decision(c) != RelayDecision.LeaveOut).ToList();
        var equatorial = included.Count == 0 || included.Average(c => c.Orbit.InclinationDeg) < RelayRing.EquatorialBelowDeg;
        var ut = request.Ut;

        // Members in order round the ring now; slot k sits at θ₀ + k·360°/n.
        var ring = included.Select(c => (Craft: c, Angle: RelayRing.AngleRound(c.Orbit, mu, ut, equatorial))).OrderBy(x => x.Angle).ToList();
        var n = ring.Count;
        var step = n > 0 ? 360.0 / n : 360.0;
        var ctx = new Context(body, aStar, tStar, ut, request.LeadS, request.TimeLimitS, equatorial);

        double theta0;
        var locked = ring.Select((x, k) => (x, k)).Where(p => decision(p.x.Craft) == RelayDecision.LockInPlace).ToList();
        if (request.RingTurnDeg is { } turn) theta0 = RelayRing.Wrap360(turn);
        else if (locked.Count > 0) theta0 = RelayRing.CircularMean(locked.Select(p => p.x.Angle - p.k * step));
        else theta0 = BestTurn(ring.Select(x => x.Craft).ToList(), step, ctx);

        var plans = new List<RelayMemberPlan>();
        for (var k = 0; k < n; k++)
        {
            var (c, angle) = ring[k];
            var slot = RelayRing.Wrap360(theta0 + k * step);
            plans.Add(decision(c) == RelayDecision.LockInPlace ? LockPlan(c, angle, slot, ctx) : MovePlan(c, slot, ctx));
        }
        foreach (var c in request.Members.Where(c => decision(c) == RelayDecision.LeaveOut))
        {
            var lockable = LockPlan(c, RelayRing.AngleRound(c.Orbit, mu, ut, equatorial), 0, ctx);
            plans.Add(new RelayMemberPlan
            {
                Id = c.Id, Name = c.Name, Decision = RelayDecision.LeaveOut, AvailableDv = c.TotalDv, CanLockInPlace = lockable.CanLockInPlace,
                Note = "left out: it keeps drifting on its own",
            });
        }

        var order = request.Members.Select((c, i) => (c.Id, i)).ToDictionary(p => p.Id, p => p.i);
        plans = plans.OrderBy(p => order[p.Id]).ToList();
        return new RelayPlan
        {
            TargetAltitudeM = request.TargetAltitudeM,
            TargetRadiusM = aStar,
            PeriodS = tStar,
            SlotCount = n,
            RingTurnDeg = theta0,
            Members = plans,
            Checks = Checks(body, request, ring.Select(x => x.Craft).ToList(), aStar),
            DoneUt = plans.Where(p => p.Decision != RelayDecision.LeaveOut).Select(p => p.DoneUt).DefaultIfEmpty(ut).Max(),
        };
    }

    /// <summary>Δv a member may spend: what it has, less the reserve.</summary>
    public static double Usable(double availableDv) => Math.Max(0, availableDv * (1 - ReserveShare));

    /// <summary>
    /// Turns the ring of slots to suit the members' fuel: the turn where the member worst off spends the smallest share of its
    /// usable Δv (so the long moves go to those with the most), then the least Δv in all. A 2° sweep, then 0.1° round the best.
    /// </summary>
    private static double BestTurn(IReadOnlyList<RelayCraftInfo> ring, double step, Context ctx)
    {
        if (ring.Count == 0) return 0;
        (double Worst, double Total) Score(double theta)
        {
            double worst = 0, total = 0;
            for (var k = 0; k < ring.Count; k++)
            {
                var dv = Options(ring[k], RelayRing.Wrap360(theta + k * step), ctx).Select(o => o.DeltaV).DefaultIfEmpty(double.PositiveInfinity).Min();
                total += dv;
                worst = Math.Max(worst, dv / Math.Max(Usable(ring[k].TotalDv), 1e-3));
            }
            return (worst, total);
        }
        var best = 0.0;
        var bestScore = (double.PositiveInfinity, double.PositiveInfinity);
        void Try(double theta)
        {
            var s = Score(theta);
            if (s.Worst < bestScore.Item1 - 1e-9 || (Math.Abs(s.Worst - bestScore.Item1) <= 1e-9 && s.Total < bestScore.Item2))
            {
                bestScore = s;
                best = theta;
            }
        }
        for (var theta = 0.0; theta < step; theta += 2) Try(theta);
        var coarse = best;
        for (var theta = coarse - 2; theta <= coarse + 2; theta += 0.1) Try(RelayRing.Wrap360(theta));
        return RelayRing.Wrap360(best);
    }

    // ---------------- One member ----------------

    private sealed record Context(CelestialBody Body, double ATarget, double TTarget, double Ut, double LeadS, double LimitS, bool Equatorial)
    {
        public double Mu => Body.Mu;
        public double End => Ut + LimitS;

        /// <summary>A phasing orbit's low point stays this far out: the body's safe parking altitude (above its air and peaks).</summary>
        public double MinRadius => Body.EquatorialRadiusM + Body.DefaultParkingAltitudeM;

        /// <summary>…and its high point well inside the SOI.</summary>
        public double MaxRadius => double.IsFinite(Body.SoiRadiusM) && Body.SoiRadiusM > 0 ? 0.9 * Body.SoiRadiusM : double.MaxValue;
    }

    /// <summary>One way to fly a member to its slot.</summary>
    private sealed record Option(IReadOnlyList<RelayBurn> Burns, double DoneUt, int Laps, string Note)
    {
        public double DeltaV => Burns.Sum(b => Math.Abs(b.ProgradeMs));
    }

    /// <summary>The member flies the cheapest way (or the soonest nearly as cheap); short when even that is more than it can spend.</summary>
    private static RelayMemberPlan MovePlan(RelayCraftInfo c, double slot, Context ctx)
    {
        var start = RelayRing.AngleRound(c.Orbit, ctx.Mu, ctx.Ut, ctx.Equatorial);
        var options = Options(c, slot, ctx).ToList();
        var usable = Usable(c.TotalDv);
        var lockable = LockPlan(c, start, slot, ctx).CanLockInPlace;
        if (options.Count == 0)
            return new RelayMemberPlan
            {
                Id = c.Id, Name = c.Name, SlotDeg = slot, MoveDeg = RelayRing.AngleDiff(slot, start), AvailableDv = c.TotalDv, IsShort = true,
                CanLockInPlace = lockable, Note = "no way to reach its slot within the time limit",
            };
        // Relays have little fuel and nothing to refill it: the cheapest way, or the soonest of those nearly as cheap.
        var cheapest = options.Min(o => o.DeltaV);
        var pick = options.Where(o => o.DeltaV <= cheapest * (1 + NearlyAsCheapShare) + NearlyAsCheapMs).OrderBy(o => o.DoneUt).First();
        var affordable = pick.DeltaV <= usable ? pick : null;
        var shortBy = pick.DeltaV - usable;
        return new RelayMemberPlan
        {
            Id = c.Id,
            Name = c.Name,
            SlotDeg = slot,
            MoveDeg = RelayRing.AngleDiff(slot, start),
            Burns = pick.Burns,
            AvailableDv = c.TotalDv,
            IsShort = affordable is null,
            CanLockInPlace = lockable,
            Laps = pick.Laps,
            DoneUt = pick.DoneUt,
            FinalOrbit = FinalOrbit(c, slot, pick.DoneUt, ctx),
            Note = affordable is null ? $"{pick.Note}; short by {shortBy:0.0} m/s (keeping {ReserveShare:P0} in reserve)" : pick.Note,
        };
    }

    /// <summary>
    /// Every way that fits the time limit: waiting then transferring, and phasing for 1, 2, … laps then transferring (for each
    /// lap count, the phasing period that costs least).
    /// </summary>
    private static IEnumerable<Option> Options(RelayCraftInfo c, double slot, Context ctx)
    {
        if (Wait(c, slot, ctx) is { } wait) yield return wait;
        var t1 = FirstBurnUt(c, ctx);
        var r1 = Kepler.StateAt(c.Orbit, ctx.Mu, t1).Position.Length;
        var aTr = (r1 + ctx.ATarget) / 2;
        var halfTr = OrbitMath.Period(ctx.Mu, aTr) / 2;
        var a1 = RelayRing.AngleRound(c.Orbit, ctx.Mu, t1, ctx.Equatorial);
        // Arriving at the target half a transfer after leaving r1, 180° on: where that is against the slot, before phasing.
        var d = RelayRing.Wrap360(a1 + 180 - slot - 360 * (t1 + halfTr - ctx.Ut) / ctx.TTarget);
        var tMin = OrbitMath.Period(ctx.Mu, (r1 + ctx.MinRadius) / 2);
        var tMax = OrbitMath.Period(ctx.Mu, (r1 + Math.Min(ctx.MaxRadius, 50 * r1)) / 2);
        var vNow = OrbitMath.VisViva(ctx.Mu, r1, c.Orbit.SemiMajorAxisM);
        var vTr = OrbitMath.VisViva(ctx.Mu, r1, aTr);
        var circ = OrbitMath.CircularVelocity(ctx.Mu, ctx.ATarget) - OrbitMath.VisViva(ctx.Mu, ctx.ATarget, aTr);
        for (var k = 1; t1 + k * tMin + halfTr <= ctx.End && k <= 5000; k++)
        {
            // k·T_ph = T*·(m + d/360): the m whose phasing orbit costs least, inside the safe band.
            var mLow = (int)Math.Ceiling(k * tMin / ctx.TTarget - d / 360);
            var mHigh = (int)Math.Floor(k * tMax / ctx.TTarget - d / 360);
            Option? best = null;
            foreach (var m in Candidates(mLow, mHigh, k, d, c, r1, aTr, ctx))
            {
                var tPh = ctx.TTarget * (m + d / 360) / k;
                if (tPh < tMin || tPh > tMax) continue;
                var done = t1 + k * tPh + halfTr;
                if (done > ctx.End) continue;
                var aPh = OrbitMath.SemiMajorAxisFromPeriod(ctx.Mu, tPh);
                var vPh = OrbitMath.VisViva(ctx.Mu, r1, aPh);
                var burns = Burns(
                    (t1, vPh - vNow, "Phasing"),
                    (t1 + k * tPh, vTr - vPh, "Transfer"),
                    (done, circ, "Circularise"));
                var o = new Option(burns, done, k, $"{k} phasing lap{(k == 1 ? "" : "s")} of {Span(tPh)}, then {(Math.Abs(r1 - ctx.ATarget) < 1000 ? "settles into its slot" : "transfers")}");
                if (best is null || o.DeltaV < best.DeltaV) best = o;
            }
            if (best is not null) yield return best;
        }
    }

    /// <summary>The phasing counts m worth trying: those nearest the current orbit's period and the transfer's (where phasing is free).</summary>
    private static IEnumerable<int> Candidates(int mLow, int mHigh, int k, double d, RelayCraftInfo c, double r1, double aTr, Context ctx)
    {
        if (mHigh < mLow) yield break;
        var tNow = OrbitMath.Period(ctx.Mu, c.Orbit.SemiMajorAxisM);
        var tTr = OrbitMath.Period(ctx.Mu, aTr);
        var lo = k * Math.Min(tNow, tTr) / ctx.TTarget - d / 360;
        var hi = k * Math.Max(tNow, tTr) / ctx.TTarget - d / 360;
        // Between the two periods every m costs the same (the phasing burn is part of the transfer burn): a few near each end
        // and one in the middle are enough.
        var picks = new SortedSet<int>();
        foreach (var centre in new[] { (int)Math.Floor(lo), (int)Math.Ceiling(hi), (int)Math.Round((lo + hi) / 2) })
            for (var m = centre - 1; m <= centre + 1; m++)
                if (m >= mLow && m <= mHigh) picks.Add(m);
        foreach (var m in picks) yield return m;
    }

    /// <summary>
    /// Waiting in its own orbit until a Hohmann transfer from there lands it in its slot: solved on the drift between its
    /// period and the ring's, then refined. Null when the wait runs past the time limit.
    /// </summary>
    private static Option? Wait(RelayCraftInfo c, double slot, Context ctx)
    {
        var tNow = OrbitMath.Period(ctx.Mu, c.Orbit.SemiMajorAxisM);
        var rate = 360 / tNow - 360 / ctx.TTarget; // °/s it gains on the slot
        if (Math.Abs(rate) < 1e-12) return null;
        double Gap(double t, out double r, out double halfTr)
        {
            r = Kepler.StateAt(c.Orbit, ctx.Mu, t).Position.Length;
            halfTr = OrbitMath.Period(ctx.Mu, (r + ctx.ATarget) / 2) / 2;
            return RelayRing.AngleRound(c.Orbit, ctx.Mu, t, ctx.Equatorial) + 180 - (slot + 360 * (t + halfTr - ctx.Ut) / ctx.TTarget);
        }
        var t0 = ctx.Ut + ctx.LeadS;
        var g = RelayRing.Wrap360(Gap(t0, out _, out _));
        // Gap shrinks to 0 (mod 360) as it drifts: forward when gaining, back when losing.
        var t1 = t0 + (rate > 0 ? (360 - g) % 360 : -g) / rate;
        for (var i = 0; i < 4; i++) t1 += -RelayRing.AngleDiff(Gap(t1, out _, out _), 0) / rate;
        if (t1 < t0) t1 += 360 / Math.Abs(rate);
        Gap(t1, out var r1, out var half);
        var done = t1 + half;
        if (done > ctx.End) return null;
        var aTr = (r1 + ctx.ATarget) / 2;
        var burns = Burns(
            (t1, OrbitMath.VisViva(ctx.Mu, r1, aTr) - OrbitMath.VisViva(ctx.Mu, r1, c.Orbit.SemiMajorAxisM), "Transfer"),
            (done, OrbitMath.CircularVelocity(ctx.Mu, ctx.ATarget) - OrbitMath.VisViva(ctx.Mu, ctx.ATarget, aTr), "Circularise"));
        return new Option(burns, done, 0, $"waits {Span(t1 - ctx.Ut)} in its own orbit, then transfers");
    }

    /// <summary>
    /// "Lock it where it sits" (docs/RELAY-KEEPING.md, "Fuel"): one burn at its next periapsis to the ring's exact period
    /// (v = √(μ(2/r − 1/a*)) against its own speed there). Offered when it's within 0.5% of the target radius and nearly
    /// circular, and the burn is affordable.
    /// </summary>
    private static RelayMemberPlan LockPlan(RelayCraftInfo c, double angle, double evenSlot, Context ctx)
    {
        var t1 = FirstBurnUt(c, ctx);
        var r1 = Kepler.StateAt(c.Orbit, ctx.Mu, t1).Position.Length;
        var dv = OrbitMath.VisViva(ctx.Mu, r1, ctx.ATarget) - OrbitMath.VisViva(ctx.Mu, r1, c.Orbit.SemiMajorAxisM);
        var near = Math.Abs(r1 - ctx.ATarget) <= LockRadiusShare * ctx.ATarget && c.Orbit.Eccentricity < LockEccentricityMax;
        var affordable = Math.Abs(dv) <= Usable(c.TotalDv);
        var burns = Burns((t1, dv, "Period fix"));
        // It keeps its place: its angle moves on at the ring's rate from the burn.
        var phaseAtStart = angle;
        return new RelayMemberPlan
        {
            Id = c.Id,
            Name = c.Name,
            Decision = RelayDecision.LockInPlace,
            SlotDeg = phaseAtStart,
            MoveDeg = RelayRing.AngleDiff(phaseAtStart, evenSlot),
            Burns = burns,
            AvailableDv = c.TotalDv,
            IsShort = !near || !affordable,
            CanLockInPlace = near && affordable,
            DoneUt = t1,
            FinalOrbit = near ? FinalOrbit(c, RelayRing.Wrap360(RelayRing.AngleRound(c.Orbit, ctx.Mu, t1, ctx.Equatorial) - 360 * (t1 - ctx.Ut) / ctx.TTarget), t1, ctx) : null,
            Note = !near ? $"not close enough to the ring to lock in place ({Km(r1 - ctx.Body.EquatorialRadiusM)}, eccentricity {c.Orbit.Eccentricity:0.000})"
                : !affordable ? $"can't afford even the period fix ({Math.Abs(dv):0.00} m/s)"
                : $"stays where it is; a {Math.Abs(dv):0.00} m/s period fix, {RelayRing.AngleDiff(phaseAtStart, evenSlot):+0.0;−0.0}° from an even slot",
        };
    }

    /// <summary>Its first burn: its next periapsis after the lead (any time on a circular orbit).</summary>
    private static double FirstBurnUt(RelayCraftInfo c, Context ctx)
    {
        var earliest = ctx.Ut + ctx.LeadS;
        if (c.Orbit.Eccentricity < 1e-5) return earliest;
        return Kepler.NextPeriapsisUt(c.Orbit, ctx.Mu, earliest) ?? earliest;
    }

    /// <summary>
    /// The orbit it's parked in: circular at the target radius, in its own plane, at the slot that sat at
    /// <paramref name="slotAtStart"/> when the plan started and has moved on at the ring's rate since. Circular, so ω = 0
    /// and the mean anomaly is the argument of latitude (on an equatorial ring, the true longitude less its LAN).
    /// </summary>
    private static OrbitalElements FinalOrbit(RelayCraftInfo c, double slotAtStart, double doneUt, Context ctx)
    {
        var angle = slotAtStart + 360 * (doneUt - ctx.Ut) / ctx.TTarget;
        var u = ctx.Equatorial ? angle - c.Orbit.LongitudeOfAscendingNodeDeg : angle;
        return new OrbitalElements(ctx.ATarget, 0, c.Orbit.InclinationDeg, c.Orbit.LongitudeOfAscendingNodeDeg, 0, RelayRing.Wrap360(u) * Math.PI / 180, doneUt);
    }

    private static IReadOnlyList<RelayBurn> Burns(params (double Ut, double Dv, string Title)[] burns) =>
        burns.Where(b => Math.Abs(b.Dv) >= TinyBurnMs).Select(b => new RelayBurn(b.Ut, b.Dv, b.Title)).ToList();

    // ---------------- Checks ----------------

    private static IReadOnlyList<RelayCheck> Checks(CelestialBody body, RelayPlanRequest request, IReadOnlyList<RelayCraftInfo> ring, double aStar)
    {
        var checks = new List<RelayCheck>();
        var alt = aStar - body.EquatorialRadiusM;
        var n = ring.Count;
        checks.Add(new RelayCheck($"Above {body.Name}'s air and peaks", aStar >= body.EquatorialRadiusM + body.DefaultParkingAltitudeM,
            $"safe from {Km(body.DefaultParkingAltitudeM)}"));
        if (double.IsFinite(body.SoiRadiusM) && body.SoiRadiusM > 0)
            checks.Add(new RelayCheck($"Inside {body.Name}'s sphere of influence", aStar < 0.9 * body.SoiRadiusM, $"SOI {Km(body.SoiAltitudeM)} up"));
        if (OrbitMath.MinimumLineOfSightAltitude(body.EquatorialRadiusM, n, request.Occlusion.ModifierFor(body)) is { } los)
            checks.Add(new RelayCheck("Neighbours see each other over the body", alt >= los, $"needs {Km(los)} or higher for {n}"));
        if (n >= 2)
        {
            var gap = 2 * aStar * Math.Sin(Math.PI / n);
            var weakest = Enumerable.Range(0, n).Select(k => (A: ring[k], B: ring[(k + 1) % n]))
                .Select(p => (p.A, p.B, Range: Ksp.CommNet.Range(p.A.RelayPower, p.B.RelayPower))).MinBy(p => p.Range);
            checks.Add(new RelayCheck("Neighbours in relay range", weakest.Range >= gap,
                $"{Km(gap)} apart; {weakest.A.Name} and {weakest.B.Name} reach {Km(weakest.Range)}"));
        }
        return checks;
    }

    // ---------------- To the game ----------------

    /// <summary>
    /// The plan as PlannerTraffic.StartSpacing takes it: a tab-separated line per member that isn't left out: persistent id,
    /// the seven elements of the orbit it's locked on, then each burn as game time, prograde Δv, title.
    /// </summary>
    public static IReadOnlyList<string> SpacingLines(RelayPlan plan)
    {
        string R(double x) => x.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        return plan.Members.Where(m => m.Decision != RelayDecision.LeaveOut && m.FinalOrbit is not null).Select(m =>
        {
            var o = m.FinalOrbit!;
            var fields = new List<string> { m.Id, R(o.SemiMajorAxisM), R(o.Eccentricity), R(o.InclinationDeg), R(o.LongitudeOfAscendingNodeDeg),
                R(o.ArgumentOfPeriapsisDeg), R(o.MeanAnomalyAtEpochRad), R(o.EpochS) };
            foreach (var b in m.Burns.OrderBy(b => b.Ut)) fields.AddRange([R(b.Ut), R(b.ProgradeMs), b.Title.Replace('\t', ' ')]);
            return string.Join('\t', fields);
        }).ToList();
    }

    private static string Km(double m) => $"{m / 1000:N0} km";

    private static string Span(double s) => GameCalendar.Kerbin.FormatDuration(s);
}

/// <summary>One relay of a spacing job in the game: its state (Flying, Parked, Locked, Failed, Moved, Gone) and a note.</summary>
public sealed record RelaySpacingMember(string VesselId, string Name, string State, string Note);

/// <summary>A spacing job as the game reports it (PlannerTraffic.SpacingJobs): "spacing", "locked" or "needs spacing".</summary>
public sealed record RelaySpacingJob(string Id, string Name, string Body, string Controller, string State, double StartedUt, IReadOnlyList<RelaySpacingMember> Members)
{
    /// <summary>The job's state from its members, as the add-on works it out: spacing while any is flying or parked, then locked or needing spacing.</summary>
    public static string StateOf(IReadOnlyList<RelaySpacingMember> members) =>
        members.Any(m => m.State is "Flying" or "Parked") ? "spacing"
        : members.All(m => m.State == "Locked") ? "locked"
        : "needs spacing";

    /// <summary>The job id the Relay groups pane sends a stored group's spacing under.</summary>
    public static string IdFor(long groupId) => "relaygroup-" + groupId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The add-on's "J"/"M" lines, grouped into jobs; lines that don't read are skipped.</summary>
    public static IReadOnlyList<RelaySpacingJob> Parse(IEnumerable<string> lines)
    {
        var jobs = new List<RelaySpacingJob>();
        var members = new Dictionary<string, List<RelaySpacingMember>>();
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            if (f[0] == "J" && f.Length >= 7)
            {
                var list = new List<RelaySpacingMember>();
                members[f[1]] = list;
                jobs.Add(new RelaySpacingJob(f[1], f[2], f[3], f[4], f[5],
                    double.TryParse(f[6], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ut) ? ut : 0, list));
            }
            else if (f[0] == "M" && f.Length >= 6 && members.TryGetValue(f[1], out var list))
                list.Add(new RelaySpacingMember(f[2], f[3], f[4], f[5]));
        }
        return jobs;
    }
}
