using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.Tests;

public sealed class ShiftRotaTests
{
    private static RosterKerbal Kerbal(string name, string trait, string vesselId = "mun") =>
        new(name, trait, "Crew", vesselId.Length > 0 ? "Assigned" : "Available", vesselId, vesselId.Length > 0 ? "Mun Station" : "", "", "",
            90, "", false, 0, "", "", "", null);

    private static CrewPost MunStation(params RosterKerbal[] crew) => new("101", "mun", "Mun Station", PostKind.Station, "Mun",
        [ShiftRotaPlanner.TrafficController, ShiftRotaPlanner.ScienceOfficer], crew, 6);

    private static RotaSlot Tc(long day, string kerbal) => new("101", "Mun Station", "Traffic Controller", day, kerbal);

    [Fact]
    public void Game_time_zero_is_the_founding_day()
    {
        var c = KerbinCalendar.Default;
        Assert.Equal("Akant, 3 Diznam 2263", c.PrintLong(0));
        Assert.Equal("Brant, 4 Diznam 2263", c.PrintLong(1));
        // Diznam has 36 days: day 34 is the 1st of Oncnam; 6 weekdays, so it's an Esant.
        Assert.Equal("Esant, 1 Oncnam 2263", c.PrintLong(34));
        // Docenam ends the year: 35 + 36 days later is 1 Unnam 2264.
        Assert.Equal("1 Unnam 2264", c.Print(34 + 35 + 36));
        Assert.Equal("2 Diznam 2263", c.Print(-1));

        var page = c.PageOf(5);
        Assert.Equal(("Diznam 2263", -2L, 36), (page.Title, page.FirstDay, page.Days));
        Assert.Equal("Oncnam 2263", c.NextPage(page).Title);
        Assert.Equal("Nuevnam 2263", c.PreviousPage(page).Title);
    }

    [Fact]
    public void Calendar_and_schedules_are_read_from_the_add_on()
    {
        var c = KerbinCalendar.Parse(["calendar\t21600\t426\t964359\t0\t1", "month\tUnnam\t35", "weekday\tAkant"]);
        // Months that don't add up to the year: plain days.
        Assert.False(c.Fits);
        Assert.Equal("Year 2263, day 322", c.Print(0));

        var r = ShiftRotaPlanner.Parse([
            "settings\t12\t8\t6\t21600\t5\t2",
            "slot\t101\tMun Station\tTraffic Controller\t4\tFermy Puddington",
            "slot\t0\tKSC\tTraffic Controller\t5\tJebediah Kerman",
        ]);
        Assert.Equal((5, 2), (r.Settings.WorkKerbalDays, r.Settings.RestKerbalDays));
        Assert.Single(r.Of("101", "Mun Station"));
        Assert.Single(r.Of("0", "KSC"));
        Assert.Equal(["Traffic Controller\t4\tFermy Puddington\t0"], ShiftRotaPlanner.ToLines(r.Of("101", "")));
    }

    [Fact]
    public void Jobs_follow_the_post_and_its_own_seats()
    {
        var cupola = new CrewPart("1", "Cupola", "Mun Station", 1, true, false, []);
        var lab = new CrewPart("2", "Lab", "Shuttle", 2, false, true, []);
        Assert.Equal([ShiftRotaPlanner.TrafficController], ShiftRotaPlanner.JobsAt(PostKind.Ksc, []));
        // A lab in a docked ship doesn't give the station lab jobs.
        Assert.Equal([ShiftRotaPlanner.TrafficController], ShiftRotaPlanner.JobsAt(PostKind.Station, [(cupola, SeatPlace.Station), (lab, SeatPlace.DockedShip)]));
        var baseJobs = ShiftRotaPlanner.JobsAt(PostKind.Base, [(cupola, SeatPlace.Station), (lab with { Craft = "Min Base" }, SeatPlace.Station)]);
        Assert.Equal(3, baseJobs.Count);
        Assert.False(baseJobs[0].IsRule);
    }

    [Fact]
    public void A_kerbal_works_five_kerbal_days_then_takes_two_off()
    {
        var s = RotaSettings.Default;
        Assert.Equal(2, s.DaysPerKerbalDay);

        // Times in hours from game time 0; shifts of 6 h.
        double[] first = [0];
        Assert.Contains("already on a shift", ShiftRotaPlanner.WhyNot(first, 3, s));
        Assert.Contains("no sleep", ShiftRotaPlanner.WhyNot(first, 6, s));   // 12 h on in a 12 h kerbal day
        Assert.Contains("no sleep", ShiftRotaPlanner.WhyNot(first, 9, s));   // 9 h on in 0:00–12:00
        Assert.Null(ShiftRotaPlanner.WhyNot(first, 10, s));                  // 8 h: just awake enough
        Assert.Null(ShiftRotaPlanner.WhyNot(first, 12, s));

        // A shift in each of kerbal days 0–4 (hours 0–59): a five-day week.
        double[] week = [0, 12, 24, 36, 48];
        Assert.Equal(5, ShiftRotaPlanner.StreakBefore(week, 60, s));
        Assert.Contains("2 kerbal days off", ShiftRotaPlanner.WhyNot(week, 60, s));
        Assert.NotNull(ShiftRotaPlanner.WhyNot(week, 72, s));       // kerbal day 6: one off so far
        Assert.Null(ShiftRotaPlanner.WhyNot(week, 84, s));           // kerbal days 5 and 6 off: a new week
        // A shift late in one kerbal day and early in the next counts one each.
        Assert.Equal(2, ShiftRotaPlanner.StreakBefore([6, 14], 26, s));
    }

    [Fact]
    public void Staggered_staffing_keeps_two_on_through_every_hand_over()
    {
        var s = RotaSettings.Default;
        Assert.Equal([0.0, 3], ShiftRotaPlanner.Positions(new Staffing(2, true), s));
        Assert.Equal([0.0, 0], ShiftRotaPlanner.Positions(new Staffing(2, false), s));

        var pilots = Enumerable.Range(1, 6).Select(i => Kerbal("Pilot " + i, "Pilot")).ToArray();
        var post = MunStation(pilots);
        var filled = ShiftRotaPlanner.Fill(post, ShiftRotas.Empty, 0, 6, j => j == ShiftRotaPlanner.TrafficController ? new Staffing(2, true) : Staffing.Default);
        var tc = filled.Where(x => x.Job == "Traffic Controller").ToList();
        // Shifts start at 0:00 and 3:00 each day; one that starts at 3:00 runs on into the next day.
        Assert.All(tc, x => Assert.Contains(x.StartHour, new[] { 0.0, 3 }));
        Assert.Equal(1, ShiftRotaPlanner.CountAt(tc, "Traffic Controller", 1.5, s));       // day 0 before the 3:00 starts
        for (var h = 3.5; h < 36; h += 1)
            Assert.Equal(2, ShiftRotaPlanner.CountAt(tc, "Traffic Controller", h, s));
        // Nobody works two shifts in a kerbal day.
        var all = new ShiftRotas(s, filled);
        Assert.DoesNotContain(ShiftRotaPlanner.Check(post, all, pilots, KerbinCalendar.Default, 0, 6), i => i.IsWarning);
        // The add-on gets the start hour.
        Assert.EndsWith("\t3", ShiftRotaPlanner.ToLines(tc.Where(x => x.StartHour == 3).Take(1)).Single());
    }

    [Fact]
    public void Fill_alternates_two_pilots_and_leaves_the_rest_day_open()
    {
        var post = MunStation(Kerbal("Fermy", "Pilot"), Kerbal("Lubro", "Pilot"), Kerbal("Bob", "Scientist"));
        var filled = ShiftRotaPlanner.Fill(post, ShiftRotas.Empty, 0, 36);
        var tc = filled.Where(x => x.Job == "Traffic Controller").ToDictionary(x => x.Day, x => x.Kerbal);
        Assert.All(filled, x => Assert.Equal(0, x.StartHour));

        Assert.Equal("Fermy", tc[0]);
        Assert.Equal("Lubro", tc[1]);
        Assert.Equal("Fermy", tc[2]);
        // After five kerbal days each, both are off for two: days with no controller.
        Assert.Contains(Enumerable.Range(0, 36), d => !tc.ContainsKey(d));
        // One scientist: every other day, with breaks.
        var so = filled.Where(x => x.Job == "Science Officer").Select(x => x.Day).ToList();
        Assert.Equal([0L, 2, 4], so.Take(3));

        var all = new ShiftRotas(RotaSettings.Default, filled);
        var issues = ShiftRotaPlanner.Check(post, all, post.Crew, KerbinCalendar.Default, 0, 36);
        Assert.DoesNotContain(issues, i => i.IsWarning);
        Assert.Contains(issues, i => i.Text.StartsWith("Traffic Controller: hours with nobody on"));
    }

    [Fact]
    public void Checks_find_strangers_wrong_traits_double_booking_no_sleep_and_no_rest()
    {
        var roster = new[] { Kerbal("Fermy", "Pilot"), Kerbal("Bill", "Engineer"), Kerbal("Jeb", "Pilot", "") };
        var post = MunStation(roster[0], roster[1]);
        var slots = new List<RotaSlot>
        {
            Tc(0, "Fermy"), Tc(1, "Fermy"),
            new("101", "Mun Station", "Science Officer", 0, "Bill"),
            new("101", "Mun Station", "Science Officer", 2, "Fermy"),
            Tc(2, "Fermy"),
            Tc(4, "Jeb"),
        };
        slots.AddRange(Enumerable.Range(0, 11).Select(i => new RotaSlot("101", "Mun Station", "Traffic Controller", 10 + i * 2, "Fermy")));
        var issues = ShiftRotaPlanner.Check(post, new ShiftRotas(RotaSettings.Default, slots), roster, KerbinCalendar.Default, 0, 36)
            .Select(i => i.Text).ToList();

        Assert.Contains("Bill is an engineer: Science Officer needs a scientist.", issues);
        Assert.Contains(issues, t => t.StartsWith("Jeb isn't at Mun Station now"));
        Assert.Contains("Fermy is on two shifts at once on 5 Diznam.", issues);
        Assert.Contains(issues, t => t.StartsWith("Fermy gets no sleep on 4 Diznam:"));
        Assert.Contains(issues, t => t.StartsWith("Fermy works a 6th kerbal day without 2 kerbal days off on 23 Diznam"));
    }

    [Fact]
    public void Cover_and_the_week_follow_the_schedule()
    {
        var rotas = new ShiftRotas(RotaSettings.Default, [Tc(1, "Lubro"), new RotaSlot("101", "Mun Station", "Science Officer", 1, "Bob"),
            new RotaSlot("101", "Mun Station", "Science Officer", 1, "Val"), new RotaSlot("101", "Mun Station", "Traffic Controller", 1, "Jeb", 3)]);
        Assert.Empty(ShiftRotaPlanner.Cover([MunStation()], rotas, "Traffic Controller", 0));
        Assert.Equal(2, ShiftRotaPlanner.Cover([MunStation()], rotas, "Science Officer", 1).Count);

        var week = new CalendarWeek(0, 21600, [new WeekDay("A", 0, ""), new WeekDay("B", 21600, ""), new WeekDay("C", 43200, "")]);
        Assert.Equal([false, true, false], ShiftRotaPlanner.Week(week, rotas, "Lubro").Select(b => b.OnDuty));
        // A shift from 3:00 runs into the next day: on the second half of day B and the first half of C.
        var jeb = ShiftRotaPlanner.Week(week, rotas, "Jeb");
        Assert.Equal([(0, false), (1, false), (1, true), (2, true), (2, false)], jeb.Select(b => (b.Day, b.OnDuty)));
        Assert.Equal(21600 + 3 * 3600, jeb[2].FromUt);
        Assert.Empty(ShiftRotaPlanner.Week(week, rotas, "Fermy"));
    }

    [Fact]
    public void Seats_limit_fill_and_the_checks_mark_too_many()
    {
        // One 2-seat lab, a 1-seat cupola and a 2-seat Hitchhiker; three scientists, an engineer and two pilots aboard.
        CrewPart Part(string title, int seats, bool command = false, bool lab = false) => new(title, title, "Mun Station", seats, command, lab, []);
        var seats = PostSeats.From([(Part("Lab", 2, lab: true), SeatPlace.Station), (Part("Cupola", 1, command: true), SeatPlace.Station),
            (Part("Hitchhiker", 2), SeatPlace.Station), (Part("Lander", 3, command: true), SeatPlace.DockedShip)]);
        Assert.Equal(new PostSeats(1, 2, 2), seats);

        var crew = new[] { Kerbal("Bob", "Scientist"), Kerbal("Val", "Scientist"), Kerbal("Sam", "Scientist"), Kerbal("Bill", "Engineer"),
            Kerbal("Fermy", "Pilot"), Kerbal("Lubro", "Pilot") };
        var post = MunStation(crew) with { Jobs = [ShiftRotaPlanner.TrafficController, ShiftRotaPlanner.ScienceOfficer, ShiftRotaPlanner.SurveyEngineer], SeatsByKind = seats };
        Assert.Equal(2, ShiftRotaPlanner.SeatsFor(post, ShiftRotaPlanner.SurveyEngineer));
        Assert.Equal(int.MaxValue, ShiftRotaPlanner.SeatsFor(post with { SeatsByKind = null }, ShiftRotaPlanner.TrafficController));

        // Asking for 3 Science Officers, 1 Survey Engineer and 2 controllers: Fill keeps to 2 in the lab and 1 in the cupola.
        var s = RotaSettings.Default;
        var filled = ShiftRotaPlanner.Fill(post, ShiftRotas.Empty, 0, 4, j => j == ShiftRotaPlanner.ScienceOfficer ? new Staffing(3) : j == ShiftRotaPlanner.TrafficController ? new Staffing(2) : Staffing.Default);
        for (var h = 0.5; h < 24; h += 1)
        {
            Assert.True(ShiftRotaPlanner.SeatedAt(filled, SeatKind.Lab, h, s) <= 2);
            Assert.True(ShiftRotaPlanner.SeatedAt(filled, SeatKind.Command, h, s) <= 1);
        }
        Assert.Equal(2, ShiftRotaPlanner.SeatedAt(filled, SeatKind.Lab, 0.5, s));

        // Put on by hand: three in the lab at once is allowed, and the checks say so.
        var slots = new List<RotaSlot>
        {
            new("101", "Mun Station", "Science Officer", 0, "Bob"), new("101", "Mun Station", "Science Officer", 0, "Val"),
            new("101", "Mun Station", "Survey Engineer", 0, "Bill", 2),
        };
        var issues = ShiftRotaPlanner.Check(post, new ShiftRotas(s, slots), crew, KerbinCalendar.Default, 0, 1).Select(i => i.Text).ToList();
        Assert.Contains("Up to 3 on duty in the lab at once, with 2 lab seats, on 3 Diznam: Science Officers and Survey Engineers share them.", issues);
        // From 0:00 to 2:00 four of the six are off duty, with two rest seats.
        Assert.Equal(4, ShiftRotaPlanner.OffDutyAt(post, new ShiftRotas(s, slots), 0.5));
        Assert.Contains(issues, t => t.StartsWith("Up to 4 off duty at once, with 2 rest seats, on 3 Diznam"));
    }
}
