using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.Tests;

/// <summary>Flying a mission with several vessels: each step's vessel, swapping the craft, and the saved mission's progress (docs/UI-OVERHAUL.md phase 3).</summary>
public sealed class MissionFlightVesselTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly PlannerDatabase _db;
    private readonly Dictionary<string, CelestialBody> _bodies;
    private readonly DeltaVMap _map;

    public MissionFlightVesselTests()
    {
        _db = new PlannerDatabase(_path) { ActiveSave = "Protogen" };
        _db.Initialize();
        var repo = new BodyRepository(_db);
        _bodies = repo.GetBodies(repo.GetSystems()[0].Id).ToDictionary(b => b.Name);
        _map = new DvMapRepository(_db).GetMap()!;
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    private static MissionDefinition Relays() => new(
        [new("kerbin.surface"), new("kerbin.lo"), new("mun.lo") { FlownBy = "B" }, new("mun.surface")],
        [], [],
        Vessels: [new("A", "Carrier", SaveVesselId: "111"), new("B", "Relay B")]);

    [Fact]
    public void A_flights_lost_craft_takes_the_id_its_missions_vessel_has_now()
    {
        var flight = new Flight { Name = "Relays", VesselTag = "A", Craft = new("Carrier", "old"), Vessels = [new("A", "Carrier", new("Carrier", "old")), new("B", "Relay B", new("Relay B", "here"))] };
        var ids = new Dictionary<string, string> { ["A"] = "new", ["B"] = "other" };
        var now = flight.Follow(ids, c => c?.SaveVesselId == "old");
        Assert.Equal(("new", "new", "here"), (now.Craft!.SaveVesselId, now.Vessels[0].Craft!.SaveVesselId, now.Vessels[1].Craft!.SaveVesselId));
        Assert.Same(now, now.Follow(ids, c => c?.SaveVesselId == "old"));
    }

    [Fact]
    public void Each_step_is_flown_by_its_stops_vessel_and_the_first_by_default()
    {
        var (_, steps) = MissionFlights.Steps(Relays(), _map, _bodies, _ => null);
        Assert.All(steps.Where(s => s.StopIndex == 2), s => Assert.Equal("B", s.VesselTag));
        Assert.All(steps.Where(s => s.StopIndex != 2), s => Assert.Equal("A", s.VesselTag));
    }

    [Fact]
    public void Moving_to_another_vessels_step_swaps_the_craft_and_keeps_the_last_one()
    {
        var (_, steps) = MissionFlights.Steps(Relays(), _map, _bodies, _ => null);
        var carrier = new FlightCraft("Carrier", "111");
        var relay = new FlightCraft("Relay B", "222");
        var flight = new Flight
        {
            Kind = FlightKind.Mission, Steps = steps, StepIndex = 0, VesselTag = "A", Craft = carrier,
            Vessels = [new("A", "Carrier", null), new("B", "Relay B", relay)],
        };
        Assert.Same(flight, flight.WithStepVessel()); // still A's step

        var bStep = steps.ToList().FindIndex(s => s.VesselTag == "B");
        var onB = (flight with { StepIndex = bStep }).WithStepVessel();
        Assert.Equal("B", onB.VesselTag);
        Assert.Equal(relay, onB.Craft);
        Assert.Equal(carrier, onB.Vessels.Single(v => v.Tag == "A").Craft); // A keeps the craft it flew

        var back = (onB with { StepIndex = bStep + 1 }).WithStepVessel();
        Assert.Equal("A", back.VesselTag);
        Assert.Equal(carrier, back.Craft);
    }

    [Fact]
    public void Choosing_a_craft_for_a_vessel_only_changes_the_flights_craft_when_it_is_flying()
    {
        var flight = new Flight { Kind = FlightKind.Mission, VesselTag = "A", Vessels = [new("A", "Carrier", null), new("B", "Relay B", null)] };
        var relay = new FlightCraft("Relay B", "222");
        var withB = flight.WithVesselCraft("B", relay);
        Assert.Null(withB.Craft);
        Assert.Equal(relay, withB.Vessels.Single(v => v.Tag == "B").Craft);
        Assert.Equal(relay, flight.WithVesselCraft("A", relay).Craft);
    }

    [Fact]
    public void Flown_stops_are_marked_but_a_hand_tick_is_kept()
    {
        var repo = new MissionRepository(_db);
        var definition = Relays() with { Stops = [.. Relays().Stops.Select((s, i) => i == 1 ? s with { Done = new StepDone(DoneHow.Marked, 5) } : s)] };
        var id = repo.Add("Relays", definition);
        var saved = repo.MarkFlown(id, [1, 2], 900)!;
        Assert.Equal(DoneHow.Marked, saved.Definition.Stops[1].Done!.How);
        Assert.Equal(new StepDone(DoneHow.Flown, 900), repo.Get(id)!.Definition.Stops[2].Done);
        Assert.Null(repo.Get(id)!.Definition.Stops[3].Done);
        Assert.Null(repo.Get(id)!.Definition.Stops[0].Done); // the start is never a step
    }

    [Fact]
    public void Starting_to_fly_moves_a_draft_to_in_flight_once()
    {
        var repo = new MissionRepository(_db);
        var id = repo.Add("Relays", Relays());
        var info = repo.StartFlying(id, 1_234)!;
        Assert.Equal(MissionState.InFlight, info.State);
        Assert.Equal(1_234, info.StartedUt);
        Assert.Equal(1_234, repo.StartFlying(id, 9_999)!.StartedUt); // already flying: left alone

        var done = repo.Add("Old", Relays(), new MissionInfo(State: MissionState.Done, StartedUt: 10));
        Assert.Equal(MissionState.Done, repo.StartFlying(done, 50)!.State);
    }

    [Fact]
    public void A_flight_with_vessels_survives_the_database()
    {
        var flights = new FlightRepository(_db);
        var id = flights.Add(new Flight
        {
            Name = "Relays", Kind = FlightKind.Mission, BodyName = "Kerbin", MissionId = 1, VesselTag = "B",
            Vessels = [new("A", "Carrier", new FlightCraft("Carrier", "111")), new("B", "Relay B", null)],
        });
        var back = flights.GetAll().Single(f => f.Id == id);
        Assert.Equal("B", back.VesselTag);
        Assert.Equal(new FlightCraft("Carrier", "111"), back.Vessels[0].Craft);
        Assert.Null(back.Vessels[1].Craft);
    }
}
