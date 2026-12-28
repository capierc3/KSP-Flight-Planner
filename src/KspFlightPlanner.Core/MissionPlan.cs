namespace KspFlightPlanner.Core;

/// <summary>A rocket phase (stage group) that has to supply the Δv of the legs assigned to it.</summary>
public sealed record PhaseDefinition(string Name, double MarginPercent = 10, double ExtraDv = 0);

/// <summary>Per-leg choices: which phase flies it and how.</summary>
public sealed record LegSetting(int PhaseIndex, bool UseAerobrake, bool IncludePlaneChange);

/// <summary>
/// A place the mission visits, with an optional note ("Dock at station, pick up Jeb") and the tools of the leg that
/// arrives here: <paramref name="Transfer"/> makes it a transfer leg flown in a chosen launch window,
/// <paramref name="Rendezvous"/> a rendezvous leg that meets the craft at this stop, <paramref name="Landing"/> a landing
/// at a chosen spot on a surface stop, <paramref name="Launch"/> a launch into an inclined orbit, <paramref name="Arrival"/>
/// an arrival in an inclined orbit of another body. <paramref name="Deploy"/> is a step at the stop itself: releasing a
/// satellite constellation from a resonant orbit.
/// </summary>
/// <remarks>
/// <see cref="FlownBy"/> is the tag of the mission vessel that flies the leg into this stop (null: the first vessel).
/// <see cref="Done"/> says the step has happened, and how we know.
/// </remarks>
public sealed record MissionStop(string NodeKey, string? Note = null, TransferLeg? Transfer = null, DeployStep? Deploy = null,
    RendezvousLeg? Rendezvous = null, LandingLeg? Landing = null, LaunchLeg? Launch = null, ArrivalLeg? Arrival = null)
{
    public string? FlownBy { get; init; }
    public StepDone? Done { get; init; }

    /// <summary>What happens at the stop once there, in order: a vessel released or docked, a task (null: nothing).</summary>
    public IReadOnlyList<StopEvent>? Events { get; init; }
}

/// <summary>What happens at a stop between vessels, or a job done there.</summary>
public enum StopEventKind
{
    /// <summary><see cref="StopEvent.Vessel"/> comes off <see cref="StopEvent.Other"/> (decoupled or undocked) and flies on its own from here.</summary>
    Release,
    /// <summary><see cref="StopEvent.Vessel"/> docks with <see cref="StopEvent.Other"/>: the two fly as one stack, steered by the other, until released.</summary>
    Dock,
    /// <summary>Something done there by hand, with no burn: an EVA, a crew transfer, an experiment (<see cref="StopEvent.Note"/> says what).</summary>
    Task,
}

/// <summary>
/// One thing that happens at a stop: <paramref name="Vessel"/> released from or docked with <paramref name="Other"/>,
/// or a task by <paramref name="Vessel"/>. Ticked done by hand, like a step.
/// </summary>
public sealed record StopEvent(StopEventKind Kind, string Vessel, string? Other = null, string? Note = null)
{
    public StepDone? Done { get; init; }

    /// <summary>"Release B from A", "Dock B with A", "Task (B): EVA to fix the antenna".</summary>
    public string Title(Func<string, string> name) => Kind switch
    {
        StopEventKind.Release => $"Release {name(Vessel)}" + (Other is { } o ? $" from {name(o)}" : ""),
        StopEventKind.Dock => $"Dock {name(Vessel)}" + (Other is { } o ? $" with {name(o)}" : ""),
        _ => string.IsNullOrWhiteSpace(Note) ? $"Task for {name(Vessel)}" : $"{Note!.Trim()} ({name(Vessel)})",
    };
}

/// <summary>How a step came to be done: flown through the planner, or ticked by hand (a mission written after the fact).</summary>
public enum DoneHow { Flown, Marked }

/// <summary>A step that has happened: how we know, and the game time it was done (or ticked), when known.</summary>
public sealed record StepDone(DoneHow How, double? Ut = null);

/// <summary>
/// One of the ships a mission flies, by a short tag (A, B, S…) its steps name. <paramref name="SaveVesselId"/> links it
/// to a vessel in the KSP save (the persistent id, as flight logs use it); <paramref name="JoinsAtStop"/> is the stop
/// it joins the mission at (null: from the start). <paramref name="RootUid"/> is the linked vessel's root part, which keeps
/// the link when docking gives the vessel another id (docs/SAVE-AND-LIVE-GAME.md §5).
/// </summary>
public sealed record MissionVessel(string Tag, string Name, string? DesignPath = null, string? SaveVesselId = null, int? JoinsAtStop = null, string? RootUid = null);

/// <summary>Where a mission is in its life.</summary>
public enum MissionState { Draft, Ready, InFlight, Done, Failed }

/// <summary>
/// A saved mission: ordered stops plus phase/leg choices, the route-wide options, the design checked against it
/// (by .craft file path) and free-form notes. <paramref name="Places"/> are the mission's own places its stops can be
/// at (crafts met, constellation orbits), kept here rather than on the Locations pane. Serialised to the database as
/// JSON; added fields need defaults so missions saved before them still read.
/// </summary>
public sealed record MissionDefinition(
    IReadOnlyList<MissionStop> Stops,
    IReadOnlyList<PhaseDefinition> Phases,
    IReadOnlyList<LegSetting> Legs,
    bool UseAerobraking = true,
    bool IncludePlaneChanges = false,
    string? DesignPath = null,
    string? Notes = null,
    IReadOnlyList<CustomLocation>? Places = null,
    IReadOnlyList<MissionVessel>? Vessels = null)
{
    /// <summary>The first vessel's tag, for steps that don't name one.</summary>
    public const string FirstTag = "A";

    /// <summary>
    /// The mission's vessels. A mission saved before missions had several (only a <see cref="DesignPath"/>) has one,
    /// A, flying that design.
    /// </summary>
    public IReadOnlyList<MissionVessel> AllVessels =>
        Vessels is { Count: > 0 } vessels ? vessels : [new MissionVessel(FirstTag, "Vessel A", DesignPath)];

    /// <summary>The tag of the vessel that flies the leg into stop <paramref name="index"/>.</summary>
    public string FlownBy(int index)
    {
        var tag = index >= 0 && index < Stops.Count ? Stops[index].FlownBy : null;
        var vessels = AllVessels;
        return tag is not null && vessels.Any(v => v.Tag == tag) ? tag : vessels[0].Tag;
    }

    /// <summary>
    /// The vessel <paramref name="tag"/> is carried by on the way into stop <paramref name="index"/> (null: it flies on its
    /// own). A vessel whose first event is a release rides its carrier from the start until then; a dock makes it ride
    /// the vessel it docked with until it's released again. Events at a stop happen after arriving there.
    /// </summary>
    public string? CarrierOf(string tag, int index)
    {
        string? carrier = null;
        var first = Stops.SelectMany(s => s.Events ?? []).FirstOrDefault(e => e.Vessel == tag && e.Kind != StopEventKind.Task);
        if (first is { Kind: StopEventKind.Release, Other: { } from } && from != tag) carrier = from;
        for (var i = 0; i < index && i < Stops.Count; i++)
            foreach (var e in Stops[i].Events ?? [])
            {
                if (e.Vessel != tag) continue;
                if (e.Kind == StopEventKind.Release) carrier = null;
                else if (e.Kind == StopEventKind.Dock && e.Other is { } host && host != tag) carrier = host;
            }
        return carrier;
    }

    /// <summary>
    /// The vessel that really flies the leg into stop <paramref name="index"/>: the one it's flown by, or what carries it
    /// (the carrier's carrier, and so on, for a stack).
    /// </summary>
    public string Flyer(int index)
    {
        var tag = FlownBy(index);
        var seen = new HashSet<string> { tag };
        while (CarrierOf(tag, index) is { } carrier && seen.Add(carrier)) tag = carrier;
        return tag;
    }

    /// <summary>
    /// Why stop <paramref name="index"/>'s "flown by" doesn't fly it: "Relay B rides on Carrier here: Carrier flies this
    /// step." Null when it's fine.
    /// </summary>
    public string? FlyerNote(int index)
    {
        var tag = FlownBy(index);
        var flyer = Flyer(index);
        if (flyer == tag) return null;
        string Name(string t) => AllVessels.FirstOrDefault(v => v.Tag == t)?.Name ?? t;
        return $"{Name(tag)} rides on {Name(CarrierOf(tag, index)!)} here: {Name(flyer)} flies this step.";
    }

    /// <summary>Whether flying step <paramref name="step"/> is done already: its event's tick, or its stop's for a leg.</summary>
    public bool StepDone(int stopIndex, int? eventIndex) =>
        stopIndex >= 0 && stopIndex < Stops.Count && (eventIndex is { } e
            ? Stops[stopIndex].Events is { } events && e < events.Count && events[e].Done is not null
            : stopIndex == 0 || Stops[stopIndex].Done is not null);

    /// <summary>Steps (stops after the start) done, counted from the first: where flying the mission picks up.</summary>
    public int DoneSteps => Stops.Skip(1).TakeWhile(s => s.Done is not null).Count();
}

/// <summary>The legs flown to reach stop <see cref="ToStop"/> from the previous stop.</summary>
public sealed record RouteSegment(int ToStop, IReadOnlyList<RouteLeg> Legs);

public sealed record PhaseSummary(PhaseDefinition Phase, double RequiredDv, double MarginDv)
{
    public double TotalDv => RequiredDv + MarginDv;
}

public static class MissionPlanner
{
    /// <summary>One segment per consecutive pair of stops (segment i ends at stop i + 1).</summary>
    public static IReadOnlyList<RouteSegment> BuildRoute(DeltaVMap map, IReadOnlyList<DvMapNode> stops) =>
        Enumerable.Range(1, Math.Max(0, stops.Count - 1))
            .Select(i => new RouteSegment(i, map.Route(stops[i - 1], stops[i])))
            .ToList();

    /// <summary>
    /// Flies "surface → low orbit → higher orbit" as one leg (and the same down): a launch goes straight to the orbit
    /// it wants rather than parking in the low orbit first. The Δv is the two map edges added (the low orbit's climb
    /// plus the Hohmann raise), which is what the launch costs either way. Only orbits <paramref name="isOrbit"/> picks
    /// are joined, and only where the low orbit isn't a stop and no leg tool supplies either edge.
    /// </summary>
    public static IReadOnlyList<RouteSegment> CombineClimbs(IReadOnlyList<RouteSegment> segments, Func<DvMapNode, bool> isOrbit) =>
        segments.Select(segment =>
        {
            var legs = new List<RouteLeg>();
            foreach (var leg in segment.Legs)
            {
                if (legs.Count > 0 && legs[^1] is { IsCombined: false, IsFromTool: false } previous && !leg.IsFromTool
                    && previous.To.Kind == "LowOrbit" && leg.From == previous.To
                    && (previous.From.Kind == "Surface" && isOrbit(leg.To) || isOrbit(previous.From) && leg.To.Kind == "Surface"))
                    legs[^1] = Combine(previous, leg);
                else legs.Add(leg);
            }
            return legs.Count == segment.Legs.Count ? segment : segment with { Legs = legs };
        }).ToList();

    /// <summary>
    /// Flies "craft → low orbit → craft" around one body as one leg. The map reaches a craft only through its body's low
    /// orbit, but going from one craft to the next you never stop there: the leg is a rendezvous (§6.4), so a low orbit
    /// in the middle would read like a stop the mission makes. <paramref name="isCraft"/> picks the craft.
    /// </summary>
    public static IReadOnlyList<RouteSegment> CombineCraftHops(IReadOnlyList<RouteSegment> segments, Func<DvMapNode, bool> isCraft) =>
        segments.Select(segment =>
        {
            var legs = segment.Legs;
            if (legs.Count < 2 || legs[0].From == legs[^1].To || !isCraft(legs[0].From) || !isCraft(legs[^1].To)
                || legs.Any(l => l.IsFromTool || l.From.BodyName != legs[0].From.BodyName || l.To.BodyName != legs[0].From.BodyName))
                return segment;
            return segment with { Legs = [Combine(legs.SelectMany(l => l.Parts ?? [l]).ToList())] };
        }).ToList();

    private static RouteLeg Combine(RouteLeg a, RouteLeg b) => Combine([a, b]);

    private static RouteLeg Combine(IReadOnlyList<RouteLeg> parts) => new(
        parts[0].From, parts[^1].To, parts[0].EdgeKey, parts.Sum(p => p.DeltaV), parts.Sum(p => p.MapDeltaV), parts.Sum(p => p.PlaneChangeDv),
        CanAerobrake: parts.Any(p => p.CanAerobrake),
        FlightTime: null,
        // Aerobraking replaces what it can on each part; the rest is still burned.
        AerobrakeDv: parts.Sum(p => p.CanAerobrake ? p.AerobrakeDv : p.DeltaV),
        Parts: parts);

    public static IReadOnlyList<RouteLeg> AllLegs(IReadOnlyList<RouteSegment> segments) =>
        segments.SelectMany(s => s.Legs).ToList();

    /// <summary>Δv this leg actually costs with the chosen options.</summary>
    public static double EffectiveDv(RouteLeg leg, LegSetting setting) =>
        setting.UseAerobrake && leg.CanAerobrake ? leg.AerobrakeDv
        : leg.DeltaV + (setting.IncludePlaneChange ? leg.PlaneChangeDv : 0);

    /// <summary>
    /// Default split. A trip "heads home" when it has an intermediate stop and ends on the start body (its surface
    /// or an orbit around it), e.g. Kerbin surface → Mun orbit → Kerbin surface:
    /// <list type="bullet">
    /// <item>Launch — from a surface start until the first low orbit (or a custom orbit around the same body).</item>
    /// <item>Lander — heading home after landing at the last intermediate stop: everything after it (ascent and
    /// trip home). On a one-way trip ending on a surface: just the final descent.</item>
    /// <item>Return — heading home without that landing: everything after the last intermediate stop.</item>
    /// <item>Transfer — everything else, so a one-way trip through stops (Kerbin surface → Kerbin LO → Duna orbit)
    /// is Launch / Transfer.</item>
    /// </list>
    /// Only phases that fly at least one leg are created (a route with no legs gets a single Transfer phase).
    /// </summary>
    public static (IReadOnlyList<PhaseDefinition> Phases, IReadOnlyList<LegSetting> Legs) DefaultPhases(
        IReadOnlyList<RouteSegment> segments, IReadOnlyList<DvMapNode> stops, bool useAerobraking = true)
    {
        var legs = AllLegs(segments);

        // Launch: leading legs from a surface into orbit, including raising to a custom orbit (e.g. a station)
        // around the same body.
        var launchBody = legs.Count > 0 ? legs[0].From.BodyName : null;
        var launchCount = legs.Count > 0 && legs[0].From.Kind == "Surface"
            ? legs.TakeWhile(l => l.From.Kind == "Surface"
                || (l.From.Kind == "LowOrbit" && l.To.Kind == "Custom" && l.To.BodyName == launchBody)).Count()
            : 0;

        // The trip heads home when it ends on the start body (surface or orbit) after an intermediate stop;
        // homewardStart is the first leg after the last intermediate stop (stops 1 .. n-2).
        var lastIntermediate = stops.Count > 2 ? stops.Count - 2 : -1;
        var headsHome = lastIntermediate > 0 && stops[^1].BodyName == stops[0].BodyName;
        var homewardStart = headsHome
            ? segments.Where(s => s.ToStop <= lastIntermediate).Sum(s => s.Legs.Count)
            : legs.Count;
        var landedBeforeHome = headsHome && stops[lastIntermediate].Kind == "Surface";
        var finalLanding = !headsHome && stops.Count >= 2 && stops[^1].Kind == "Surface";

        var names = Enumerable.Range(0, legs.Count).Select(i =>
            i < launchCount ? "Launch"
            : finalLanding && i == legs.Count - 1 ? "Lander"
            : i >= homewardStart ? (landedBeforeHome ? "Lander" : "Return")
            : "Transfer").ToList();

        // Only the phases some leg flies, in burn order.
        var phases = new[] { "Launch", "Transfer", "Lander", "Return" }
            .Where(names.Contains).Select(n => new PhaseDefinition(n)).ToList();
        if (phases.Count == 0) phases.Add(new PhaseDefinition("Transfer"));

        var settings = names.Select((name, i) => new LegSetting(
            phases.FindIndex(p => p.Name == name), useAerobraking && AerobrakeByDefault(legs, i), false)).ToList();
        return (phases, settings);
    }

    /// <summary>
    /// Re-plans after the stops changed without losing the user's work on the build: every phase is kept as it is
    /// (names, margins, phases they added), and a leg the old route also flew (same from → to, matched in order) keeps
    /// its setting. Only new legs get the default split; their default phase is matched by name, and added at the end
    /// when the user has no phase of that name.
    /// </summary>
    public static (IReadOnlyList<PhaseDefinition> Phases, IReadOnlyList<LegSetting> Legs) KeepPhases(
        IReadOnlyList<PhaseDefinition> phases, IReadOnlyList<RouteLeg> oldLegs, IReadOnlyList<LegSetting> oldSettings,
        IReadOnlyList<RouteSegment> segments, IReadOnlyList<DvMapNode> stops, bool useAerobraking = true, bool includePlaneChanges = false)
    {
        var defaults = DefaultPhases(segments, stops, useAerobraking);
        if (phases.Count == 0) return defaults;

        var old = new Dictionary<(string, string), Queue<LegSetting>>();
        for (var i = 0; i < Math.Min(oldLegs.Count, oldSettings.Count); i++)
        {
            var key = (oldLegs[i].From.Key, oldLegs[i].To.Key);
            if (!old.TryGetValue(key, out var queue)) old[key] = queue = new Queue<LegSetting>();
            queue.Enqueue(oldSettings[i]);
        }

        var kept = phases.ToList();
        var legs = AllLegs(segments);
        var settings = new List<LegSetting>();
        for (var i = 0; i < legs.Count; i++)
        {
            if (old.TryGetValue((legs[i].From.Key, legs[i].To.Key), out var queue) && queue.Count > 0)
            {
                var setting = queue.Dequeue();
                settings.Add(setting with { PhaseIndex = Math.Clamp(setting.PhaseIndex, 0, kept.Count - 1) });
                continue;
            }
            var fallback = defaults.Legs[i];
            var name = defaults.Phases[fallback.PhaseIndex].Name;
            var index = kept.FindIndex(p => p.Name == name);
            if (index < 0)
            {
                kept.Add(new PhaseDefinition(name));
                index = kept.Count - 1;
            }
            settings.Add(fallback with { PhaseIndex = index, IncludePlaneChange = includePlaneChanges });
        }
        return (kept, settings);
    }

    /// <summary>
    /// Aerobraking down to a low orbit only makes sense by default when the trip continues to the surface
    /// (re-entry). Dipping into the atmosphere to reach low orbit and then leaving it again is left to the user.
    /// </summary>
    private static bool AerobrakeByDefault(IReadOnlyList<RouteLeg> legs, int index)
    {
        if (legs[index].To.Kind != "LowOrbit") return true;
        return index + 1 >= legs.Count || legs[index + 1].To.Kind == "Surface";
    }

    /// <summary>
    /// The Δv each vessel flies: every leg into a stop counts for the vessel that flies it (<see cref="MissionDefinition.FlownBy"/>),
    /// with its options, plus <paramref name="steps"/> (Δv of steps at a stop, by stop index). Legs into stops already
    /// done are left out when <paramref name="leftOnly"/>.
    /// </summary>
    public static IReadOnlyDictionary<string, double> DvByVessel(MissionDefinition mission, IReadOnlyList<RouteSegment> segments,
        IReadOnlyList<LegSetting> settings, IEnumerable<(int Stop, double DeltaV)>? steps = null, bool leftOnly = false)
    {
        var result = mission.AllVessels.ToDictionary(v => v.Tag, _ => 0.0);
        var i = 0;
        foreach (var segment in segments)
            foreach (var leg in segment.Legs)
            {
                var setting = i < settings.Count ? settings[i] : new LegSetting(0, false, false);
                i++;
                if (leftOnly && Done(segment.ToStop)) continue;
                result[mission.Flyer(segment.ToStop)] += EffectiveDv(leg, setting);
            }
        foreach (var (stop, dv) in steps ?? [])
            if (!(leftOnly && Done(stop))) result[mission.Flyer(stop)] += dv;
        return result;

        bool Done(int stop) => stop < mission.Stops.Count && mission.Stops[stop].Done is not null;
    }

    /// <param name="steps">Δv of steps at stops (e.g. a constellation deployment), each charged to a phase.</param>
    public static IReadOnlyList<PhaseSummary> Summarize(
        IReadOnlyList<PhaseDefinition> phases, IReadOnlyList<RouteLeg> legs, IReadOnlyList<LegSetting> settings,
        IEnumerable<(int PhaseIndex, double DeltaV)>? steps = null)
    {
        if (legs.Count != settings.Count) throw new ArgumentException("Each leg needs a setting.");

        var required = new double[phases.Count];
        for (var i = 0; i < legs.Count; i++)
            required[Math.Clamp(settings[i].PhaseIndex, 0, phases.Count - 1)] += EffectiveDv(legs[i], settings[i]);
        foreach (var (phase, dv) in steps ?? [])
            required[Math.Clamp(phase, 0, phases.Count - 1)] += dv;

        return phases.Select((p, i) =>
            new PhaseSummary(p, required[i], required[i] * p.MarginPercent / 100 + p.ExtraDv)).ToList();
    }
}
