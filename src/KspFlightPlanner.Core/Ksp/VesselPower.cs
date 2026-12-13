using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core.Ksp;

/// <summary>
/// A vessel's power where it is now (docs/VESSELS.md "Power through the night"): its night and day there, and what share of
/// the time its core needs and its secondary loads have power. Core is keeping control (probe cores and pods); secondary is
/// work that can wait for daylight (the lab, drills and converters), counted on top of the core. Transmitting comes in short
/// bursts, so it isn't a share of the time: it's what sending draws, and how long full batteries keep it up.
/// </summary>
/// <param name="Core">The budget with only the core on.</param>
/// <param name="All">With the secondary loads on as well.</param>
/// <param name="CoreCoverage">Share of the time (0 to 1) the core has power, day and night.</param>
/// <param name="AllCoverage">Share of the time the core and the secondary loads can all run.</param>
/// <param name="Transmitter">The antenna it would send through (the hungriest) and its draw while sending, EC/s; null without one.</param>
public sealed record VesselPower(PowerSituation Situation, PowerBudgetResult Core, PowerBudgetResult All, double CoreCoverage, double AllCoverage,
    PowerLine? Transmitter)
{
    public static readonly IReadOnlySet<string> CoreLoads = new HashSet<string> { nameof(PowerKind.Command) };

    public static readonly IReadOnlySet<string> AllLoads = new HashSet<string>
    {
        nameof(PowerKind.Command), nameof(PowerKind.Lab), nameof(PowerKind.Converter), nameof(PowerKind.Drill),
    };

    /// <summary>It has secondary loads (a lab, drills or converters).</summary>
    public bool HasSecondary => All.UsedEcS > Core.UsedEcS + 1e-12;

    /// <summary>How long full batteries keep it sending in the dark, on top of the core (s); null without a transmitter.</summary>
    public double? SendingS => Transmitter is { } t && t.EcPerSecond > 0
        ? Core.BatteryEc / Math.Max(1e-12, t.EcPerSecond + Core.UsedEcS - Core.MadeInDarkEcS)
        : null;

    /// <summary>In sunlight its panels keep up with sending (on top of the core).</summary>
    public bool SendsOnSunlight => Transmitter is { } t && Core.MadeInSunEcS >= t.EcPerSecond + Core.UsedEcS;

    /// <summary>Null when it isn't somewhere with a steady day and night (escaping, or not at a known body).</summary>
    public static VesselPower? Of(SavedVessel vessel, IEnumerable<SavedPart> parts, PartCatalog catalog, IReadOnlyDictionary<string, CelestialBody> bodies)
    {
        if (vessel.Orbit is not { } o || o.BodyName is not { } name || !bodies.TryGetValue(name, out var body)) return null;
        if (bodies.Values.FirstOrDefault(b => b.IsDefault) is not { } home) return null;
        var system = bodies.Values.ToList();
        PowerSituation situation;
        if (vessel.Situation is "LANDED" or "SPLASHED" or "PRELAUNCH") situation = PowerBudget.OnSurface(body, system);
        else if (o.Eccentricity >= 1 || o.SemiMajorAxisM <= 0) return null;
        else if (body.ParentId is null) situation = new PowerSituation($"{body.Name} orbit", o.SemiMajorAxisM, 0, 1); // around the Sun: no night
        else situation = PowerBudget.InOrbit(body, o.SemiMajorAxisM - body.EquatorialRadiusM, system);

        var list = parts.Select(p => catalog.Part(p.Name)).OfType<KspPart>().GroupBy(p => p.Name).Select(g => (g.First(), g.Count())).ToList();
        var homeSun = PowerBudget.SunDistance(home, system);
        var core = PowerBudget.Work(list, catalog, situation, homeSun, CoreLoads, fuelCells: false);
        var all = PowerBudget.Work(list, catalog, situation, homeSun, AllLoads, fuelCells: false);
        var transmitter = core.Lines.FirstOrDefault(l => l.Kind == nameof(PowerKind.Antenna));
        return new VesselPower(situation, core, all, Coverage(core), Coverage(all), transmitter);
    }

    /// <summary>
    /// Share of the time the loads counted have power, once day and night have settled into a pattern. In sunlight they run
    /// while what's made keeps up (all of the day if it does, Made/Used of it if not); a surplus fills the batteries, up to
    /// what they hold. At night they run off the batteries until they're flat, t = E / (Used − Made in the dark), then only
    /// as much as the dark makes. Batteries are taken as flat at dawn unless the night never empties them.
    /// </summary>
    public static double Coverage(PowerBudgetResult r)
    {
        var used = r.UsedEcS;
        if (used <= 1e-12) return 1;
        var day = r.Situation.DayS;
        var night = r.Situation.NightS;
        var total = day + night;
        if (total <= 0) return 1;
        var sun = r.MadeInSunEcS;
        var dark = r.MadeInDarkEcS;

        var dayRun = sun >= used ? day : day * sun / used;
        double nightRun;
        if (dark >= used) nightRun = night;
        else
        {
            var stored = sun > used ? Math.Min(r.BatteryEc, (sun - used) * day) : 0;
            // Nothing to fill them in the day, but they hold some to begin with: it doesn't last past the first night.
            var t = Math.Min(night, stored / (used - dark));
            nightRun = t + (night - t) * dark / used;
        }
        return Math.Clamp((dayRun + nightRun) / total, 0, 1);
    }
}
