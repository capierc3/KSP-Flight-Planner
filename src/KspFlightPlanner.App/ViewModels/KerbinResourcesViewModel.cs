using System.Collections.ObjectModel;
using System.ComponentModel;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A row of the Kerbin Resources tree: an SOI, or a post in it.</summary>
public sealed class ManagerNode(string title, string subtitle, string glyph, string? body, CrewPost? post) : ObservableObject
{
    private bool _isSelected;
    private bool _isExpanded = true;

    public string Title { get; } = title;
    public string Subtitle { get; } = subtitle;
    public string Glyph { get; } = glyph;

    /// <summary>The SOI it is (or is in).</summary>
    public string? Body { get; } = body;

    /// <summary>The post, for a post row; null for an SOI.</summary>
    public CrewPost? Post { get; } = post;

    public ObservableCollection<ManagerNode> Children { get; } = [];
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    public bool IsExpanded { get => _isExpanded; set => SetProperty(ref _isExpanded, value); }
}

/// <summary>How much of the calendar shows: a month of day boxes, a week or a kerbal day of hours.</summary>
public enum CalendarView { Month, Week, Day }

public sealed record ViewChoice(CalendarView View, string Text)
{
    public override string ToString() => Text;
}

/// <summary>A line in a month box: a job's letter, who works it that day, and whether hours are left with nobody on.</summary>
public sealed record MonthLine(string Mark, string Text, bool IsGap);

/// <summary>A day's box on the month calendar (or a blank before the 1st).</summary>
public sealed record MonthBox(long Day, string Number, bool IsBlank, bool IsToday, bool IsPast, IReadOnlyList<MonthLine> Lines, string Tip);

/// <summary>A day's heading over its hours.</summary>
public sealed record DayHead(string Text, string Tip, bool IsToday, bool IsPast);

/// <summary>An hour's heading: the hour of the day.</summary>
public sealed record HourHead(string Text, bool IsDayStart);

/// <summary>A job's hour on a cover strip: how many are on, and whether that's none or fewer than wanted.</summary>
public sealed record CoverHour(string Text, string Tip, bool IsGap, bool IsShort, bool IsMany, bool IsPast, bool IsDayStart, bool IsOver = false);

/// <summary>A job's cover strip: a cell per hour shown.</summary>
public sealed record CoverStrip(PostJob Job, string Title, string Staffing, IReadOnlyList<CoverHour> Hours)
{
    public string Mark => Job.Mark;
    public string Hint => $"{Job.Hint}. Needs a {Job.Trait.ToLowerInvariant()}.";
}

/// <summary>An hour on a kerbal's track: the job they work here then (and whether a shift starts in it), or a shift elsewhere.</summary>
public sealed class KerbalHour(double hour, bool isPast, bool isDayStart) : ObservableObject
{
    private string _mark = "";
    private string _letter = "";
    private bool _isElsewhere;
    private bool _hasIssue;
    private string _tip = "";

    /// <summary>The hour's start, in hours from game time 0.</summary>
    public double Hour { get; } = hour;
    public bool IsPast { get; } = isPast;
    public bool IsDayStart { get; } = isDayStart;

    /// <summary>The job's mark when on a shift here (T, B, S, E), "" off.</summary>
    public string Mark { get => _mark; private set => SetProperty(ref _mark, value); }

    /// <summary>The mark, shown in the hour a shift starts.</summary>
    public string Letter { get => _letter; private set => SetProperty(ref _letter, value); }

    /// <summary>On a shift at another post then.</summary>
    public bool IsElsewhere { get => _isElsewhere; private set => SetProperty(ref _isElsewhere, value); }

    public bool HasIssue { get => _hasIssue; private set => SetProperty(ref _hasIssue, value); }
    public string Tip { get => _tip; private set => SetProperty(ref _tip, value); }

    public void Set(string mark, bool start, bool elsewhere, bool issue, string tip)
    {
        Mark = mark;
        Letter = start ? mark : "";
        IsElsewhere = elsewhere;
        HasIssue = issue;
        Tip = tip;
    }
}

/// <summary>A kerbal's row of hours on a post's week or day.</summary>
public sealed record KerbalTrack(string Name, string Trait, string Note, bool IsHere, IReadOnlyList<KerbalHour> Hours)
{
    public string Tip => $"{Name}, {Trait.ToLowerInvariant()}{(IsHere ? "" : " — " + Note)}. Click an hour to start a shift there, click a shift for the next job, right-click to take it off. Double-click the name for their file.";
}

/// <summary>How the post wants one job staffed: how many on at once, staggered or not.</summary>
public sealed class StaffingRow(PostJob job, Staffing staffing, int seats, Action<StaffingRow> changed) : ObservableObject
{
    private Staffing _staffing = staffing with { OnDuty = Math.Clamp(staffing.OnDuty, 1, Math.Max(1, Math.Min(6, seats))) };

    /// <summary>The most on at once: the post's seats for the job (at most 6).</summary>
    public int Max { get; } = Math.Max(1, Math.Min(6, seats));

    public string SeatsText { get; } = seats == int.MaxValue ? "" :
        $"{seats} {(ShiftRotaPlanner.SeatOf(job) == SeatKind.Lab ? "lab" : "command")} seat{(seats == 1 ? "" : "s")}";

    public PostJob Job { get; } = job;
    public string Mark => Job.Mark;
    public string Title => Job.Title + (Job.IsRule ? "" : " *");

    public int OnDuty
    {
        get => _staffing.OnDuty;
        set
        {
            var v = Math.Clamp(value, 1, Max);
            if (v == _staffing.OnDuty) return;
            _staffing = _staffing with { OnDuty = v };
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStagger));
            changed(this);
        }
    }

    public bool Stagger
    {
        get => _staffing.Stagger;
        set
        {
            if (value == _staffing.Stagger) return;
            _staffing = _staffing with { Stagger = value };
            OnPropertyChanged();
            changed(this);
        }
    }

    public bool CanStagger => OnDuty > 1;
    public Staffing Staffing => _staffing;
    public RelayCommand LessCommand => new(() => OnDuty--, () => OnDuty > 1);
    public RelayCommand MoreCommand => new(() => OnDuty++, () => OnDuty < Max);
}

/// <summary>A post's line in its SOI's list.</summary>
public sealed record SoiPostRow(string Name, string Kind, string Crew, string Traits, string Jobs, string OnDutyNow, CrewPost Post);

/// <summary>
/// The Kerbin Resources window (docs/KERBIN-RESOURCES.md "The manager's window"): the agency's posts (KSC, stations and
/// bases) by SOI, who's at each, and each post's duty schedule on the agency calendar, as a month of day boxes, or a week or
/// kerbal day of hours: which kerbal works which job when, how many on at once, staggered for hand-overs. Schedules are
/// planned here and sent to the game, where Kerbin Resources keeps them; the game doesn't carry them out yet.
/// </summary>
public sealed class KerbinResourcesViewModel : ObservableObject
{
    private readonly SaveSync _sync;
    private readonly CrewViewModel _crew;
    private IReadOnlyList<CrewPost> _posts = [];
    private ManagerNode? _selected;
    private string? _selectedKey;
    private CalendarView _view = CalendarView.Week;

    /// <summary>The day the calendar is on; follows today until ◀ ▶ or a month box picks another.</summary>
    private long _focus;
    private bool _focusPicked;

    /// <summary>The picked post's schedule as edited (every shift, not just those shown).</summary>
    private List<RotaSlot> _edit = [];
    private bool _dirty;
    private bool _busy;
    private string _status = "";

    public KerbinResourcesViewModel(SaveSync sync, CrewViewModel crew)
    {
        _sync = sync;
        _crew = crew;
        crew.DataChanged += () => { if (!_dirty) Rebuild(); };
        sync.Link.PropertyChanged += OnLinkChanged;
        SendCommand = new RelayCommand(() => _ = SendAsync(), () => CanSend);
        RevertCommand = new RelayCommand(() => { _dirty = false; Rebuild(); }, () => _dirty);
        FillCommand = new RelayCommand(Fill, () => SelectedPost is { Jobs.Count: > 0 } && EditFrom < RangeTo);
        ClearCommand = new RelayCommand(Clear, () => SelectedPost is not null && _edit.Any(x => x.Start(Settings) >= NowHours && x.Day >= EditFrom && x.Day < RangeTo));
        PreviousCommand = new RelayCommand(() => Move(-1));
        NextCommand = new RelayCommand(() => Move(1));
        TodayCommand = new RelayCommand(() => { _focusPicked = false; _focus = Today; ShowSelected(keepEdit: true); });
        Rebuild();
    }

    /// <summary>Asks for a kerbal's file in the Astronaut report.</summary>
    public event Action<string>? OpenKerbalRequested;

    public ObservableCollection<ManagerNode> Tree { get; } = [];

    public bool IsEmpty => Tree.Count == 0;

    public RotaSettings Settings => _crew.Rotas.Settings;
    public KerbinCalendar Calendar => _crew.Calendar;

    /// <summary>Now, in hours from game time 0 (the game's time, or the save's).</summary>
    private double NowHours => (_sync.Now ?? _crew.Week?.NowUt ?? 0) / 3600;

    /// <summary>Today on the calendar.</summary>
    public long Today => (long)Math.Floor(NowHours / Settings.DayHours);

    public string TodayText => $"Today: {Calendar.PrintLong(Today)}, {Clock(NowHours - Today * Settings.DayHours)}";

    /// <summary>"Kerbal day 12 h (8 awake, 4 asleep) · …", and where it's set.</summary>
    public string SettingsText => Settings.Summary + ". Set in KSP's difficulty settings › KSP Flight Planner › Kerbin Resources.";

    /// <summary>Where the numbers come from (live, or as last read).</summary>
    public string Source => _crew.IsLive ? "Live from the game." : _crew.Status;

    public bool CanAct => _sync.Link is { IsConnected: true, AddOnsRunHere: true };
    public bool CanSend => CanAct && _dirty && !_busy && SelectedPost is not null;

    public string SendHint => !CanAct ? "Connect to KSP to send the schedule to the game"
        : !_dirty ? "No changes to send" : "Keep this schedule in the game (Kerbin Resources). The game doesn't carry it out yet";

    public string Status { get => _status; private set { if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(HasStatus)); } }
    public bool HasStatus => _status.Length > 0;

    /// <summary>The schedule has changes not sent to the game.</summary>
    public bool IsDirty => _dirty;

    public RelayCommand SendCommand { get; }
    public RelayCommand RevertCommand { get; }
    public RelayCommand FillCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand PreviousCommand { get; }
    public RelayCommand NextCommand { get; }
    public RelayCommand TodayCommand { get; }

    // ---------------- The view and its range ----------------

    public IReadOnlyList<ViewChoice> Views { get; } =
    [
        new(CalendarView.Month, "Month"),
        new(CalendarView.Week, "Week"),
        new(CalendarView.Day, "Day (one kerbal day)"),
    ];

    public ViewChoice SelectedView
    {
        get => Views.First(v => v.View == _view);
        set
        {
            if (value is null || value.View == _view) return;
            _view = value.View;
            OnPropertyChanged();
            ShowSelected(keepEdit: true);
        }
    }

    public bool IsMonth => _view == CalendarView.Month;
    public bool IsHours => _view != CalendarView.Month;

    /// <summary>The first day shown, and how many.</summary>
    public long RangeFrom => _view switch
    {
        CalendarView.Month => Calendar.PageOf(_focus).FirstDay,
        CalendarView.Week => Calendar.WeekStart(_focus),
        _ => (long)Math.Floor((double)_focus / Settings.DaysPerKerbalDay) * Settings.DaysPerKerbalDay,
    };

    public int RangeDays => _view switch
    {
        CalendarView.Month => Calendar.PageOf(_focus).Days,
        CalendarView.Week => Calendar.WeekLength,
        _ => Settings.DaysPerKerbalDay,
    };

    private long RangeTo => RangeFrom + RangeDays;

    /// <summary>The days that can still be planned: from today on.</summary>
    private long EditFrom => Math.Max(RangeFrom, Today);

    /// <summary>"Oncnam 2264", "Week of 1 Oncnam 2264", "Kerbal day of 4–5 Oncnam 2264".</summary>
    public string RangeTitle => _view switch
    {
        CalendarView.Month => Calendar.PageOf(_focus).Title,
        CalendarView.Week => $"Week of {Calendar.Print(RangeFrom)}",
        _ => $"Kerbal day: {ShiftRotaPlanner.Runs([RangeFrom, RangeTo - 1], Calendar)} {Calendar.Date(RangeFrom).Year}",
    };

    private void Move(int by)
    {
        _focus = _view switch
        {
            CalendarView.Month => by < 0 ? Calendar.PreviousPage(Calendar.PageOf(_focus)).FirstDay : Calendar.NextPage(Calendar.PageOf(_focus)).FirstDay,
            CalendarView.Week => _focus + by * Calendar.WeekLength,
            _ => _focus + by * Settings.DaysPerKerbalDay,
        };
        _focusPicked = true;
        ShowSelected(keepEdit: true);
    }

    /// <summary>A month box was clicked: show that kerbal day hour by hour.</summary>
    public void OpenDay(long day)
    {
        _focus = day;
        _focusPicked = true;
        _view = CalendarView.Day;
        OnPropertyChanged(nameof(SelectedView));
        ShowSelected(keepEdit: true);
    }

    // Month
    public ObservableCollection<string> WeekdayHeads { get; } = [];
    public ObservableCollection<MonthBox> MonthBoxes { get; } = [];
    public int WeekColumns => Calendar.WeekLength;

    // Week and day
    public ObservableCollection<DayHead> DayHeads { get; } = [];
    public ObservableCollection<HourHead> HourHeads { get; } = [];

    // ---------------- Selection ----------------

    public ManagerNode? Selected => _selected;
    public CrewPost? SelectedPost => _selected?.Post;
    public bool IsPostSelected => SelectedPost is not null;
    public bool IsSoiSelected => _selected is { Post: null };
    public bool HasNothingSelected => _selected is null;

    public void Select(ManagerNode? node)
    {
        if (node == _selected) return;
        if (_dirty && _selected?.Post is not null && node?.Post != _selected.Post)
        {
            var keep = System.Windows.MessageBox.Show($"The schedule for {_selected.Post.Name} has changes not sent to the game. Drop them?",
                "Kerbin Resources", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
            if (keep != System.Windows.MessageBoxResult.Yes)
            {
                // Back to the post being edited.
                _selected.IsSelected = true;
                return;
            }
            _dirty = false;
        }
        _selected = node;
        _selectedKey = node is null ? null : Key(node);
        ShowSelected(keepEdit: false);
    }

    /// <summary>Picks a post's row (from the SOI's post list).</summary>
    public void SelectPost(CrewPost post)
    {
        foreach (var soi in Tree)
            foreach (var p in soi.Children)
                if (p.Post?.PostId == post.PostId && p.Post.Name == post.Name)
                {
                    soi.IsExpanded = true;
                    p.IsSelected = true;
                    Select(p);
                    return;
                }
    }

    public void OpenKerbal(string name) => OpenKerbalRequested?.Invoke(name);

    // ---------------- SOI view ----------------

    public string SoiTitle => _selected is { Post: null } s ? $"{s.Body} SOI" : "";
    public string SoiSubtitle { get; private set; } = "";
    public ObservableCollection<SoiPostRow> SoiPosts { get; } = [];
    public ObservableCollection<CoverStrip> SoiCover { get; } = [];
    public string SoiControllersNow { get; private set; } = "";
    public string SoiNote { get; private set; } = "";

    // ---------------- Post view ----------------

    public string PostTitle => SelectedPost?.Name ?? "";
    public string PostSubtitle { get; private set; } = "";
    public ObservableCollection<StaffingRow> Staffing { get; } = [];

    /// <summary>Science Officers and Survey Engineers share the lab: a note when more are wanted at once than its seats.</summary>
    public string StaffingNote
    {
        get
        {
            if (SelectedPost?.SeatsByKind is not { } seats) return "";
            var lab = Staffing.Where(r => ShiftRotaPlanner.SeatOf(r.Job) == SeatKind.Lab).Sum(r => r.OnDuty);
            return lab > seats.Lab ? $"Science Officers and Survey Engineers share the lab's {seats.Lab} seats: {lab} wanted at once won't fit. Fill keeps within the seats." : "";
        }
    }

    public bool HasStaffingNote => StaffingNote.Length > 0;
    public ObservableCollection<CoverStrip> PostCover { get; } = [];
    public ObservableCollection<KerbalTrack> Tracks { get; } = [];
    public bool HasJobs => SelectedPost is { Jobs.Count: > 0 };
    public bool HasTracks => Tracks.Count > 0;
    public string NoJobsText => SelectedPost is null || HasJobs ? "" : SelectedPost.Kind == PostKind.Ksc ? ""
        : $"{SelectedPost.Name} has no seat a job is worked from: a command seat in its own parts (traffic control) or a lab (science and survey).";
    public bool HasPlanningOnlyJob => SelectedPost?.Jobs.Any(j => !j.IsRule) == true;
    public ObservableCollection<RotaIssue> Issues { get; } = [];
    public bool HasIssues => Issues.Count > 0;

    public string HelpText => IsMonth
        ? "Click a day to plan it hour by hour. Fill plans the open shifts from today to the end of the month."
        : "Click an hour on a kerbal's row to start a shift there; click the shift again for the next job, then off; right-click takes it off. " +
          "Drag along the row to start shifts at the same hour on other days. A shift outlined red breaks a check, such as more on than the seats: hover for why. Grey is a shift at another post.";

    // ---------------- Building ----------------

    private void OnLinkChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(KspLink.IsConnected) or nameof(KspLink.AddOnsRunHere))) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            OnPropertyChanged(nameof(CanAct));
            OnPropertyChanged(nameof(CanSend));
            OnPropertyChanged(nameof(SendHint));
        });
    }

    /// <summary>Called by the view when shown: the Crew pane's reading of the game runs while it is.</summary>
    public void Activate() => _crew.Activate();
    public void Deactivate() => _crew.Deactivate();

    private static string Key(ManagerNode n) => n.Post is { } p ? $"post:{p.PostId}:{p.Name}" : $"soi:{n.Body}";

    private void Rebuild()
    {
        if (!_focusPicked) _focus = Today;
        _posts = BuildPosts();
        Tree.Clear();
        var rotas = _crew.Rotas;
        var to = Calendar.PageOf(Today) is var page ? page.FirstDay + page.Days : Today + 1;
        foreach (var soi in _posts.GroupBy(p => p.Body).OrderBy(g => BodyOrder(g.Key)))
        {
            var posts = soi.ToList();
            var crew = posts.Sum(p => p.Crew.Count);
            var tc = "";
            if (posts.Any(p => p.Jobs.Contains(ShiftRotaPlanner.TrafficController)))
            {
                var slots = posts.SelectMany(p => rotas.Of(p.PostId, p.Name)).ToList();
                var gaps = 0;
                for (var d = Today; d < to; d++)
                    if (LeastOn(slots, ShiftRotaPlanner.TrafficController.Title, d) == 0) gaps++;
                tc = gaps == 0 ? " · TC every hour" : gaps == to - Today ? " · no TC scheduled" : $" · TC gaps on {Count(gaps, "day")}";
            }
            var node = new ManagerNode(soi.Key, $"{Count(posts.Count, "post")} · {Count(crew, "kerbal")}{tc}", "◉", soi.Key, null);
            foreach (var p in posts.OrderBy(p => p.Kind).ThenBy(p => p.Name))
                node.Children.Add(new ManagerNode(p.Name, $"{p.KindText} · {p.Crew.Count} {(p.Kind == PostKind.Ksc ? "here" : "aboard")} · {p.Crew.Count(k => k.OnDuty)} on duty",
                    p.Kind switch { PostKind.Ksc => "⌂", PostKind.Base => "▲", _ => "◇" }, p.Body, p));
            Tree.Add(node);
        }
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(SettingsText));
        OnPropertyChanged(nameof(Source));
        OnPropertyChanged(nameof(TodayText));
        // Keep the pick across a rebuild.
        _selected = null;
        if (_selectedKey is not null)
            foreach (var n in Tree.Concat(Tree.SelectMany(t => t.Children)))
                if (Key(n) == _selectedKey)
                {
                    _selected = n;
                    n.IsSelected = true;
                }
        _selected ??= Tree.FirstOrDefault();
        if (_selected is not null) _selected.IsSelected = true;
        ShowSelected(keepEdit: false);
    }

    /// <summary>The fewest on a job in any hour of a day still to come (0: an hour with nobody on; MaxValue: the day is over).</summary>
    private int LeastOn(IReadOnlyList<RotaSlot> slots, string job, long day)
    {
        var least = int.MaxValue;
        for (var h = 0; h < (int)Math.Ceiling(Settings.DayHours); h++)
        {
            var at = day * Settings.DayHours + h + 0.5;
            if (at < NowHours) continue;
            least = Math.Min(least, ShiftRotaPlanner.CountAt(slots, job, at, Settings));
        }
        return least;
    }

    /// <summary>KSC, and every station and base in the save, with their crew from the roster and the jobs their seats give.</summary>
    private IReadOnlyList<CrewPost> BuildPosts()
    {
        var roster = _crew.Roster;
        var posts = new List<CrewPost>
        {
            new("0", "", "KSC", PostKind.Ksc, "Kerbin", ShiftRotaPlanner.JobsAt(PostKind.Ksc, []),
                roster.Where(k => !k.IsAboard && !k.IsGone && k.Type == "Crew").ToList(), 0),
        };
        if (_sync.Save is not { } save) return posts;
        foreach (var v in save.Vessels)
        {
            if (v.DockedInId is not null || v.Type is not ("Station" or "Base")) continue;
            var docked = _sync.DockedIn(v);
            string? craftOf(string uid) => docked.FirstOrDefault(p => p.Craft.Parts.Any(x => x.Uid == uid))?.Name;
            var parts = CrewAboard.FromSave(v, _sync.Parts.Catalog, save.CrewTraits, craftOf);
            if (parts.Count == 0) continue;
            var ships = StationLayout.Pieces(v, _sync.EffectiveDockedChoice).Where(p => p.IsCraft).Select(p => p.Name).ToHashSet();
            var seats = parts.Select(p => (p, p.Craft != v.Name && ships.Contains(p.Craft) ? SeatPlace.DockedShip : SeatPlace.Station)).ToList();
            var kind = v.Type == "Base" || v.Situation is "LANDED" or "SPLASHED" ? PostKind.Base : PostKind.Station;
            posts.Add(new CrewPost(v.PersistentId.Length > 0 ? v.PersistentId : v.Id, v.Id, v.Name, kind, v.Orbit?.BodyName ?? "Unknown",
                ShiftRotaPlanner.JobsAt(kind, seats), roster.Where(k => k.VesselId == v.Id).ToList(),
                seats.Where(s => s.Item2 != SeatPlace.DockedShip).Sum(s => s.p.Seats), PostSeats.From(seats)));
        }
        return posts;
    }

    private static int BodyOrder(string body)
    {
        if (body == "Kerbin") return -1;
        var i = Array.IndexOf(SavedOrbit.StockBodyOrder, body);
        return i < 0 ? 999 : i;
    }

    private void ShowSelected(bool keepEdit)
    {
        BuildHeads();
        if (_selected?.Post is { } post) ShowPost(post, keepEdit);
        else if (_selected is { Body: { } body }) ShowSoi(body);
        foreach (var name in new[]
                 {
                     nameof(Selected), nameof(SelectedPost), nameof(IsPostSelected), nameof(IsSoiSelected), nameof(HasNothingSelected),
                     nameof(SoiTitle), nameof(PostTitle), nameof(RangeTitle), nameof(IsMonth), nameof(IsHours), nameof(WeekColumns),
                     nameof(HasJobs), nameof(NoJobsText), nameof(HasPlanningOnlyJob), nameof(HelpText), nameof(TodayText),
                 })
            OnPropertyChanged(name);
        RaiseEditState();
    }

    private void RaiseEditState()
    {
        OnPropertyChanged(nameof(CanSend));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(SendHint));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>The headings: weekdays for the month, days and hours for a week or a kerbal day.</summary>
    private void BuildHeads()
    {
        WeekdayHeads.Clear();
        DayHeads.Clear();
        HourHeads.Clear();
        if (IsMonth)
        {
            var first = Calendar.WeekStart(RangeFrom);
            for (var i = 0; i < Calendar.WeekLength; i++) WeekdayHeads.Add(Calendar.Date(first + i).Weekday is { Length: > 0 } w ? w : $"Day {i + 1}");
            return;
        }
        for (var d = RangeFrom; d < RangeTo; d++)
        {
            var date = Calendar.Date(d);
            var text = _view == CalendarView.Day ? Calendar.PrintLong(d) : $"{(date.Weekday.Length > 0 ? date.Weekday : "")} {Calendar.PrintShort(d)}";
            DayHeads.Add(new DayHead(text.Trim(), Calendar.PrintLong(d), d == Today, d < Today));
            for (var h = 0; h < (int)Math.Ceiling(Settings.DayHours); h++)
                HourHeads.Add(new HourHead(_view == CalendarView.Day ? $"{h}:00" : h.ToString(), h == 0));
        }
    }

    /// <summary>The hours shown, in hours from game time 0.</summary>
    private IEnumerable<(double Hour, bool DayStart)> Hours()
    {
        for (var d = RangeFrom; d < RangeTo; d++)
            for (var h = 0; h < (int)Math.Ceiling(Settings.DayHours); h++)
                yield return (d * Settings.DayHours + h, h == 0);
    }

    private bool IsPastHour(double hour) => hour + 1 <= NowHours;

    private static string Clock(double hours)
    {
        var h = (int)Math.Floor(hours + 1e-9);
        var m = (int)Math.Round((hours - h) * 60);
        return $"{h}:{m:00}";
    }

    /// <summary>"6:00", or "3:00 next day" for a shift that runs on.</summary>
    private string EndClock(RotaSlot x)
    {
        var end = x.StartHour + Settings.ShiftHours;
        var days = (int)Math.Floor(end / Settings.DayHours + 1e-9);
        var clock = Clock(end - days * Settings.DayHours);
        return days == 0 ? clock : days == 1 ? (clock == "0:00" ? "end of day" : $"{clock} next day") : $"{clock}, {days} days on";
    }

    private string When(RotaSlot x) => $"{Calendar.PrintShort(x.Day)} {Clock(x.StartHour)}";

    private static string First(string name) => name.Split(' ')[0];

    private static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    /// <summary>A job's cover strip over the hours shown, from these shifts.</summary>
    private CoverStrip Strip(PostJob job, IReadOnlyList<RotaSlot> slots, Staffing? staffing, bool showPost, int seats = int.MaxValue)
    {
        var kind = ShiftRotaPlanner.SeatOf(job);
        var any = slots.Any(x => x.Job == job.Title && x.Overlaps(RangeFrom * Settings.DayHours, RangeTo * Settings.DayHours, Settings));
        var want = staffing?.OnDuty ?? 1;
        var hours = new List<CoverHour>();
        foreach (var (h, dayStart) in Hours())
        {
            var who = slots.Where(x => x.Job == job.Title && x.Covers(h + 0.5, Settings)).ToList();
            var past = IsPastHour(h);
            var day = (long)Math.Floor(h / Settings.DayHours);
            var seated = seats == int.MaxValue ? 0 : ShiftRotaPlanner.SeatedAt(slots, kind, h + 0.5, Settings);
            var over = seated > seats && who.Count > 0;
            hours.Add(new CoverHour(who.Count == 0 ? "·" : who.Count.ToString(),
                $"{Calendar.PrintLong(day)} {Clock(h - day * Settings.DayHours)} · {job.Title}: " +
                (who.Count == 0 ? "nobody" : string.Join(", ", who.Select(x => showPost ? $"{x.Kerbal} ({x.PostName})" : x.Kerbal))) +
                (staffing is not null ? $" (wanted {want})" : "") +
                (!over ? "" : kind == SeatKind.Lab ? $" — {seated} in the lab, which has {seats} seats" : $" — {seated} on in {seats} command seats"),
                any && who.Count == 0 && !past, any && who.Count > 0 && who.Count < want && !past, who.Count > 1, past, dayStart, over));
        }
        var staffingText = staffing is null ? "" : $"{staffing.OnDuty} on{(staffing.OnDuty > 1 && staffing.Stagger ? ", staggered" : "")}";
        return new CoverStrip(job, job.Title + (job.IsRule ? "" : " *"), staffingText, hours);
    }

    /// <summary>The month's day boxes, each listing who starts a shift that day per job, with blanks before the 1st.</summary>
    private void BuildMonth(IReadOnlyList<PostJob> jobs, IReadOnlyList<RotaSlot> slots, bool showPost)
    {
        MonthBoxes.Clear();
        var lead = (int)(RangeFrom - Calendar.WeekStart(RangeFrom));
        for (var i = 0; i < lead; i++) MonthBoxes.Add(new MonthBox(0, "", true, false, false, [], ""));
        // A job's gaps show up to its last planned shift: days after that aren't planned yet.
        var planned = jobs.ToDictionary(j => j, j => slots.Where(x => x.Job == j.Title).Select(x => (long?)x.Day).Max());
        for (var d = RangeFrom; d < RangeTo; d++)
        {
            var lines = new List<MonthLine>();
            var tip = new List<string> { Calendar.PrintLong(d) };
            foreach (var job in jobs)
            {
                var starts = slots.Where(x => x.Job == job.Title && x.Day == d).OrderBy(x => x.StartHour).ThenBy(x => x.Kerbal).ToList();
                var gap = planned[job] >= d && d >= Today && LeastOn(slots, job.Title, d) == 0;
                if (starts.Count == 0 && !gap) continue;
                var names = starts.Select(x => First(x.Kerbal) + (x.StartHour > 0 ? " " + Clock(x.StartHour) : "") + (showPost ? $" ({x.PostName})" : "")).ToList();
                lines.Add(new MonthLine(job.Mark, names.Count == 0 ? "gap" : string.Join(", ", names) + (gap ? " · gap" : ""), gap));
                tip.Add($"{job.Title}: " + (starts.Count == 0 ? "nobody starts" : string.Join(", ", starts.Select(x => $"{x.Kerbal} from {Clock(x.StartHour)}" + (showPost ? $" at {x.PostName}" : "")))) +
                        (gap ? " — hours with nobody on" : ""));
            }
            MonthBoxes.Add(new MonthBox(d, Calendar.Date(d).Day.ToString(), false, d == Today, d < Today, lines, string.Join("\n", tip)));
        }
    }

    private void ShowSoi(string body)
    {
        var posts = _posts.Where(p => p.Body == body).ToList();
        var crew = posts.SelectMany(p => p.Crew).ToList();
        SoiSubtitle = $"{Count(posts.Count, "post")} · {Count(crew.Count, "kerbal")}: " +
                      $"{Count(crew.Count(k => k.Trait == "Pilot"), "pilot")}, {Count(crew.Count(k => k.Trait == "Scientist"), "scientist")}, " +
                      Count(crew.Count(k => k.Trait == "Engineer"), "engineer");
        SoiPosts.Clear();
        foreach (var p in posts.OrderBy(p => p.Kind).ThenBy(p => p.Name))
            SoiPosts.Add(new SoiPostRow(p.Name, p.KindText, p.Seats > 0 ? $"{p.Crew.Count}/{p.Seats}" : p.Crew.Count.ToString(),
                $"{p.Crew.Count(k => k.Trait == "Pilot")} P · {p.Crew.Count(k => k.Trait == "Scientist")} S · {p.Crew.Count(k => k.Trait == "Engineer")} E",
                p.Jobs.Count == 0 ? "—" : string.Join(", ", p.Jobs.Select(j => j.Title + (j.IsRule ? "" : " *"))),
                p.Crew.Count(k => k.OnDuty) is var n && n > 0 ? $"{n} on duty" : "—", p));

        var rotas = _crew.Rotas;
        var slots = posts.SelectMany(p => rotas.Of(p.PostId, p.Name)).ToList();
        var jobs = posts.SelectMany(p => p.Jobs).Distinct().ToList();
        SoiCover.Clear();
        if (IsMonth) BuildMonth(jobs, slots, showPost: true);
        else foreach (var job in jobs) SoiCover.Add(Strip(job, slots, null, showPost: true));

        var now = crew.Where(k => k.OnDuty && k.Job.EndsWith(SeatJobs.TrafficController.Title, StringComparison.Ordinal)).ToList();
        SoiControllersNow = now.Count == 0 ? "No traffic controller on duty in this SOI now." :
            "On duty now: " + string.Join(", ", now.Select(k => $"{k.Name} ({k.Post})")) + ".";
        SoiNote = $"Amber: hours with nobody on a job that's scheduled; for traffic control, probe burns in {body}'s SOI are missed then. Pick a post to plan its schedule.";
        OnPropertyChanged(nameof(SoiSubtitle));
        OnPropertyChanged(nameof(SoiControllersNow));
        OnPropertyChanged(nameof(SoiNote));
    }

    private void ShowPost(CrewPost post, bool keepEdit)
    {
        if (!keepEdit || !_dirty)
        {
            _edit = _crew.Rotas.Of(post.PostId, post.Name).ToList();
            _dirty = false;
        }
        PostSubtitle = $"{post.KindText} · {post.Body} SOI · {post.Crew.Count}" + (post.Seats > 0 ? $" of {post.Seats} seats" : " kerbals") +
                       $" · {post.Crew.Count(k => k.OnDuty)} on duty now" + (post.SeatsByKind is { } seats ? $" · seats: {seats.Summary}" : "");
        OnPropertyChanged(nameof(PostSubtitle));

        Staffing.Clear();
        foreach (var job in post.Jobs) Staffing.Add(new StaffingRow(job, _crew.StaffingOf(post, job), ShiftRotaPlanner.SeatsFor(post, job), StaffingChanged));
        OnPropertyChanged(nameof(StaffingNote));
        OnPropertyChanged(nameof(HasStaffingNote));

        // A track for each kerbal here (by trait), and anyone on the shown shifts who isn't.
        Tracks.Clear();
        var here = post.Crew.Where(k => k.Type == "Crew" && !k.IsGone).OrderBy(k => CrewRoster.TraitOrder(k.Trait)).ThenBy(k => k.Name).ToList();
        var roster = _crew.Roster.GroupBy(k => k.Name).ToDictionary(g => g.Key, g => g.First());
        var away = _edit.Where(x => x.Overlaps(RangeFrom * Settings.DayHours, RangeTo * Settings.DayHours, Settings)).Select(x => x.Kerbal).Distinct()
            .Where(n => here.All(k => k.Name != n)).OrderBy(n => n).ToList();
        if (IsHours)
        {
            foreach (var k in here)
                Tracks.Add(new KerbalTrack(k.Name, k.Trait, k.OnDuty ? $"on duty now: {k.Job}" : "", true, NewHours()));
            foreach (var n in away)
            {
                var k = roster.GetValueOrDefault(n);
                Tracks.Add(new KerbalTrack(n, k?.Trait ?? "", k is null ? "not on the roster" : k.IsGone ? k.Status.ToLowerInvariant() :
                    k.IsAboard ? $"not here: aboard {k.VesselName}" : "not here: at KSC", false, NewHours()));
            }
        }
        Refresh();
        OnPropertyChanged(nameof(HasTracks));
    }

    private List<KerbalHour> NewHours() => Hours().Select(h => new KerbalHour(h.Hour, IsPastHour(h.Hour), h.DayStart)).ToList();

    private Staffing StaffingFor(PostJob job) => Staffing.FirstOrDefault(r => r.Job == job)?.Staffing ?? Core.Ksp.Staffing.Default;

    private void StaffingChanged(StaffingRow row)
    {
        if (SelectedPost is not { } post) return;
        _crew.SetStaffing(post, row.Job, row.Staffing);
        OnPropertyChanged(nameof(StaffingNote));
        OnPropertyChanged(nameof(HasStaffingNote));
        Refresh();
    }

    /// <summary>The cover, the month boxes, the checks and each hour's marks, after a change.</summary>
    private void Refresh()
    {
        if (SelectedPost is not { } post) return;
        var s = Settings;
        PostCover.Clear();
        if (IsMonth) BuildMonth(post.Jobs, _edit, showPost: false);
        else foreach (var job in post.Jobs) PostCover.Add(Strip(job, _edit, StaffingFor(job), showPost: false, ShiftRotaPlanner.SeatsFor(post, job)));

        var all = Merged(post);
        Issues.Clear();
        foreach (var issue in ShiftRotaPlanner.Check(post, all, _crew.Roster, Calendar, EditFrom, RangeTo, StaffingFor)) Issues.Add(issue);
        OnPropertyChanged(nameof(HasIssues));

        foreach (var track in Tracks)
        {
            var mine = all.OfKerbal(track.Name).ToList();
            var starts = mine.Select(x => x.Start(s)).ToList();
            foreach (var cell in track.Hours)
            {
                var day = (long)Math.Floor(cell.Hour / s.DayHours);
                var at = $"{Calendar.PrintLong(day)} {Clock(cell.Hour - day * s.DayHours)}";
                var x = mine.FirstOrDefault(x => x.Covers(cell.Hour + 0.5, s));
                if (x is null)
                {
                    cell.Set("", false, false, false, $"{at} · {track.Name}: off");
                    continue;
                }
                var here = ShiftRotaPlanner.IsPost(x, post.PostId, post.Name);
                var t = x.Start(s);
                var why = cell.IsPast ? null
                    : starts.Count(o => Math.Abs(o - t) < s.ShiftHours - 1e-9) > 1 ? "on two shifts at once"
                    : ShiftRotaPlanner.WhyNot(starts.Where(o => o < t - 1e-9).ToList(), t, s);
                if (why is null && here && !cell.IsPast && ShiftRotaPlanner.Job(x.Job) is { } job && ShiftRotaPlanner.SeatsFor(post, job) is var seats && seats != int.MaxValue
                    && ShiftRotaPlanner.SeatedAt(_edit, ShiftRotaPlanner.SeatOf(job), cell.Hour + 0.5, s) is var seated && seated > seats)
                    why = ShiftRotaPlanner.SeatOf(job) == SeatKind.Lab ? $"{seated} on in the lab, which has {seats} seats" : $"{seated} on in {seats} command seats";
                var streak = ShiftRotaPlanner.StreakBefore(starts.Where(o => o < t - 1e-9), t, s) + 1;
                var start = t >= cell.Hour - 1e-9 && t < cell.Hour + 1 - 1e-9;
                cell.Set(here ? ShiftRotaPlanner.Job(x.Job)?.Mark ?? "?" : "", start, !here, why is not null && here,
                    $"{at} · {track.Name}: {x.Job}{(here ? "" : " at " + x.PostName)}, shift {When(x)}–{EndClock(x)}" +
                    (s.WorkKerbalDays > 0 ? $" · kerbal day {streak} of {s.WorkKerbalDays} this week" : "") + (why is null ? "" : $" — {why}"));
            }
        }
        RaiseEditState();
    }

    /// <summary>Every post's schedule with this post's edits in it.</summary>
    private ShiftRotas Merged(CrewPost post) =>
        _crew.Rotas with { Slots = _crew.Rotas.Slots.Where(x => !ShiftRotaPlanner.IsPost(x, post.PostId, post.Name)).Concat(_edit).ToList() };

    // ---------------- Editing ----------------

    /// <summary>What a drag along a row does: start shifts at this hour of the day, or take shifts off.</summary>
    public sealed record Paint(KerbalTrack Track, string? Job, double HourOfDay);

    /// <summary>
    /// A click on a kerbal's hour: on an empty hour, a shift starts there with the first job here that suits them (and a drag
    /// starts more at the same hour on other days); on one of this post's shifts, it moves to the next job, then off;
    /// right-click takes it off (and a drag takes more off). Null when nothing is to be dragged.
    /// </summary>
    public Paint? Press(KerbalTrack track, KerbalHour cell, bool right)
    {
        if (cell.IsPast || SelectedPost is not { } post || post.Jobs.Count == 0) return null;
        var s = Settings;
        var shift = _edit.FirstOrDefault(x => x.Kerbal == track.Name && x.Covers(cell.Hour + 0.5, s));
        if (right)
        {
            if (shift is not null) Remove(shift);
            return new Paint(track, null, 0);
        }
        var jobs = post.Jobs.Where(j => j.Trait == track.Trait).Select(j => j.Title).ToList();
        if (jobs.Count == 0) jobs = post.Jobs.Select(j => j.Title).ToList();
        if (shift is not null)
        {
            var i = jobs.IndexOf(shift.Job);
            Remove(shift);
            if (i >= 0 && i + 1 < jobs.Count) Add(shift with { Job = jobs[i + 1] });
            return null;
        }
        if (Busy(track.Name, cell.Hour)) return null;
        Add(ShiftRotaPlanner.SlotAt(post, jobs[0], track.Name, cell.Hour, s));
        return new Paint(track, jobs[0], cell.Hour - Math.Floor(cell.Hour / s.DayHours) * s.DayHours);
    }

    /// <summary>The mouse moved onto another hour with the button held.</summary>
    public void Drag(Paint paint, KerbalTrack track, KerbalHour cell)
    {
        if (cell.IsPast || track != paint.Track || SelectedPost is not { } post) return;
        var s = Settings;
        if (paint.Job is null)
        {
            if (_edit.FirstOrDefault(x => x.Kerbal == track.Name && x.Covers(cell.Hour + 0.5, s)) is { } shift) Remove(shift);
            return;
        }
        var hourOfDay = cell.Hour - Math.Floor(cell.Hour / s.DayHours) * s.DayHours;
        if (Math.Abs(hourOfDay - paint.HourOfDay) > 1e-6 || Busy(track.Name, cell.Hour)) return;
        Add(ShiftRotaPlanner.SlotAt(post, paint.Job, track.Name, cell.Hour, s));
    }

    /// <summary>The kerbal would be on two shifts at once here (at this post or another).</summary>
    private bool Busy(string kerbal, double start) =>
        SelectedPost is { } post && Merged(post).OfKerbal(kerbal).Any(x => x.Overlaps(start, start + Settings.ShiftHours, Settings));

    private void Add(RotaSlot slot)
    {
        _edit.Add(slot);
        _dirty = true;
        Status = "";
    }

    private void Remove(RotaSlot slot)
    {
        _edit.Remove(slot);
        _dirty = true;
        Status = "";
    }

    /// <summary>A click or a drag finished: the cover, marks and checks follow.</summary>
    public void EditDone() => Refresh();

    /// <summary>Fills the open shifts shown, from today (see <see cref="ShiftRotaPlanner.Fill"/>), as the staffing wants.</summary>
    private void Fill()
    {
        if (SelectedPost is not { } post) return;
        _edit = ShiftRotaPlanner.Fill(post, Merged(post), EditFrom, RangeTo, StaffingFor).ToList();
        _dirty = true;
        // Shifts that would start before now aren't planned.
        _edit.RemoveAll(x => x.Start(Settings) < NowHours - 1 && !_crew.Rotas.Slots.Contains(x));
        ShowPost(post, keepEdit: true);
        var gaps = 0;
        foreach (var job in post.Jobs)
        {
            var want = StaffingFor(job).OnDuty;
            for (var d = EditFrom; d < RangeTo; d++)
                if (LeastOn(_edit, job.Title, d) < want) gaps++;
        }
        var left = RangeTo * Settings.DayHours - NowHours;
        Status = left < Settings.ShiftHours ? $"Little of this {(_view == CalendarView.Month ? "month" : _view == CalendarView.Week ? "week" : "kerbal day")} is left to plan: ▶ for the next." :
            gaps == 0 ? "Every shift filled." :
            $"{Count(gaps, "job-day")} short of the staffing wanted. A kerbal works at most {Settings.AwakeHours:0} h in a {Settings.CycleHours:0} h kerbal day and " +
            $"{Settings.WorkKerbalDays} kerbal days a week, so a job worked round the clock takes about three kerbals of its trait for each one on duty at once.";
    }

    private void Clear()
    {
        if (SelectedPost is not { } post) return;
        _edit.RemoveAll(x => x.Start(Settings) >= NowHours && x.Day >= EditFrom && x.Day < RangeTo);
        _dirty = true;
        ShowPost(post, keepEdit: true);
    }

    private async Task SendAsync()
    {
        if (SelectedPost is not { } post) return;
        _busy = true;
        RaiseEditState();
        try
        {
            var slots = _edit.ToList();
            var why = await _sync.Link.SetRotaAsync(post.PostId, post.Name, slots);
            if (why.Length > 0)
            {
                Status = $"Not sent: {why}";
                return;
            }
            _dirty = false;
            _crew.RotaSent(post.PostId, post.Name, slots);
            Status = $"{post.Name}'s schedule is kept in the game (once KSP saves). The game doesn't carry it out yet: put kerbals on duty from the Crew pane.";
        }
        catch (Exception e)
        {
            Status = $"Couldn't send the schedule: {e.Message}. Is the planner's add-on installed and up to date?";
        }
        finally
        {
            _busy = false;
            RaiseEditState();
        }
    }
}
