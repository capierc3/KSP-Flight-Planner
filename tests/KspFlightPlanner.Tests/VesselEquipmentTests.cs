using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.Tests;

/// <summary>A vessel report's Equipment (docs/VESSELS.md "Equipment"): the parts that say what a craft can do.</summary>
public sealed class VesselEquipmentTests
{
    private static KspPart Def(string name, string title, string? category, int crew = 0, IReadOnlyList<PartAntenna>? antennas = null,
        IReadOnlyList<PartPower>? power = null) =>
        new(name, title, category, null, 0.1, 100, crew, [], [], antennas ?? [], Power: power);

    private static readonly PartCatalog Catalog = new(
    [
        Def("probeCoreOcto", "Probe Core OKTO", "Pods", antennas: [new("INTERNAL", 5000, true, 0.75)]),
        Def("mk1pod", "Mk1 Command Pod", "Pods", crew: 1),
        Def("RelayAntenna5", "RA-2 Relay Antenna", "Communication", antennas: [new("RELAY", 2e9, true, 0.75)]),
        Def("longAntenna", "Communotron 16", "Communication", antennas: [new("DIRECT", 5e5, true, 1)]),
        Def("sensorThermometer", "2HOT Thermometer", "Science"),
        Def("solarPanels5", "OX-STAT Photovoltaic Panels", "Electrical", power: [new(PowerKind.Solar, 0.35, Tracking: false)]),
        Def("batteryPack", "Z-100 Rechargeable Battery Pack", "Electrical"),
        Def("dockingPort2", "Clamp-O-Tron Docking Port", "Coupling"),
        Def("navLight1", "Navigation Light Mk1", "Utility", power: [new(PowerKind.Light, -0.04)]),
        Def("MiniDrill", "Drill-O-Matic Junior", "Utility", power: [new(PowerKind.Drill, -1.5)]),
    ], []);

    private static SavedPart Part(string name, double ec = 0) =>
        new(name, 0.1, ec > 0 ? [new PartResource("ElectricCharge", ec, ec)] : [], [], []);

    [Fact]
    public void Lists_the_parts_that_matter_and_leaves_out_the_rest()
    {
        var parts = new[]
        {
            Part("probeCoreOcto", 10) with { IsCommand = true },
            Part("RelayAntenna5"), Part("RelayAntenna5"), Part("longAntenna"),
            Part("sensorThermometer"),
            Part("solarPanels5"), Part("solarPanels5"), Part("batteryPack", 100),
            Part("dockingPort2") with { DockingPorts = [new SavedDockingPort("Ready", "", null)] },
            Part("navLight1"), Part("navLight1"),
            Part("MiniDrill"),
        };
        var e = VesselEquipment.Of(parts, Catalog);

        Assert.Equal([new EquipmentItem("2HOT Thermometer", 1)], e.Science);
        Assert.Equal([new EquipmentItem("RA-2 Relay Antenna", 2), new EquipmentItem("Communotron 16", 1)], e.Antennas);
        Assert.Equal([new EquipmentItem("OX-STAT Photovoltaic Panels", 2)], e.Power);
        Assert.Equal([new EquipmentItem("Probe Core OKTO", 1)], e.Command);
        Assert.Equal([new EquipmentItem("Clamp-O-Tron Docking Port", 1)], e.Docking);
        Assert.Equal([new EquipmentItem("Drill-O-Matic Junior", 1)], e.Mining);
        Assert.DoesNotContain(new[] { e.Science, e.Antennas, e.Power, e.Command, e.Docking, e.Mining }.SelectMany(l => l),
            i => i.Title == "Navigation Light Mk1");
        Assert.Equal((0.7, 110.0, 0), (e.SolarEcPerSecond, e.BatteryEc, e.Seats));
        Assert.False(e.InternalOnly);
        // Two RA-2s combine: 2 Gm · (4 Gm / 2 Gm)^0.75 ≈ 3.36 Gm, as relays and with the Communotron too.
        Assert.Equal(2e9 * Math.Pow(2, 0.75), e.RelayPower, 0);
        Assert.True(e.AntennaPower > e.RelayPower);
    }

    [Fact]
    public void A_pod_with_only_its_own_antenna_says_so_and_counts_its_seats()
    {
        var e = VesselEquipment.Of([Part("mk1pod") with { IsCommand = true }, Part("probeCoreOcto") with { IsCommand = true }], Catalog);
        Assert.True(e.InternalOnly);
        Assert.Empty(e.Antennas);
        Assert.Equal(5000, e.AntennaPower);
        Assert.Equal(1, e.Seats);
    }
}
