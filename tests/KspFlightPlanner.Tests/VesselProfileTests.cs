using KspFlightPlanner.Data;

namespace KspFlightPlanner.Tests;

public sealed class VesselProfileTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly PlannerDatabase _db;

    public VesselProfileTests()
    {
        _db = new PlannerDatabase(_path) { ActiveSave = "Protogen Hauler Test" };
        _db.Initialize();
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    [Fact]
    public void Cargo_tanks_are_kept_with_the_ship()
    {
        var repo = new VesselProfileRepository(_db);
        repo.SaveCargoTanks("a", "OST-02", ["11", "12"]);
        repo.SaveText("a", "OST-02", "Tug", null);
        Assert.Equal(["11", "12"], repo.GetAll().Single().CargoTanks!);
        repo.SaveText("a", "OST-02", null, null);
        repo.SaveCargoTanks("a", "OST-02", []);
        Assert.Empty(repo.GetAll());
    }

    [Fact]
    public void Text_and_picture_are_kept_apart_and_an_empty_profile_goes()
    {
        var repo = new VesselProfileRepository(_db);
        repo.SaveText("101", "Min Tanker 01", "Tanker", "Minmus base ↔ station");
        repo.SaveImage("101", "Min Tanker 01", [1, 2, 3], "tanker.png");

        var profile = Assert.Single(repo.GetAll());
        Assert.Equal(("Tanker", "Minmus base ↔ station", "tanker.png", true), (profile.Role, profile.Notes, profile.ImageName, profile.HasImage));
        Assert.Equal([1, 2, 3], repo.GetImage("101"));

        repo.SaveText("101", "Min Tanker 01", " ", null);
        Assert.True(Assert.Single(repo.GetAll()).HasImage);
        repo.SaveImage("101", "Min Tanker 01", null, null);
        Assert.Empty(repo.GetAll());
    }

    [Fact]
    public void Profiles_belong_to_their_save()
    {
        new VesselProfileRepository(_db).SaveText("7", "MSS-01", "Science satellite", null);
        _db.ActiveSave = "Another save";
        Assert.Empty(new VesselProfileRepository(_db).GetAll());
    }
}
