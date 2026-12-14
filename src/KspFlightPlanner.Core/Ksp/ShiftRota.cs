using System.Globalization;

namespace KspFlightPlanner.Core.Ksp;

/// <summary>A month of the agency calendar.</summary>
public sealed record CalendarMonth(string Name, int Days);

/// <summary>A date on the agency calendar: <paramref name="Month"/> is 1-based, 0 when the calendar doesn't fit the game's year.</summary>
public sealed record AgencyDate(long Year, int Month, int Day, string MonthName, string Weekday);

/// <summary>A page of the schedule: a month, or 30 days of the year when the calendar doesn't fit the game's year.</summary>
public sealed record CalendarPage(long FirstDay, int Days, string Title, long Year, int Month);

/// <summary>
/// The agency calendar (Kerbin Resources, docs/KERBIN-RESOURCES.md "The calendar"): game time 0 is the founding day, by
/// default Akant, 3 Diznam 2263, and days are counted from there. Months and weekdays come from KerbinResources.cfg.
/// </summary>
public sealed record KerbinCalendar(double DaySeconds, int YearDays, long FoundingDay, int FoundingWeekday, bool Fits,
    IReadOnlyList<CalendarMonth> Months, IReadOnlyList<string> Weekdays)
{
    private static readonly CalendarMonth[] StockMonths =
    [
        new("Unnam", 35), new("Dosnam", 36), new("Trenam", 35), new("Cuatnam", 36), new("Cinqnam", 35), new("Seinam", 36),
        new("Sietnam", 35), new("Ocnam", 36), new("Nuevnam", 35), new("Diznam", 36), new("Oncnam", 35), new("Docenam", 36),
    ];

    /// <summary>The add-on's defaults: KerbinResources.cfg as shipped, founded 3 Diznam 2263 on an Akant.</summary>
    public static readonly KerbinCalendar Default = new(21600, 426, 2263L * 426 + StockMonths.Take(9).Sum(m => m.Days) + 2, 0, true,
        StockMonths, ["Akant", "Brant", "Casant", "Dovant", "Esant", "Flant"]);

    /// <summary>The Kerbin day a game time falls on, counted from game time 0.</summary>
    public long DayOf(double ut) => (long)Math.Floor(ut / DaySeconds);

    public double StartOf(long day) => day * DaySeconds;

    public AgencyDate Date(long day)
    {
        var n = FoundingDay + day;
        var year = FloorDiv(n, YearDays);
        var dayOfYear = (int)(n - year * YearDays);
        var weekday = Weekdays.Count > 0 ? Weekdays[(int)Mod(FoundingWeekday + day, Weekdays.Count)] : "";
        if (!Fits || Months.Count == 0) return new AgencyDate(year, 0, dayOfYear + 1, "", weekday);
        var m = 0;
        while (dayOfYear >= Months[m].Days) dayOfYear -= Months[m++].Days;
        return new AgencyDate(year, m + 1, dayOfYear + 1, Months[m].Name, weekday);
    }

    /// <summary>Days in a week: the calendar's weekdays, or 7 without any.</summary>
    public int WeekLength => Weekdays.Count > 0 ? Weekdays.Count : 7;

    /// <summary>The first day of the week a day is in (the first weekday, Akant by default).</summary>
    public long WeekStart(long day) => day - Mod(FoundingWeekday + day, WeekLength);

    /// <summary>"3 Diznam 2263", or "Year 2263, day 45".</summary>
    public string Print(long day)
    {
        var d = Date(day);
        return d.Month > 0 ? $"{d.Day} {d.MonthName} {d.Year}" : $"Year {d.Year}, day {d.Day}";
    }

    /// <summary>"Akant, 3 Diznam 2263".</summary>
    public string PrintLong(long day) => Date(day) is { Weekday.Length: > 0 } d ? $"{d.Weekday}, {Print(day)}" : Print(day);

    /// <summary>"3 Diznam" (or "day 45"): short, within a page.</summary>
    public string PrintShort(long day) => Date(day) is { Month: > 0 } d ? $"{d.Day} {d.MonthName}" : $"day {Date(day).Day}";

    /// <summary>The page (month) a day is on.</summary>
    public CalendarPage PageOf(long day)
    {
        var d = Date(day);
        if (d.Month > 0) return new CalendarPage(day - (d.Day - 1), Months[d.Month - 1].Days, $"{d.MonthName} {d.Year}", d.Year, d.Month);
        var chunk = (d.Day - 1) / 30;
        var first = day - (d.Day - 1) + chunk * 30;
        var days = Math.Min(30, YearDays - chunk * 30);
        return new CalendarPage(first, days, $"Year {d.Year}, days {chunk * 30 + 1}–{chunk * 30 + days}", d.Year, 0);
    }

    public CalendarPage NextPage(CalendarPage page) => PageOf(page.FirstDay + page.Days);

    public CalendarPage PreviousPage(CalendarPage page) => PageOf(page.FirstDay - 1);

    /// <summary>The add-on's CalendarInfo lines; <see cref="Default"/> when they can't be read.</summary>
    public static KerbinCalendar Parse(IEnumerable<string> lines)
    {
        KerbinCalendar? c = null;
        var months = new List<CalendarMonth>();
        var weekdays = new List<string>();
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            if (f[0] == "calendar" && f.Length >= 6 && double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var day) && day > 0 &&
                int.TryParse(f[2], CultureInfo.InvariantCulture, out var yearDays) && yearDays > 0 &&
                long.TryParse(f[3], CultureInfo.InvariantCulture, out var founding) && int.TryParse(f[4], CultureInfo.InvariantCulture, out var weekday))
                c = new KerbinCalendar(day, yearDays, founding, weekday, f[5] == "1", [], []);
            else if (f[0] == "month" && f.Length >= 3 && int.TryParse(f[2], CultureInfo.InvariantCulture, out var days)) months.Add(new CalendarMonth(f[1], days));
            else if (f[0] == "weekday" && f.Length >= 2) weekdays.Add(f[1]);
        }
        return c is null ? Default : c with { Months = months, Weekdays = weekdays, Fits = c.Fits && months.Sum(m => m.Days) == c.YearDays };
    }

    private static long FloorDiv(long a, long b) => a >= 0 ? a / b : -((-a + b - 1) / b);
    private static long Mod(long a, long b) => ((a % b) + b) % b;
}

/// <summary>
/// The duty settings (Kerbin Resources, in KSP's difficulty settings): a kerbal's own day of waking and sleeping, hours
/// awake in it, a shift's length, the game's day, and the rest rule. By default a kerbal day is 12 h (8 awake, 4 asleep), a
/// shift 6 h, and a kerbal's week is 5 kerbal days worked, then 2 kerbal days off: a five-day working week on the kerbal's
/// own clock (14 Kerbin days). Times on a schedule are hours from game time 0.
/// </summary>
public sealed record RotaSettings(double CycleHours, double AwakeHours, double ShiftHours, double DaySeconds, int WorkKerbalDays = 5, int RestKerbalDays = 2)
{
    public static readonly RotaSettings Default = new(12, 8, 6, 21600);

    /// <summary>Hours in a Kerbin day: 6.</summary>
    public double DayHours => DaySeconds / 3600;

    /// <summary>Kerbin days in a kerbal day: 2 by default.</summary>
    public int DaysPerKerbalDay => Math.Max(1, (int)Math.Round(CycleHours / DayHours));

    /// <summary>The kerbal day a time (hours from game time 0) is in.</summary>
    public long KerbalDayOf(double hour) => (long)Math.Floor(hour / CycleHours + 1e-9);

    /// <summary>"Kerbal day 12 h (8 awake, 4 asleep) · shifts of 6 h · a kerbal's week: 5 kerbal days on, 2 off".</summary>
    public string Summary =>
        $"Kerbal day {CycleHours:0} h ({AwakeHours:0} awake, {Math.Max(0, CycleHours - AwakeHours):0} asleep) · shifts of {ShiftHours:0} h" +
        (WorkKerbalDays > 0 ? $" · a kerbal's week: {WorkKerbalDays} kerbal days on, {RestKerbalDays} off" : "");
}

/// <summary>
/// One shift of a post's schedule: on Kerbin day <paramref name="Day"/> (from game time 0), from <paramref name="StartHour"/>
/// hours into it, a kerbal works a job there for one shift. A shift can run on into the next day.
/// </summary>
public sealed record RotaSlot(string PostId, string PostName, string Job, long Day, string Kerbal, double StartHour = 0)
{
    /// <summary>When it starts and ends, in hours from game time 0.</summary>
    public double Start(RotaSettings s) => Day * s.DayHours + StartHour;
    public double End(RotaSettings s) => Start(s) + s.ShiftHours;

    public bool Covers(double hour, RotaSettings s) => Start(s) <= hour + 1e-9 && hour < End(s) - 1e-9;

    public bool Overlaps(double from, double to, RotaSettings s) => Start(s) < to - 1e-9 && End(s) > from + 1e-9;
}

/// <summary>Every post's schedule and the settings, as the add-on keeps them (PlannerCrew.Rotas).</summary>
public sealed record ShiftRotas(RotaSettings Settings, IReadOnlyList<RotaSlot> Slots)
{
    public static readonly ShiftRotas Empty = new(RotaSettings.Default, []);

    public IEnumerable<RotaSlot> Of(string postId, string postName) => Slots.Where(s => ShiftRotaPlanner.IsPost(s, postId, postName));

    public IEnumerable<RotaSlot> OfKerbal(string kerbal) => Slots.Where(s => s.Kerbal == kerbal);
}

/// <summary>
/// How a post wants a job worked: how many on duty at once, and whether their shifts start at different times so someone
/// stays on through each hand-over (staggered: with 2 on and 6 h shifts, one starts at 0:00 and one at 3:00).
/// </summary>
public sealed record Staffing(int OnDuty = 1, bool Stagger = false)
{
    public static readonly Staffing Default = new();
}

/// <summary>What kind of place a post is.</summary>
public enum PostKind { Ksc, Station, Base }

/// <summary>
/// A job worked at a post: its title, the trait it needs, a one-letter mark for the calendar, and whether the game has a
/// rule for it yet (a base's traffic controller is planned only).
/// </summary>
public sealed record PostJob(string Title, string Trait, bool IsRule, string Hint, string Mark);

/// <summary>
/// A post kerbals can be on duty at: KSC (Kerbin's SOI), a station or a base. <paramref name="PostId"/> is its craft's
/// persistent id ("0" at KSC), <paramref name="VesselId"/> its save id, <paramref name="Body"/> the SOI it's in.
/// </summary>
public sealed record CrewPost(string PostId, string VesselId, string Name, PostKind Kind, string Body, IReadOnlyList<PostJob> Jobs,
    IReadOnlyList<RosterKerbal> Crew, int Seats, PostSeats? SeatsByKind = null)
{
    public string KindText => Kind switch { PostKind.Ksc => "Space centre", PostKind.Base => "Base", _ => "Station" };
}

/// <summary>Where a kerbal sits: in a command part (traffic control), a lab (science and survey), or anywhere else (resting).</summary>
public enum SeatKind { Command, Lab, Rest }

/// <summary>
/// A post's seats by kind, in its own parts (not a docked ship's): command seats, lab seats, and the rest (a Hitchhiker,
/// crew cabins), where kerbals off duty sit. Null on a post means no limit (KSC).
/// </summary>
public sealed record PostSeats(int Command, int Lab, int Rest)
{
    public int Of(SeatKind kind) => kind switch { SeatKind.Command => Command, SeatKind.Lab => Lab, _ => Rest };

    /// <summary>A post's seats from its parts: a lab's seats are lab seats, a command part's command seats, the rest rest.</summary>
    public static PostSeats From(IEnumerable<(CrewPart Part, SeatPlace Place)> seats)
    {
        var own = seats.Where(s => s.Place != SeatPlace.DockedShip).Select(s => s.Part).ToList();
        return new PostSeats(own.Where(p => p.Command && !p.Lab).Sum(p => p.Seats), own.Where(p => p.Lab).Sum(p => p.Seats),
            own.Where(p => !p.Command && !p.Lab).Sum(p => p.Seats));
    }

    public string Summary => $"{Command} command, {Lab} lab, {Rest} rest";
}

/// <summary>Something wrong (or worth knowing) about a schedule.</summary>
public sealed record RotaIssue(bool IsWarning, string Text);

/// <summary>
/// Posts by SOI and duty schedules (docs/KERBIN-RESOURCES.md "The manager's window"): which jobs each post has, who's there,
/// the checks on a schedule, filling one, and the cover hour by hour.
/// </summary>
public static class ShiftRotaPlanner
{
    public static readonly PostJob TrafficController = new(SeatJobs.TrafficController.Title, SeatJobs.Pilot, true,
        "Uploads probe burns in this SOI, clears departures and dockings. More on duty, more craft handled", "T");
    public static readonly PostJob BaseController = new("Base Traffic Controller", SeatJobs.Pilot, false,
        "Launches and departures round the base. Planning only: the game has no rule for it yet", "B");
    public static readonly PostJob ScienceOfficer = new(SeatJobs.ScienceOfficer.Title, SeatJobs.Scientist, true,
        "Works linked probes' experiments and the lab. More on duty together, faster science", "S");
    public static readonly PostJob SurveyEngineer = new(SeatJobs.SurveyEngineer.Title, SeatJobs.Engineer, true,
        "Maps the ore of the body below (needs a scanner aboard or on a linked probe)", "E");

    /// <summary>
    /// The jobs a post has: KSC's traffic controller; at a station, a traffic controller with a command seat in its own
    /// parts, and the lab jobs with a lab there (not in a docked ship); at a base, a base controller (planning only) with a
    /// command seat, and the lab jobs with a lab.
    /// </summary>
    public static IReadOnlyList<PostJob> JobsAt(PostKind kind, IEnumerable<(CrewPart Part, SeatPlace Place)> seats)
    {
        if (kind == PostKind.Ksc) return [TrafficController];
        var own = seats.Where(s => s.Place != SeatPlace.DockedShip).Select(s => s.Part).ToList();
        var jobs = new List<PostJob>();
        if (own.Any(p => p.Command)) jobs.Add(kind == PostKind.Base ? BaseController : TrafficController);
        if (own.Any(p => p.Lab))
        {
            jobs.Add(ScienceOfficer);
            jobs.Add(SurveyEngineer);
        }
        return jobs;
    }

    /// <summary>The seat a job is worked from: traffic control from a command seat, science and survey from a lab seat.</summary>
    public static SeatKind SeatOf(PostJob job) => job == ScienceOfficer || job == SurveyEngineer ? SeatKind.Lab : SeatKind.Command;

    /// <summary>The seats a post has for a job's kind (int.MaxValue with no limit, as at KSC).</summary>
    public static int SeatsFor(CrewPost post, PostJob job) => post.SeatsByKind?.Of(SeatOf(job)) ?? int.MaxValue;

    /// <summary>How many sit in seats of a kind at an hour: the shifts covering it of the jobs worked from it.</summary>
    public static int SeatedAt(IEnumerable<RotaSlot> slots, SeatKind kind, double hour, RotaSettings s) =>
        slots.Count(x => Job(x.Job) is { } j && SeatOf(j) == kind && x.Covers(hour, s));

    /// <summary>
    /// How many of the post's crew aboard now are off duty at an hour: not on a shift then, here or anywhere (they need a
    /// rest seat, planning only).
    /// </summary>
    public static int OffDutyAt(CrewPost post, ShiftRotas all, double hour)
    {
        var here = post.Crew.Where(k => !k.IsGone && k.Type == "Crew").Select(k => k.Name).ToHashSet();
        var on = all.Slots.Where(x => here.Contains(x.Kerbal) && x.Covers(hour, all.Settings)).Select(x => x.Kerbal).Distinct().Count();
        return here.Count - on;
    }

    /// <summary>The job with this title, for its mark and trait (null for a title the planner doesn't know).</summary>
    public static PostJob? Job(string title) =>
        new[] { TrafficController, BaseController, ScienceOfficer, SurveyEngineer }.FirstOrDefault(j => j.Title == title);

    public static bool IsPost(RotaSlot s, string postId, string postName) =>
        postId != "0" && postId.Length > 0 ? s.PostId == postId : s.PostId == "0" && s.PostName == postName;

    /// <summary>The add-on's Rotas lines; <see cref="ShiftRotas.Empty"/> when there are none.</summary>
    public static ShiftRotas Parse(IEnumerable<string> lines)
    {
        var settings = RotaSettings.Default;
        var slots = new List<RotaSlot>();
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            if (f[0] == "settings" && f.Length >= 5 && Num(f[1]) is { } cycle && Num(f[2]) is { } awake && Num(f[3]) is { } shift && Num(f[4]) is { } day)
                settings = new RotaSettings(cycle, awake, shift, day,
                    f.Length >= 7 && int.TryParse(f[5], CultureInfo.InvariantCulture, out var work) ? work : 5,
                    f.Length >= 7 && int.TryParse(f[6], CultureInfo.InvariantCulture, out var off) ? Math.Max(1, off) : 2);
            else if (f[0] == "slot" && f.Length >= 6 && long.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var d))
                slots.Add(new RotaSlot(f[1], f[2], f[3], d, f[5], f.Length >= 7 && Num(f[6]) is { } h ? h : 0));
        }
        return new ShiftRotas(settings, slots.Distinct().ToList());
    }

    /// <summary>A post's schedule as SetRota lines: "job", day, kerbal, start hour.</summary>
    public static IReadOnlyList<string> ToLines(IEnumerable<RotaSlot> slots) =>
        slots.Select(s => string.Join('\t', s.Job, s.Day.ToString(CultureInfo.InvariantCulture), s.Kerbal,
            s.StartHour.ToString("R", CultureInfo.InvariantCulture))).ToList();

    /// <summary>A shift starting at an hour from game time 0, as a slot (day and hour into it).</summary>
    public static RotaSlot SlotAt(CrewPost post, string job, string kerbal, double hour, RotaSettings s)
    {
        var day = (long)Math.Floor(hour / s.DayHours + 1e-9);
        return new RotaSlot(post.PostId, post.Name, job, day, kerbal, Math.Round(hour - day * s.DayHours, 6));
    }

    /// <summary>
    /// Whether a kerbal can take a shift starting at <paramref name="start"/> (hours from game time 0), given the starts of
    /// the shifts they already work (<paramref name="starts"/>, every post): not on another shift then, inside their hours
    /// awake over any kerbal day, and not past their week's kerbal days worked. Null when they can, else why not.
    /// </summary>
    public static string? WhyNot(IReadOnlyCollection<double> starts, double start, RotaSettings settings)
    {
        var shift = settings.ShiftHours;
        if (starts.Any(t => Math.Abs(t - start) < shift - 1e-9)) return "already on a shift then";
        // The most hours on duty in any span of a kerbal day starts at a shift's start.
        var all = starts.Append(start).ToList();
        foreach (var t in all.Where(t => t >= start - settings.CycleHours - 1e-9 && t < start + shift))
        {
            var hours = all.Sum(x => Math.Max(0, Math.Min(x + shift, t + settings.CycleHours) - Math.Max(x, t)));
            if (hours > settings.AwakeHours + 1e-9) return $"no sleep: {hours:0.#} h on duty in a {settings.CycleHours:0} h kerbal day, awake only {settings.AwakeHours:0}";
        }
        if (settings.WorkKerbalDays > 0 && StreakBefore(starts, start, settings) >= settings.WorkKerbalDays)
            return $"due {settings.RestKerbalDays} kerbal days off after {settings.WorkKerbalDays} worked";
        return null;
    }

    /// <summary>
    /// Kerbal days worked before the one <paramref name="start"/> is in, since the last break: a run of the rest rule's kerbal
    /// days with no shift. A kerbal day counts as worked when a shift starts in it.
    /// </summary>
    public static int StreakBefore(IEnumerable<double> starts, double start, RotaSettings settings)
    {
        var kd = settings.KerbalDayOf(start);
        var count = 0;
        var next = kd;
        foreach (var k in starts.Select(settings.KerbalDayOf).Where(k => k < kd).Distinct().OrderByDescending(k => k))
        {
            if (next - k - 1 >= settings.RestKerbalDays) break;
            count++;
            next = k;
        }
        return count;
    }

    /// <summary>How many work a job at an hour (from game time 0): the shifts covering it.</summary>
    public static int CountAt(IEnumerable<RotaSlot> slots, string job, double hour, RotaSettings s) =>
        slots.Count(x => x.Job == job && x.Covers(hour, s));

    /// <summary>
    /// The checks on one post's schedule from <paramref name="fromDay"/> to before <paramref name="toDay"/> (the days shown,
    /// from today on), given every post's (<paramref name="all"/>, with this post's edits in it), the roster and how the post
    /// wants each job staffed:
    /// <list type="bullet">
    /// <item>hours of a job with nobody on, or fewer on than wanted (for jobs worked at all in the range);</item>
    /// <item>a kerbal who isn't at the post (aboard it, or at KSC for KSC), or is dead or missing;</item>
    /// <item>a kerbal without the trait the job needs;</item>
    /// <item>a kerbal on two shifts at once, here or at another post;</item>
    /// <item>a kerbal on duty longer than they're awake in a kerbal day;</item>
    /// <item>a kerbal working past their week's kerbal days;</item>
    /// <item>more on duty than the post's command or lab seats at once (Science Officers and Survey Engineers share the lab);</item>
    /// <item>more off duty than its rest seats (planning only).</item>
    /// </list>
    /// </summary>
    public static IReadOnlyList<RotaIssue> Check(CrewPost post, ShiftRotas all, IReadOnlyList<RosterKerbal> roster, KerbinCalendar calendar,
        long fromDay, long toDay, Func<PostJob, Staffing>? staffing = null)
    {
        var s = all.Settings;
        var issues = new List<RotaIssue>();
        double from = fromDay * s.DayHours, to = toDay * s.DayHours;
        var slots = all.Of(post.PostId, post.Name).Where(x => x.Overlaps(from, to, s)).ToList();
        var byName = roster.GroupBy(k => k.Name).ToDictionary(g => g.Key, g => g.First());

        foreach (var job in post.Jobs)
        {
            if (!slots.Any(x => x.Job == job.Title)) continue;
            var want = Math.Max(1, (staffing?.Invoke(job) ?? Staffing.Default).OnDuty);
            var none = new List<long>();
            var short_ = new List<long>();
            for (var d = fromDay; d < toDay; d++)
            {
                var least = int.MaxValue;
                for (var h = 0; h < (int)Math.Ceiling(s.DayHours); h++)
                    least = Math.Min(least, CountAt(slots, job.Title, d * s.DayHours + h + 0.5, s));
                if (least == 0) none.Add(d);
                else if (least < want) short_.Add(d);
            }
            if (none.Count > 0)
                issues.Add(new RotaIssue(false, $"{job.Title}: hours with nobody on, {Runs(none, calendar)}" +
                                                (job == TrafficController ? $" (another post in {post.Body}'s SOI can cover)." : ".")));
            if (short_.Count > 0)
                issues.Add(new RotaIssue(false, $"{job.Title}: fewer than {want} on for some hours, {Runs(short_, calendar)}."));
        }
        if (post.SeatsByKind is { } seats && slots.Count > 0)
        {
            foreach (var kind in new[] { SeatKind.Command, SeatKind.Lab })
            {
                if (!post.Jobs.Any(j => SeatOf(j) == kind)) continue;
                var over = new List<long>();
                var most = 0;
                for (var d = fromDay; d < toDay; d++)
                    for (var h = 0; h < (int)Math.Ceiling(s.DayHours); h++)
                    {
                        var n = SeatedAt(slots, kind, d * s.DayHours + h + 0.5, s);
                        if (n <= seats.Of(kind)) continue;
                        most = Math.Max(most, n);
                        if (over.LastOrDefault(-1) != d) over.Add(d);
                    }
                if (over.Count > 0)
                    issues.Add(new RotaIssue(true, kind == SeatKind.Lab
                        ? $"Up to {most} on duty in the lab at once, with {seats.Lab} lab seats, on {Runs(over, calendar)}: Science Officers and Survey Engineers share them."
                        : $"Up to {most} traffic controllers on at once, with {seats.Command} command seats, on {Runs(over, calendar)}."));
            }
            var crowded = new List<long>();
            var mostOff = 0;
            for (var d = fromDay; d < toDay; d++)
                for (var h = 0; h < (int)Math.Ceiling(s.DayHours); h++)
                {
                    var off = OffDutyAt(post, all, d * s.DayHours + h + 0.5);
                    if (off <= seats.Rest) continue;
                    mostOff = Math.Max(mostOff, off);
                    if (crowded.LastOrDefault(-1) != d) crowded.Add(d);
                }
            if (crowded.Count > 0)
                issues.Add(new RotaIssue(false, $"Up to {mostOff} off duty at once, with {Count(seats.Rest, "rest seat")}, on {Runs(crowded, calendar)} " +
                                                "(resting out of the lab and command seats, planning only)."));
        }
        foreach (var name in slots.Select(x => x.Kerbal).Distinct())
        {
            if (!byName.TryGetValue(name, out var k))
            {
                issues.Add(new RotaIssue(true, $"{name} isn't on the roster."));
                continue;
            }
            if (k.IsGone) issues.Add(new RotaIssue(true, $"{k.Name} is {k.Status.ToLowerInvariant()}."));
            else if (!IsAt(k, post)) issues.Add(new RotaIssue(true, $"{k.Name} isn't at {post.Name} now: {(k.IsAboard ? $"aboard {k.VesselName}" : "at KSC")}."));
            foreach (var job in slots.Where(x => x.Kerbal == name).Select(x => Job(x.Job)).OfType<PostJob>().Distinct())
                if (k.Trait != job.Trait) issues.Add(new RotaIssue(true, $"{k.Name} is {A(k.Trait)}: {job.Title} needs {A(job.Trait)}."));

            var mine = all.OfKerbal(name).ToList();
            var starts = mine.Select(x => x.Start(s)).ToList();
            var twice = new List<long>();
            var awake = new List<long>();
            var rest = new List<long>();
            foreach (var x in mine.Where(x => x.Overlaps(from, to, s)).OrderBy(x => x.Start(s)))
            {
                var t = x.Start(s);
                var before = starts.Where(o => o < t - 1e-9).ToList();
                if (starts.Count(o => Math.Abs(o - t) < s.ShiftHours - 1e-9) > 1) twice.Add(x.Day);
                else if (WhyNot(before, t, s with { WorkKerbalDays = 0 }) is not null) awake.Add(x.Day);
                if (s.WorkKerbalDays > 0 && StreakBefore(before, t, s) >= s.WorkKerbalDays) rest.Add(x.Day);
            }
            if (twice.Count > 0) issues.Add(new RotaIssue(true, $"{name} is on two shifts at once on {Runs(twice, calendar)}."));
            if (awake.Count > 0)
                issues.Add(new RotaIssue(true, $"{name} gets no sleep on {Runs(awake, calendar)}: more than {s.AwakeHours:0} h on duty in a {s.CycleHours:0} h kerbal day."));
            if (rest.Count > 0)
                issues.Add(new RotaIssue(true, $"{name} works a {Ordinal(s.WorkKerbalDays + 1)} kerbal day without {s.RestKerbalDays} kerbal days off on {Runs(rest, calendar)} (rest rule, planning only)."));
        }
        return issues;
    }

    /// <summary>
    /// Where a job's shifts start each day for a staffing: one place per kerbal wanted on duty, all at the day's start, or,
    /// staggered, spread through the shift (2 on with 6 h shifts: 0:00 and 3:00), in hours into the day.
    /// </summary>
    public static IReadOnlyList<double> Positions(Staffing staffing, RotaSettings s)
    {
        var n = Math.Max(1, staffing.OnDuty);
        return Enumerable.Range(0, n).Select(p => staffing.Stagger ? Math.Round(p * s.ShiftHours / n) : 0).ToList();
    }

    /// <summary>
    /// Fills a post's empty shifts from <paramref name="fromDay"/> to before <paramref name="toDay"/>: for each day, job and
    /// place the staffing wants (see <see cref="Positions"/>), with nobody starting there, the kerbal at the post with the
    /// job's trait who can take it (awake, within their week, not on another shift then) and has the fewest shifts in the range.
    /// Returns the post's new schedule with the shifts added.
    /// </summary>
    public static IReadOnlyList<RotaSlot> Fill(CrewPost post, ShiftRotas all, long fromDay, long toDay, Func<PostJob, Staffing>? staffing = null)
    {
        var s = all.Settings;
        var mine = all.Slots.Where(x => IsPost(x, post.PostId, post.Name)).ToList();
        var starts = all.Slots.GroupBy(x => x.Kerbal).ToDictionary(g => g.Key, g => g.Select(x => x.Start(s)).ToList());
        double from = fromDay * s.DayHours, to = toDay * s.DayHours;
        for (var d = fromDay; d < toDay; d++)
            foreach (var job in post.Jobs)
            {
                var places = Positions(staffing?.Invoke(job) ?? Staffing.Default, s);
                // Two places at one time want two kerbals there.
                foreach (var group in places.GroupBy(p => p))
                {
                    var at = d * s.DayHours + group.Key;
                    var need = group.Count() - mine.Count(x => x.Job == job.Title && Math.Abs(x.Start(s) - at) < 1e-6);
                    for (var i = 0; i < need; i++)
                    {
                        var pick = post.Crew.Where(k => !k.IsGone && k.Trait == job.Trait)
                            .Select(k => (k.Name, Starts: starts.GetValueOrDefault(k.Name) ?? []))
                            .Where(k => WhyNot(k.Starts, at, s) is null)
                            .OrderBy(k => k.Starts.Count(t => t >= from && t < to)).ThenBy(k => k.Name)
                            .Select(k => k.Name).FirstOrDefault();
                        if (pick is null || !Fits(post, mine, job, at, s)) break;
                        mine.Add(SlotAt(post, job.Title, pick, at, s));
                        if (!starts.TryGetValue(pick, out var list)) starts[pick] = list = [];
                        list.Add(at);
                    }
                }
            }
        return mine;
    }

    /// <summary>Whether one more shift of a job from <paramref name="at"/> keeps within the post's seats for it every hour.</summary>
    private static bool Fits(CrewPost post, IReadOnlyList<RotaSlot> slots, PostJob job, double at, RotaSettings s)
    {
        var seats = SeatsFor(post, job);
        if (seats == int.MaxValue) return true;
        for (var h = at; h < at + s.ShiftHours - 1e-9; h += 1)
            if (SeatedAt(slots, SeatOf(job), h + 0.5, s) + 1 > seats) return false;
        return true;
    }

    /// <summary>Who's on a job at some time in a day, across an SOI's posts.</summary>
    public static IReadOnlyList<RotaSlot> Cover(IEnumerable<CrewPost> soiPosts, ShiftRotas rotas, string job, long day)
    {
        var s = rotas.Settings;
        return soiPosts.SelectMany(p => rotas.Of(p.PostId, p.Name))
            .Where(x => x.Job == job && x.Overlaps(day * s.DayHours, (day + 1) * s.DayHours, s)).ToList();
    }

    /// <summary>The kerbal is at the post: aboard its craft, or at KSC (not aboard anything) for KSC.</summary>
    public static bool IsAt(RosterKerbal k, CrewPost post) =>
        !k.IsGone && (post.Kind == PostKind.Ksc ? !k.IsAboard : k.VesselId == post.VesselId);

    /// <summary>
    /// A kerbal's week as duty blocks from their schedule: on duty through each shift (job at post), cut at day boundaries,
    /// off between. Empty when they aren't on any schedule.
    /// </summary>
    public static IReadOnlyList<DutyBlock> Week(CalendarWeek week, ShiftRotas rotas, string kerbal)
    {
        var mine = rotas.OfKerbal(kerbal).ToList();
        if (mine.Count == 0) return [];
        var s = rotas.Settings;
        var blocks = new List<DutyBlock>();
        for (var i = 0; i < week.Days.Count; i++)
        {
            var from = week.Days[i].StartUt;
            var to = from + week.DaySeconds;
            var t = from;
            foreach (var x in mine.Where(x => x.Overlaps(from / 3600, to / 3600, s)).OrderBy(x => x.Start(s)))
            {
                var a = Math.Max(from, x.Start(s) * 3600);
                var b = Math.Min(to, x.End(s) * 3600);
                if (a > t + 0.5) blocks.Add(new DutyBlock(i, t, a, false, "Off duty"));
                if (b > Math.Max(t, a)) blocks.Add(new DutyBlock(i, Math.Max(t, a), b, true, $"{x.Job} · {x.PostName}"));
                t = Math.Max(t, b);
            }
            if (t < to - 0.5) blocks.Add(new DutyBlock(i, t, to, false, "Off duty"));
        }
        return blocks;
    }

    /// <summary>"3, 5, 7–9 Diznam": days as runs.</summary>
    public static string Runs(IReadOnlyList<long> days, KerbinCalendar calendar)
    {
        var sorted = days.Distinct().OrderBy(d => d).ToList();
        var parts = new List<string>();
        for (var i = 0; i < sorted.Count;)
        {
            var j = i;
            while (j + 1 < sorted.Count && sorted[j + 1] == sorted[j] + 1) j++;
            var (a, b) = (calendar.Date(sorted[i]), calendar.Date(sorted[j]));
            parts.Add(j == i ? calendar.PrintShort(sorted[i])
                : a.Month > 0 && a.Month == b.Month ? $"{a.Day}–{b.Day} {a.MonthName}"
                : $"{calendar.PrintShort(sorted[i])}–{calendar.PrintShort(sorted[j])}");
            i = j + 1;
        }
        const int most = 6;
        return parts.Count <= most ? string.Join(", ", parts) : string.Join(", ", parts.Take(most)) + $" and {parts.Count - most} more";
    }

    /// <summary>"6th", "1st".</summary>
    private static string Ordinal(int n) => n + (n % 100 is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    /// <summary>"an engineer", "a pilot".</summary>
    private static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    private static string A(string trait)
    {
        var t = trait.Length > 0 ? trait.ToLowerInvariant() : "kerbal";
        return ("aeiou".Contains(t[0]) ? "an " : "a ") + t;
    }

    private static double? Num(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;
}
