using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KRPC.Service.Attributes;

namespace KspFlightPlanner.KerbinResources
{
    /// <summary>
    /// The planner's Crew and Astronaut panes: the roster, one kerbal's file and the calendar's week (docs/KERBIN-RESOURCES.md
    /// "In the planner"). Everything the in-game Crew window shows, as lines the planner reads.
    /// </summary>
    public static partial class KerbinResourcesService
    {
        /// <summary>
        /// Every kerbal on the roster (crew and tourists, the dead and missing too; applicants left out), tab-separated:
        /// name, trait, type ("Crew", "Tourist"), status ("Available", "Assigned", "Dead", "Missing"), the craft they're
        /// aboard (save id, name, "" when not aboard one), the part they sit in (persistent id, title), age ("" with no
        /// record), call sign, founding member ("veteran" or ""), flights logged, then duty: job title ("" off duty), post,
        /// body, game time the shift started.
        /// </summary>
        [KRPCProcedure]
        public static IList<string> Roster()
        {
            var game = HighLogic.CurrentGame;
            var scenario = KerbinResourcesScenario.Instance;
            if (game?.CrewRoster == null) return new List<string>();
            var now = Planetarium.GetUniversalTime();
            var seats = Seats();
            var lines = new List<string>();
            foreach (var k in game.CrewRoster.Crew.Concat(game.CrewRoster.Tourist))
            {
                if (k == null) continue;
                seats.TryGetValue(k.name, out var seat);
                var rec = scenario?.Personnel.Of(k.name);
                var shift = scenario?.Duty.ShiftOf(k.name);
                lines.Add(string.Join(Tab, new[]
                {
                    k.name, k.trait ?? "", k.type.ToString(), k.rosterStatus.ToString(),
                    seat?.VesselId ?? "", seat?.VesselName ?? "", seat?.PartId ?? "", seat?.PartTitle ?? "",
                    rec != null ? Calendar.YearsBetween(rec.BirthUt, now).ToString(CultureInfo.InvariantCulture) : "",
                    rec?.CallSign ?? "", k.veteran ? "veteran" : "",
                    (scenario?.Log.FlightsOf(k.name).Count() ?? 0).ToString(CultureInfo.InvariantCulture),
                    shift?.JobTitle ?? "", shift?.PostName ?? "", shift?.Body ?? "", shift != null ? R(shift.StartUt) : "",
                }));
            }
            return lines;
        }

        /// <summary>
        /// One kerbal's file, everything the in-game Crew window's data card and lists show, one line each, tab-separated,
        /// kind first:
        /// <list type="bullet">
        /// <item>"head": trait, gender, call sign, founding member ("veteran"/""), courage and stupidity (0–1), "badass"/"".</item>
        /// <item>"card": label, value: a line of the data card (age, born, birthplace, hired, family, been to, time on duty,
        /// and other add-ons' rows), as the window words it.</item>
        /// <item>"duty": job title, post, body, the craft they sit in, "docked" or "", game time started: on duty now.</item>
        /// <item>"trip": from, to, times, times by hand, game time last arrived, its date.</item>
        /// <item>"flight": departed, arrived (game times), from, to, craft, "autopilot"/"hand", their trait then, the others
        /// aboard ("name (trait)" joined by ", "), arrival date.</item>
        /// <item>"control": game time, date, what happened (worded).</item>
        /// <item>"shift": started, ended ("" while on), date started, post, body, jobs ("A then B"), why it ended.</item>
        /// <item>Other add-ons' lines (Traffic Controller: "route", "controller").</item>
        /// </list>
        /// Empty when there's no such kerbal.
        /// </summary>
        [KRPCProcedure]
        public static IList<string> Kerbal(string name)
        {
            var lines = new List<string>();
            var game = HighLogic.CurrentGame;
            var scenario = KerbinResourcesScenario.Instance;
            ProtoCrewMember pcm;
            try { pcm = game?.CrewRoster?[name]; }
            catch (Exception) { pcm = null; }
            if (pcm == null) return lines;
            var now = Planetarium.GetUniversalTime();
            string L(params string[] f) => string.Join(Tab, f.Select(x => (x ?? "").Replace("\t", " ").Replace("\n", " ")).ToArray());
            var rec = scenario?.Personnel.Of(name);

            lines.Add(L("head", pcm.trait, pcm.gender.ToString(), rec?.CallSign ?? "", pcm.veteran ? "veteran" : "",
                pcm.courage.ToString("R", CultureInfo.InvariantCulture), pcm.stupidity.ToString("R", CultureInfo.InvariantCulture), pcm.isBadass ? "badass" : ""));

            if (rec != null)
            {
                var age = Calendar.YearsBetween(rec.BirthUt, now);
                var config = KerbinResourcesConfig.Current;
                var stage = config.LifeStage(age);
                var toRetire = config.RetirementAge - age;
                lines.Add(L("card", "Age", age + (stage.Length > 0 ? " · " + stage : "") +
                    (config.RetirementAge > 0 ? " · " + (toRetire > 0 ? "retires in " + toRetire + " year" + (toRetire == 1 ? "" : "s") : "past retirement age") : "")));
                lines.Add(L("card", "Born", Calendar.PrintLong(rec.BirthUt)));
                if (rec.Birthplace.Length > 0) lines.Add(L("card", "Birthplace", rec.Birthplace));
                lines.Add(L("card", "Hired", double.IsNaN(rec.HiredUt) ? "Not yet (applicant)" : Calendar.Print(rec.HiredUt) + " · " + Calendar.Between(rec.HiredUt, now) + " with the company"));
                var family = scenario.Personnel.FamilyOf(rec).ToList();
                if (family.Count > 0) lines.Add(L("card", "Family", string.Join(", ", family.Select(f => f.Name + CrewWindow.Relation(f.Name)).ToArray())));
            }
            var visited = CrewWindow.Visited(pcm);
            lines.Add(L("card", "Been to", visited.Length > 0 ? visited : "Nowhere yet"));

            if (scenario != null)
            {
                var duty = scenario.Duty;
                var shift = duty.ShiftOf(name);
                if (shift != null) lines.Add(L("duty", shift.JobTitle, shift.PostName, shift.AtKsc ? "" : shift.Body, shift.Seat, shift.InDockedShip ? "docked" : "", R(shift.StartUt)));
                var shifts = duty.ShiftsOf(name).ToList();
                if (shifts.Count > 0) lines.Add(L("card", "Time on duty", Span(duty.TimeOnDuty(name, now)) + " over " + shifts.Count + " shift" + (shifts.Count == 1 ? "" : "s")));
                var control = scenario.Control;
                int burns = control.BurnsOf(name), handOffs = control.HandOffsOf(name), clearances = control.ClearancesOf(name);
                if (burns + handOffs + clearances > 0)
                    lines.Add(L("card", "Controlled", burns + " burn" + (burns == 1 ? "" : "s") + " · " + handOffs + " hand-off" + (handOffs == 1 ? "" : "s") + " · " +
                                                      clearances + " clearance" + (clearances == 1 ? "" : "s") + " · " +
                                                      string.Join(", ", control.Of(name).Select(e => e.Body).Where(b => b.Length > 0).Distinct().ToArray())));
                foreach (var row in KerbinResourcesScenario.CardRows(name))
                    if (!KerbinResourcesScenario.CardRowsNotInFile.Contains(row.Key)) lines.Add(L("card", row.Key, row.Value));

                var flights = scenario.Log.FlightsOf(name).ToList();
                if (flights.Count > 0)
                    lines.Add(L("card", "Flights", flights.Count + " logged · " + Span(flights.Sum(f => Math.Max(0, f.ArrivedUt - f.DepartedUt))) + " flying · longest " +
                                                    Span(flights.Max(f => f.ArrivedUt - f.DepartedUt))));
                foreach (var trip in flights.GroupBy(f => (f.FromId != 0 ? f.FromId.ToString() : f.FromName) + "→" + (f.ToId != 0 ? f.ToId.ToString() : f.ToName)))
                {
                    var last = trip.OrderBy(f => f.ArrivedUt).Last();
                    lines.Add(L("trip", last.FromName, last.ToName, trip.Count().ToString(CultureInfo.InvariantCulture),
                        trip.Count(f => !f.Autopilot).ToString(CultureInfo.InvariantCulture), R(last.ArrivedUt), Calendar.Print(last.ArrivedUt)));
                }
                foreach (var f in flights.OrderByDescending(f => f.ArrivedUt))
                {
                    var me = f.Crew.FirstOrDefault(c => c.Name == name);
                    lines.Add(L("flight", R(f.DepartedUt), R(f.ArrivedUt), f.FromName, f.ToName, f.Vessel, f.Autopilot ? "autopilot" : "hand", me?.Trait ?? "",
                        string.Join(", ", f.Crew.Where(c => c.Name != name).Select(c => c.Name + (c.Trait.Length > 0 ? " (" + c.Trait + ")" : "")).ToArray()),
                        Calendar.Print(f.ArrivedUt)));
                }
                foreach (var e in control.Of(name).OrderByDescending(e => e.Ut).Take(50))
                    lines.Add(L("control", R(e.Ut), Calendar.Print(e.Ut), e.Kind == ControlEntry.Clearance
                        ? e.Vessel + (e.BurnKind == "docking" ? ": cleared to dock at " : ": cleared to leave ") + e.PostName
                        : e.Kind == ControlEntry.Burn
                        ? e.Vessel + ": " + (e.BurnKind.Length > 0 ? e.BurnKind : "burn") + " (priority " + e.Priority + ", " + Span(e.BurnSeconds) + ") from " + e.PostName
                        : e.Vessel + (e.Gave ? " handed to " : " taken from ") + e.Other + (e.OtherBody.Length > 0 ? " (" + e.OtherBody + ")" : "")));
                foreach (var s in shifts.OrderByDescending(s => s.StartUt).Take(50))
                    lines.Add(L("shift", R(s.StartUt), s.OnNow ? "" : R(s.EndUt), Calendar.Print(s.StartUt), s.PostName, s.AtKsc ? "" : s.Body,
                        string.Join(" then ", s.Jobs.Select(j => string.IsNullOrEmpty(j.Value) ? DutyShift.AwaitingOrders : j.Value).Distinct().ToArray()),
                        s.OnNow ? "" : s.EndReason));
            }
            lines.AddRange(KerbinResourcesScenario.FileLines(name));
            return lines;
        }

        /// <summary>
        /// The calendar's week now: the first line "now", game time now, the day's length in seconds; then one line per
        /// day of this week, from its first weekday: "day", weekday name, game time the day starts, its date. Earth-time
        /// saves and calendars without weekdays get a plain 7-day week named by date.
        /// </summary>
        [KRPCProcedure]
        public static IList<string> Week()
        {
            var now = Planetarium.GetUniversalTime();
            var day = Calendar.Day;
            var config = KerbinResourcesConfig.Current;
            var names = config.Weekdays;
            var length = names.Count > 0 ? names.Count : 7;
            var today = Math.Floor(now / day);
            var first = names.Count > 0 ? Math.Max(0, names.IndexOf(config.FoundingWeekday)) : 0;
            var index = (int)(((first + (long)today) % length + length) % length);
            var start = (today - index) * day;
            var lines = new List<string> { string.Join(Tab, new[] { "now", R(now), R(day) }) };
            for (var i = 0; i < length; i++)
            {
                var ut = start + i * day;
                var date = Calendar.Date(ut);
                lines.Add(string.Join(Tab, new[] { "day", names.Count > 0 ? date.Weekday : "Day " + (i + 1), R(ut), Calendar.Print(ut) }));
            }
            return lines;
        }

        /// <summary>
        /// The agency calendar, so the planner can print any date: "calendar", a Kerbin day (s), days in a year, the founding
        /// day's number counted from year 0 day 1, the founding weekday (index), "1" when the months fit the game's year; then
        /// "month", name, days for each month; then "weekday", name for each weekday. docs/KERBIN-RESOURCES.md "The calendar".
        /// </summary>
        [KRPCProcedure]
        public static IList<string> CalendarInfo()
        {
            var config = KerbinResourcesConfig.Current;
            var lines = new List<string>
            {
                string.Join(Tab, new[]
                {
                    "calendar", R(Calendar.Day), Calendar.YearDays.ToString(CultureInfo.InvariantCulture),
                    Calendar.FoundingDay().ToString(CultureInfo.InvariantCulture),
                    Math.Max(0, config.Weekdays.IndexOf(config.FoundingWeekday)).ToString(CultureInfo.InvariantCulture), Calendar.Fits ? "1" : "0",
                }),
            };
            lines.AddRange(config.Months.Select(m => string.Join(Tab, new[] { "month", m.Key, m.Value.ToString(CultureInfo.InvariantCulture) })));
            lines.AddRange(config.Weekdays.Select(w => "weekday" + Tab + w));
            return lines;
        }

        /// <summary>
        /// The duty settings and every post's schedule: first "settings", kerbal-day hours, hours awake, shift hours, a Kerbin
        /// day's length (s), kerbal days worked in a week (0: no rule), kerbal days off in a week; then one line per day
        /// worked, "slot", post id (0 at KSC), post name, job, Kerbin day (from game time 0), kerbal, the shift's start in hours into that day.
        /// docs/KERBIN-RESOURCES.md "The manager's window".
        /// </summary>
        [KRPCProcedure]
        public static IList<string> Rotas()
        {
            var s = KerbinResourcesSettings.Current;
            var lines = new List<string>
            {
                string.Join(Tab, new[]
                {
                    "settings", s.CycleHours.ToString(CultureInfo.InvariantCulture), s.AwakeHours.ToString(CultureInfo.InvariantCulture),
                    s.ShiftHours.ToString(CultureInfo.InvariantCulture), R(Calendar.Day),
                    s.WorkKerbalDays.ToString(CultureInfo.InvariantCulture), s.RestKerbalDays.ToString(CultureInfo.InvariantCulture),
                }),
            };
            var rotas = KerbinResourcesScenario.Instance?.Rotas;
            if (rotas != null)
                lines.AddRange(rotas.Slots.Select(r => string.Join(Tab, new[]
                {
                    "slot", r.PostId.ToString(CultureInfo.InvariantCulture), r.PostName, r.Job, r.Day.ToString(CultureInfo.InvariantCulture), r.Kerbal, R(r.StartHour),
                })));
            return lines;
        }

        /// <summary>
        /// Replaces one post's schedule: <paramref name="postId"/> its craft's persistent id ("0" at KSC), <paramref name="slots"/>
        /// one per shift, "job", Kerbin day, kerbal, start hour (tab-separated). An empty list clears it. Returns "" when done, else why not.
        /// </summary>
        [KRPCProcedure]
        public static string SetRota(string postId, string postName, IList<string> slots)
        {
            var rotas = KerbinResourcesScenario.Instance?.Rotas;
            if (rotas == null) return "Kerbin Resources isn't running";
            if (!uint.TryParse(postId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) return "No such post.";
            var list = new List<RotaSlot>();
            foreach (var line in slots ?? new List<string>())
            {
                var f = line.Split('\t');
                if (f.Length < 3 || !long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var day)) continue;
                double start = 0;
                if (f.Length >= 4) double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out start);
                list.Add(new RotaSlot { Job = f[0], Day = day, Kerbal = f[2], StartHour = start });
            }
            rotas.SetPost(id, postName, list);
            return "";
        }

        private sealed class SeatInfo
        {
            public string VesselId, VesselName, PartId, PartTitle;
        }

        /// <summary>Where each kerbal aboard a craft sits: the craft (save id and name) and part. Loaded craft from the game, the rest from the save.</summary>
        private static Dictionary<string, SeatInfo> Seats()
        {
            var map = new Dictionary<string, SeatInfo>();
            var loaded = new HashSet<Guid>();
            if (HighLogic.LoadedSceneIsFlight && FlightGlobals.Vessels != null)
                foreach (var v in FlightGlobals.Vessels)
                {
                    if (v == null || !v.loaded) continue;
                    loaded.Add(v.id);
                    foreach (var p in v.parts)
                        foreach (var c in p.protoModuleCrew)
                            map[c.name] = new SeatInfo
                            {
                                VesselId = v.id.ToString("N"), VesselName = v.vesselName,
                                PartId = p.persistentId.ToString(CultureInfo.InvariantCulture), PartTitle = p.partInfo != null ? p.partInfo.title : p.name,
                            };
                }
            var saved = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (saved != null)
                foreach (var pv in saved)
                {
                    if (pv == null || loaded.Contains(pv.vesselID)) continue;
                    foreach (var pp in pv.protoPartSnapshots)
                        foreach (var c in pp.protoModuleCrew)
                            if (!map.ContainsKey(c.name))
                                map[c.name] = new SeatInfo
                                {
                                    VesselId = pv.vesselID.ToString("N"), VesselName = pv.vesselName,
                                    PartId = pp.persistentId.ToString(CultureInfo.InvariantCulture), PartTitle = CrewMove.Title(pp),
                                };
                }
            return map;
        }

        /// <summary>A length of time as days, hours and minutes, in the game's own day.</summary>
        private static string Span(double seconds)
        {
            seconds = Math.Max(0, seconds);
            var day = KSPUtil.dateTimeFormatter.Day;
            var days = (int)(seconds / day);
            var hours = (int)(seconds % day / 3600);
            var minutes = (int)(seconds % 3600 / 60);
            return days > 0 ? days + "d " + hours + "h" : hours > 0 ? hours + "h " + minutes + "m" : minutes + "m";
        }
    }
}
