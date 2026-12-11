using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.Tests;

/// <summary>Release, dock and task events at stops, and who really flies each step (docs/UI-OVERHAUL.md phase 4).</summary>
public sealed class MissionEventTests : IDisposable
{
    private const double Now = 1_000_000;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly PlannerDatabase _db;
    private readonly Dictionary<string, CelestialBody> _bodies;
    private readonly DeltaVMap _map;

    public MissionEventTests()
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

    // A carries B to low Mun orbit and lets it go; B goes on to Minmus while A lands on the Mun.
    private static MissionDefinition Carrier() => new(
        [
            new("kerbin.surface"),
            new("kerbin.lo") { FlownBy = "B" }, // B is still aboard here: A flies it
            new("mun.lo") { Events = [new StopEvent(StopEventKind.Release, "B", "A"), new StopEvent(StopEventKind.Task, "A", Note: "EVA: check the probe")] },
            new("minmus.lo") { FlownBy = "B" },
            new("mun.surface"),
        ],
        [], [],
        Vessels: [new("A", "Carrier"), new("B", "Relay B")]);

    [Fact]
    public void A_vessel_released_later_rides_its_carrier_until_then()
    {
        var m = Carrier();
        Assert.Equal("A", m.CarrierOf("B", 1));
        Assert.Equal("A", m.CarrierOf("B", 2));
        Assert.Null(m.CarrierOf("B", 3)); // released at stop 2, on the way to stop 3 it's free
        Assert.Equal("A", m.Flyer(1));
        Assert.Equal("B", m.Flyer(3));
        Assert.Equal("Relay B rides on Carrier here: Carrier flies this step.", m.FlyerNote(1));
        Assert.Null(m.FlyerNote(3));
    }

    [Fact]
    public void A_docked_vessel_rides_the_one_it_docked_with_until_released()
    {
        var m = new MissionDefinition(
            [
                new("kerbin.surface"), new("kerbin.lo") { Events = [new StopEvent(StopEventKind.Dock, "B", "A")] },
                new("mun.lo") { FlownBy = "B", Events = [new StopEvent(StopEventKind.Release, "B", "A")] }, new("mun.surface") { FlownBy = "B" },
            ], [], [], Vessels: [new("A", "Tug"), new("B", "Lander")]);
        Assert.Null(m.CarrierOf("B", 1)); // flies up on its own
        Assert.Equal("A", m.CarrierOf("B", 2)); // docked at stop 1: the tug pushes the stack to the Mun
        Assert.Equal("A", m.Flyer(2));
        Assert.Equal("B", m.Flyer(3)); // undocked at stop 2, lands on its own
    }

    [Fact]
    public void Steps_after_a_release_are_flown_from_the_carrier_and_each_vessel_goes_on_from_its_own_place()
    {
        var (_, steps) = MissionFlights.Steps(Carrier(), _map, _bodies, _ => null);
        var events = steps.Where(s => s.Kind == MissionStepKind.Event).ToList();
        Assert.Equal(["Release Relay B from Carrier", "EVA: check the probe (Carrier)"], events.Select(e => e.Title));
        Assert.All(events, e => Assert.Equal(2, e.StopIndex));
        Assert.All(steps.Where(s => s.StopIndex == 1), s => Assert.Equal("A", s.VesselTag)); // B aboard: A flies

        var plans = MissionFlights.Plan(steps, 0, new MissionSituation("Kerbin", null, Landed: true, Now),
            new MissionPlanContext(_bodies, 120, InitialRotationDeg: _ => 90));
        int StepTo(int stop, MissionStepKind kind) => steps.ToList().FindIndex(s => s.StopIndex == stop && s.Kind == kind);
        var release = plans.Single(p => p.Step == StepTo(2, MissionStepKind.Event));
        Assert.Equal("Mun", release.StartBodyName);
        Assert.Empty(release.Burns);

        // B's trip to Minmus leaves from the Mun, where A let it go…
        var toMinmus = plans.First(p => steps[p.Step].StopIndex == 3);
        Assert.Equal("Mun", toMinmus.StartBodyName);
        // …and A's landing goes on from A's Mun orbit, not from where B ended up.
        var landing = plans.Single(p => p.Step == StepTo(4, MissionStepKind.Land));
        Assert.Equal("Mun", landing.StartBodyName);
        Assert.True(landing.IsPlanned, landing.Problem);
    }

    [Fact]
    public void A_vessels_dv_counts_only_what_it_flies_itself()
    {
        var m = Carrier();
        var leg = new RouteLeg(_map["kerbin.surface"], _map["kerbin.lo"], "kerbin.lo", 3400, 3400, 0, false, null);
        var segments = new List<RouteSegment> { new(1, [leg]), new(3, [leg with { DeltaV = 500 }]) };
        var dv = MissionPlanner.DvByVessel(m, segments, [new(0, false, false), new(0, false, false)]);
        Assert.Equal(3400, dv["A"]); // stop 1 says B, but B rides on A there
        Assert.Equal(500, dv["B"]);
    }

    [Fact]
    public void An_event_is_done_on_its_own_tick_and_flying_ticks_it()
    {
        var repo = new MissionRepository(_db);
        var id = repo.Add("Carrier", Carrier());
        Assert.False(Carrier().StepDone(2, 0));
        var saved = repo.MarkFlown(id, [1, 2], 500, [(2, 0)])!;
        Assert.True(saved.Definition.StepDone(2, 0));
        Assert.False(saved.Definition.StepDone(2, 1)); // the task isn't
        Assert.True(saved.Definition.StepDone(2, null));
        Assert.Equal(new StepDone(DoneHow.Flown, 500), repo.Get(id)!.Definition.Stops[2].Events![0].Done);
    }
}

public sealed class MissionNeedsTests
{
    private static readonly Dictionary<long, MissionNeedInfo> Missions = new()
    {
        [1] = new(1, "JE I", MissionState.Done), [2] = new(2, "JE II", MissionState.Draft), [3] = new(3, "JE III", MissionState.InFlight),
        [4] = new(4, "JE IV", MissionState.Failed),
    };

    [Fact]
    public void Done_or_flying_missions_are_out_of_the_way() => Assert.Null(MissionNeeds.Unmet([1, 3, 99], Missions));

    [Fact]
    public void The_warning_names_what_is_still_in_the_way() =>
        Assert.Equal("Needs JE II (draft) and JE IV (failed) first.", MissionNeeds.Unmet([1, 2, 4], Missions));
}

public sealed class MissionDoneHintTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly DeltaVMap _map;

    public MissionDoneHintTests()
    {
        var db = new PlannerDatabase(_path) { ActiveSave = "Protogen" };
        db.Initialize();
        _map = new DvMapRepository(db).GetMap()!;
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    private static MissionDefinition Relays(params int[] done) => new(
        [
            new("kerbin.surface"),
            new("kerbin.lo") { Done = done.Contains(1) ? new StepDone(DoneHow.Marked) : null },
            new("mun.lo") { Events = [new StopEvent(StopEventKind.Release, "B", "A")], Done = done.Contains(2) ? new StepDone(DoneHow.Marked) : null },
            new("minmus.lo") { FlownBy = "B" },
            new("mun.surface"),
        ], [], [], Vessels: [new("A", "Carrier"), new("B", "Relay B")]);

    [Fact]
    public void A_vessel_in_orbit_where_a_later_stop_is_suggests_ticking_up_to_it()
    {
        var hint = MissionDoneHints.Suggest(Relays(), _map, t => t == "A" ? new VesselWhere("Mun", false) : null);
        Assert.Equal(2, hint!.StopIndex);
        Assert.Equal("Carrier is in orbit around Mun in the save: tick the steps up to stop 3?", hint.Text);
    }

    [Fact]
    public void A_passenger_counts_and_the_furthest_vessel_wins()
    {
        // B rode to the Mun on A and flew on to Minmus; A landed on the Mun.
        var hint = MissionDoneHints.Suggest(Relays(), _map, t => t == "A" ? new VesselWhere("Mun", true) : new VesselWhere("Minmus", false));
        Assert.Equal(4, hint!.StopIndex);
        Assert.Equal(3, MissionDoneHints.Suggest(Relays(), _map, t => t == "B" ? new VesselWhere("Minmus", false) : null)!.StopIndex);
    }

    [Fact]
    public void Nothing_is_suggested_when_already_ticked_or_somewhere_else()
    {
        Assert.Null(MissionDoneHints.Suggest(Relays(1, 2), _map, t => t == "A" ? new VesselWhere("Mun", false) : null));
        Assert.Null(MissionDoneHints.Suggest(Relays(), _map, t => new VesselWhere("Duna", false)));
    }
}

public sealed class StackDeltaVTests
{
    [Fact]
    public void A_payload_cuts_each_stages_dv_by_the_rocket_equation()
    {
        // 10 t → 4 t at 3,000 m/s exhaust speed: 2,748.9 m/s alone; with 2 t aboard 3,000·ln(12/6) = 2,079.4 m/s.
        var stage = new StageResult(0, 10, 4, 3000 * Math.Log(2.5), 0, 0, 0, 0, 0, 0, []);
        Assert.Equal(3000 * Math.Log(2.5), StackDeltaV.WithPayload([stage], 0), 6);
        Assert.Equal(2079.4, StackDeltaV.WithPayload([stage], 2), 1);
    }
}
