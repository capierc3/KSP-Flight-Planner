using KspFlightPlanner.Core;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.Tests;

/// <summary>The program report's worked-out parts: destination status, statistics, registry order, Markdown.</summary>
public sealed class ProgramDocumentTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly PlannerDatabase _db;
    private readonly DeltaVMap _map;
    private readonly MissionRepository _repo;

    public ProgramDocumentTests()
    {
        _db = new PlannerDatabase(_path) { ActiveSave = "Protogen" };
        _db.Initialize();
        _map = new DvMapRepository(_db).GetMap()!;
        _repo = new MissionRepository(_db);
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    private long Mission(long program, string number, MissionState state, params MissionStop[] stops) =>
        _repo.Add(number + " mission", new MissionDefinition(stops, [], []), new MissionInfo(program, number, state));

    [Fact]
    public void A_destination_is_proposed_then_initiated_then_visited()
    {
        var program = _repo.AddProgram("Duna Advancement and Worlds Network", "DAWN");
        Mission(program, "DAWN I", MissionState.Draft, new("kerbin.surface"), new("duna.lo"));
        Assert.Equal(DestinationStatus.Proposed, ProgramDocument.StatusOf("Duna", _repo.GetAll(), _map));

        Mission(program, "DAWN II", MissionState.InFlight, new("kerbin.surface"), new("duna.lo"));
        Assert.Equal(DestinationStatus.Initiated, ProgramDocument.StatusOf("Duna", _repo.GetAll(), _map));

        Mission(program, "DAWN III", MissionState.InFlight, new("kerbin.surface"), new("duna.lo") { Done = new StepDone(DoneHow.Flown) });
        Assert.Equal(DestinationStatus.Visited, ProgramDocument.StatusOf("Duna", _repo.GetAll(), _map));
        Assert.Equal(DestinationStatus.Proposed, ProgramDocument.StatusOf("Ike", _repo.GetAll(), _map));
    }

    [Fact]
    public void Stats_count_missions_by_state_and_the_bodies_visited()
    {
        var program = _repo.AddProgram("Duna Advancement and Worlds Network", "DAWN");
        Mission(program, "DAWN I", MissionState.Done, new("kerbin.surface"), new("kerbin.lo") { Done = new StepDone(DoneHow.Marked) },
            new("duna.lo") { Done = new StepDone(DoneHow.Flown) });
        Mission(program, "DAWN II", MissionState.InFlight, new("kerbin.surface"), new("ike.lo"));
        Mission(program, "DAWN III", MissionState.Draft, new("kerbin.surface"), new("ike.surface"));
        var stats = ProgramDocument.Stats(ProgramDocument.Registry(_repo.GetPrograms().Single(), _repo.GetAll()), _map);
        Assert.Equal((3, 1, 1, 1, 0, 2), (stats.Missions, stats.Drafts, stats.InFlight, stats.Done, stats.Failed, stats.StopsFlown));
        Assert.Equal(["Duna"], stats.BodiesVisited); // home doesn't count
    }

    [Fact]
    public void The_registry_orders_missions_by_number_as_numbers()
    {
        var program = _repo.AddProgram("Jool Exploration", "JE");
        foreach (var n in new[] { "JE IV", "JE II", "JE X", "JE I" }) Mission(program, n, MissionState.Draft, new("kerbin.surface"), new("jool.lo"));
        var other = _repo.AddProgram("Frontier", "FROST");
        foreach (var n in new[] { "FROST-10", "FROST-2" }) Mission(other, n, MissionState.Draft, new("kerbin.surface"), new("eeloo.lo"));
        var programs = _repo.GetPrograms();
        Assert.Equal(["JE I", "JE II", "JE IV", "JE X"], ProgramDocument.Registry(programs.Single(p => p.Code == "JE"), _repo.GetAll()).Select(m => m.Info.Number));
        Assert.Equal(["FROST-2", "FROST-10"], ProgramDocument.Registry(programs.Single(p => p.Code == "FROST"), _repo.GetAll()).Select(m => m.Info.Number));
    }

    [Fact]
    public void Markdown_reads_as_the_report()
    {
        var id = _repo.AddProgram("Frontier Research and Outer System Telemetry", "FROST", "Study the outer system.", new ProgramReport
        {
            Motto = "Beyond the cold horizon",
            Status = ProgramStatus.Active,
            Objectives = [new("Reach Eeloo", Done: true), new("Return data")],
            Destinations = [new("Eeloo", "Ice composition")],
            Risks = [new("Deep-space comms", "A Jool relay")],
        });
        Mission(id, "FROST-01", MissionState.InFlight, new("kerbin.surface"), new("eeloo.lo"));
        var md = ProgramDocument.Markdown(_repo.GetPrograms().Single(), _repo.GetAll(), _map, GameCalendar.Kerbin, _ => null);
        Assert.StartsWith("# Frontier Research and Outer System Telemetry (FROST)", md);
        Assert.Contains("*Beyond the cold horizon*", md);
        Assert.Contains("- [x] **OBJ-01** Reach Eeloo", md);
        Assert.Contains("| FROST-01 | FROST-01 mission | Other | In flight |", md);
        Assert.Contains("| Eeloo | Ice composition | Initiated |", md);
        Assert.Contains("| Deep-space comms | A Jool relay |", md);
    }

    [Fact]
    public void Flags_are_kept_with_their_program_and_mission_and_can_be_cleared()
    {
        var program = _repo.AddProgram("Frontier", "FROST");
        var mission = Mission(program, "FROST-01", MissionState.Draft, new("kerbin.surface"), new("eeloo.lo"));
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
        Assert.Null(_repo.GetProgramFlag(program));
        _repo.SetProgramFlag(program, png);
        _repo.SetMissionFlag(mission, [9, 9]);
        Assert.Equal(png, _repo.GetProgramFlag(program));
        Assert.Equal([9, 9], _repo.GetMissionFlag(mission));
        _repo.SetProgramFlag(program, null);
        Assert.Null(_repo.GetProgramFlag(program));
        Assert.Equal([9, 9], _repo.GetMissionFlag(mission)); // the mission's patch is its own
    }
}
