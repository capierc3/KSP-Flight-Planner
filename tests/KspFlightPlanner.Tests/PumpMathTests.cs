using KspFlightPlanner.Refueler;

namespace KspFlightPlanner.Tests;

/// <summary>Unloading down to exactly what a craft keeps, and why a base makes no fuel (docs/TRAFFIC-CONTROLLER.md, docs/DISPATCHER.md).</summary>
public class PumpMathTests
{
    private static readonly double[] Density = [0.005, 0.005, 0.004];

    // About STOT-01: 10.7 t dry, a vacuum engine burning LF and oxidizer 9 to 11.
    private static double DeltaV(double[] u)
    {
        var fuel = Math.Min(u[0] / 9, u[1] / 11) * 20 * 0.005;
        var mass = 10.7 + u[0] * 0.005 + u[1] * 0.005 + u[2] * 0.004;
        return 340 * 9.80665 * Math.Log(mass / (mass - fuel));
    }

    [Theory]
    [InlineData(0.00125)] // a quarter second through a standard port
    [InlineData(1.3)]
    [InlineData(1000)] // hours in one step, at high time warp
    public void Unloading_keeps_exactly_the_delta_v_and_monopropellant(double step)
    {
        double[] held = [4590, 5610, 640], room = [20000, 20000, 5000];
        var steps = 0;
        while (PumpMath.Unload(held, room, Density, step, 400, 70, DeltaV) > PumpMath.NothingT) Assert.True(++steps < 100_000);
        Assert.Equal(400, DeltaV(held), 1);
        Assert.True(DeltaV(held) >= 400);
        Assert.Equal(70, held[2], 1);
        Assert.Empty(PumpMath.NoRoomFor(held, room, Density, 400, 70, DeltaV));
    }

    [Fact]
    public void What_leaves_the_craft_is_what_the_station_gets()
    {
        double[] held = [4590, 5610, 640], room = [20000, 20000, 5000];
        var tons = PumpMath.Unload(held, room, Density, 2, 400, 70, DeltaV);
        Assert.Equal(2, tons, 6);
        for (var i = 0; i < 3; i++)
            Assert.Equal(new[] { 4590.0, 5610, 640 }[i] - held[i], new[] { 20000.0, 20000, 5000 }[i] - room[i], 6);
    }

    [Fact]
    public void A_station_with_no_room_is_told_from_a_craft_that_is_done()
    {
        double[] held = [4590, 5610, 640], room = [20000, 100, 5000];
        while (PumpMath.Unload(held, room, Density, 5, 400, 70, DeltaV) > PumpMath.NothingT) { }
        Assert.Contains(1, PumpMath.NoRoomFor(held, room, Density, 400, 70, DeltaV));
        Assert.True(DeltaV(held) >= 400);
    }

    [Fact]
    public void A_craft_already_below_what_it_keeps_gives_only_spare_monopropellant()
    {
        double[] held = [90, 110, 100], room = [1000, 1000, 1000];
        PumpMath.Unload(held, room, Density, 10, 400, 70, DeltaV);
        Assert.Equal([90.0, 110, 70], held);
    }

    [Fact]
    public void A_base_says_what_stops_it()
    {
        static KeyValuePair<double, bool> Drill(double ore, bool on) => new(ore, on);
        Assert.Empty(BaseHealth.Problems([Drill(0.3, true)], 2, 1, 1));
        Assert.Equal(["its drills are switched off"], BaseHealth.Problems([Drill(0.3, false)], 1, 1, 1));
        Assert.Equal(["there's no ore in the ground here"], BaseHealth.Problems([Drill(0, true)], 1, 1, 1));
        Assert.Equal(["it has no drills", "its converters are switched off"], BaseHealth.Problems([], 1, 0, 1));
        Assert.Equal(["it has no power for its drills and converters"], BaseHealth.Problems([Drill(0.3, true)], 1, 1, 0));
        Assert.Equal(["its power runs the drills and converters 82% of the time"], BaseHealth.Problems([Drill(0.3, true)], 1, 1, 0.82));
    }
}
