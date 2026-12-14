using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.Tests;

public sealed class CrewRosterTests
{
    [Fact]
    public void Roster_lines_are_read_and_sorted_pilots_first()
    {
        var roster = CrewRoster.Parse([
            "Bill Kerman\tEngineer\tCrew\tAvailable\t\t\t\t\t88\t\tveteran\t3\t\t\t\t",
            "Jebediah Kerman\tPilot\tCrew\tAssigned\tabc\tMun Station\t101\tPPD-12 Cupola Module\t92\tJeb\tveteran\t12\tMun Station Traffic Controller\tMun Station\tMun\t1000",
            "broken line",
        ]);

        Assert.Equal(["Jebediah Kerman", "Bill Kerman"], roster.Select(k => k.Name));
        var jeb = roster[0];
        Assert.True(jeb.IsAboard);
        Assert.True(jeb.OnDuty);
        Assert.Equal("101", jeb.PartId);
        Assert.Equal(92, jeb.Age);
        Assert.Equal(12, jeb.Flights);
        Assert.Equal(1000, jeb.DutySinceUt);
        Assert.False(roster[1].IsAboard);
        Assert.False(roster[1].OnDuty);
        Assert.True(roster[1].CanBeOnDuty);
    }

    [Fact]
    public void From_the_save_kerbals_are_placed_in_their_parts()
    {
        var station = new SavedVessel("abc", "Mun Station", "Station", "ORBITING", null)
        {
            Parts = [new SavedPart("cupola", 1, [], [], ["Jebediah Kerman"]) { PersistentId = "101" }],
        };
        var save = new KspSave("t", "SCIENCE", 0, [station])
        {
            Roster =
            [
                new SavedKerbal("Jebediah Kerman", "Pilot", "Crew", "Available", true, "Male", 0.5, 0.5, true),
                new SavedKerbal("Val Kerman", "Pilot", "Crew", "Dead", true, "Female", 0.5, 0.5, true),
            ],
        };

        var roster = CrewRoster.FromSave(save);

        var jeb = roster.Single(k => k.Name == "Jebediah Kerman");
        Assert.Equal("Assigned", jeb.Status);
        Assert.Equal("Mun Station", jeb.VesselName);
        Assert.Equal("101", jeb.PartId);
        Assert.Null(jeb.Age);
        var val = roster.Single(k => k.Name == "Val Kerman");
        Assert.True(val.IsGone);
        Assert.False(val.CanBeOnDuty);
    }

    [Fact]
    public void A_file_is_read_by_kind()
    {
        var file = CrewRoster.ParseFile("Jebediah Kerman", [
            "head\tPilot\tMale\tJeb\tveteran\t0.5\t0\tbadass",
            "card\tAge\t92 · Middle-aged",
            "duty\tMun Station Traffic Controller\tMun Station\tMun\tMun Station\t\t500",
            "trip\tMun Station\tKerb Station\t3\t1\t9000\t4 Diznam 2263",
            "flight\t100\t9000\tMun Station\tKerb Station\tKerb Shuttle\thand\tPilot\tBill Kerman (Engineer)\t4 Diznam 2263",
            "shift\t500\t\t3 Diznam 2263\tMun Station\tMun\tMun Station Traffic Controller\t",
            "route\tMun Station\tKerb Station\t5\t0\t1\t5\t9000\ton",
            "route\tKerb Station\tMin Station\t0\t1\t2\t5\t8000\ton",
            "controller\t12\t4\t20\t8\ton",
            "unknown\tkind",
        ])!;

        Assert.True(file.Head!.Badass);
        Assert.Equal("Jeb", file.Head.CallSign);
        Assert.Equal("Age", file.Card.Single().Key);
        Assert.Equal(500, file.Duty!.SinceUt);
        Assert.Single(file.Trips);
        Assert.False(file.Flights.Single().Autopilot);
        Assert.True(file.Shifts.Single().OnNow);
        Assert.Equal(2, file.Routes.Count);
        Assert.True(file.Routes[0].Cleared);
        Assert.True(file.Routes[0].TrainsOthers);
        Assert.False(file.Routes[1].Cleared);
        Assert.Equal(4, file.Controller!.Slots);
        Assert.False(file.Controller.AtTop);
        Assert.Null(CrewRoster.ParseFile("Nobody", []));
    }

    [Fact]
    public void Full_time_duty_fills_the_week_from_when_the_shift_started()
    {
        var week = CrewRoster.ParseWeek([
            "now\t25000\t21600",
            "day\tAkant\t0\t1 Diznam 2263",
            "day\tBenot\t21600\t2 Diznam 2263",
            "day\tCrent\t43200\t3 Diznam 2263",
        ])!;
        Assert.Equal(3, week.Days.Count);
        Assert.Equal(64800, week.EndUt);

        var off = CrewRoster.FullTimeWeek(week, null);
        Assert.Equal(3, off.Count);
        Assert.All(off, b => Assert.False(b.OnDuty));

        // On duty since partway through day 2: day 1 off, day 2 split, day 3 on.
        var on = CrewRoster.FullTimeWeek(week, new KerbalDuty("KSC Traffic Controller", "KSC", "", "", false, 30000));
        Assert.Equal(4, on.Count);
        Assert.False(on[0].OnDuty);
        Assert.False(on[1].OnDuty);
        Assert.Equal(30000, on[2].FromUt);
        Assert.True(on[2].OnDuty);
        Assert.True(on[3].OnDuty);
    }
}
