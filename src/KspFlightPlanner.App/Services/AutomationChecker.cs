using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Dispatch;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.Services;

/// <summary>Checks that an automation can work (<see cref="AutomationCheck"/>), with the ships, places and debris the save has now.</summary>
public sealed class AutomationChecker(SaveSync sync, BodyRotation rotation, JobRepository jobs, VesselProfileRepository profiles)
{
    /// <summary>What's wrong with the steps as they're filled in; quick, for while they're edited.</summary>
    public IReadOnlyList<CheckLine> Settings(Automation a) => AutomationCheck.Settings(a, Actions(), World(a, new Dictionary<string, CelestialBody>(), new Dictionary<string, double?>()));

    /// <summary>The base plan: every trip planned from where it would start.</summary>
    public async Task<CheckResult> RunAsync(Automation a)
    {
        var bodies = sync.StockBodies();
        var world = World(a, bodies, new Dictionary<string, double?>());
        var turned = new Dictionary<string, double?>();
        foreach (var name in world.Places.Values.Where(p => p.Orbit is null).Select(p => p.Body).Concat(world.Ships.Values.Where(s => s.Orbit is null).Select(s => s.Body)).Distinct())
            if (bodies.TryGetValue(name, out var body)) turned[name] = await rotation.InitialRotationDegAsync(body);
        world = World(a, bodies, turned);
        var actions = Actions();
        return await Task.Run(() => AutomationCheck.Run(a, actions, world));
    }

    private Dictionary<string, string> Actions() => jobs.GetJobs().ToDictionary(j => j.Id, j => j.Action);

    public static bool HasKlaw(SavedVessel v) =>
        v.Parts.Any(p => p.Name.Contains("claw", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("grappl", StringComparison.OrdinalIgnoreCase));

    /// <summary>The debris round a body that the sweep could go to, as the save has it.</summary>
    private List<SavedVessel> Debris(CelestialBody body) =>
        sync.Save?.Vessels.Where(v => v.Type == "Debris" && sync.InGame(v.Id) && DebrisSweep.Graspable(v, sync.Parts.Catalog) && v.Orbit is { IsClosed: true } o && o.BodyName == body.Name
                                      && Kepler.PeriapsisRadius(o.ToElements()) >= Rendezvous.LowestPassRadiusM(body)).ToList() ?? [];

    private CheckWorld World(Automation a, IReadOnlyDictionary<string, CelestialBody> bodies, IReadOnlyDictionary<string, double?> rotations)
    {
        var ships = new Dictionary<string, CheckShip>();
        var places = new Dictionary<string, CheckPlace>();
        if (sync.Save is not { } save) return new CheckWorld(ships, places, 0, _ => throw new ArgumentException("Pick a KSP save first."));
        var stock = bodies.Count > 0 ? bodies : sync.StockBodies();
        var catalog = sync.Parts.Catalog;
        static bool Down(SavedVessel v) => v.Situation is "LANDED" or "SPLASHED" or "PRELAUNCH";
        string BodyOf(SavedVessel v) => v.Orbit?.BodyName ?? "";

        foreach (var id in a.Steps.Select(s => s.PlaceId).Where(i => i.Length > 0).Distinct())
            if (save.Vessels.FirstOrDefault(v => v.PersistentId == id) is { } v)
                places[id] = new CheckPlace(id, v.Name, BodyOf(v), Down(v) ? null : v.Orbit?.ToElements(),
                    Down(v) && stock.TryGetValue(BodyOf(v), out var ground)
                        ? Landing.PadsOf(ground, save, v).Select(p => new CheckPad(p.LandingPad!.Number, p.Name, p.LandingPad.LatitudeDeg, p.LandingPad.LongitudeDeg, p.LandingPad.DeckHeightM)).ToList()
                        : []);

        var craft = sync.Craft;
        var cargo = profiles.GetAll().SelectMany(p => p.CargoTanks ?? []).ToHashSet();
        foreach (var id in a.Steps.Select(s => s.CraftId).Where(i => i.Length > 0).Distinct())
        {
            if (craft.Where(v => v.Parts.Any(p => p.PersistentId == id)).MinBy(v => v.Parts.Count) is not { } v) continue;
            var stack = v.DockedInId is { } s ? save.FindVessel(s) : null;
            var at = stack ?? v;
            var body = stock.GetValueOrDefault(BodyOf(at));
            var pad = body is null || !Down(at) ? null
                : save.Vessels.Where(p => p.LandingPad is not null && BodyOf(p) == body.Name).FirstOrDefault(p => Landing.OnPad(body, save, p)?.Id == at.Id);
            var place = stack?.PersistentId ?? (pad is null ? "" : Landing.PadBase(body!, save, pad)?.PersistentId ?? "");
            var report = VesselAnalysis.Analyze(v, catalog);
            var mono = report.Resources.FirstOrDefault(r => r.Name == "MonoPropellant");
            // What its engines are for: the first base it goes to, else where it is.
            var weighedAt = a.Steps.Where(x => x.CraftId == id).Select(x => places.GetValueOrDefault(x.PlaceId)).FirstOrDefault(p => p is { Orbit: null })?.Body ?? BodyOf(at);
            var g = stock.TryGetValue(weighedAt, out var w) ? w.Mu / (w.EquatorialRadiusM * w.EquatorialRadiusM) : 0;
            ships[id] = new CheckShip(id, v.Name, BodyOf(at), place, report.DeltaVVacuum, FullDeltaV(report, catalog), mono?.Amount ?? 0, mono?.MaxAmount ?? 0, report.WetMassT,
                g > 0 && report.WetMassT > 0 ? report.FullThrustKn / report.WetMassT / g : 0, HasKlaw(v))
            {
                Orbit = Down(at) ? null : at.Orbit?.ToElements(),
                Ground = (at.LatitudeDeg, at.LongitudeDeg, at.AltitudeM),
                HasCargo = v.Parts.Any(p => cargo.Contains(p.PersistentId)),
                DvWith = (pick, filled) => VesselAnalysis.Analyze(Holding(v, cargo, pick, filled), catalog).DeltaVVacuum,
            };
        }

        // Looked up here, on the UI's thread; weighed when it's planned.
        var debris = a.Steps.Any(s => s.PlaceId.Length == 0) ? stock.Values.ToDictionary(b => b.Name, Debris) : [];
        return new CheckWorld(ships, places, sync.Now ?? save.Ut, r => r.Kind == TripKind.Sweep
            ? TripDesk.Sweep(r, (debris.GetValueOrDefault(r.FromBody) ?? []).Select(d =>
            {
                var report = VesselAnalysis.Analyze(d, catalog);
                return new DebrisPiece(d.Id, d.Name, report.WetMassT, report.DeltaVVacuum, d.Orbit!.ToElements());
            }).ToList(), stock, RouteWatch.LeadS)
            : TripDesk.Plan(r, stock, RouteWatch.LeadS, r.Kind == TripKind.Meet ? null : rotations.GetValueOrDefault(r.ToBody), r.Kind == TripKind.Meet ? null : rotation.Bake(r.ToBody)))
        {
            DebrisRound = b => debris.GetValueOrDefault(b)?.Count ?? 0,
        };
    }

    /// <summary>The ship with the tanks picked full and its other fuel gone, or those empty and the rest full.</summary>
    private static SavedVessel Holding(SavedVessel v, IReadOnlySet<string> cargo, FuelPick pick, bool filled) => v with
    {
        Parts = v.Parts.Select(p => p with
        {
            Resources = p.Resources.Select(r => r.Name is not ("LiquidFuel" or "Oxidizer" or "MonoPropellant") ? r
                : r with { Amount = pick.Takes(r.Name, cargo.Contains(p.PersistentId)) == filled ? r.MaxAmount : 0 }).ToList(),
        }).ToList(),
    };

    /// <summary>Its Δv with the tanks of what its engines burn, and its monopropellant, full: Isp·g₀·ln(m / (m − fuel)).</summary>
    private static double FullDeltaV(VesselReport r, PartCatalog catalog)
    {
        var burns = r.Engines.Where(e => e.CountedForDeltaV).SelectMany(e => e.Propellants.Select(p => p.Name)).ToHashSet();
        double Room(ResourceTotal t) => Math.Max(0, t.MaxAmount - t.Amount) * catalog.Density(t.Name);
        var fuelRoom = r.Resources.Where(t => burns.Contains(t.Name)).Sum(Room);
        var mass = r.WetMassT + fuelRoom + r.Resources.Where(t => t.Name == "MonoPropellant" && !burns.Contains(t.Name)).Sum(Room);
        var fuel = r.PropellantMassT + fuelRoom;
        return fuel <= 0 || fuel >= mass || r.EffectiveIspS <= 0 ? r.DeltaVVacuum : r.EffectiveIspS * VesselAnalysis.G0 * Math.Log(mass / (mass - fuel));
    }
}
