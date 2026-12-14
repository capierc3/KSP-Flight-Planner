using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Threading;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A row of the Crew pane: one kerbal, where they sit and their duty.</summary>
/// <param name="dutyKnown">Duty is live (true, with <paramref name="lastKnown"/> false), last read (both true), or never read (false).</param>
public sealed class CrewRow(RosterKerbal kerbal, bool lastKnown, bool dutyKnown = true)
{
    public RosterKerbal Kerbal { get; } = kerbal;
    public string Name => Kerbal.Name;
    public string Trait => Kerbal.Trait;
    public int TraitSort => CrewRoster.TraitOrder(Kerbal.Trait);
    public string Age => Kerbal.Age?.ToString() ?? "";
    public int AgeSort => Kerbal.Age ?? -1;

    /// <summary>"KSC", "Mun Station › PPD-12 Cupola Module", "Dead", "Missing".</summary>
    public string Where => Kerbal.IsGone ? Kerbal.Status
        : Kerbal.IsAboard ? Kerbal.VesselName + (Kerbal.PartTitle.Length > 0 ? " › " + Kerbal.PartTitle : "")
        : Kerbal.Status == "Available" ? "KSC" : Kerbal.Status;

    /// <summary>The job on duty, "Off duty", or "—" for tourists and the gone; "(last known)" offline.</summary>
    public string Duty => !Kerbal.CanBeOnDuty || !dutyKnown ? "—"
        : (Kerbal.OnDuty ? Kerbal.Job : "Off duty") + (lastKnown ? " (last known)" : "");

    /// <summary>The duty on the row's right: the job without its post ("Traffic Controller"), "Off duty", or "—".</summary>
    public string DutyShort => Kerbal.OnDuty && Duty.StartsWith(Kerbal.Post + " ", StringComparison.Ordinal) ? Duty[(Kerbal.Post.Length + 1)..] : Duty;

    /// <summary>"Pilot · 92 · Mun Station › PPD-12 Cupola Module".</summary>
    public string Line2 => string.Join(" · ", new[] { Kerbal.Trait, Age, Where }.Where(x => x.Length > 0));

    public string Tip => $"{Name}\n{Line2}\n{Duty}" + (Kerbal.Flights is { } f ? $"\n{f} flight{(f == 1 ? "" : "s")} logged" : "");

    public bool OnDuty => Kerbal.OnDuty;
    public string Flights => Kerbal.Flights?.ToString() ?? "";
    public int FlightsSort => Kerbal.Flights ?? -1;
    public bool IsGone => Kerbal.IsGone;
}

/// <summary>
/// The Crew pane and the Astronaut report (docs/KERBIN-RESOURCES.md "In the planner"): Kerbin Resources' in-game Crew
/// window, in the planner. Every kerbal on the roster, where they sit, their duty; the picked one can be moved to another
/// seat of their craft and put on or taken off duty, and their file opens in the Astronaut report. Read live while
/// connected; offline it's the save's roster with what was last read from the game, and the actions are greyed out.
/// </summary>
public sealed class CrewViewModel : ObservableObject
{
    public static readonly IReadOnlyList<string> TraitFilters = ["Everyone", "Pilots", "Engineers", "Scientists", "Tourists"];

    private static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(20);

    private readonly SaveSync _sync;
    private readonly CrewRosterMemory _memory;
    private readonly KerbalProfileRepository _pictures;
    private readonly DispatcherTimer _timer = new() { Interval = ReadEvery };
    private IReadOnlyList<RosterKerbal> _roster = [];
    private bool _isLive;
    private bool _busy;
    private int _shown;
    private string _traitFilter = TraitFilters[0];
    private bool _showGone;
    private string _search = "";
    private CrewRow? _selected;
    private string _status = "";
    private string _actionStatus = "";
    private IReadOnlyList<CrewSeatChoice> _moveChoices = [];
    private CrewSeatChoice? _moveTo;
    private CalendarWeek? _week;
    private ShiftRotas _rotas = ShiftRotas.Empty;
    private KerbinCalendar _calendar = KerbinCalendar.Default;
    private AstronautViewModel? _astronaut;

    public CrewViewModel(SaveSync sync, CrewRosterMemory memory, KerbalProfileRepository pictures)
    {
        _sync = sync;
        _memory = memory;
        _pictures = pictures;
        _timer.Tick += (_, _) => { if (CanAct && !_busy && MoveTo is null) _ = ReadAsync(); };
        sync.PropertyChanged += OnSyncChanged;
        sync.Link.PropertyChanged += OnLinkChanged;
        DutyCommand = new RelayCommand(() => _ = ToggleDutyAsync(), () => CanAct && !_busy && Selected?.Kerbal.CanBeOnDuty == true);
        MoveCommand = new RelayCommand(() => _ = MoveAsync(), () => CanAct && !_busy && MoveTo is not null && Selected is not null);
        RefreshCommand = new RelayCommand(() => _ = ReadAsync(), () => CanAct && !_busy);
        FromSave();
    }

    /// <summary>The picked row wants its report brought forward (a double-click).</summary>
    public event Action? OpenReportRequested;

    public ObservableCollection<CrewRow> Rows { get; } = [];

    /// <summary>The whole roster as last read (live or from the save), for the Kerbin Resources window.</summary>
    public IReadOnlyList<RosterKerbal> Roster => _roster;

    /// <summary>The calendar's week, as last read from the game; null when never read.</summary>
    public CalendarWeek? Week => _week;

    /// <summary>The shift settings and every post's rota, as last read from the game.</summary>
    public ShiftRotas Rotas => _rotas;

    /// <summary>How a post wants a job staffed (kept by the planner, per save).</summary>
    public Staffing StaffingOf(CrewPost post, PostJob job) => _memory.StaffingOf(post, job);

    public void SetStaffing(CrewPost post, PostJob job, Staffing staffing) => _memory.RememberStaffing(post, job, staffing);

    /// <summary>The agency calendar, as last read from the game (the add-on's defaults until then).</summary>
    public KerbinCalendar Calendar => _calendar;

    /// <summary>The roster, week or rotas were read again.</summary>
    public event Action? DataChanged;

    /// <summary>Reads the game again now (after a rota was sent).</summary>
    public Task RefreshAsync() => ReadAsync();

    /// <summary>A post's rota was sent to the game: keep it until the next read.</summary>
    public void RotaSent(string postId, string postName, IReadOnlyList<RotaSlot> slots)
    {
        var others = _rotas.Slots.Where(s => !(postId != "0" ? s.PostId == postId : s.PostId == "0" && s.PostName == postName));
        _rotas = _rotas with { Slots = others.Concat(slots).ToList() };
        _memory.RememberRotas(_rotas);
        Astronaut?.UpdateRotas(_rotas, _calendar);
        DataChanged?.Invoke();
    }

    public string TraitFilter { get => _traitFilter; set { if (SetProperty(ref _traitFilter, value)) Rebuild(); } }
    public bool ShowGone { get => _showGone; set { if (SetProperty(ref _showGone, value)) Rebuild(); } }
    public string Search { get => _search; set { if (SetProperty(ref _search, value)) Rebuild(); } }

    public bool IsEmpty => Rows.Count == 0;
    public string EmptyText => _roster.Count == 0
        ? "No kerbals: link a KSP save (KSP › Link save…), or connect to the game."
        : "Nobody matches.";

    /// <summary>"12 kerbals · 3 on duty · 4 at KSC".</summary>
    public string Summary
    {
        get
        {
            var crew = _roster.Where(k => !k.IsGone).ToList();
            return $"{crew.Count} kerbal{(crew.Count == 1 ? "" : "s")}" +
                   (_isLive || _roster.Any(k => k.Age is not null) ? $" · {crew.Count(k => k.OnDuty)} on duty" : "") +
                   $" · {crew.Count(k => !k.IsAboard)} at KSC · {crew.Count(k => k.IsAboard)} aboard craft";
        }
    }

    /// <summary>Read from the game just now (not the save or the last read).</summary>
    public bool IsLive { get => _isLive; private set => SetProperty(ref _isLive, value); }

    /// <summary>Moving crew and duty need the game and the add-on, in a scene where it runs.</summary>
    public bool CanAct => _sync.Link is { IsConnected: true, AddOnsRunHere: true };

    /// <summary>Where the list comes from, and what connecting gives.</summary>
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>How the last move or duty change went.</summary>
    public string ActionStatus { get => _actionStatus; private set { if (SetProperty(ref _actionStatus, value)) OnPropertyChanged(nameof(HasActionStatus)); } }
    public bool HasActionStatus => _actionStatus.Length > 0;

    public CrewRow? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            ActionStatus = "";
            OnSelectionChanged();
        }
    }

    public bool HasSelected => _selected is not null;

    /// <summary>The picked kerbal's file, for the Astronaut report; null with nobody picked.</summary>
    public AstronautViewModel? Astronaut { get => _astronaut; private set { if (SetProperty(ref _astronaut, value)) OnPropertyChanged(nameof(ReportTitle)); } }

    /// <summary>The Astronaut tab's title: the kerbal's name.</summary>
    public string ReportTitle => _astronaut?.Name ?? "Astronaut";

    /// <summary>"Put on duty" or "Take off duty", for the picked kerbal.</summary>
    public string DutyText => Selected?.OnDuty == true ? "Take off duty" : "Put on duty";

    public string DutyHint => !CanAct ? "Connect to KSP to change duty"
        : Selected is null ? "Pick a kerbal"
        : !Selected.Kerbal.CanBeOnDuty ? "Only hired crew go on duty"
        : Selected.OnDuty ? $"{Selected.Name} comes off duty now"
        : $"{Selected.Name} goes on duty where they are: {(Selected.Kerbal.IsAboard ? Selected.Kerbal.VesselName : "at KSC")}";

    /// <summary>The other parts of the picked kerbal's craft with a free seat (read from the game).</summary>
    public IReadOnlyList<CrewSeatChoice> MoveChoices { get => _moveChoices; private set { if (SetProperty(ref _moveChoices, value)) OnPropertyChanged(nameof(CanMoveAnywhere)); } }
    public bool CanMoveAnywhere => _moveChoices.Count > 0;

    public CrewSeatChoice? MoveTo { get => _moveTo; set { if (SetProperty(ref _moveTo, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); } }

    /// <summary>Why the picked kerbal can't be moved, or where to; "" when the dropdown says it all.</summary>
    public string MoveHint => Selected is null ? ""
        : !Selected.Kerbal.IsAboard ? "At KSC: put them on a craft in the game to move them."
        : !CanAct ? "Connect to KSP to move crew."
        : _moveChoices.Count == 0 ? $"No free seat elsewhere aboard {Selected.Kerbal.VesselName}." : "";

    public RelayCommand DutyCommand { get; }
    public RelayCommand MoveCommand { get; }
    public RelayCommand RefreshCommand { get; }

    public void RequestReport() => OpenReportRequested?.Invoke();

    /// <summary>Called by the views when shown: reads the game now if connected, and every 20 s while one stays shown.</summary>
    public void Activate()
    {
        if (_shown++ > 0) return;
        _timer.Start();
        if (CanAct) _ = ReadAsync();
    }

    public void Deactivate()
    {
        if (_shown == 0 || --_shown > 0) return;
        _timer.Stop();
    }

    /// <summary>Selects a kerbal by name (from a report elsewhere). False if they're not on the list.</summary>
    public bool SelectKerbal(string name)
    {
        if (Rows.FirstOrDefault(r => r.Name == name) is not { } row)
        {
            TraitFilter = TraitFilters[0];
            ShowGone = true;
            Search = "";
            row = Rows.FirstOrDefault(r => r.Name == name);
        }
        if (row is null) return false;
        Selected = row;
        return true;
    }

    private void OnSyncChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SaveSync.Save) && !IsLive) System.Windows.Application.Current?.Dispatcher.BeginInvoke(FromSave);
    }

    private void OnLinkChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(KspLink.IsConnected) or nameof(KspLink.AddOnsRunHere))) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            OnPropertyChanged(nameof(CanAct));
            OnPropertyChanged(nameof(DutyHint));
            OnPropertyChanged(nameof(MoveHint));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            if (CanAct && _shown > 0) _ = ReadAsync();
            else if (!_sync.Link.IsConnected) FromSave();
        });
    }

    /// <summary>
    /// Offline: the save's roster (who's where as KSP last saved), with Kerbin Resources' age, flights and duty as last
    /// read from the game.
    /// </summary>
    private void FromSave()
    {
        IsLive = false;
        _week = _memory.Week;
        _rotas = _memory.Rotas;
        _calendar = _memory.Calendar;
        var known = _memory.Roster.ToDictionary(k => k.Name);
        var fromSave = _sync.Save is { } save ? CrewRoster.FromSave(save, _sync.Parts.Catalog) : [];
        _roster = fromSave.Count == 0 ? _memory.Roster
            : fromSave.Select(k => known.TryGetValue(k.Name, out var m)
                ? k with { Age = m.Age, CallSign = m.CallSign, Flights = m.Flights, Job = m.Job, Post = m.Post, Body = m.Body, DutySinceUt = m.DutySinceUt }
                : k).ToList();
        var when = _memory.RosterUt is { } ut ? $" (read {GameCalendar.Kerbin.FormatDate(ut)})" : "";
        Status = _sync.Link.IsConnected && !_sync.Link.AddOnsRunHere
            ? "KSP is in a scene the add-on doesn't run in (the VAB or SPH): showing the last read. Go to the space centre, tracking station or flight."
            : _roster.Count == 0 ? ""
            : $"From the save{(_memory.Roster.Count > 0 ? $", with duty and records as last read from the game{when}" : "")}. Connect to KSP to see it live, move crew and change duty.";
        Rebuild();
    }

    private async Task ReadAsync()
    {
        if (!CanAct || _busy) return;
        _busy = true;
        try
        {
            var roster = await _sync.Link.RosterAsync();
            CalendarWeek? week = null;
            try { week = await _sync.Link.WeekAsync(); }
            catch (Exception) { /* an older add-on: no week */ }
            _roster = roster;
            _week = week ?? _week;
            _memory.RememberRoster(roster, week, _sync.Now);
            try
            {
                _rotas = await _sync.Link.RotasAsync();
                _memory.RememberRotas(_rotas);
                _calendar = await _sync.Link.CalendarAsync();
                _memory.RememberCalendar(_calendar);
            }
            catch (Exception) { /* an older add-on: no rotas */ }
            IsLive = true;
            Status = "Live from the game.";
            Rebuild();
            if (_selected is not null) await ReadSelectedAsync();
        }
        catch (Exception e)
        {
            Status = $"Couldn't read the roster from the game ({e.Message}). Is the planner's add-on installed and up to date?";
        }
        finally
        {
            _busy = false;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    private void Rebuild()
    {
        var name = _selected?.Name;
        var trait = _traitFilter switch
        {
            "Pilots" => "Pilot",
            "Engineers" => "Engineer",
            "Scientists" => "Scientist",
            "Tourists" => "Tourist",
            _ => null,
        };
        // Offline, duty is what was last read from the game: marked so, for the kerbals it was read for.
        var known = IsLive ? [] : _memory.Roster.Select(k => k.Name).ToHashSet();
        Rows.Clear();
        foreach (var k in _roster)
        {
            if (trait is not null && k.Trait != trait) continue;
            if (!_showGone && k.IsGone) continue;
            if (_search.Length > 0 && !k.Name.Contains(_search, StringComparison.OrdinalIgnoreCase)
                                   && !k.VesselName.Contains(_search, StringComparison.OrdinalIgnoreCase)
                                   && !k.Job.Contains(_search, StringComparison.OrdinalIgnoreCase)) continue;
            Rows.Add(new CrewRow(k, known.Contains(k.Name), IsLive || known.Contains(k.Name)));
        }
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(Summary));
        DataChanged?.Invoke();
        // Keep the pick across a refresh (a new row object for the same kerbal).
        var again = name is null ? null : Rows.FirstOrDefault(r => r.Name == name);
        _selected = again;
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelected));
        OnPropertyChanged(nameof(DutyText));
        OnPropertyChanged(nameof(DutyHint));
        OnPropertyChanged(nameof(MoveHint));
        Astronaut?.UpdateRotas(_rotas, _calendar);
        if (again is not null && Astronaut is not null) Astronaut.UpdateRoster(again.Kerbal, _week, !IsLive);
        else if (again is null && name is not null && !_roster.Any(k => k.Name == name)) Astronaut = null;
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(HasSelected));
        OnPropertyChanged(nameof(DutyText));
        OnPropertyChanged(nameof(DutyHint));
        MoveChoices = [];
        MoveTo = null;
        OnPropertyChanged(nameof(MoveHint));
        if (_selected is null) return;
        var known = _memory.FileOf(_selected.Name);
        var save = _sync.Save?.Roster.FirstOrDefault(k => k.Name == _selected.Name);
        Astronaut = new AstronautViewModel(_selected.Kerbal, known?.File, known?.Ut, save, _week, _pictures, isLastKnown: true);
        Astronaut.UpdateRotas(_rotas, _calendar);
        if (CanAct) _ = ReadSelectedAsync();
    }

    /// <summary>The picked kerbal's file and the seats they could move to, from the game.</summary>
    private async Task ReadSelectedAsync()
    {
        if (_selected is not { } row || !CanAct) return;
        try
        {
            var file = await _sync.Link.KerbalFileAsync(row.Name);
            if (_selected?.Name != row.Name) return;
            if (file is not null)
            {
                _memory.RememberFile(file, _sync.Now);
                Astronaut?.UpdateFile(file, _selected.Kerbal, _week);
            }
            if (row.Kerbal.IsAboard)
            {
                var parts = await _sync.Link.CrewAboardAsync(row.Kerbal.VesselId);
                if (_selected?.Name != row.Name) return;
                var main = parts.FirstOrDefault()?.Craft ?? row.Kerbal.VesselName;
                MoveChoices = parts.Where(p => p.FreeSeats > 0 && p.PartId != row.Kerbal.PartId)
                    .Select(p => new CrewSeatChoice(p.PartId,
                        (p.Craft.Length > 0 && p.Craft != main ? p.Craft + " › " : "") + p.Title + $" ({p.FreeSeats} free)" +
                        (p.Command ? " · controls" : p.Lab ? " · lab" : ""), p.Title))
                    .ToList();
            }
            OnPropertyChanged(nameof(MoveHint));
        }
        catch (Exception e)
        {
            ActionStatus = $"Couldn't read {row.Name}'s file from the game: {e.Message}";
        }
    }

    private async Task ToggleDutyAsync()
    {
        if (_selected is not { } row) return;
        _busy = true;
        try
        {
            if (row.OnDuty)
            {
                await _sync.Link.TakeOffDutyAsync(row.Name);
                ActionStatus = $"{row.Name} is off duty.";
            }
            else
            {
                var why = await _sync.Link.PutOnDutyAsync(row.Name);
                ActionStatus = why.Length == 0 ? $"{row.Name} is on duty." : $"Can't put {row.Name} on duty: {why}";
            }
        }
        catch (Exception e)
        {
            ActionStatus = $"Couldn't change {row.Name}'s duty: {e.Message}";
        }
        finally
        {
            _busy = false;
        }
        await ReadAsync();
    }

    private async Task MoveAsync()
    {
        if (_selected is not { } row || MoveTo is not { } to) return;
        _busy = true;
        try
        {
            var why = await _sync.Link.MoveCrewAsync(row.Kerbal.VesselId, row.Name, to.PartId);
            ActionStatus = why.Length == 0 ? $"{row.Name} moved to {to.Name}." : why;
            MoveTo = null;
        }
        catch (Exception e)
        {
            ActionStatus = $"Couldn't move {row.Name}: {e.Message}";
        }
        finally
        {
            _busy = false;
        }
        await ReadAsync();
    }
}
