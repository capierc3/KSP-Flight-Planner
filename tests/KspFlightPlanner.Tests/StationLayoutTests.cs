using System.Numerics;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.Tests;

public sealed class StationLayoutTests
{
    private static SavedPart Part(string name, string uid, int parent, params SavedDockingPort[] ports) =>
        new(name, 0.1, [], [], []) { Uid = uid, ParentIndex = parent, DockingPorts = ports };

    /// <summary>A station core with a hab module docked to it, the hab with a free Junior port open to tankers only.</summary>
    private static SavedVessel Station() => new("pid1", "Kerb Station", "Station", "ORBITING", null)
    {
        RootIndex = 0,
        Parts =
        [
            Part("probeCoreOcto", "1", 0) with { IsCommand = true },
            Part("dockingPort2", "2", 0, new SavedDockingPort("Docked (dockee)", "10", null)),
            Part("dockingPort2", "10", 1, new SavedDockingPort("Docked (docker)", "2", new DockedVesselInfo("Hab Module", "Station", "10"))),
            Part("crewCabin", "11", 2),
            Part("dockingPort3", "12", 3, new SavedDockingPort("Ready", "0", null)) with { TrafficAccess = "Tankers" },
        ],
    };

    [Fact]
    public void Splits_the_stack_into_its_core_and_modules()
    {
        var pieces = StationLayout.Pieces(Station());
        Assert.Equal(["Kerb Station", "Hab Module"], pieces.Select(p => p.Name));
        Assert.True(pieces[0].IsCore);
        Assert.False(pieces[1].IsCraft); // a station module, not a craft (no engine)
        Assert.Equal(["1", "2"], pieces[0].Craft.Parts.Select(p => p.Uid));
        Assert.Equal(["10", "11", "12"], pieces[1].Craft.Parts.Select(p => p.Uid));
        Assert.True(pieces[1].Craft.Parts.Count == 3 && StationLayout.Pieces(Station(), _ => true)[1].IsCraft);
    }

    [Fact]
    public void Says_what_is_docked_on_each_port()
    {
        var ports = StationLayout.Ports(Station());
        Assert.Equal(3, ports.Count);
        Assert.Equal(("Kerb Station", "Hab Module"), (ports[0].Piece, ports[0].DockedPiece));
        Assert.Equal(("Hab Module", "Kerb Station"), (ports[1].Piece, ports[1].DockedPiece));
        Assert.Equal(("Hab Module", "Junior", true, "Tankers"), (ports[2].Piece, ports[2].Size, ports[2].IsFree, ports[2].Access));
        Assert.True(StationLayout.IsStationLike(Station()));
        Assert.Equal([1, 2, 3], ports.Select(p => p.Number));
    }

    [Fact]
    public void The_station_alone_leaves_out_craft_parked_there()
    {
        // Counted as a craft by the player's say (or its role): its parts go; counted as the station's, they stay.
        Assert.Equal(["1", "2"], StationLayout.StationOnly(Station(), _ => true).Parts.Select(p => p.Uid));
        var all = StationLayout.StationOnly(Station(), _ => false);
        Assert.Equal(5, all.Parts.Count);
        Assert.All(all.Parts.Select((p, i) => (p, i)), x => Assert.InRange(x.p.ParentIndex, 0, all.Parts.Count - 1));
    }

    [Theory]
    [InlineData("dockingPort3", "Junior")]
    [InlineData("dockingPort2", "Standard")]
    [InlineData("dockingPortLarge", "Senior")]
    [InlineData("mk2DockingPort", "Standard")]
    public void Port_sizes(string part, string size) => Assert.Equal(size, StationLayout.SizeOf(part));
}

public sealed class RefuelStackTests
{
    [Fact]
    public void Reads_the_add_ons_answer()
    {
        var stack = RefuelStack.Parse(
        [
            "STACK\tKerb Station",
            "JOB\tHomeward Bound 4\t0\t0\t1250.5\t20",
            "PIECE\tKerb Station\tStation\t1\t-\t0\t20\t\t100\t200\t120\t240\t10\t50",
            "PIECE\tHomeward Bound 4\tShip\t0\t-\t812.4\t20\tClamp-O-Tron Docking Port (standard)\t5\t360\t6\t440\t0\t0",
            "STATION\t1000\t2000\t1200\t2400\t40\t50",
        ])!;
        Assert.Equal("Kerb Station", stack.Name);
        Assert.Equal(2, stack.Pieces.Count);
        Assert.True(stack.Pieces[0].IsStation);
        Assert.Null(stack.Pieces[0].Mark);
        Assert.Equal(812.4, stack.Pieces[1].DeltaV);
        Assert.Equal(360, stack.Pieces[1].Fuel.LiquidFuelMax);
        Assert.Equal(2400, stack.Station.OxidizerMax);
        Assert.Equal(("Homeward Bound 4", false), (stack.Jobs[0].Craft, stack.Jobs[0].Unload));
        Assert.Equal(1250.5 / 20, stack.Jobs[0].SecondsLeft);
        Assert.Null(RefuelStack.Parse([]));
    }
}

public sealed class StationHeadingTests
{
    [Theory]
    [InlineData(0, 0, 1, 0, "Top")]            // no turn: faces +Y
    [InlineData(1, 0, 0, 180, "Bottom")]       // half a turn about x: faces −Y
    [InlineData(1, 0, 0, -90, "000°")] // a quarter turn about x tips +Y over to −Z
    [InlineData(1, 0, 0, 90, "180°")]
    [InlineData(0, 0, 1, -90, "090°")]  // a quarter turn about z tips +Y over to +X
    [InlineData(0, 0, 1, 90, "270°")]
    public void A_port_is_named_by_the_way_it_faces(float x, float y, float z, float degrees, string heading)
    {
        var axis = Vector3.Normalize(new Vector3(x, y, z));
        Assert.Equal(heading, StationLayout.Heading(Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180)));
    }

    [Fact]
    public void A_port_between_two_sides_gets_the_heading_between()
    {
        // Tip +Y over to −Z (000°), then turn it 45° about the long axis towards −X: halfway to 270°, so 315°.
        var down = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4);
        Assert.Equal("315°", StationLayout.Heading(Quaternion.Concatenate(down, turn)));
    }
}

public sealed class PortNameTests
{
    private static StationPort Port(int number, string heading, Vector3 facing, Vector3 at) =>
        new("Core", "dockingPort2", $"u{number}", "Standard", "Ready", null, "Any") { Number = number, Heading = heading, Facing = facing, Position = at };

    [Fact]
    public void A_lone_port_is_its_heading_in_tens()
    {
        var names = StationLayout.RunwayNames([
            Port(1, "090°", Vector3.UnitX, Vector3.Zero), Port(2, "000°", -Vector3.UnitZ, Vector3.Zero),
            Port(3, "Top", Vector3.UnitY, Vector3.Zero), Port(4, "Bottom", -Vector3.UnitY, Vector3.Zero), Port(5, "184°", Vector3.UnitZ, Vector3.Zero),
        ]);
        Assert.Equal(["09", "36", "TOP", "BTM", "18"], new[] { 1, 2, 3, 4, 5 }.Select(n => names[n]));
    }

    [Fact]
    public void Ports_sharing_a_heading_get_left_and_right_as_seen_coming_in()
    {
        // Both face +X. Coming in from +X, looking along −X with the top up, right is +Z (KSP's left-handed axes).
        var names = StationLayout.RunwayNames([Port(1, "090°", Vector3.UnitX, new Vector3(2, 0, 3)), Port(2, "090°", Vector3.UnitX, new Vector3(2, 0, -3))]);
        Assert.Equal(("09R", "09L"), (names[1], names[2]));
    }

    [Fact]
    public void Three_abreast_are_left_centre_right()
    {
        var names = StationLayout.RunwayNames([
            Port(1, "090°", Vector3.UnitX, new Vector3(0, 0, 0)), Port(2, "090°", Vector3.UnitX, new Vector3(0, 0, 5)), Port(3, "090°", Vector3.UnitX, new Vector3(0, 0, -5)),
        ]);
        Assert.Equal(("09C", "09R", "09L"), (names[1], names[2], names[3]));
    }
}

public sealed class PortDirectionTests
{
    [Fact]
    public void Reads_the_add_on_answer()
    {
        var d = PortDirections.Parse(["ORBIT\tloaded\tPrograde", "PORT\t123\t0.990\t0.000\t0.141", "PORT\t456\t0\t0\t-1"])!;
        Assert.True(d.Held);
        Assert.Equal(("prograde", "retrograde"), (d.Ports["123"].Nearest.Way, d.Ports["123"].Nearest.Opposite));
        Assert.Equal(8, d.Ports["123"].Nearest.DegreesOff, 0);
        Assert.Equal(("radial in", "radial out", 0.0), d.Ports["456"].Nearest);
    }

    [Fact]
    public void On_rails_it_is_not_held_and_no_orbit_means_no_answer()
    {
        Assert.False(PortDirections.Parse(["ORBIT\trails\t"])!.Held);
        Assert.False(PortDirections.Parse(["ORBIT\tloaded\tStabilityAssist"])!.Held);
        Assert.Null(PortDirections.Parse([]));
    }
}
