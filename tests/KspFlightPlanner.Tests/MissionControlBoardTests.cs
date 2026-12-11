using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.Tests;

public sealed class MissionControlBoardTests
{
    private static SavedVessel V(string id, string name, string type, string situation, string body) =>
        new(id, name, type, situation, new SavedOrbit(700_000, 0, 0, 0, 0, 0, 0, 1, "Squad/" + body));

    [Fact]
    public void The_fleet_is_grouped_by_body_home_first_landed_first_without_debris()
    {
        var fleet = MissionControlBoard.Fleet(
            [
                V("1", "Relay B", "Relay", "ORBITING", "Mun"), V("2", "Mun Base", "Base", "LANDED", "Mun"),
                V("3", "Junk", "Debris", "ORBITING", "Kerbin"), V("4", "Station", "Station", "ORBITING", "Kerbin"),
                V("5", "Probe", "Probe", "ORBITING", "Duna"),
            ],
            new Dictionary<string, string> { ["1"] = "JE II  Relays" });
        Assert.Equal(["Kerbin (1)", "Duna (1)", "Mun (2)"], fleet.Select(g => g.Title));
        Assert.Equal(["Mun Base", "Relay B"], fleet[2].Vessels.Select(v => v.Name));
        Assert.Equal("JE II  Relays", fleet[2].Vessels[1].Mission);
        Assert.Equal("Landed", fleet[2].Vessels[0].Where);
    }

    [Fact]
    public void Coming_up_merges_burns_and_windows_soonest_first()
    {
        var flights = new[]
        {
            new Flight { Name = "Relays", Craft = new FlightCraft("Carrier", "c"), Burns = [new FlightBurn("Escape", 500, new NodeBurn(1, 0, 0)), new FlightBurn("Old", 50, new NodeBurn(1, 0, 0))] },
            new Flight { Name = "Sat", Burns = [new FlightBurn("Circularize", 300, new NodeBurn(1, 0, 0)) { ByReleasedCraft = true }] },
        };
        var up = MissionControlBoard.Upcoming(100, flights, [("Duna", 400)]);
        Assert.Equal(["Window to Duna", "Relays · Carrier: Escape"], up.Select(e => e.Title));
    }

    [Fact]
    public void Alerts_name_missing_craft_blocked_missions_and_missions_with_no_flight()
    {
        var alerts = MissionControlBoard.Alerts(
            [
                new AlertMission("JE II", MissionState.InFlight, ["1", "9"], "Needs JE I (draft) first.", HasFlight: false),
                new AlertMission("JE I", MissionState.Done, ["9"], null, false),
                new AlertMission("JE III", MissionState.Draft, [], "Needs JE II (draft) first.", false),
            ],
            new HashSet<string> { "1" });
        Assert.Equal(
        [
            "JE II: a linked craft is no longer in the save (recovered, destroyed or renamed?).",
            "JE II: Needs JE I (draft) first.",
            "JE II is in flight but no flight follows it: Fly this mission to plan its burns.",
        ], alerts);
    }
}
