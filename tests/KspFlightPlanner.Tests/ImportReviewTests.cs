using KspFlightPlanner.Core;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.Tests;

/// <summary>The import wizard's checks and fixes (Data/ImportReview.cs), on files like an AI writes.</summary>
public sealed class ImportReviewTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly PlannerDatabase _db;
    private readonly MissionRepository _repo;
    private readonly DeltaVMap _map;

    public ImportReviewTests()
    {
        _db = new PlannerDatabase(_path) { ActiveSave = "Protogen" };
        _db.Initialize();
        _repo = new MissionRepository(_db);
        _map = new DvMapRepository(_db).GetMap()!;
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    private static MissionPackage Read(string json) => MissionPackage.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));

    // Like DAWN III: objectives serving milestones by title, one unknown place, a step naming an unlisted vessel.
    private static MissionPackage Gateway() => Read("""
        { "format": "kspmission", "version": 1, "missions": [ {
            "name": "Gateway", "number": "DAWN III",
            "report": { "objectives": [
                { "title": "Enter Duna's SOI", "serves": "enter duna's sphere of influence" },
                { "title": "Deploy relays", "serves": "OBJ-02" },
                { "title": "Verify coverage", "serves": "Establish operational Duna relay network" },
                { "title": "Have fun", "serves": "Something unrelated entirely" } ] },
            "definition": {
              "stops": [ { "nodeKey": "kerbin.surface" }, { "nodeKey": "duna.low" },
                         { "nodeKey": "duna.lo", "events": [ { "kind": "Release", "vessel": "B", "other": "A" } ] } ],
              "vessels": [ { "tag": "A", "name": "DRS-01", "designPath": "VAB/DRS.craft" } ] } } ] }
        """);

    private static readonly ProgramReport Dawn = new()
    {
        Objectives = [new("Map Duna"), new("Duna relay network")],
        Milestones = [new("Enter Duna's sphere of influence", "Duna", MilestoneEvent.EnterSoi), new("Duna relay network operational")],
    };

    [Fact]
    public void An_unknown_place_suggests_what_was_meant_first()
    {
        var issue = Assert.Single(ImportReview.Places(Gateway(), _map));
        Assert.Equal("duna.low", issue.Key);
        Assert.Equal("duna.lo", issue.Suggestions[0]);
        Assert.Equal("eve.lo", ImportReview.Places(Read("""{ "format": "kspmission", "version": 1, "missions": [ { "name": "x", "definition": { "stops": [ { "nodeKey": "eve.orbit" } ] } } ] }"""), _map).Single().Suggestions[0]);
    }

    [Fact]
    public void Replacing_or_dropping_a_place()
    {
        var fixedPackage = ImportReview.ReplacePlace(Gateway(), 0, "duna.low", "duna.elliptical");
        Assert.Equal(["kerbin.surface", "duna.elliptical", "duna.lo"], fixedPackage.Missions[0].Definition!.Stops.Select(s => s.NodeKey));
        Assert.Empty(ImportReview.Places(fixedPackage, _map));
        var dropped = ImportReview.ReplacePlace(Gateway(), 0, "duna.low", null);
        Assert.Equal(["kerbin.surface", "duna.lo"], dropped.Missions[0].Definition!.Stops.Select(s => s.NodeKey));
    }

    [Fact]
    public void Serves_that_the_program_lacks_are_found_with_the_likeliest_match()
    {
        var issues = ImportReview.Serves(Gateway(), Dawn);
        Assert.Equal([0, 2, 3], issues.Select(i => i.Objective)); // OBJ-02 is fine
        Assert.Equal("Enter Duna's sphere of influence", issues[0].Suggestion); // same title, other case
        Assert.Equal("Duna relay network operational", issues[1].Suggestion); // closest by words
        Assert.Null(issues[2].Suggestion);
        // With no program, any "serves" is an issue, and nothing to suggest.
        Assert.Equal(4, ImportReview.Serves(Gateway(), null).Count);
        // OBJ-03 doesn't exist in a program with two objectives.
        Assert.Single(ImportReview.Serves(ImportReview.SetServes(Gateway(), 0, 1, "OBJ-03"), new ProgramReport { Objectives = [new("a"), new("b")] }),
            i => i.Objective == 1);
    }

    [Fact]
    public void A_milestone_added_for_an_objective_ends_up_in_the_program()
    {
        var id = _repo.AddProgram("Duna Advancement and Worlds Network", "DAWN", null, Dawn);
        var program = _repo.GetPrograms().Single();
        var package = Gateway().WithMilestone("Something unrelated entirely");
        Assert.DoesNotContain(ImportReview.Serves(package, Dawn, package.MilestonesToAdd), i => i.Objective == 3);
        package.Import(_repo, program, null);
        Assert.Contains(_repo.GetPrograms().Single(p => p.Id == id).Report.Milestones, m => m.Title == "Something unrelated entirely");
    }

    [Fact]
    public void Unlisted_vessels_are_added_or_their_steps_given_to_another()
    {
        Assert.Equal("B", Assert.Single(ImportReview.Vessels(Gateway())).Tag);
        var added = ImportReview.AddVessel(Gateway(), 0, "B", "DRP-01A");
        Assert.Empty(ImportReview.Vessels(added));
        Assert.Equal(["DRS-01", "DRP-01A"], added.Missions[0].Definition!.AllVessels.Select(v => v.Name));
        // Given to A: "release A from A" makes no sense, so that step goes.
        var reassigned = ImportReview.ReassignVessel(Gateway(), 0, "B", "A");
        Assert.Empty(ImportReview.Vessels(reassigned));
        Assert.Empty(reassigned.Missions[0].Definition!.Stops[2].Events!);
    }

    [Fact]
    public void Designs_the_save_doesnt_have_can_be_picked_or_cleared()
    {
        var issue = Assert.Single(ImportReview.Designs(Gateway(), copyingCrafts: false, inSave: _ => false));
        Assert.Equal(("A", "VAB/DRS.craft"), (issue.Tag, issue.Design));
        Assert.Empty(ImportReview.Designs(Gateway(), false, d => d == "VAB/DRS.craft"));
        var picked = ImportReview.SetDesign(Gateway(), 0, "A", @"C:\KSP\saves\Protogen\Ships\VAB\Relay Carrier.craft");
        Assert.Equal(@"C:\KSP\saves\Protogen\Ships\VAB\Relay Carrier.craft", picked.Missions[0].Definition!.AllVessels[0].DesignPath);
        Assert.Empty(ImportReview.Designs(ImportReview.SetDesign(Gateway(), 0, "A", null), false, _ => false));
    }

    [Fact]
    public void Gaps_and_details_and_needs_on_missions_already_here()
    {
        Assert.Equal(["type", "purpose"], ImportReview.Gaps(Gateway().Missions[0]));
        var programId = _repo.AddProgram("Duna Advancement and Worlds Network", "DAWN");
        var first = _repo.Add("Frist Light", new MissionDefinition([new("kerbin.surface"), new("duna.lo")], [], []), new MissionInfo(programId, "DAWN I"));
        var package = ImportReview.SetDetails(Gateway(), 0, MissionType.Relay, "Relays at Duna");
        package = ImportReview.SetExistingNeeds(package, 0, [first]);
        Assert.Empty(ImportReview.Gaps(package.Missions[0]));
        var id = package.Import(_repo, _repo.GetPrograms().Single(), null).MissionIds.Single();
        var saved = _repo.Get(id)!;
        Assert.Equal((MissionType.Relay, "Relays at Duna"), (saved.Info.Report.Type, saved.Info.Report.Purpose));
        Assert.Equal([first], saved.Info.Needs);
    }

    [Fact]
    public void Names_titles_and_success_criteria_can_be_edited_and_blank_keeps_them()
    {
        var p = ImportReview.RenameVessel(Gateway(), 0, "A", "Relay Carrier");
        p = ImportReview.RenameVessel(p, 0, "A", "  ");
        p = ImportReview.SetObjectiveTitle(p, 0, 1, "Release all three relays");
        p = ImportReview.RenameMission(p, 0, "Gateway Relays");
        p = ImportReview.SetDetails(p, 0, MissionType.Relay, "Relays", "All three up");
        Assert.Equal("Relay Carrier", p.Missions[0].Definition!.AllVessels[0].Name);
        Assert.Equal("Release all three relays", p.Missions[0].Report.Objectives[1].Title);
        Assert.Equal("Gateway Relays", p.Missions[0].Name);
        Assert.Equal("All three up", p.Missions[0].Report.SuccessCriteria);
    }

    [Fact]
    public void A_vessel_linked_to_a_craft_in_flight_brings_the_mission_in_flying()
    {
        var p = ImportReview.LinkCraft(Gateway(), 0, "A", "4242", 1.9e7);
        var id = p.Import(_repo, null, null).MissionIds.Single();
        var saved = _repo.Get(id)!;
        var a = saved.Definition.AllVessels[0];
        Assert.Equal(("4242", "vessel:4242"), (a.SaveVesselId, a.DesignPath));
        Assert.Equal((MissionState.InFlight, 1.9e7), (saved.Info.State, saved.Info.StartedUt));
        Assert.Equal("4242", _repo.LinkedVessels().Keys.Single()); // shows as used by this mission
        // Picking a craft file instead drops the link.
        var unlinked = ImportReview.SetDesign(p, 0, "A", null).Missions[0].Definition!.AllVessels[0];
        Assert.Null(unlinked.SaveVesselId);
    }
}
