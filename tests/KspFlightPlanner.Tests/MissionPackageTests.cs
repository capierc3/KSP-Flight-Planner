using KspFlightPlanner.Core;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.Tests;

/// <summary>.kspmission files: what each level carries, what's never carried, and importing (docs/PROGRAMS-AND-MISSIONS.md).</summary>
public sealed class MissionPackageTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly string _ships = Path.Combine(Path.GetTempPath(), $"kspfp-ships-{Guid.NewGuid():N}");
    private readonly PlannerDatabase _db;
    private readonly MissionRepository _repo;

    public MissionPackageTests()
    {
        _db = new PlannerDatabase(_path) { ActiveSave = "Protogen" };
        _db.Initialize();
        _repo = new MissionRepository(_db);
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
        if (Directory.Exists(_ships)) Directory.Delete(_ships, true);
    }

    private static readonly CustomLocation Station = new(42, "Kerbin Station", "Kerbin", 200_000, 200_000);

    /// <summary>FROST with two missions flown in this save: ticks, a linked craft, dates, an outcome, a needs link.</summary>
    private (MissionProgram Program, IReadOnlyList<SavedMission> Missions) Frost()
    {
        var id = _repo.AddProgram("Frontier", "FROST", "Outer system.", new ProgramReport
        {
            Objectives = [new("Reach Eeloo", Done: true)],
            Milestones = [new("First Eeloo orbit", "Eeloo", MilestoneEvent.Orbit, Done: true, DoneUt: 5e6)],
            Related = [new(99, "Relays")],
            EstablishedUt = 1e6,
        });
        var first = _repo.Add("Relay", new MissionDefinition(
            [new("kerbin.surface"), new("custom.42") { Done = new StepDone(DoneHow.Flown, 2e6) }], [], [],
            Vessels: [new("A", "Relay 1", @"C:\KSP\saves\Protogen\Ships\VAB\Relay.craft", SaveVesselId: "123")]),
            new MissionInfo(id, "FROST-01", MissionState.Done, 1e6, 3e6, "Success")
            {
                Report = new MissionReport { Purpose = "Comms", Objectives = [new("Orbit", Done: true)], OutcomeSummary = "Went well" },
            });
        var second = _repo.Add("Probe", new MissionDefinition([new("kerbin.surface"), new("eeloo.lo")], [], [],
                Vessels: [new("A", "Probe", "vessel:555")]),
            new MissionInfo(id, "FROST-02") { Needs = [first] });
        var program = _repo.GetPrograms().Single();
        return (program, ProgramDocument.Registry(program, _repo.GetAll()));
    }

    private static MissionPackage RoundTrip(MissionPackage package)
    {
        using var stream = new MemoryStream();
        package.Write(stream);
        stream.Position = 0;
        return MissionPackage.Read(stream);
    }

    [Fact]
    public void A_brief_carries_the_words_but_no_route()
    {
        var (program, missions) = Frost();
        var package = RoundTrip(MissionPackage.Export(PackageLevel.Brief, program, missions, [Station]));
        Assert.Equal(PackageLevel.Brief, package.Level);
        Assert.Equal("FROST", package.Program!.Code);
        Assert.Equal(["FROST-01", "FROST-02"], package.Missions.Select(m => m.Number));
        Assert.Equal("Comms", package.Missions[0].Report.Purpose);
        Assert.All(package.Missions, m => Assert.Null(m.Definition));
        Assert.All(package.Missions, m => Assert.Empty(m.Needs));
        Assert.Empty(package.Crafts);
    }

    [Fact]
    public void Nothing_from_the_save_it_was_flown_in_goes_in_the_file()
    {
        var (program, missions) = Frost();
        var package = RoundTrip(MissionPackage.Export(PackageLevel.Plan, program, missions, [Station]));
        var report = package.Program!.Report;
        Assert.False(report.Objectives[0].Done);
        Assert.False(report.Milestones[0].Done);
        Assert.Null(report.Milestones[0].DoneUt);
        Assert.Empty(report.Related);
        Assert.Null(report.EstablishedUt);
        var relay = package.Missions[0];
        Assert.False(relay.Report.Objectives[0].Done);
        Assert.Null(relay.Report.OutcomeSummary);
        Assert.All(relay.Definition!.Stops, s => Assert.Null(s.Done));
        Assert.Null(relay.Definition.AllVessels[0].SaveVesselId);
        Assert.Equal("VAB/Relay.craft", relay.Definition.AllVessels[0].DesignPath); // by name only
        Assert.Null(package.Missions[1].Definition!.AllVessels[0].DesignPath); // a craft in flight has no design to carry
        Assert.Equal([0], package.Missions[1].Needs);
    }

    [Fact]
    public void A_stop_at_a_Locations_pane_place_carries_the_place()
    {
        var (program, missions) = Frost();
        var relay = RoundTrip(MissionPackage.Export(PackageLevel.Plan, program, missions, [Station])).Missions[0].Definition!;
        var place = Assert.Single(relay.Places!);
        Assert.True(place.IsMissionPlace);
        Assert.Equal("Kerbin Station", place.Name);
        Assert.Equal(place.Key, relay.Stops[1].NodeKey);
    }

    [Fact]
    public void Importing_a_program_makes_it_with_its_missions_as_drafts()
    {
        var (program, missions) = Frost();
        var package = RoundTrip(MissionPackage.Export(PackageLevel.Plan, program, missions, [Station]));
        var result = package.Import(_repo, null, null);
        var made = _repo.GetPrograms().Single(p => p.Id == result.ProgramId);
        Assert.Equal("FROST2", made.Code); // FROST is taken here
        var imported = result.MissionIds.Select(id => _repo.Get(id)!).ToList();
        Assert.Equal(["FROST-01", "FROST-02"], imported.Select(m => m.Info.Number));
        Assert.All(imported, m => Assert.Equal(MissionState.Draft, m.Info.State));
        Assert.All(imported, m => Assert.Null(m.Info.StartedUt));
        Assert.Equal([imported[0].Id], imported[1].Info.Needs);
        Assert.Null(imported[0].Definition.AllVessels[0].DesignPath); // no craft copied, none of that name in the save
    }

    [Fact]
    public void Importing_into_a_program_numbers_after_its_own()
    {
        var (program, missions) = Frost();
        var package = RoundTrip(MissionPackage.Export(PackageLevel.Brief, null, [missions[1]], []));
        var next = _repo.NextNumber(program); // in the program's own numbering
        var result = package.Import(_repo, program, null);
        Assert.Equal(program.Id, result.ProgramId);
        Assert.Equal(next, _repo.Get(result.MissionIds.Single())!.Info.Number);
        Assert.Equal(["kerbin.surface", "kerbin.lo"], _repo.Get(result.MissionIds.Single())!.Definition.Stops.Select(s => s.NodeKey)); // a brief has no route: a starter one
    }

    [Fact]
    public void Full_carries_craft_files_and_flags_and_never_overwrites_a_craft()
    {
        var (program, missions) = Frost();
        byte[] craft = [1, 2, 3];
        var package = RoundTrip(MissionPackage.Export(PackageLevel.Full, program, missions, [Station],
            flagOf: id => id is null ? [7] : [8],
            craftOf: path => path.EndsWith("Relay.craft") ? new PackageCraft("VAB", "Relay.craft", craft) : null));
        Assert.Equal("Full of the program FROST (2 missions), 1 craft file", package.Summary);
        Assert.Equal([7], package.Program!.Flag);
        Assert.Equal([8], package.Missions[0].Flag);

        Directory.CreateDirectory(Path.Combine(_ships, "VAB"));
        File.WriteAllBytes(Path.Combine(_ships, "VAB", "Relay.craft"), [9]); // already there
        var result = package.Import(_repo, null, _ships);
        var copied = Assert.Single(result.CraftsWritten);
        Assert.Equal("Relay (imported).craft", Path.GetFileName(copied));
        Assert.Equal([9], File.ReadAllBytes(Path.Combine(_ships, "VAB", "Relay.craft")));
        Assert.Equal(craft, File.ReadAllBytes(copied));
        Assert.Equal(copied, _repo.Get(result.MissionIds[0])!.Definition.AllVessels[0].DesignPath);
        Assert.Equal([7], _repo.GetProgramFlag(result.ProgramId!.Value));
        Assert.Equal([8], _repo.GetMissionFlag(result.MissionIds[0]));
    }

    [Fact]
    public void A_file_that_isnt_a_package_says_so()
    {
        using var stream = new MemoryStream([1, 2, 3, 4]);
        Assert.Throws<InvalidDataException>(() => MissionPackage.Read(stream));
    }

    // ---------------- The single JSON file form (docs/KSPMISSION-FORMAT.md) ----------------

    private static MissionPackage ReadText(string json) => MissionPackage.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));

    private static string Example()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "KSPMISSION-FORMAT.md"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "docs", "examples", "outer-relay-program.kspmission.json"));
    }

    [Fact]
    public void The_documented_example_imports_as_written()
    {
        var map = new DvMapRepository(_db).GetMap()!;
        var package = ReadText(Example());
        Assert.Empty(package.Problems(map));
        Assert.Equal("Plan of the program ORN (2 missions)", package.Summary);
        var result = package.Import(_repo, null, null);
        var program = _repo.GetPrograms().Single(p => p.Id == result.ProgramId);
        Assert.Equal(("Outer Relay Network", "ORN", ProgramStatus.Proposed, NumberStyle.Numbered), (program.Name, program.Code, program.Report.Status, program.Report.Numbering));
        Assert.Equal(["Duna", "Jool"], program.Report.Destinations.Select(d => d.Body));
        Assert.Equal(MilestoneEvent.Orbit, program.Report.Milestones[0].Event);
        var relay = _repo.Get(result.MissionIds[0])!;
        var pair = _repo.Get(result.MissionIds[1])!;
        Assert.Equal(["kerbin.surface", "kerbin.lo", "duna.lo"], relay.Definition.Stops.Select(s => s.NodeKey));
        Assert.Equal(MissionType.Relay, relay.Info.Report.Type);
        Assert.Equal("OBJ-01", relay.Info.Report.Objectives[0].Serves);
        Assert.Equal(["A", "B", "C"], pair.Definition.AllVessels.Select(v => v.Tag));
        Assert.Equal(StopEventKind.Release, pair.Definition.Stops[2].Events![0].Kind);
        Assert.Equal([relay.Id], pair.Info.Needs);
        Assert.Empty(relay.Definition.Phases); // left out of the file, filled in empty
    }

    [Fact]
    public void A_minimal_hand_written_file_imports()
    {
        var package = ReadText("""
            { "format": "kspmission", "version": 1,
              "missions": [ { "name": "Mun hop", "definition": { "stops": [ { "nodeKey": "Mun.Surface" } ] } },
                            { "name": "Just an idea", "report": { "purpose": "Look at Eeloo" } } ] }
            """);
        Assert.Equal(PackageLevel.Plan, package.Level);
        Assert.Null(package.Program);
        var ids = package.Import(_repo, null, null).MissionIds;
        Assert.Equal(["kerbin.surface", "mun.surface"], _repo.Get(ids[0])!.Definition.Stops.Select(s => s.NodeKey)); // starts on Kerbin
        Assert.Equal(["kerbin.surface", "kerbin.lo"], _repo.Get(ids[1])!.Definition.Stops.Select(s => s.NodeKey));
        Assert.Null(_repo.Get(ids[1])!.Info.ProgramId);
    }

    [Fact]
    public void Problems_name_unknown_places_and_vessels()
    {
        var package = ReadText("""
            { "format": "kspmission", "version": 1,
              "missions": [ { "name": "Typo", "number": "X-1", "definition": {
                  "stops": [ { "nodeKey": "kerbin.surface" }, { "nodeKey": "duna.low" }, { "nodeKey": "ike.lo", "flownBy": "Z" } ] } } ] }
            """);
        var problems = package.Problems(new DvMapRepository(_db).GetMap()!);
        Assert.Contains(problems, p => p.Contains("X-1") && p.Contains("duna.low"));
        Assert.Contains(problems, p => p.Contains("Z"));
    }

    [Fact]
    public void Json_that_isnt_a_mission_file_says_so()
    {
        Assert.Throws<InvalidDataException>(() => ReadText("""{ "missions": [] }"""));
        Assert.Throws<InvalidDataException>(() => ReadText("not json"));
    }

    [Fact]
    public void An_export_saved_as_json_reads_back()
    {
        var (program, missions) = Frost();
        using var stream = new MemoryStream();
        MissionPackage.Export(PackageLevel.Plan, program, missions, [Station]).WriteJson(stream);
        stream.Position = 0;
        var back = MissionPackage.Read(stream);
        Assert.Equal(PackageLevel.Plan, back.Level);
        Assert.Equal(["FROST-01", "FROST-02"], back.Missions.Select(m => m.Number));
        Assert.Equal([0], back.Missions[1].Needs);
    }
}
