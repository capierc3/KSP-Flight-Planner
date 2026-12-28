using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.Tests;

public sealed class ImportCleanupTests
{
    private static CustomLocation Import(long id, string vessel, string? text = "Imported from the KSP save \"Protogen\" (ship).") =>
        new(id, "Ship " + vessel, "Kerbin", 100_000, 100_000, IsPlaced: true, Description: text) { KspSave = "Protogen", KspVesselId = vessel };

    private static readonly KspSave Save = KspSaveReader.Parse("GAME\n{\nFLIGHTSTATE\n{\nUT = 1\nVESSEL\n{\npid = here\nname = A\n}\n}\n}\n");

    private static IReadOnlyList<OldImport> Find(params CustomLocation[] all) =>
        ImportCleanup.Find(all, id => id.StartsWith("here") ? Save.Vessels[0] : null, l => l.Id == 7 ? "mission Mun I" : null, l => l.Id == 8);

    [Fact]
    public void Gone_ships_are_offered_and_ones_still_there_arent()
    {
        var old = Assert.Single(Find(Import(1, "here"), Import(2, "gone")));
        Assert.Equal((2, true), (old.Location.Id, old.Suggested));
    }

    [Fact]
    public void Ones_in_use_or_with_the_players_own_things_arent_ticked()
    {
        var old = Find(Import(7, "gone"), Import(8, "gone"), Import(9, "gone", "My first station"), Import(10, "gone", null));
        Assert.Equal([10L], old.Where(o => o.Suggested).Select(o => o.Location.Id));
        Assert.Equal("Used by mission Mun I", old.Single(o => o.Location.Id == 7).Keep);
    }

    [Fact]
    public void Of_several_copies_the_one_in_use_or_the_newest_stays()
    {
        Assert.Equal([1L, 2L], Find(Import(1, "here"), Import(2, "here"), Import(3, "here")).Select(o => o.Location.Id));
        Assert.Equal([9L], Find(Import(7, "here"), Import(9, "here-too")).Select(o => o.Location.Id));
    }
}
