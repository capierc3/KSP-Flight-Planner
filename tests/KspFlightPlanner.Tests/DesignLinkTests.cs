using KspFlightPlanner.Core;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.Tests;

/// <summary>Ships linked to the saved design they were built from (docs/DESIGNS.md): by hand, and through missions.</summary>
public sealed class DesignLinkTests : IDisposable
{
    private const string Shuttle = @"C:\KSP\saves\Protogen\Ships\VAB\Kerb Shuttle mk2.craft";
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly PlannerDatabase _db;

    public DesignLinkTests()
    {
        _db = new PlannerDatabase(_path) { ActiveSave = "Protogen" };
        _db.Initialize();
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    [Fact]
    public void A_hand_link_is_kept_with_the_role_and_unlinking_leaves_the_rest()
    {
        var repo = new VesselProfileRepository(_db);
        repo.SaveText("101", "Kerb Shuttle mk2", "Ship", null);
        repo.SaveDesign("101", "Kerb Shuttle mk2", Shuttle);
        Assert.Equal(("Ship", Shuttle), (repo.GetAll().Single().Role, repo.GetAll().Single().DesignPath));

        repo.SaveText("101", "Kerb Shuttle mk2", "Crew transfer", "Seats 4");
        Assert.Equal(Shuttle, repo.GetAll().Single().DesignPath); // a role change keeps the link

        repo.SaveDesign("101", "Kerb Shuttle mk2", null);
        Assert.Equal(("Crew transfer", null), (repo.GetAll().Single().Role, repo.GetAll().Single().DesignPath));
    }

    [Fact]
    public void A_profile_holding_only_a_link_stays_until_it_is_unlinked()
    {
        var repo = new VesselProfileRepository(_db);
        repo.SaveDesign("202", "Min Bus mk1", Shuttle);
        Assert.Single(repo.GetAll());
        repo.SaveDesign("202", "Min Bus mk1", null);
        Assert.Empty(repo.GetAll());
    }

    [Fact]
    public void Missions_link_a_save_vessel_to_a_design_only_when_they_name_both()
    {
        var missions = new MissionRepository(_db);
        MissionDefinition With(params MissionVessel[] vessels) =>
            new([new("kerbin.surface"), new("mun.low")], [new("Launch")], [], Vessels: vessels);
        missions.Add("Shuttle run", With(new MissionVessel("A", "Shuttle", Shuttle, "101"), new MissionVessel("B", "Tug", Shuttle)));
        // Linked to a craft in flight without a design: "vessel:<id>" is no design.
        missions.Add("Relay drop", With(new MissionVessel("A", "Carrier", "vessel:303", "303")));

        var link = Assert.Single(missions.DesignLinks());
        Assert.Equal(("101", Shuttle, "Shuttle run"), link);
    }
}
