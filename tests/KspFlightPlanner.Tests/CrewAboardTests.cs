using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.Tests;

public sealed class CrewAboardTests
{
    private static readonly PartCatalog Catalog = new([
        new KspPart("cupola", "PPD-12 Cupola Module", "Pods", null, 1.8, 3200, 1, [], [], []),
        new KspPart("hitchhiker", "PPD-10 Hitchhiker Storage Container", "Utility", null, 2.5, 1700, 4, [], [], []),
        new KspPart("lab", "Mobile Processing Lab MPL-LG-2", "Science", null, 3.5, 4000, 2, [], [], []),
        new KspPart("tank", "FL-T400", "FuelTank", null, 2.25, 500, 0, [], [], []),
    ], []);

    private static SavedPart Part(string name, string uid, string pid, params string[] crew) =>
        new(name, 1, [], [], crew) { Uid = uid, PersistentId = pid, IsCommand = name == "cupola", ModuleNames = name == "lab" ? ["ModuleScienceLab"] : [] };

    [Fact]
    public void From_the_save_lists_parts_with_seats_and_names_docked_craft()
    {
        var station = new SavedVessel("id", "Kerb Station", "Station", "ORBITING", null)
        {
            Parts =
            [
                Part("cupola", "1", "101", "Jebediah Kerman"),
                Part("tank", "2", "102"),
                Part("hitchhiker", "3", "103", "Bill Kerman", "Bob Kerman"),
                Part("lab", "4", "104"),
            ],
        };
        var traits = new Dictionary<string, string> { ["Jebediah Kerman"] = "Pilot", ["Bill Kerman"] = "Engineer" };

        var parts = CrewAboard.FromSave(station, Catalog, traits, uid => uid == "3" ? "Kerb Station - Habitat" : null);

        Assert.Equal(["101", "104", "103"], parts.Select(p => p.PartId)); // the station's own parts first, the tank (no seats) left out
        var cupola = parts[0];
        Assert.True(cupola.Command);
        Assert.Equal(0, cupola.FreeSeats);
        Assert.Equal("Pilot", cupola.Crew.Single().Trait);
        Assert.True(parts[1].Lab);
        var hab = parts[2];
        Assert.Equal("Kerb Station - Habitat", hab.Craft);
        Assert.Equal(2, hab.FreeSeats);
        Assert.Equal("", hab.Crew.Single(k => k.Name == "Bob Kerman").Trait); // not in the roster read
    }

    [Fact]
    public void Add_on_lines_are_read_with_jobs_and_flags()
    {
        var parts = CrewAboard.Parse([
            "101\tPPD-12 Cupola Module\tKerb Station\t1\tcommand\tJebediah Kerman:Pilot:Traffic Controller",
            "104\tMobile Processing Lab MPL-LG-2\tKerb Station\t2\tlab\t",
            "103\tPPD-10 Hitchhiker Storage Container\tHabitat\t4\t\tBill Kerman:Engineer:; Bob Kerman:Scientist:",
            "bad line",
        ]);

        Assert.Equal(3, parts.Count);
        Assert.True(parts[0].Command);
        Assert.Equal("Traffic Controller", parts[0].Crew.Single().Job);
        Assert.True(parts[1].Lab);
        Assert.Empty(parts[1].Crew);
        Assert.Equal(2, parts[1].FreeSeats);
        Assert.Equal(["Bill Kerman", "Bob Kerman"], parts[2].Crew.Select(k => k.Name));
        Assert.Equal("", parts[2].Crew[0].Job);
        Assert.Equal("Scientist", parts[2].Crew[1].Trait);
    }

    private static CrewPart Seat(string id, string title, bool command = false, bool lab = false, int seats = 1, params AboardKerbal[] crew) =>
        new(id, title, "Kerb Station", seats, command, lab, crew);

    [Fact]
    public void Seat_jobs_follow_the_add_ons_rules()
    {
        var cupola = Seat("1", "Cupola", command: true);
        var lab = Seat("2", "Lab", lab: true, seats: 2);
        var can = Seat("3", "Hitchhiker", seats: 4);

        Assert.Equal([SeatJobs.TrafficController], SeatJobs.For(cupola, SeatPlace.Station));
        Assert.Equal([SeatJobs.ShuttlePilot], SeatJobs.For(cupola, SeatPlace.DockedShip));
        Assert.Equal([SeatJobs.ShuttlePilot], SeatJobs.For(cupola, SeatPlace.Craft));
        Assert.Equal([SeatJobs.ScienceOfficer, SeatJobs.SurveyEngineer], SeatJobs.For(lab, SeatPlace.Station));
        Assert.Empty(SeatJobs.For(lab, SeatPlace.DockedShip)); // a docked ship's lab isn't the station's office
        Assert.Empty(SeatJobs.For(can, SeatPlace.Station));
    }

    [Fact]
    public void Seat_advice_warns_the_untrained_and_points_others_to_their_seat()
    {
        var cupola = Seat("1", "Cupola", command: true);
        var lab = Seat("2", "Lab", lab: true, seats: 2);
        var can = Seat("3", "Hitchhiker", seats: 4);
        var stack = new[] { (cupola, SeatPlace.Station), (lab, SeatPlace.Station), (can, SeatPlace.Station) };

        Assert.Null(SeatJobs.Advice(new("Jeb", "Pilot"), cupola, SeatPlace.Station, stack));
        var engineer = SeatJobs.Advice(new("Bill", "Engineer"), cupola, SeatPlace.Station, stack)!;
        Assert.True(engineer.IsWarning);
        Assert.Equal("Not trained for Traffic Controller: that needs a pilot.", engineer.Text);
        var pilotInLab = SeatJobs.Advice(new("Val", "Pilot"), lab, SeatPlace.Station, stack)!;
        Assert.Equal("Not trained for Science Officer or Survey Engineer: that needs a scientist or engineer.", pilotInLab.Text);
        var tourist = SeatJobs.Advice(new("Tim", "Tourist"), cupola, SeatPlace.Station, stack)!;
        Assert.Equal("A tourist: not trained for Traffic Controller.", tourist.Text);

        var hint = SeatJobs.Advice(new("Bob", "Scientist"), can, SeatPlace.Station, stack)!;
        Assert.False(hint.IsWarning);
        Assert.Equal("No job in this seat: move to Lab to work as Science Officer.", hint.Text);
        Assert.Null(SeatJobs.Advice(new("Tim", "Tourist"), can, SeatPlace.Station, stack)); // a passenger seat suits a tourist
        Assert.Null(SeatJobs.Advice(new("?", ""), cupola, SeatPlace.Station, stack)); // trait unknown: say nothing
    }
}
