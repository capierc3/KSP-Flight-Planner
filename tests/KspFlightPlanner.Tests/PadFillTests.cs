using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.LandingPad;
using KspFlightPlanner.Refueler;

namespace KspFlightPlanner.Tests;

/// <summary>What a base makes for the craft on its pad with nobody there (docs/LANDING-PAD.md "The fuel line").</summary>
public class PadFillTests
{
    // The Planetary Base ISRU's recipes.
    private static FuelMaker LfOx => new() { Ore = 0.4, Makes = [0.36, 0.44, 0] };
    private static FuelMaker Mono => new() { Ore = 0.4, Makes = [0, 0, 0.8] };

    [Fact]
    public void Fuel_made_is_what_the_drills_can_keep_up()
    {
        // Three converters want 1.2 ore/s and the drills bring 0.3: a quarter each.
        var made = PadFill.Make(1000, 0.3, [LfOx, LfOx, LfOx], [5000, 6000, 0]);
        Assert.Equal(270, made[0], 6);
        Assert.Equal(330, made[1], 6);
        // Ore to spare: the converter's own rate.
        Assert.Equal(360, PadFill.Make(1000, 5, [LfOx], [5000, 6000, 0])[0], 6);
    }

    [Fact]
    public void A_full_tank_stops_its_recipe_and_leaves_its_ore_to_the_others()
    {
        double[] room = [36, 100, 800];
        // Sharing 0.4 ore/s: LF fills after 200 s, then monopropellant has all the ore.
        var made = PadFill.Make(600, 0.4, [LfOx, Mono], room);
        Assert.Equal(36, made[0], 6);
        Assert.Equal(44, made[1], 6);
        Assert.Equal(0.4 * 200 + 0.8 * 400, made[2], 6);
        Assert.Equal([36.0, 100, 800], room);
    }

    [Fact]
    public void Never_more_than_there_is_room_for_and_nothing_without_ore()
    {
        var made = PadFill.Make(1e9, 0.4, [LfOx, Mono], [4590, 5610, 640]);
        Assert.Equal(4590, made[0], 3);
        Assert.Equal(5610, made[1], 3);
        Assert.Equal(640, made[2], 3);
        Assert.Equal([0.0, 0, 0], PadFill.Make(1000, 0, [LfOx], [5000, 6000, 0]));
        Assert.Equal([0.0, 0, 0], PadFill.Make(1000, 1, [], [5000, 6000, 0]));
    }

    [Fact]
    public void The_planner_and_the_add_on_agree_on_the_deck()
    {
        Assert.Equal(PadGround.Radius, SavedLandingPad.RadiusM, 6);
        Assert.Equal(PadGround.Thickness, SavedLandingPad.ThicknessM, 6);
    }

    [Fact]
    public void A_craft_on_a_pad_is_read_from_the_add_ons_lines()
    {
        var stack = RefuelStack.Parse(
        [
            "STACK\tMin Base", "JOB\tSTOT-01\t0\t0\t9000\t1.6\t0\ttaking what the base makes",
            "PIECE\tMin Base\tBase\t1\t-\t0\t5\t\t1\t2\t3\t4\t5\t6\t",
            "PIECE\tSTOT-01\tProbe\t0\t-\t1200\t5\tpad 1's fuel line\t1\t2\t3\t4\t5\t6\t1",
            "PIECE\tOld\tShip\t0\t-\t1200\t5\tport\t1\t2\t3\t4\t5\t6",
        ])!;
        Assert.Equal("taking what the base makes", stack.JobOf("STOT-01")!.Doing);
        Assert.Equal([null, 1, null], stack.Pieces.Select(p => p.PadNumber));
    }

    [Fact]
    public void How_long_a_fill_takes_matches_what_is_made()
    {
        double[] room = [36, 100, 800], none = [0, 0, 0];
        // 200 s till LF is full, then 720 units of monopropellant at 0.8 a second.
        Assert.Equal(200 + 720 / 0.8, PadFill.Seconds(0.4, [LfOx, Mono], room, none), 3);
        // Enough monopropellant already: only the liquid fuel counts, and oxidizer's last 56 can never come.
        Assert.Equal(200, PadFill.Seconds(0.4, [LfOx, Mono], room, [0, 56, 800]), 3);
        Assert.Equal(100, PadFill.Seconds(0.4, [LfOx, Mono], room, [18, 100, 800]), 3);
        Assert.Equal(0, PadFill.Seconds(0.4, [LfOx], room, room));
        Assert.Equal(0, PadFill.Seconds(0, [LfOx], room, none));
        // A real tanker and base (with converters for either alone): what's made by then leaves just the 1%.
        FuelMaker[] makers = [LfOx, LfOx, new() { Ore = 0.36, Makes = [0.72, 0, 0] }, new() { Ore = 0.44, Makes = [0, 0.88, 0] }];
        double[] tanker = [2700, 2470, 0], enough = [45.9, 56.1, 0];
        var s = PadFill.Seconds(0.28, makers, tanker, enough);
        var made = PadFill.Make(s, 0.28, makers, tanker);
        Assert.True(tanker[0] - made[0] <= enough[0] + 0.01 && tanker[1] - made[1] <= enough[1] + 0.01);
    }

    [Fact]
    public void The_flow_is_averaged_through_the_batteries_running_out()
    {
        var flow = new FlowMeter();
        Assert.True(double.IsNaN(flow.KgS));
        flow.Add(1000, 500); // what came before the clock started doesn't count
        for (var t = 1; t <= 40; t++) flow.Add(1000 + t, 3);
        Assert.True(double.IsNaN(flow.KgS)); // under a minute
        for (var t = 41; t <= 600; t++) flow.Add(1000 + t, t <= 300 ? 3 : 0);
        Assert.Equal(1.5, flow.KgS, 2);
        // The half hour before is forgotten.
        for (var t = 601; t <= 3000; t++) flow.Add(1000 + t, 1);
        Assert.Equal(1, flow.KgS, 2);
        flow.Reset();
        Assert.True(double.IsNaN(flow.KgS));
    }
}
