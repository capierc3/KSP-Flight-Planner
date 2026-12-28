using KspFlightPlanner.Core;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.Tests;

/// <summary>Programs, several vessels per mission, done marks and the mission link on flights (docs/UI-OVERHAUL.md phase 2).</summary>
public sealed class MissionProgramTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly PlannerDatabase _db;

    public MissionProgramTests()
    {
        _db = new PlannerDatabase(_path) { ActiveSave = "Protogen" };
        _db.Initialize();
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    private static MissionDefinition JoolRelays() => new(
        [
            new("kerbin.surface") { Done = new StepDone(DoneHow.Marked, 1_000) },
            new("kerbin.lo") { Done = new StepDone(DoneHow.Flown, 2_000) },
            new("mun.lo") { FlownBy = "B" },
            new("mun.surface") { FlownBy = "L" },
        ],
        [new("Launch")], [],
        Vessels:
        [
            new("A", "Jool Carrier", @"C:\KSP\Ships\VAB\Carrier.craft", "1234567"),
            new("B", "Relay B", SaveVesselId: "7654321", JoinsAtStop: 2),
            new("L", "Lander"),
        ]);

    [Fact]
    public void Programs_number_their_missions_and_keep_them_when_deleted()
    {
        var repo = new MissionRepository(_db);
        var jool = repo.AddProgram("Jool Exploration", "JE", "Relays first");
        var program = Assert.Single(repo.GetPrograms());
        Assert.Equal((jool, "Jool Exploration", "JE", "Relays first"), (program.Id, program.Name, program.Code, program.Notes));

        Assert.Equal("JE I", repo.NextNumber(program));
        var first = repo.Add("Relays", JoolRelays(), new MissionInfo(jool, repo.NextNumber(program), MissionState.InFlight, StartedUt: 1_000));
        Assert.Equal("JE II", repo.NextNumber(program));

        var info = repo.Get(first)!.Info;
        Assert.Equal(new MissionInfo(jool, "JE I", MissionState.InFlight, 1_000), info);

        repo.UpdateProgram(program with { Name = "Jool Program" });
        Assert.Equal("Jool Program", Assert.Single(repo.GetPrograms()).Name);

        repo.DeleteProgram(jool);
        Assert.Empty(repo.GetPrograms());
        Assert.Null(repo.Get(first)!.Info.ProgramId);

        // Another save's programs aren't listed.
        repo.AddProgram("Duna Base");
        _db.ActiveSave = "Other";
        Assert.Empty(repo.GetPrograms());
    }

    [Fact]
    public void A_program_keeps_its_report_and_numbers_by_its_style()
    {
        var repo = new MissionRepository(_db);
        var report = new ProgramReport
        {
            Motto = "Discovery at the edge of the Kerbol system.",
            Status = ProgramStatus.Active,
            Crew = ProgramCrew.Uncrewed,
            Classification = "Planetary science",
            Numbering = NumberStyle.Numbered,
            Destinations = [new("Eeloo", "Geology and ice composition"), new("Jool", "Atmospheric science")],
            Objectives = [new("Planetary reconnaissance", "Characterize unexplored outer bodies.")],
            Milestones = [new("Establish FROST program", Done: true), new(ProgramMilestone.TitleFor(MilestoneEvent.Orbit, "Eeloo"), "Eeloo", MilestoneEvent.Orbit)],
            Risks = [new("Deep-space communication", "Long-range antenna and relay coverage")],
            SuccessCriteria = "Meaningful science from the outer bodies.",
        };
        var id = repo.AddProgram("Frontier Research and Outer System Telemetry", "FROST", "Outer system science.", report);
        var program = Assert.Single(repo.GetPrograms());
        Assert.Equal(report, program.Report);
        Assert.True(program.Report.Milestones[1].IsPicked);
        Assert.Equal("FROST-01", repo.NextNumber(program));

        repo.UpdateProgram(program with { Report = report with { Status = ProgramStatus.OnHold, Related = [new(id, "Itself, for the test")] } });
        Assert.Equal(ProgramStatus.OnHold, Assert.Single(repo.GetPrograms()).Report.Status);
        Assert.Single(repo.GetPrograms()[0].Report.Related);
    }

    [Theory]
    [InlineData("Frontier Research and Outer System Telemetry", "FROST")]
    [InlineData("Jool Exploration", "JE")]
    [InlineData("Minmus Infrastructure Program", "MIP")]
    [InlineData("Artemis", "ARTE")]
    [InlineData("  ", "")]
    public void A_code_comes_from_the_initials(string name, string code) => Assert.Equal(code, ProgramCodes.FromName(name));

    [Theory]
    [InlineData(NumberStyle.Roman, 4, "JE IV")]
    [InlineData(NumberStyle.Numbered, 4, "JE-04")]
    [InlineData(NumberStyle.Numbered, 12, "JE-12")]
    public void Mission_numbers_follow_the_style(NumberStyle style, int n, string number) => Assert.Equal(number, ProgramCodes.Number("JE", n, style));

    [Theory]
    [InlineData(1, "I")]
    [InlineData(4, "IV")]
    [InlineData(9, "IX")]
    [InlineData(14, "XIV")]
    [InlineData(1994, "MCMXCIV")]
    public void Roman_numerals(int n, string roman) => Assert.Equal(roman, MissionRepository.Roman(n));

    [Fact]
    public void Vessels_flown_by_and_done_marks_round_trip_and_survive_a_rebuild()
    {
        var repo = new MissionRepository(_db);
        var id = repo.Add("Relays", JoolRelays(), new MissionInfo(State: MissionState.InFlight));

        using (var c = _db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "DROP TABLE ksp_part_antennas;"; // forces a rebuild that carries user tables over
            cmd.ExecuteNonQuery();
        }
        TestDb.Release(_path);
        _db.Initialize();

        var saved = new MissionRepository(_db).Get(id)!;
        var mission = saved.Definition;
        Assert.Equal(JoolRelays().Vessels, mission.Vessels);
        Assert.Equal(["A", "A", "B", "L"], Enumerable.Range(0, 4).Select(mission.FlownBy));
        Assert.Equal(new StepDone(DoneHow.Flown, 2_000), mission.Stops[1].Done);
        Assert.Equal(1, mission.DoneSteps);
        Assert.Equal(MissionState.InFlight, saved.Info.State);
        Assert.Equal(new Dictionary<string, string> { ["1234567"] = "Relays", ["7654321"] = "Relays" }, new MissionRepository(_db).LinkedVessels());
    }

    [Fact]
    public void Linked_vessels_skip_the_mission_asked_about_and_follow_its_saves()
    {
        var repo = new MissionRepository(_db);
        var id = repo.Add("Relays", JoolRelays());
        Assert.Empty(repo.LinkedVessels(exceptMission: id));

        var other = repo.Add("Other", JoolRelays() with { Vessels = [new("A", "Carrier", SaveVesselId: "999")] });
        Assert.Equal(["999"], repo.LinkedVessels(exceptMission: id).Keys);

        // Unlinking in a later save of the mission drops it from the index.
        repo.Update(other, "Other", JoolRelays() with { Vessels = [new("A", "Carrier")] });
        Assert.Empty(repo.LinkedVessels(exceptMission: id));
        repo.Delete(id);
        Assert.Empty(repo.LinkedVessels());
    }

    [Fact]
    public void A_missions_vessel_moves_to_its_ships_new_id_with_its_design()
    {
        _db.ActiveSave = "Protogen";
        var repo = new MissionRepository(_db);
        var id = repo.Add("Relays", JoolRelays() with { DesignPath = "vessel:old", Vessels = [new("A", "Carrier", "vessel:old", "old"), new("B", "Relay B", "x.craft", "b"), new("C", "Spare")] });
        repo.Add("Over", JoolRelays() with { Vessels = [new("A", "Carrier", SaveVesselId: "past")] }, new MissionInfo(State: MissionState.Done));
        Assert.Equal([("old", true), ("b", true), ("past", false)], repo.LinkedShips("Protogen").Select(s => (s.Link.VesselId, s.Link.ByName)));
        Assert.Empty(repo.LinkedShips("Another save"));
        var saved = repo.Get(id)!.UpdatedUtc;

        repo.Relink(id, new Dictionary<string, (string, string?)> { ["A"] = ("station#301", "301"), ["B"] = ("b", "77"), ["C"] = ("no", null) });

        var now = repo.Get(id)!;
        Assert.Equal(new MissionVessel("A", "Carrier", "vessel:station#301", "station#301", RootUid: "301"), now.Definition.AllVessels[0]);
        Assert.Equal(new MissionVessel("B", "Relay B", "x.craft", "b", RootUid: "77"), now.Definition.AllVessels[1]);
        Assert.Null(now.Definition.AllVessels[2].SaveVesselId);
        Assert.Equal("vessel:station#301", now.Definition.DesignPath);
        Assert.Equal(saved, now.UpdatedUtc);
        Assert.Contains(repo.LinkedShips("Protogen"), s => s.Link is { VesselId: "station#301", RootUid: "301" });
    }

    [Fact]
    public void A_record_of_a_past_mission_needs_only_a_start()
    {
        var repo = new MissionRepository(_db);
        repo.Add("Unfinished", new MissionDefinition([new("kerbin.surface")], [], []));
        var record = repo.Add("Mun landing", new MissionDefinition([new("kerbin.surface")], [], []),
            new MissionInfo(State: MissionState.Done, StartedUt: 10, FinishedUt: 5_000, Outcome: "Landed, came home", IsRecord: true));

        var only = Assert.Single(repo.GetAll());
        Assert.Equal(record, only.Id);
        Assert.Equal(("Landed, came home", true, MissionState.Done), (only.Info.Outcome, only.Info.IsRecord, only.Info.State));
    }

    [Fact]
    public void Old_mission_json_reads_as_one_vessel_flying_its_design()
    {
        var old = new MissionDefinition([new("kerbin.surface"), new("mun.lo")], [], [], DesignPath: @"C:\KSP\Ships\VAB\Mun 1.craft");
        var vessel = Assert.Single(old.AllVessels);
        Assert.Equal(new MissionVessel("A", "Vessel A", @"C:\KSP\Ships\VAB\Mun 1.craft"), vessel);
        Assert.Equal("A", old.FlownBy(1));
        Assert.Equal(0, old.DoneSteps);

        // A step naming a vessel the mission doesn't have is flown by the first.
        var odd = old with { Stops = [old.Stops[0], old.Stops[1] with { FlownBy = "Z" }] };
        Assert.Equal("A", odd.FlownBy(1));
    }

    [Fact]
    public void Flights_keep_their_mission_and_vessel()
    {
        var flights = new FlightRepository(_db);
        flights.Add(new Flight { Name = "Quick hop", Kind = FlightKind.Rendezvous, BodyName = "Kerbin" });
        var relay = flights.Add(new Flight { Name = "JE I relay B", Kind = FlightKind.Mission, BodyName = "Kerbin", MissionId = 7, VesselTag = "B" });
        flights.Add(new Flight { Name = "JE I carrier", Kind = FlightKind.Mission, BodyName = "Kerbin", MissionId = 7 });

        var mine = flights.ForMission(7);
        Assert.Equal(2, mine.Count);
        Assert.Equal("B", mine.Single(f => f.Id == relay).VesselTag);
        Assert.Equal(3, flights.GetAll().Count);

        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT vessel_tag FROM flights WHERE mission_id = 7 ORDER BY id;";
        using var reader = cmd.ExecuteReader();
        var tags = new List<string>();
        while (reader.Read()) tags.Add(reader.GetString(0));
        Assert.Equal(["B", "A"], tags);
    }

    [Fact]
    public void Dv_budget_splits_by_the_vessel_that_flies_each_leg()
    {
        var map = new DvMapRepository(_db).GetMap()!;
        var mission = JoolRelays();
        var nodes = mission.Stops.Select(s => map[s.NodeKey]).ToList();
        var segments = MissionPlanner.BuildRoute(map, nodes);
        var settings = MissionPlanner.AllLegs(segments).Select(_ => new LegSetting(0, false, false)).ToList();
        var legDv = segments.Select(s => s.Legs.Sum(l => l.DeltaV)).ToList(); // into stops 1, 2, 3

        var all = MissionPlanner.DvByVessel(mission, segments, settings, steps: [(3, 50)]);
        Assert.Equal(legDv[0], all["A"], 6);
        Assert.Equal(legDv[1], all["B"], 6);
        Assert.Equal(legDv[2] + 50, all["L"], 6);

        // What's left: the leg into stop 1 is done.
        var left = MissionPlanner.DvByVessel(mission, segments, settings, steps: [(3, 50)], leftOnly: true);
        Assert.Equal(0, left["A"], 6);
        Assert.Equal(all["L"], left["L"], 6);
    }
}
