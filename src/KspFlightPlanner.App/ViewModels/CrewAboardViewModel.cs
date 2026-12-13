using System.Collections.ObjectModel;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A part a kerbal can be moved into: its title (and the craft it came with, if not the main one) and free seats.</summary>
public sealed record CrewSeatChoice(string PartId, string Text, string Name)
{
    public override string ToString() => Text;
}

/// <summary>
/// One seat aboard, like a row of Station ports: the part it's in, who's in it (or that it's free), the jobs it can be
/// worked from, and a warning when the kerbal in it isn't trained for them. A part's free seats share one row.
/// </summary>
public sealed class CrewSeatRow(string partTitle, string seatText, AboardKerbal? kerbal, string duty, string dutyNote, string jobs,
    SeatAdvice? advice, IReadOnlyList<CrewSeatChoice> moves) : ObservableObject
{
    private CrewSeatChoice? _moveTo;

    public string PartTitle { get; } = partTitle;

    /// <summary>"seat 1 of 4", "seats 2–4".</summary>
    public string SeatText { get; } = seatText;

    public bool IsFree => kerbal is null;
    public string Name => kerbal?.Name ?? "";

    /// <summary>The kerbal's name, or "free" / "3 free".</summary>
    public string Occupant { get; init; } = kerbal?.Name ?? "free";
    public string Trait => kerbal is null ? "" : kerbal.Trait.Length > 0 ? kerbal.Trait : "—";

    /// <summary>The job on duty or "off duty": live, or the last read from the game marked "(last known)"; "—" when never read.</summary>
    public string Duty { get; } = kerbal is null ? "" : duty;

    /// <summary>When the duty shown was read, for its tooltip; null when it's live or unknown.</summary>
    public string? DutyNote { get; } = dutyNote.Length > 0 ? dutyNote : null;

    /// <summary>The jobs this seat can be worked from ("Traffic Controller (pilot)"), or "—" for a seat with none.</summary>
    public string Jobs { get; } = jobs;

    public string? Advice => advice?.Text;
    public bool HasAdvice => advice is not null;
    public bool IsWarning => advice?.IsWarning == true;

    /// <summary>The other parts with a free seat (none for a free seat: nobody to move).</summary>
    public IReadOnlyList<CrewSeatChoice> Moves { get; } = moves;

    public bool CanMoveAnywhere => kerbal is not null && Moves.Count > 0;

    public CrewSeatChoice? MoveTo
    {
        get => _moveTo;
        set
        {
            if (SetProperty(ref _moveTo, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
}

/// <summary>
/// The seats of one craft of a stack: the station's own (core and modules) or one docked ship's, counted apart so a
/// station's seats aren't inflated by the ships parked there.
/// </summary>
public sealed record CrewGroup(string Title, string SeatsText, bool IsShip, IReadOnlyList<CrewSeatRow> Seats)
{
    public bool HasKerbals => Seats.Any(s => !s.IsFree);
}

/// <summary>
/// The Crew section of a vessel's or station's report: who sits in which part (a docked stack counts as one craft), the
/// free seats, and moving a kerbal to another part through the add-on (Kerbin Resources' Move…, docs/KERBIN-RESOURCES.md
/// "Moving crew"). Starts from the save; once the game is read (when the section is shown, and after each move) it's the
/// game's, with each kerbal's job on duty.
/// </summary>
public sealed class CrewAboardViewModel : ObservableObject
{
    private readonly string _vesselId;
    private readonly string _mainCraft;
    private readonly KspLink? _link;
    private readonly Func<string, bool> _isShip;
    private readonly CrewDutyMemory? _memory;
    private readonly Func<double?> _now;
    private readonly bool _isStation;
    private IReadOnlyList<CrewPart> _parts;
    private string _status = "";
    private bool _busy;
    private bool _isLive;

    /// <param name="vesselId">The save id of the craft or stack the add-on moves crew in; null when it can't (a piece docked into a stack).</param>
    /// <param name="mainCraft">The name of the craft whose parts are listed without a craft name after them.</param>
    /// <param name="isShip">Whether a craft of the stack (by name) is a ship docked there, whose seats are counted apart; none when null.</param>
    /// <param name="memory">Where each kerbal's last read job on duty is kept, to show while not connected; null keeps nothing.</param>
    /// <param name="now">The game time now, stamped on what's read; null when unknown.</param>
    public CrewAboardViewModel(IReadOnlyList<CrewPart> fromSave, string? vesselId, string mainCraft, KspLink? link, string? moveElsewhere = null,
        Func<string, bool>? isShip = null, CrewDutyMemory? memory = null, Func<double?>? now = null, bool isStation = false)
    {
        _isStation = isStation;
        _parts = fromSave;
        _vesselId = vesselId ?? "";
        _mainCraft = mainCraft;
        _link = vesselId is null ? null : link;
        _isShip = isShip ?? (_ => false);
        _memory = memory;
        _now = now ?? (() => null);
        MoveElsewhereNote = moveElsewhere;
        MoveCommand = new RelayCommand<CrewSeatRow>(row => _ = MoveAsync(row!), row => row?.MoveTo is not null && CanMove && !_busy);
        RefreshCommand = new RelayCommand(() => _ = ReadAsync(), () => _link is not null && !_busy);
        Build();
    }

    /// <summary>The station's own seats first, then each docked ship's; a craft with nothing docked has one group.</summary>
    public ObservableCollection<CrewGroup> Groups { get; } = [];

    /// <summary>Group headings show when there's more than one group (a stack with ships docked).</summary>
    public bool ShowGroupTitles => Groups.Count > 1;

    public bool HasKerbals => Groups.Any(g => g.HasKerbals);

    /// <summary>Shown when it has seats at all: an uncrewed probe has no Crew section.</summary>
    public bool HasSeats => _parts.Count > 0;

    /// <summary>The headline seat count: the station's (or craft's) own seats only, never a docked ship's.</summary>
    public string SeatsText => Groups.FirstOrDefault()?.SeatsText ?? "";

    /// <summary>The game has been read: the list is current, with jobs on duty.</summary>
    public bool IsLive { get => _isLive; private set => SetProperty(ref _isLive, value); }

    /// <summary>Moving needs the game and the add-on.</summary>
    public bool CanMove => _link is { IsConnected: true };

    private bool _isSnapshot;

    /// <summary>True while the report image is taken: the move controls hide.</summary>
    public bool IsSnapshot
    {
        get => _isSnapshot;
        set
        {
            if (SetProperty(ref _isSnapshot, value)) OnPropertyChanged(nameof(ShowMove));
        }
    }

    /// <summary>The move controls show: connected, and not in the report image.</summary>
    public bool ShowMove => CanMove && !IsSnapshot;

    /// <summary>For a piece docked into a stack: where to move its crew from (the stack's report); null otherwise.</summary>
    public string? MoveElsewhereNote { get; }
    public bool HasMoveElsewhereNote => MoveElsewhereNote is not null;

    /// <summary>How the last read or move went, or what to do to move crew.</summary>
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    public RelayCommand<CrewSeatRow> MoveCommand { get; }
    public RelayCommand RefreshCommand { get; }

    /// <summary>While shown and connected, the game is read again this often, so moves and duty changes made in KSP show up.</summary>
    private static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(30);

    private System.Windows.Threading.DispatcherTimer? _timer;
    private bool _shown;

    /// <summary>
    /// Called by the view when the section is shown: reads the game now if connected, again whenever the link connects
    /// (or KSP leaves the VAB/SPH), and every 30 s while it stays shown.
    /// </summary>
    public void Activate()
    {
        if (_link is null || _shown) return;
        _shown = true;
        _link.PropertyChanged += OnLinkChanged;
        _timer ??= new System.Windows.Threading.DispatcherTimer { Interval = ReadEvery };
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Start();
        ShowLink();
        if (_link.IsConnected) _ = ReadAsync();
    }

    /// <summary>Called by the view when the section goes: stops listening and reading.</summary>
    public void Deactivate()
    {
        if (!_shown) return;
        _shown = false;
        if (_link is not null) _link.PropertyChanged -= OnLinkChanged;
        _timer?.Stop();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        // Not while a move is being picked: a rebuild would drop the pick.
        if (_link is { IsConnected: true, AddOnsRunHere: true } && !_busy && !Groups.Any(g => g.Seats.Any(r => r.MoveTo is not null))) _ = ReadAsync();
    }

    private void OnLinkChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(KspLink.IsConnected) or nameof(KspLink.AddOnsRunHere))) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            ShowLink();
            if (_link is { IsConnected: true, AddOnsRunHere: true }) _ = ReadAsync();
        });
    }

    /// <summary>The move controls follow the link; offline, says where the list comes from.</summary>
    private void ShowLink()
    {
        OnPropertyChanged(nameof(CanMove));
        OnPropertyChanged(nameof(ShowMove));
        Refresh();
        if (_link is { IsConnected: true }) return;
        Status = (IsLive ? "Lost the connection: showing the last read from the game" : "From the save" +
                     (Groups.Any(g => g.Seats.Any(k => k.DutyNote is not null)) ? ", with duty as last read from the game" : "")) +
                 ". Connect to KSP to see who's on duty now and to move crew.";
    }

    private bool IsShipPart(CrewPart p) => p.Craft.Length > 0 && p.Craft != _mainCraft && _isShip(p.Craft);

    /// <summary>A part's name within its group: a station module's (not a ship's) gets its module name after it.</summary>
    private string PartName(CrewPart p) =>
        p.Craft == _mainCraft || p.Craft.Length == 0 || IsShipPart(p) ? p.Title : $"{p.Title} ({StationViewModel.ShortName(p.Craft)})";

    /// <summary>A part's name anywhere in the stack (in the move list): a ship's part says which ship.</summary>
    private string FullName(CrewPart p) => IsShipPart(p) ? $"{p.Craft} › {p.Title}" : PartName(p);

    private static string Seats(IReadOnlyList<CrewPart> parts, Func<CrewPart, string> name)
    {
        var seats = parts.Sum(p => p.Seats);
        var free = parts.Where(p => p.FreeSeats > 0).ToList();
        return $"{seats} seat{(seats == 1 ? "" : "s")} in {parts.Count} part{(parts.Count == 1 ? "" : "s")}, " +
               (free.Count == 0 ? "none free." : $"{free.Sum(p => p.FreeSeats)} free: {string.Join(", ", free.Select(p => $"{name(p)} {p.FreeSeats}"))}.");
    }

    private (string Duty, string Note) DutyOf(AboardKerbal k)
    {
        if (IsLive) return (k.Job.Length > 0 ? k.Job : "off duty", "");
        if (_memory?.Of(k.Name) is not { } known) return ("—", "");
        var when = known.Ut is { } ut ? $"Read from the game {Core.GameCalendar.Kerbin.FormatDate(ut)}." : "Last read from the game.";
        return ((known.Job.Length > 0 ? known.Job : "off duty") + " (last known)", when + " Connect to KSP to see it now.");
    }

    private void Build()
    {
        Groups.Clear();
        var station = _parts.Where(p => !IsShipPart(p)).ToList();
        var ships = _parts.Where(IsShipPart).GroupBy(p => p.Craft).ToList();
        var stationTitle = ships.Count > 0 ? "Station" : _mainCraft;
        if (station.Count > 0) Groups.Add(Group(stationTitle, station, false));
        foreach (var ship in ships) Groups.Add(Group(ship.Key, ship.ToList(), true));
        OnPropertyChanged(nameof(HasKerbals));
        OnPropertyChanged(nameof(HasSeats));
        OnPropertyChanged(nameof(SeatsText));
        OnPropertyChanged(nameof(ShowGroupTitles));

        CrewGroup Group(string title, IReadOnlyList<CrewPart> parts, bool isShip)
        {
            var rows = new List<CrewSeatRow>();
            var all = _parts.Select(p => (Part: p, Place: PlaceOf(p))).ToList();
            foreach (var part in parts)
            {
                var place = PlaceOf(part);
                var jobs = SeatJobs.For(part, place);
                var jobsText = jobs.Count == 0 ? "—" : string.Join(", ", jobs.Select(j => $"{j.Title} ({j.Trait.ToLowerInvariant()})"));
                // Its own craft's seats first, then the station's, then the other ships'; controls first within each.
                var moves = _parts.Where(p => p.PartId != part.PartId && p.FreeSeats > 0 && p.PartId.Length > 0)
                    .OrderBy(p => p.Craft == part.Craft ? 0 : IsShipPart(p) ? 2 : 1).ThenBy(p => p.Craft).ThenBy(p => p.Command ? 0 : 1)
                    .Select(p => new CrewSeatChoice(p.PartId, $"{FullName(p)}, {p.FreeSeats} free{(p.Command ? ", has controls" : p.Lab ? ", lab" : "")}", FullName(p)))
                    .ToList();
                var name = PartName(part);
                for (var i = 0; i < part.Crew.Count; i++)
                {
                    var k = part.Crew[i];
                    var (duty, note) = DutyOf(k);
                    rows.Add(new CrewSeatRow(name, $"seat {i + 1} of {part.Seats}", k, duty, note, jobsText, SeatJobs.Advice(k, part, place, all), moves));
                }
                if (part.FreeSeats > 0)
                {
                    var first = part.Crew.Count + 1;
                    var seats = part.FreeSeats == 1 ? $"seat {first} of {part.Seats}" : $"seats {first}–{part.Seats}";
                    rows.Add(new CrewSeatRow(name, seats, null, "", "", jobsText, null, [])
                    {
                        Occupant = part.FreeSeats == 1 ? "free" : $"{part.FreeSeats} free",
                    });
                }
            }
            var aboard = rows.Count(r => !r.IsFree) is var n && n == 0 ? "nobody aboard" : $"{n} aboard";
            var heading = isShip ? $"{title} · docked ship · {aboard}" : $"{title} · {aboard}";
            return new CrewGroup(heading, Seats(parts, PartName), isShip, rows);
        }
    }

    /// <summary>A part's place for its jobs: a docked ship's, the station's own, or a craft that isn't a station.</summary>
    private SeatPlace PlaceOf(CrewPart p) => IsShipPart(p) ? SeatPlace.DockedShip : _isStation ? SeatPlace.Station : SeatPlace.Craft;

    private async Task ReadAsync()
    {
        if (_link is not { IsConnected: true } link || _busy) return;
        _busy = true;
        Refresh();
        try
        {
            var live = await link.CrewAboardAsync(_vesselId);
            if (live.Count == 0)
            {
                Status = "The game doesn't have this craft (it may have been recovered, or the save is older than the game).";
                return;
            }
            var same = IsLive && Signature(live) == Signature(_parts);
            _parts = live;
            IsLive = true;
            _memory?.Remember(live.SelectMany(p => p.Crew), _now());
            if (!same) Build(); // unchanged: leave the rows (and any pick in them) as they are
            Status = "";
        }
        catch (KRPC.Client.RPCException)
        {
            Status = "The add-on in KSP is older than this app: install it again to move crew from here.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException)
        {
            Status = "Couldn't read the game: " + ex.Message;
        }
        finally
        {
            _busy = false;
            OnPropertyChanged(nameof(CanMove));
            OnPropertyChanged(nameof(ShowMove));
            Refresh();
        }
    }

    private async Task MoveAsync(CrewSeatRow row)
    {
        if (_link is not { IsConnected: true } link || row.MoveTo is not { } to) return;
        _busy = true;
        Refresh();
        try
        {
            var why = await link.MoveCrewAsync(_vesselId, row.Name, to.PartId);
            Status = why.Length > 0 ? why : $"{row.Name} moved to {to.Name}.";
        }
        catch (KRPC.Client.RPCException)
        {
            Status = "The add-on in KSP is older than this app: install it again to move crew from here.";
            return;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException)
        {
            Status = "The game didn't take it: " + ex.Message;
            return;
        }
        finally
        {
            _busy = false;
        }
        var said = Status;
        await ReadAsync();
        if (Status.Length == 0) Status = said;
    }

    /// <summary>Who sits where and their jobs, as one string, to tell whether a read changed anything.</summary>
    private static string Signature(IEnumerable<CrewPart> parts) =>
        string.Join("|", parts.Select(p => $"{p.PartId}:{p.Seats}:{p.Craft}:{string.Join(",", p.Crew.Select(k => k.Name + "=" + k.Job))}"));

    private static void Refresh() => System.Windows.Input.CommandManager.InvalidateRequerySuggested();
}
