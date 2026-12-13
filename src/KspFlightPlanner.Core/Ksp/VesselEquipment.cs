namespace KspFlightPlanner.Core.Ksp;

/// <summary>One kind of part on a vessel, and how many.</summary>
public sealed record EquipmentItem(string Title, int Count);

/// <summary>
/// The parts on a vessel that say what it can do, for its report (docs/VESSELS.md "Equipment"): science, antennas, power,
/// command and crew space, docking ports and mining. Struts, lights, tanks and the like are left out; engines have their own
/// section. Read from the parts in the save and what the part catalog knows of each.
/// </summary>
/// <param name="AntennaPower">All its antennas together (CommNet's combined power, m); 0 without any.</param>
/// <param name="RelayPower">Its relay antennas together (m): how far it passes others' signals on; 0 if it can't.</param>
/// <param name="InternalOnly">Its only antenna is a probe core's or pod's own short one.</param>
/// <param name="SolarEcPerSecond">Its solar panels at Kerbin's distance from the Sun, facing it.</param>
/// <param name="GeneratorEcPerSecond">What it makes without the Sun or fuel (RTGs).</param>
/// <param name="BatteryEc">Electric charge it can store.</param>
public sealed record VesselEquipment(
    IReadOnlyList<EquipmentItem> Science,
    IReadOnlyList<EquipmentItem> Antennas,
    IReadOnlyList<EquipmentItem> Power,
    IReadOnlyList<EquipmentItem> Command,
    IReadOnlyList<EquipmentItem> Docking,
    IReadOnlyList<EquipmentItem> Mining,
    double AntennaPower,
    double RelayPower,
    bool InternalOnly,
    double SolarEcPerSecond,
    double GeneratorEcPerSecond,
    double FuelCellEcPerSecond,
    double BatteryEc,
    int Seats)
{
    public static VesselEquipment Of(IEnumerable<SavedPart> parts, PartCatalog catalog)
    {
        var all = parts.Select(p => (Saved: p, Part: catalog.Part(p.Name))).ToList();
        var known = all.Where(p => p.Part is not null).Select(p => (p.Saved, Part: p.Part!)).ToList();

        static IReadOnlyList<EquipmentItem> Count(IEnumerable<KspPart> list) =>
            list.GroupBy(p => p.Title).Select(g => new EquipmentItem(g.Key, g.Count()))
                .OrderByDescending(i => i.Count).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

        var antennas = known.SelectMany(p => p.Part.Antennas).ToList();
        var power = known.SelectMany(p => p.Part.PowerModules).ToList();
        double Makes(PowerKind kind) => power.Where(m => m.Kind == kind).Sum(m => Math.Abs(m.EcPerSecond));

        return new VesselEquipment(
            Count(known.Where(p => p.Part.Category == "Science").Select(p => p.Part)),
            Count(known.Where(p => p.Part.Antennas.Any(a => a.Type != "INTERNAL")).Select(p => p.Part)),
            Count(known.Where(p => p.Part.PowerModules.Any(m => m.Makes)).Select(p => p.Part)),
            Count(known.Where(p => p.Part.CrewCapacity > 0 || p.Saved.IsCommand).Select(p => p.Part)),
            Count(known.Where(p => p.Saved.DockingPorts.Count > 0).Select(p => p.Part)),
            Count(known.Where(p => p.Part.PowerModules.Any(m => m.Kind is PowerKind.Drill or PowerKind.Converter)).Select(p => p.Part)),
            CommNet.CombinedPower(antennas),
            CommNet.RelayPower(antennas),
            antennas.Count > 0 && antennas.All(a => a.Type == "INTERNAL"),
            Makes(PowerKind.Solar),
            Makes(PowerKind.Generator),
            Makes(PowerKind.FuelCell),
            all.SelectMany(p => p.Saved.Resources).Where(r => r.Name == "ElectricCharge").Sum(r => r.MaxAmount),
            known.Sum(p => p.Part.CrewCapacity));
    }
}
