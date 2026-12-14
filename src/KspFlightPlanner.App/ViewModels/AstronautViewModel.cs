using System.Windows;
using System.Windows.Media.Imaging;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A route a pilot has flown, as the Astronaut report lists it.</summary>
public sealed record AstronautRouteRow(string Route, string Flights, string Standing, string LastFlown, bool Cleared);

/// <summary>
/// A day of the week on the Astronaut report: its name and date, and the day split into off duty before, on duty, and
/// off duty after (as star widths), with what the on-duty part is.
/// </summary>
public sealed record AstronautDayRow(string Name, string Date, bool IsToday, GridLength Before, GridLength On, GridLength After, string OnText, string Hint)
{
    public bool HasOn => On.Value > 0;
}

/// <summary>
/// One kerbal's report (docs/KERBIN-RESOURCES.md "In the planner"): Kerbin Resources' data card with a picture, stats,
/// duty and this week's schedule, the routes a pilot may fly and how experienced a controller they are, then trips,
/// flights, what they controlled and their shifts. Live while connected; otherwise as last read from the game.
/// </summary>
public sealed class AstronautViewModel : ObservableObject
{
    private readonly KerbalProfileRepository _pictures;
    private readonly SavedKerbal? _save;
    private RosterKerbal _kerbal;
    private KerbalFile? _file;
    private double? _fileUt;
    private CalendarWeek? _week;
    private ShiftRotas _rotas = ShiftRotas.Empty;
    private KerbinCalendar _calendar = KerbinCalendar.Default;
    private bool _isLastKnown;
    private BitmapSource? _picture;
    private string? _pictureName;

    public AstronautViewModel(RosterKerbal kerbal, KerbalFile? file, double? fileUt, SavedKerbal? save, CalendarWeek? week,
        KerbalProfileRepository pictures, bool isLastKnown)
    {
        _kerbal = kerbal;
        _file = file;
        _fileUt = fileUt;
        _save = save;
        _week = week;
        _pictures = pictures;
        _isLastKnown = isLastKnown;
        if (pictures.GetImage(kerbal.Name) is { } image)
        {
            _picture = CustomLocationEditorViewModel.Decode(image.Image);
            _pictureName = image.Name;
        }
    }

    /// <summary>A fresh read of the file from the game.</summary>
    public void UpdateFile(KerbalFile file, RosterKerbal kerbal, CalendarWeek? week)
    {
        _file = file;
        _fileUt = null;
        _kerbal = kerbal;
        _week = week ?? _week;
        _isLastKnown = false;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The schedules were read again (or one was sent): the week follows the kerbal's schedule when they're on one.</summary>
    public void UpdateRotas(ShiftRotas rotas, KerbinCalendar calendar)
    {
        _rotas = rotas;
        _calendar = calendar;
        OnPropertyChanged(nameof(NextDays));
        OnPropertyChanged(nameof(Week));
        OnPropertyChanged(nameof(WeekTitle));
        OnPropertyChanged(nameof(WeekNote));
    }

    /// <summary>The roster was read again (live or from the save): where they are and their duty.</summary>
    public void UpdateRoster(RosterKerbal kerbal, CalendarWeek? week, bool lastKnown)
    {
        _kerbal = kerbal;
        _week = week ?? _week;
        if (lastKnown) _isLastKnown = true;
        OnPropertyChanged(string.Empty);
    }

    private KerbalHead? Head => _file?.Head ?? (_save is null ? null : CrewRoster.HeadFromSave(_save));

    public string Name => _kerbal.Name;

    /// <summary>"Jeb": the call sign, if they have one.</summary>
    public string CallSign => Head?.CallSign is { Length: > 0 } c ? $"“{c}”" : _kerbal.CallSign is { Length: > 0 } r ? $"“{r}”" : "";

    /// <summary>"PILOT · FOUNDING MEMBER".</summary>
    public string Badge => (_kerbal.Trait.Length > 0 ? _kerbal.Trait : "Crew").ToUpperInvariant() +
                           (_kerbal.Veteran || Head?.Veteran == true ? " · FOUNDING MEMBER" : "") +
                           (_kerbal.Type == "Tourist" ? "" : "");

    /// <summary>"Aboard Mun Station, in the PPD-12 Cupola Module" / "At KSC" / "Dead".</summary>
    public string WhereText => _kerbal.IsGone ? _kerbal.Status
        : _kerbal.IsAboard ? $"Aboard {_kerbal.VesselName}" + (_kerbal.PartTitle.Length > 0 ? $", in the {_kerbal.PartTitle}" : "")
        : "At KSC";

    /// <summary>The kerbal's duty now, worded: "Mun Station Traffic Controller, on duty for 2d 3h", "Off duty".</summary>
    public string DutyText
    {
        get
        {
            if (!_kerbal.CanBeOnDuty) return _kerbal.Type == "Tourist" ? "Tourist: not company crew" : "—";
            if (_file?.Duty is { } d && !_isLastKnown)
            {
                var since = _kerbalNow is { } now ? $", on duty for {GameCalendar.Kerbin.FormatDuration(Math.Max(0, now - d.SinceUt))}" : "";
                return d.Job + (d.Job.StartsWith(d.Post, StringComparison.Ordinal) ? "" : $" at {d.Post}") +
                       (d.Body.Length > 0 && !d.AtKsc ? $" ({d.Body})" : "") + (d.InDockedShip ? $", in {d.Seat} (docked)" : "") + since;
            }
            if (_file is null && !_kerbal.OnDuty && _kerbal.Age is null) return "Duty not known: connect to KSP";
            return (_kerbal.OnDuty ? _kerbal.Job : "Off duty") + (_isLastKnown ? " (last known)" : "");
        }
    }

    public bool OnDuty => _kerbal.OnDuty;

    private double? _kerbalNow => _week?.NowUt;

    /// <summary>Where this report's Kerbin Resources lines come from, when not live.</summary>
    public string SourceNote => _file is null
        ? "Kerbin Resources' records (age, flights, duty history) aren't known: connect to KSP to read them. Shown from the save."
        : _isLastKnown ? $"As last read from the game{(_fileUt is { } ut ? $" ({GameCalendar.Kerbin.FormatDate(ut)})" : "")}. Connect to KSP to see it now."
        : "";

    public bool HasSourceNote => SourceNote.Length > 0;

    // ---------------- Stats ----------------

    public double Courage => Head?.Courage ?? 0.5;
    public double Stupidity => Head?.Stupidity ?? 0.5;
    public string CourageText => $"{Courage * 100:0}%";
    public string StupidityText => $"{Stupidity * 100:0}%";
    public bool IsBadass => Head?.Badass == true;
    public string Gender => Head?.Gender ?? "";

    /// <summary>The data card's lines, as Kerbin Resources words them (age, born, hired, family, been to, time on duty…).</summary>
    public IReadOnlyList<Fact> Card => _file?.Card.Select(c => new Fact(c.Key, c.Value)).ToList() ?? [];

    public bool HasCard => Card.Count > 0;

    // ---------------- Picture ----------------

    /// <summary>The player's picture of them, or null (initials show instead).</summary>
    public BitmapSource? Picture { get => _picture; private set { if (SetProperty(ref _picture, value)) OnPropertyChanged(nameof(HasPicture)); } }

    public bool HasPicture => _picture is not null;
    public bool HasNoPicture => _picture is null;
    public string? PictureName => _pictureName;

    /// <summary>"JK": shown in the portrait frame without a picture.</summary>
    public string Initials => string.Concat(_kerbal.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => w[0]));

    /// <summary>Stores a new picture; false (and nothing stored) if the bytes aren't an image.</summary>
    public bool SetPicture(byte[] data, string name)
    {
        if (CustomLocationEditorViewModel.Decode(data) is not { } picture) return false;
        _pictures.SaveImage(_kerbal.Name, data, name);
        _pictureName = name;
        Picture = picture;
        OnPropertyChanged(nameof(HasNoPicture));
        return true;
    }

    public void RemovePicture()
    {
        _pictures.SaveImage(_kerbal.Name, null, null);
        _pictureName = null;
        Picture = null;
        OnPropertyChanged(nameof(HasNoPicture));
    }

    // ---------------- This week ----------------

    /// <summary>"Week of 1 Diznam 2263 · on duty full time" — today a kerbal is on duty full time or off duty full time.</summary>
    public string WeekTitle => _week is null ? "" : $"Week of {_week.Days[0].Date} · " +
        (!_kerbal.CanBeOnDuty ? "not on the duty roster"
            : OnRota ? ThisWeeksJobs() is { Length: > 0 } jobs ? jobs : "nothing scheduled this week"
            : _kerbal.OnDuty ? "on duty full time" : "off duty full time");

    private bool OnRota => _rotas.OfKerbal(_kerbal.Name).Any();

    /// <summary>"Traffic Controller at Mun Station, 3 days": the jobs they're scheduled for in this week.</summary>
    private string ThisWeeksJobs()
    {
        if (_week is null) return "";
        var first = (long)Math.Floor((_week.Days[0].StartUt + 1) / _week.DaySeconds);
        return string.Join(", ", _rotas.OfKerbal(_kerbal.Name).Where(s => s.Day >= first && s.Day < first + _week.Days.Count)
            .GroupBy(s => (s.Job, s.PostName)).Select(g => $"{g.Key.Job} at {g.Key.PostName}, {g.Count()} day{(g.Count() == 1 ? "" : "s")}"));
    }

    /// <summary>Under the week: where it comes from.</summary>
    public string WeekNote => OnRota
        ? $"From their duty schedule ({_rotas.Settings.Summary}). The game doesn't carry schedules out yet: their duty now is what's set in the game."
        : "Not on a duty schedule: on duty full time or off duty full time. Plan schedules in the Kerbin Resources window.";

    /// <summary>"Next on duty: Brant, 4 Diznam 2263 (Traffic Controller at Mun Station), …": their next few scheduled days.</summary>
    public string NextDays
    {
        get
        {
            var today = _calendar.DayOf(_week?.NowUt ?? 0);
            var next = _rotas.OfKerbal(_kerbal.Name).Where(s => s.Day >= today).OrderBy(s => s.Day).Take(4).ToList();
            return next.Count == 0 ? "" : "Next on duty: " + string.Join(" · ", next.Select(s => $"{_calendar.PrintLong(s.Day)} ({s.Job} at {s.PostName})"));
        }
    }

    public bool HasWeek => _week is not null;

    public string NoWeekText => "This week's schedule comes from the game's calendar: connect to KSP to read it.";

    public IReadOnlyList<AstronautDayRow> Week
    {
        get
        {
            if (_week is not { } week) return [];
            var duty = _kerbal.OnDuty
                ? _file?.Duty ?? new KerbalDuty(_kerbal.Job, _kerbal.Post, _kerbal.Body, "", false, _kerbal.DutySinceUt ?? week.StartUt)
                : null;
            var rota = ShiftRotaPlanner.Week(week, _rotas, _kerbal.Name);
            var blocks = rota.Count > 0 ? rota : CrewRoster.FullTimeWeek(week, duty);
            var today = (int)Math.Floor((week.NowUt - week.StartUt) / week.DaySeconds);
            var rows = new List<AstronautDayRow>();
            for (var i = 0; i < week.Days.Count; i++)
            {
                var day = week.Days[i];
                var on = blocks.FirstOrDefault(b => b.Day == i && b.OnDuty);
                double before = 0, onLength = 0, after = week.DaySeconds;
                if (on is not null)
                {
                    before = on.FromUt - day.StartUt;
                    onLength = on.ToUt - on.FromUt;
                    after = week.DaySeconds - before - onLength;
                }
                var hours = week.DaySeconds / 3600;
                rows.Add(new AstronautDayRow(day.Name, day.Date, i == today,
                    new GridLength(Math.Max(0, before), GridUnitType.Star), new GridLength(Math.Max(0, onLength), GridUnitType.Star),
                    new GridLength(Math.Max(0, after), GridUnitType.Star), on?.Text ?? "",
                    on is null ? $"{day.Name}: off duty" : $"{day.Name}: {on.Text}, {Clock(before)}–{Clock(before + onLength)} of a {hours:0} h day"));
            }
            return rows;
        }
    }

    /// <summary>The hour marks above the week: "0h", "1h", … to the day's length.</summary>
    public IReadOnlyList<string> HourMarks => _week is null ? [] : Enumerable.Range(0, (int)Math.Round(_week.DaySeconds / 3600)).Select(h => $"{h}h").ToList();

    private static string Clock(double seconds) => $"{(int)(seconds / 3600)}:{(int)(seconds % 3600 / 60):00}";

    // ---------------- Routes and controller ----------------

    public bool IsPilot => _kerbal.Trait == "Pilot";

    /// <summary>The trips a pilot has flown and their standing on each (Traffic Controller's route qualification).</summary>
    public IReadOnlyList<AstronautRouteRow> Routes => _file?.Routes.Select(r => new AstronautRouteRow(
        $"{r.From} → {r.To}", r.Flights.ToString(),
        r.TrainsOthers ? "Cleared · trains others" : r.Cleared ? "Cleared" : $"Training ({r.Rides}/{r.RidesNeeded} rides)",
        r.LastUt > 0 ? GameCalendar.Kerbin.FormatDate(r.LastUt) : "", r.Cleared)).ToList() ?? [];

    public bool HasRoutes => Routes.Count > 0;

    public string RoutesNote => !IsPilot ? ""
        : _file is null ? "Connect to KSP to read the routes they're cleared for."
        : _file.Routes.Count > 0 && !_file.Routes[0].RuleOn ? "Route qualification is off in the game's settings: any pilot may fly any route."
        : _file.Routes.Count == 0 ? "No routes flown yet. A pilot is cleared for a route by flying it once by hand, or by training rides with a pilot who trains others."
        : $"A route counts once flown by hand or on the autopilot; {_file.Routes[0].MentorFlights} flights on a route and they train others on it.";

    public ControllerStanding? Controller => _file?.Controller;
    public bool HasController => IsPilot && Controller is not null;

    /// <summary>"12 handled · 4 craft at once".</summary>
    public string ControllerText => Controller is not { } c ? ""
        : $"{c.Handled} handled (burns, hand-offs and clearances) · {c.Slots} craft at once";

    /// <summary>"8 more to reach 8 craft at once (at 20)", or that they're at the top.</summary>
    public string ControllerNext => Controller is not { } c ? ""
        : !c.RulesOn ? "The controller rules are off in the game's settings."
        : c.AtTop ? "At the top tier."
        : $"{c.NextAt - c.Handled} more to handle {c.NextSlots} at once (at {c.NextAt}).";

    /// <summary>0–1 of the way to the next tier (1 at the top).</summary>
    public double ControllerProgress => Controller is not { } c ? 0 : c.AtTop ? 1 : Math.Clamp((double)c.Handled / Math.Max(1, c.NextAt), 0, 1);

    // ---------------- Records ----------------

    public IReadOnlyList<KerbalTrip> Trips => _file?.Trips ?? [];
    public IReadOnlyList<KerbalFlight> Flights => _file?.Flights ?? [];
    public IReadOnlyList<KerbalControl> Controlled => _file?.Controlled ?? [];
    public IReadOnlyList<KerbalShift> Shifts => _file?.Shifts ?? [];
    public bool HasTrips => Trips.Count > 0;
    public bool HasFlights => Flights.Count > 0;
    public bool HasControlled => Controlled.Count > 0;
    public bool HasShifts => Shifts.Count > 0;
}
