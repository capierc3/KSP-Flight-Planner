using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;
using Xunit.Abstractions;

namespace KspFlightPlanner.Tests;

public sealed class LongBurnsTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly IReadOnlyList<CelestialBody> _bodies;

    public LongBurnsTests(ITestOutputHelper output)
    {
        _output = output;
        var db = new PlannerDatabase(_path);
        db.Initialize();
        var repo = new BodyRepository(db);
        _bodies = repo.GetBodies(repo.GetSystems()[0].Id);
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    private CelestialBody Kerbin => _bodies.Single(b => b.Name == "Kerbin");

    // A NERV craft: 30 t, 60 kN, 800 s.
    private static readonly BurnEngine Nerv = new(30, 60, 800);
    private const double Start = 1_000_000;

    private OrbitalElements Low() => new(Kerbin.EquatorialRadiusM + 80_000, 0, 0, 0, 0, 0.3, Start);

    [Fact]
    public void A_long_escape_burn_is_split_into_kicks_that_leave_exactly_as_planned()
    {
        var orbit = Low();
        var ejectUt = Start + 86_400;
        var eject = new FlightBurn("Leave Kerbin for Jool", ejectUt, new NodeBurn(2_700, 40, 0));
        var after = Rendezvous.OrbitAfter(ejectUt, eject.Burn, orbit, Kerbin.Mu);

        var (burns, note) = LongBurns.Split([eject], orbit, Kerbin, _bodies, Nerv, LongBurns.DefaultMaxBurnS, Start + 300);
        foreach (var b in burns) _output.WriteLine($"{b.Title}: {(b.Ut - Start) / 3600:0.00} h, {b.DeltaV:0} m/s, {Nerv.Seconds(b.DeltaV, 30):0} s");
        _output.WriteLine(note);

        Assert.NotNull(note);
        Assert.True(burns.Count >= 3);
        Assert.Equal(ejectUt, burns[^1].Ut);
        Assert.Equal("Leave Kerbin for Jool", burns[^1].Title);
        Assert.All(burns.SkipLast(1), b => Assert.True(Nerv.Seconds(b.DeltaV, 30) <= LongBurns.DefaultMaxBurnS * 1.01));
        Assert.True(burns[0].Ut >= Start + 300);

        // Flown in turn, every kick is at the ejection's spot and the craft ends on the planned path.
        var o = orbit;
        var spot = Kepler.StateAt(orbit, Kerbin.Mu, ejectUt).Position;
        foreach (var b in burns)
        {
            Assert.True((Kepler.StateAt(o, Kerbin.Mu, b.Ut).Position - spot).Length < 50, b.Title);
            o = Rendezvous.OrbitAfter(b.Ut, b.Burn, o, Kerbin.Mu);
        }
        var want = Kepler.StateAt(after, Kerbin.Mu, ejectUt + 3600);
        var got = Kepler.StateAt(o, Kerbin.Mu, ejectUt + 3600);
        Assert.True((want.Position - got.Position).Length < 500);

        // Kicks never reach the Mun.
        var mun = _bodies.Single(b => b.Name == "Mun");
        var o2 = orbit;
        foreach (var b in burns.SkipLast(1))
        {
            o2 = Rendezvous.OrbitAfter(b.Ut, b.Burn, o2, Kerbin.Mu);
            Assert.True(o2.SemiMajorAxisM * (1 + o2.Eccentricity) < Kepler.PeriapsisRadius(mun.Orbit!) - mun.SoiRadiusM);
        }
    }

    [Fact]
    public void Short_burns_and_ones_too_soon_are_left_alone()
    {
        var orbit = Low();
        var shortBurn = new FlightBurn("Leave Kerbin", Start + 86_400, new NodeBurn(400, 0, 0));
        Assert.Null(LongBurns.Split([shortBurn], orbit, Kerbin, _bodies, Nerv, 180, Start + 300).Note);

        var soon = new FlightBurn("Leave Kerbin", Start + 600, new NodeBurn(2_700, 0, 0));
        var (burns, note) = LongBurns.Split([soon], orbit, Kerbin, _bodies, Nerv, 180, Start + 300);
        Assert.Null(note);
        Assert.Single(burns);
    }

    [Fact]
    public void Splitting_again_changes_nothing()
    {
        var orbit = Low();
        var eject = new FlightBurn("Leave Kerbin for Duna", Start + 86_400, new NodeBurn(2_000, 0, 0));
        var (once, _) = LongBurns.Split([eject], orbit, Kerbin, _bodies, Nerv, 180, Start + 300);
        var (twice, note) = LongBurns.Split(once, orbit, Kerbin, _bodies, Nerv, 180, Start + 300);
        Assert.Null(note);
        Assert.Equal(once.Count, twice.Count);
    }
}
