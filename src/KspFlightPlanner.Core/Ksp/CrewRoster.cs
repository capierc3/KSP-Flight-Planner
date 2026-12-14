using System.Globalization;

namespace KspFlightPlanner.Core.Ksp;

/// <summary>
/// A kerbal on the roster, as the Crew pane lists them: KSP's trait, type and status, the craft and part they sit in
/// (empty when not aboard), and from Kerbin Resources their age, call sign, flights logged and duty. Read live from the
/// add-on (PlannerCrew.Roster) or from the save, where the Kerbin Resources fields are unknown (null / "").
/// </summary>
public sealed record RosterKerbal(string Name, string Trait, string Type, string Status, string VesselId, string VesselName, string PartId, string PartTitle,
    int? Age, string CallSign, bool Veteran, int? Flights, string Job, string Post, string Body, double? DutySinceUt)
{
    public bool IsAboard => VesselId.Length > 0;
    public bool IsGone => Status is "Dead" or "Missing";
    public bool OnDuty => Job.Length > 0;

    /// <summary>Only hired crew go on duty (not tourists, not the dead or missing).</summary>
    public bool CanBeOnDuty => Type == "Crew" && !IsGone;
}

/// <summary>A kerbal's stats from the file's head: trait, gender, call sign, founding member, courage and stupidity (0–1), badass.</summary>
public sealed record KerbalHead(string Trait, string Gender, string CallSign, bool Veteran, double Courage, double Stupidity, bool Badass);

/// <summary>A kerbal on duty now: job title, post, body ("" at KSC), the craft they sit in, whether that's a ship docked to the post, since when.</summary>
public sealed record KerbalDuty(string Job, string Post, string Body, string Seat, bool InDockedShip, double SinceUt)
{
    public bool AtKsc => Post == "KSC";
}

/// <summary>A trip flown: from, to, times flown, times by hand, last arrival (game time and date).</summary>
public sealed record KerbalTrip(string From, string To, int Times, int ByHand, double LastUt, string LastDate);

/// <summary>A flight: departed and arrived (game time), from, to, craft, by autopilot, their trait then, who else was aboard, arrival date.</summary>
public sealed record KerbalFlight(double DepartedUt, double ArrivedUt, string From, string To, string Vessel, bool Autopilot, string Trait, string Others, string Date);

/// <summary>Something a controller oversaw: when, its date, and what (worded by the add-on).</summary>
public sealed record KerbalControl(double Ut, string Date, string What);

/// <summary>A duty shift: started, ended (null while on), date started, post, body, jobs held, why it ended.</summary>
public sealed record KerbalShift(double StartUt, double? EndUt, string Date, string Post, string Body, string Jobs, string EndReason)
{
    public bool OnNow => EndUt is null;
}

/// <summary>
/// A trip a pilot has flown, as Traffic Controller's route qualification counts it: flights that count, training rides taken
/// and needed, the flights a pilot needs to train others, the last arrival, and whether the rule is on.
/// </summary>
public sealed record PilotRoute(string From, string To, int Flights, int Rides, int RidesNeeded, int MentorFlights, double LastUt, bool RuleOn)
{
    public bool Cleared => Flights > 0;
    public bool TrainsOthers => Flights >= MentorFlights;
}

/// <summary>
/// A pilot as a Traffic Controller: things handled (burns, hand-offs, clearances), slots (craft at once) now, handled
/// needed for the next tier (0 at the top) and its slots, and whether the controller rules are on.
/// </summary>
public sealed record ControllerStanding(int Handled, int Slots, int NextAt, int NextSlots, bool RulesOn)
{
    public bool AtTop => NextAt <= 0;
}

/// <summary>
/// One kerbal's file, everything the in-game Crew window shows (PlannerCrew.Kerbal). <see cref="Card"/> holds the data card's
/// lines as the add-on words them (age, born, hired, family, been to, time on duty…).
/// </summary>
public sealed record KerbalFile(string Name, KerbalHead? Head, IReadOnlyList<KeyValuePair<string, string>> Card, KerbalDuty? Duty,
    IReadOnlyList<KerbalTrip> Trips, IReadOnlyList<KerbalFlight> Flights, IReadOnlyList<KerbalControl> Controlled, IReadOnlyList<KerbalShift> Shifts,
    IReadOnlyList<PilotRoute> Routes, ControllerStanding? Controller);

/// <summary>A day of the calendar's week: weekday name, game time it starts, its date.</summary>
public sealed record WeekDay(string Name, double StartUt, string Date);

/// <summary>The calendar's week now (PlannerCrew.Week): the game time, a day's length, and the week's days in order.</summary>
public sealed record CalendarWeek(double NowUt, double DaySeconds, IReadOnlyList<WeekDay> Days)
{
    public double StartUt => Days.Count > 0 ? Days[0].StartUt : NowUt;
    public double EndUt => StartUt + Days.Count * DaySeconds;
}

/// <summary>
/// One block of a kerbal's week: on duty or off, from and to (game times). Today a kerbal is on duty full time or off duty
/// full time, so the week is one block each day; shift schedules will split the days (docs/KERBIN-RESOURCES.md).
/// </summary>
public sealed record DutyBlock(int Day, double FromUt, double ToUt, bool OnDuty, string Text);

/// <summary>Reads Kerbin Resources' roster, kerbal files and week (docs/KERBIN-RESOURCES.md "In the planner").</summary>
public static class CrewRoster
{
    /// <summary>The add-on's Roster lines (tab-separated, see PlannerCrew.Roster). Lines it can't read are skipped.</summary>
    public static IReadOnlyList<RosterKerbal> Parse(IEnumerable<string> lines)
    {
        var list = new List<RosterKerbal>();
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            if (f.Length < 16 || f[0].Length == 0) continue;
            list.Add(new RosterKerbal(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], Int(f[8]), f[9], f[10] == "veteran", Int(f[11]),
                f[12], f[13], f[14], Num(f[15])));
        }
        return Sorted(list);
    }

    /// <summary>
    /// The roster as the save has it: trait, status and where each kerbal sits (from the craft's parts). Kerbin Resources'
    /// fields (age, flights, duty) are left unknown.
    /// </summary>
    public static IReadOnlyList<RosterKerbal> FromSave(KspSave save, PartCatalog? catalog = null)
    {
        var seats = new Dictionary<string, (SavedVessel Vessel, SavedPart Part)>();
        foreach (var v in save.Vessels)
            foreach (var p in v.Parts)
                foreach (var k in p.Crew)
                    seats.TryAdd(k, (v, p));
        return Sorted(save.Roster.Select(k =>
        {
            var aboard = seats.TryGetValue(k.Name, out var seat);
            return new RosterKerbal(k.Name, k.Trait, k.Type, aboard && !(k.State is "Dead" or "Missing") ? "Assigned" : k.State,
                aboard ? seat.Vessel.Id : "", aboard ? seat.Vessel.Name : "", aboard ? seat.Part.PersistentId : "",
                aboard ? catalog?.Part(seat.Part.Name)?.Title ?? seat.Part.Name : "",
                null, "", k.Veteran, null, "", "", "", null);
        }).ToList());
    }

    /// <summary>A save kerbal's head (trait, stats) for when the add-on's file isn't known.</summary>
    public static KerbalHead HeadFromSave(SavedKerbal k) =>
        new(k.Trait, k.Gender, "", k.Veteran, double.IsFinite(k.Courage) ? k.Courage : 0.5, double.IsFinite(k.Stupidity) ? k.Stupidity : 0.5, k.Badass);

    /// <summary>Pilots, engineers and scientists in that order, then the rest, each by name.</summary>
    private static IReadOnlyList<RosterKerbal> Sorted(List<RosterKerbal> list) =>
        list.OrderBy(k => TraitOrder(k.Trait)).ThenBy(k => k.Name, StringComparer.OrdinalIgnoreCase).ToList();

    public static int TraitOrder(string trait) => trait switch
    {
        "Pilot" => 0,
        "Engineer" => 1,
        "Scientist" => 2,
        "Tourist" => 4,
        _ => 3,
    };

    /// <summary>The add-on's Kerbal lines (kind first, tab-separated, see PlannerCrew.Kerbal); null when there are none.</summary>
    public static KerbalFile? ParseFile(string name, IEnumerable<string> lines)
    {
        KerbalHead? head = null;
        KerbalDuty? duty = null;
        ControllerStanding? controller = null;
        var card = new List<KeyValuePair<string, string>>();
        var trips = new List<KerbalTrip>();
        var flights = new List<KerbalFlight>();
        var control = new List<KerbalControl>();
        var shifts = new List<KerbalShift>();
        var routes = new List<PilotRoute>();
        var any = false;
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            string F(int i) => i < f.Length ? f[i] : "";
            any = true;
            switch (f[0])
            {
                case "head":
                    head = new KerbalHead(F(1), F(2), F(3), F(4) == "veteran", Num(F(5)) ?? 0.5, Num(F(6)) ?? 0.5, F(7) == "badass");
                    break;
                case "card" when f.Length >= 3:
                    card.Add(new KeyValuePair<string, string>(f[1], f[2]));
                    break;
                case "duty" when f.Length >= 7:
                    duty = new KerbalDuty(f[1], f[2], f[3], f[4], f[5] == "docked", Num(f[6]) ?? 0);
                    break;
                case "trip" when f.Length >= 7:
                    trips.Add(new KerbalTrip(f[1], f[2], Int(f[3]) ?? 0, Int(f[4]) ?? 0, Num(f[5]) ?? 0, f[6]));
                    break;
                case "flight" when f.Length >= 10:
                    flights.Add(new KerbalFlight(Num(f[1]) ?? 0, Num(f[2]) ?? 0, f[3], f[4], f[5], f[6] == "autopilot", f[7], f[8], f[9]));
                    break;
                case "control" when f.Length >= 4:
                    control.Add(new KerbalControl(Num(f[1]) ?? 0, f[2], f[3]));
                    break;
                case "shift" when f.Length >= 8:
                    shifts.Add(new KerbalShift(Num(f[1]) ?? 0, Num(f[2]), f[3], f[4], f[5], f[6], f[7]));
                    break;
                case "route" when f.Length >= 9:
                    routes.Add(new PilotRoute(f[1], f[2], Int(f[3]) ?? 0, Int(f[4]) ?? 0, Int(f[5]) ?? 0, Int(f[6]) ?? 0, Num(f[7]) ?? 0, f[8] == "on"));
                    break;
                case "controller" when f.Length >= 6:
                    controller = new ControllerStanding(Int(f[1]) ?? 0, Int(f[2]) ?? 0, Int(f[3]) ?? 0, Int(f[4]) ?? 0, f[5] == "on");
                    break;
            }
        }
        if (!any) return null;
        return new KerbalFile(name, head, card, duty, trips.OrderByDescending(t => t.Times).ToList(), flights, control, shifts,
            routes.OrderByDescending(r => r.Flights).ThenBy(r => r.From).ToList(), controller);
    }

    /// <summary>The add-on's Week lines (PlannerCrew.Week); null when they can't be read.</summary>
    public static CalendarWeek? ParseWeek(IEnumerable<string> lines)
    {
        double? now = null, day = null;
        var days = new List<WeekDay>();
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            if (f[0] == "now" && f.Length >= 3) (now, day) = (Num(f[1]), Num(f[2]));
            else if (f[0] == "day" && f.Length >= 4 && Num(f[2]) is { } start) days.Add(new WeekDay(f[1], start, f[3]));
        }
        return now is { } n && day is > 0 && days.Count > 0 ? new CalendarWeek(n, day.Value, days) : null;
    }

    /// <summary>
    /// A kerbal's week as duty blocks. Without shift schedules a kerbal is on duty full time or off duty full time: every
    /// day is one block, on duty while they're on duty now (from when the shift started, if that's this week).
    /// </summary>
    public static IReadOnlyList<DutyBlock> FullTimeWeek(CalendarWeek week, KerbalDuty? duty)
    {
        var blocks = new List<DutyBlock>();
        for (var i = 0; i < week.Days.Count; i++)
        {
            var from = week.Days[i].StartUt;
            var to = from + week.DaySeconds;
            if (duty is null)
            {
                blocks.Add(new DutyBlock(i, from, to, false, "Off duty"));
                continue;
            }
            // Before the shift started this week: off; the rest of the day and the days after: on.
            if (duty.SinceUt >= to)
            {
                blocks.Add(new DutyBlock(i, from, to, false, "Off duty"));
                continue;
            }
            if (duty.SinceUt > from) blocks.Add(new DutyBlock(i, from, duty.SinceUt, false, "Off duty"));
            blocks.Add(new DutyBlock(i, Math.Max(from, duty.SinceUt), to, true, duty.Job));
        }
        return blocks;
    }

    private static int? Int(string s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;

    private static double? Num(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;
}
