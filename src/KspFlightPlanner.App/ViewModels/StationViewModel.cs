using System.IO;
using System.Collections.ObjectModel;
using System.Windows.Threading;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>One docking port in the docking map: its number on its piece, size, what's on it and who may dock there.</summary>
/// <param name="Mark">■ docked, □ free, ─ built in (joined in the editor), · anything else.</param>
public sealed record StationPortRow(string Number, string Size, string Mark, string State, string Access, bool IsDocked, string Heading);

/// <summary>A block of the docking map: the core, a module or a craft parked there, with its ports.</summary>
public sealed record StationPieceRow(string Name, string Kind, string Line, string Fuel, IReadOnlyList<StationPortRow> Ports)
{
    public bool IsCraft => Kind == "CRAFT";
}

/// <summary>A craft parked at the station: where, its Δv, fuel and crew (for the Station summary and the ports table).</summary>
public sealed record ParkedRow(string Craft, string Where, string DeltaV, string Fuel, string Crew);

/// <summary>A route-craft setting for a port, as the dropdown shows it.</summary>
public sealed record PortAccessOption(string Value, string Name)
{
    public static readonly IReadOnlyList<PortAccessOption> All =
    [
        new("Any", "Any craft"), new("CrewSupplies", "Crew & supplies only"), new("Tankers", "Tankers only"), new("Closed", "No route craft"),
    ];

    public override string ToString() => Name;
}

/// <summary>
/// One of the station's own ports that's free or has a craft on it (ports joining a module to the station, and ports built
/// in, are left out): its number, the piece it's on, its route-craft setting (changed through the game while connected),
/// and what's docked there.
/// </summary>
public sealed class StationPortTableRow(StationViewModel owner, StationPort port, string on, ParkedRow? craft) : ObservableObject
{
    private PortAccessOption _access = PortAccessOption.All.FirstOrDefault(o => o.Value == port.Access) ?? PortAccessOption.All[0];

    public string Number => port.Number.ToString();
    public string On => on;
    public string Size => port.Size;
    public string Heading => port.Heading;
    public string Name => port.Name;
    public string PartPersistentId => port.PartPersistentId;

    private string _facesNow = "";
    private string _approach = "";

    /// <summary>The navball direction it faces right now and how far off, like "radial out · 8°"; empty offline.</summary>
    public string FacesNow { get => _facesNow; private set => SetProperty(ref _facesNow, value); }

    /// <summary>How to come in: from that side, pointing your ship the opposite way on the navball.</summary>
    public string Approach { get => _approach; private set => SetProperty(ref _approach, value); }

    internal void SetFacing(PortFacing? facing)
    {
        // The game's own setting wins over the save's (the save only catches up when KSP writes it).
        if (facing?.Access is { } live && live != _access.Value && DateTime.UtcNow - _pickedAt > TimeSpan.FromSeconds(8) && PortAccessOption.All.FirstOrDefault(o => o.Value == live) is { } now)
        {
            _access = now;
            OnPropertyChanged(nameof(Access));
            OnPropertyChanged(nameof(AccessText));
        }
        if (facing is null)
        {
            FacesNow = "";
            Approach = "";
            return;
        }
        var (way, opposite, off) = facing.Nearest;
        FacesNow = off < 1 ? way : $"{way} · {off:0}°";
        Approach = $"point {opposite}";
    }
    public bool IsFree => craft is null;
    public string Docked => craft?.Craft ?? "free";
    public string DeltaV => craft?.DeltaV ?? "";
    public string Fuel => craft?.Fuel ?? "";
    public string Crew => craft is null ? "" : craft.Crew;
    public bool HasSetting => port.Access is not null;
    public IReadOnlyList<PortAccessOption> Choices => PortAccessOption.All;
    public string AccessText => HasSetting ? _access.Name : "—";

    /// <summary>Who may dock here; picking another tells the game (the save shows it once KSP writes it again).</summary>
    public PortAccessOption Access
    {
        get => _access;
        set
        {
            if (value is null || value == _access) return;
            var before = _access;
            _access = value;
            _pickedAt = DateTime.UtcNow; // a read already on its way has the old setting: don't let it put that back
            OnPropertyChanged();
            OnPropertyChanged(nameof(AccessText));
            owner.SetAccess(this, port, value, before);
        }
    }

    private DateTime _pickedAt = DateTime.MinValue;

    internal void Revert(PortAccessOption before)
    {
        _access = before;
        OnPropertyChanged(nameof(Access));
        OnPropertyChanged(nameof(AccessText));
    }
}

/// <summary>One fuel's gauge on the refuel panel.</summary>
public sealed record FuelGaugeRow(string Name, string Text, double Fraction);

/// <summary>A piece on the refuel panel: whether it's a station tank (tickable), and for a craft its Δv, fuel and pump.</summary>
public sealed class RefuelPieceRow(StationViewModel owner, RefuelPiece piece, string? role) : ObservableObject
{
    private RefuelPiece piece = piece;
    private string? role = role;

    /// <summary>The same piece read again: only what changed is redrawn, so the 5-second read doesn't blink the table.</summary>
    internal void Update(RefuelPiece now, string? nowRole)
    {
        if (now == piece && nowRole == role) return;
        var before = (Type, IsCraft, DeltaV, Fuel, Pump, MarkNote, IsStationTank, CanTick);
        piece = now;
        role = nowRole;
        if (before.Type != Type) OnPropertyChanged(nameof(Type));
        if (before.IsCraft != IsCraft) OnPropertyChanged(nameof(IsCraft));
        if (before.DeltaV != DeltaV) OnPropertyChanged(nameof(DeltaV));
        if (before.Fuel != Fuel) OnPropertyChanged(nameof(Fuel));
        if (before.Pump != Pump) OnPropertyChanged(nameof(Pump));
        if (before.MarkNote != MarkNote) OnPropertyChanged(nameof(MarkNote));
        if (before.IsStationTank != IsStationTank) OnPropertyChanged(nameof(IsStationTank));
        if (before.CanTick != CanTick) OnPropertyChanged(nameof(CanTick));
        OnPropertyChanged(nameof(TickNote));
    }

    internal void PumpingChanged() => OnPropertyChanged(nameof(CanTick));

    public string Name => piece.Name;
    public string Type => (role ?? piece.Type) + (piece.PadNumber is { } pad ? $", on pad {pad}" : "");
    public bool IsCraft => !piece.IsStation;
    public string DeltaV => IsCraft ? Units.Dv(piece.DeltaV) : "";
    public string Fuel => StationViewModel.Short(piece.Fuel);
    public string Pump => IsCraft && piece.PumpKgS > 0 ? $"{piece.PumpKgS:0.#} kg/s via {piece.Through}" : "";
    public string MarkNote => piece.Mark is null ? "by the rule" : "your choice";

    /// <summary>Its fuel is the station's (the Refueler pumps to and from these). Ticking it tells the game and the planner.</summary>
    public bool IsStationTank
    {
        get => piece.IsStation;
        set { if (value != piece.IsStation) owner.SetStationTank(piece.Name, value); }
    }

    public bool CanTick => !owner.AnyPumping && piece.PadNumber is null && piece.Through.Length > 0; // the core is always the station's

    /// <summary>What the tick means for this row.</summary>
    public string TickNote => piece.Through.Length == 0 ? "The station's own tanks: always used."
        : piece.PadNumber is not null ? "Standing on one of its landing pads: a craft of its own, to fill or unload through the pad's fuel line."
        : IsStationTank ? "Ticked: its tanks count as the station's, so a fill can take from them. Untick to fill or unload it instead."
        : "Unticked: a craft of its own, to fill or unload. Tick to use its tanks as the station's.";
}

/// <summary>
/// The station part of a Vessel page (docs/VESSELS.md "Stations"): a docking map of the core, its modules and the craft
/// parked there, port by port, read from the save; the station's fuel; and the Refueler's controls through the live link,
/// so fuel can be moved from the app as from the in-game Station window.
/// </summary>
public sealed class StationViewModel : ObservableObject
{
    private readonly SavedVessel _stack;
    private readonly KspLink? _link;
    private readonly Action<string, bool?>? _setChoice;
    // Every call to the game runs on KSP's main thread, so the page asks little: one refuel read and one direction read
    // (each a single call for the whole stack) every 5 s, the refuel read every 2 s only while fuel is moving, and
    // nothing while the page isn't shown. docs/VESSELS.md "Live approach direction".
    private static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PumpingEvery = TimeSpan.FromSeconds(2);
    private readonly DispatcherTimer _timer = new() { Interval = IdleEvery };
    private DateTime _directionsAt = DateTime.MinValue;
    private bool _polling;
    private bool _noDirections;
    private bool _namesSent;
    private readonly IReadOnlyList<StationPort> _allPorts;
    private RefuelStack? _live;
    private string _status = "";
    private string? _craft;
    private bool _unload;
    private string _keepText = "300";
    private string _keepMonoText = "50";
    private bool _busy;
    private readonly Dictionary<string, string> _roles = [];

    /// <param name="choice">The player's "counts as" by docked vessel name (true: a craft).</param>
    /// <param name="setChoice">Stores a new "counts as" (true: a craft; null: the rule).</param>
    /// <param name="roleOf">What each vessel is for: the player's role, else KSP's type (as the Vessels pane shows it).</param>
    public StationViewModel(SavedVessel stack, PartCatalog catalog, Func<string, bool?> choice, KspLink? link, Action<string, bool?>? setChoice,
        Func<SavedVessel, string>? roleOf = null)
    {
        _stack = stack;
        _link = link;
        _setChoice = setChoice;
        _timer.Tick += async (_, _) => await RefreshAsync();
        StartCommand = new RelayCommand(async () => await StartAsync(), () => CanStart);
        StopCommand = new RelayCommand(async () => await StopAsync(), () => IsPumping && !_busy);
        RefreshCommand = new RelayCommand(async () => await RefreshAsync(), () => _link is not null);

        var pieces = StationLayout.Pieces(stack, choice);
        var ports = StationLayout.Ports(stack, choice);
        _allPorts = ports;
        var analysis = pieces.Select(p => VesselAnalysis.Analyze(p.Craft, catalog)).ToList();
        VesselReport report(StationPiece p) => analysis[pieces.ToList().IndexOf(p)];

        Pieces = pieces.Select(p =>
        {
            var r = report(p);
            var crew = p.Craft.Crew.Count();
            var kind = p.IsCore ? "CORE" : p.IsCraft ? "CRAFT" : "MODULE";
            var role = roleOf?.Invoke(p.IsCore ? stack : p.Craft) ?? Capitalize(SaveImport.TypeText(p.Type));
            _roles.TryAdd(p.Name, role);
            var line = $"{role} · {p.Craft.Parts.Count} parts · {Units.Tonnes(r.WetMassT)}" +
                       (crew > 0 ? $" · {crew} aboard" : "") +
                       (p.IsCraft && r.Engines.Any(e => e.CountedForDeltaV) ? $" · Δv {Units.Dv(r.DeltaVVacuum)}" : "");
            var own = ports.Where(x => x.Piece == p.Name).Select(PortRow).ToList();
            return new StationPieceRow(p.Name, kind, line, Short(FuelOf(p.Craft)), own);
        }).ToList();

        Parked = pieces.Where(p => p.IsCraft).Select(p =>
        {
            var r = report(p);
            var at = ports.FirstOrDefault(x => x.Piece == p.Name && x.IsDocked);
            var crew = p.Craft.Crew.ToList();
            return new ParkedRow(p.Name, at is null ? (p.Docked?.ByHose == true ? "KAS hose" : "?") : $"{at.DockedPiece} ({at.Size})",
                r.Engines.Any(e => e.CountedForDeltaV) ? Units.Dv(r.DeltaVVacuum) : "—", Short(FuelOf(p.Craft)),
                crew.Count == 0 ? "—" : string.Join(", ", crew));
        }).ToList();

        var stationPieces = pieces.Where(p => !p.IsCraft).ToList();
        var craftNames = pieces.Where(p => p.IsCraft).Select(p => p.Name).ToHashSet();
        PortTable = StationLayout.Open(ports, pieces)
            .Select(x => new StationPortTableRow(this, x, x.Piece == stack.Name ? "Core" : ShortName(x.Piece),
                x.DockedPiece is { } d ? Parked.FirstOrDefault(c => c.Craft == d) : null))
            .ToList();
        var stationPorts = ports.Where(x => stationPieces.Any(p => p.Name == x.Piece)).ToList();
        var crewAboard = pieces.Sum(p => p.Craft.Crew.Count());
        var stationFuel = Sum(stationPieces.Select(p => FuelOf(p.Craft)));
        Summary =
        [
            new("Modules", stationPieces.Count == 1 ? "none (core only)" : string.Join(", ", stationPieces.Skip(1).Select(p => p.Name))),
            new("Craft parked", Parked.Count == 0 ? "none" : string.Join(", ", Parked.Select(p => p.Craft))),
            new("Station ports", $"{stationPorts.Count(x => x.IsDocked)} in use, {stationPorts.Count(x => x.IsFree)} free" +
                                 (stationPorts.Any(x => x.IsBuiltIn) ? $", {stationPorts.Count(x => x.IsBuiltIn)} built in" : "")),
            new("Crew aboard", crewAboard == 0 ? "none" : crewAboard.ToString()),
        ];
        StationFuel = Gauges(stationFuel);
    }

    public IReadOnlyList<StationPieceRow> Pieces { get; }
    public IReadOnlyList<ParkedRow> Parked { get; }
    public bool HasParked => Parked.Count > 0;

    /// <summary>The station's own ports that are free or have a craft on them.</summary>
    public IReadOnlyList<StationPortTableRow> PortTable { get; }
    public bool HasPortTable => PortTable.Count > 0;

    private string _portStatus = "";
    private bool _isSnapshot;

    /// <summary>True while the report image is taken: settings show as text, not dropdowns.</summary>
    public bool IsSnapshot
    {
        get => _isSnapshot;
        set
        {
            if (SetProperty(ref _isSnapshot, value)) OnPropertyChanged(nameof(ShowAccessPicker));
        }
    }

    /// <summary>Port settings are dropdowns: connected, and not in the report image.</summary>
    public bool ShowAccessPicker => CanSetAccess && !IsSnapshot;

    /// <summary>How the last change of a port's setting went.</summary>
    public string PortStatus { get => _portStatus; private set => SetProperty(ref _portStatus, value); }

    /// <summary>Changing a port's setting needs the game.</summary>
    public bool CanSetAccess => _link is { IsConnected: true };

    public IReadOnlyList<Fact> Summary { get; }

    /// <summary>The station's fuel (core and modules) as the save has it, or as the game has it once read.</summary>
    public IReadOnlyList<FuelGaugeRow> StationFuel { get; private set; }

    // ---------------- Refuelling (live) ----------------

    public bool CanRefuel => _link is not null;
    public bool IsLive => _live is not null;
    public ObservableCollection<RefuelPieceRow> RefuelPieces { get; } = [];
    public IReadOnlyList<string> Crafts { get; private set; } = [];
    public bool HasCrafts => Crafts.Count > 0;

    /// <summary>The craft to fill or unload.</summary>
    public string? Craft
    {
        get => _craft;
        set
        {
            if (!SetProperty(ref _craft, value)) return;
            foreach (var name in new[] { nameof(CraftFuel), nameof(IsPumping), nameof(CanStart), nameof(JobText), nameof(OthersText) }) OnPropertyChanged(name);
            if (_live is not null) Status = NoteText;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    public IReadOnlyList<FuelGaugeRow> CraftFuel =>
        _live?.Pieces.FirstOrDefault(p => p.Name == _craft) is { } c ? Gauges(c.Fuel) : [];

    public bool Fill { get => !_unload; set { if (value) Unload = false; } }

    public bool Unload
    {
        get => _unload;
        set
        {
            if (!SetProperty(ref _unload, value)) return;
            OnPropertyChanged(nameof(Fill));
        }
    }

    /// <summary>Unloading stops when the craft is down to this Δv (m/s).</summary>
    public string KeepText { get => _keepText; set => SetProperty(ref _keepText, value); }

    /// <summary>Unloading: the monopropellant left in the craft for its RCS (units); a docking trip needs some.</summary>
    public string KeepMonoText { get => _keepMonoText; set => SetProperty(ref _keepMonoText, value); }

    /// <summary>The picked craft is being filled or unloaded. Others there can be at the same time (<see cref="AnyPumping"/>).</summary>
    public bool IsPumping => Job is not null;
    public bool AnyPumping => _live?.Jobs.Count > 0;
    private RefuelJob? Job => _live?.JobOf(_craft);
    private string NoteText => Job is not null ? "" : _live?.NoteOf(_craft) ?? "";
    public bool CanStart => IsLive && !IsPumping && HasCrafts && _craft is not null && !_busy;

    /// <summary>What the pump is doing or last did, or why it can't.</summary>
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>The other craft being pumped here; "" when there's none.</summary>
    public string OthersText => _live is null ? "" : string.Join(" ", _live.Jobs.Where(j => j.Craft != _craft)
        .Select(j => $"{j.Craft} is {(j.Waiting ? "waiting to be " + (j.Unload ? "unloaded" : "filled") : j.Unload ? "being unloaded" : "being filled")} too, {j.KgLeft:N0} kg to go."));

    /// <summary>At a base: whether it makes fuel, and what stops or slows it.</summary>
    public string BaseText => _live?.Base is not { } b ? "" :
        (b.MakesFuel ? $"The base makes fuel from {b.OrePerS:0.##} ore/s" + (b.Problems.Length > 0 ? $"; {b.Problems}" : "") : "The base isn't making fuel" + (b.Problems.Length > 0 ? $": {b.Problems}" : "")) +
        (b.IsNow ? "." : ", when you were last there.");

    public string JobText => Job is not { } job ? "" :
        job.Waiting ? $"{(job.Unload ? "Unloading" : "Filling")} {job.Craft} is {job.Doing} It carries on by itself once that's put right; {job.KgLeft:N0} kg to go." :
        $"{(job.Unload ? $"Unloading {job.Craft} into the station, keeping {job.KeepDv:N0} m/s" + (job.KeepMono > 0 ? $" and {job.KeepMono:N0} monopropellant" : "") : job.Doing.Length > 0 ? $"Filling {job.Craft} on its pad, {job.Doing}" : $"Filling {job.Craft} from the station")}: " +
        $"{job.KgLeft:N0} kg to go" + (job.SecondsLeft is { } s ? $", about {Units.Duration(s)} at {job.PumpKgS:0.##} kg/s (game time)" : "") +
        ". It carries on with the app closed, on rails and through time warp.";

    public RelayCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand RefreshCommand { get; }

    /// <summary>Tells the game a port's new setting; puts the old one back if it doesn't take.</summary>
    internal async void SetAccess(StationPortTableRow row, StationPort port, PortAccessOption access, PortAccessOption before)
    {
        if (_link is not { IsConnected: true })
        {
            row.Revert(before);
            PortStatus = "Connect to KSP to change a port's setting.";
            return;
        }
        try
        {
            var why = await _link.SetPortAccessAsync(_stack.Id, port.PartPersistentId, access.Value);
            if (why.Length > 0) row.Revert(before);
            PortStatus = why.Length > 0 ? why : $"Port {port.Number} now takes {access.Name.ToLowerInvariant()}.";
        }
        catch (Exception ex) when (ex is KRPC.Client.RPCException or InvalidOperationException or System.IO.IOException)
        {
            row.Revert(before);
            PortStatus = ex is KRPC.Client.RPCException ? "The add-on in KSP is older than this app: install it again to change port settings from here."
                : "The game didn't take it: " + ex.Message;
        }
    }

    /// <summary>"Kerb Station - Electrical" → "Electrical": the part after the last " - ", else the whole name.</summary>
    internal static string ShortName(string name) => name.LastIndexOf(" - ", StringComparison.Ordinal) is var i and > 0 ? name[(i + 3)..] : name;

    /// <summary>Called by the view while the page is shown: reads the game now and every 5 s (2 s while fuel moves).</summary>
    public async void Activate()
    {
        if (_link is null) return;
        _directionsAt = DateTime.MinValue;
        _timer.Start();
        await RefreshAsync();
    }

    public void Deactivate() => _timer.Stop();

    private async Task RefreshAsync()
    {
        if (_link is null || _busy || _polling) return;
        _polling = true;
        try
        {
            await RefuelAsync();
            if (DateTime.UtcNow - _directionsAt >= IdleEvery - TimeSpan.FromMilliseconds(250)) await DirectionsAsync();
        }
        finally
        {
            _polling = false;
            _timer.Interval = AnyPumping ? PumpingEvery : IdleEvery;
        }
    }

    private string _directionNote = "";

    /// <summary>Where the live approach directions stand: on rails, SAS holding, drifting, or why there are none.</summary>
    public string DirectionNote { get => _directionNote; private set => SetProperty(ref _directionNote, value); }

    /// <summary>One read of every port's facing against the orbit, for the Approach column.</summary>
    private async Task DirectionsAsync()
    {
        _directionsAt = DateTime.UtcNow;
        if (_link is null || !HasPortTable || _noDirections) return;
        if (!_link.IsConnected)
        {
            foreach (var row in PortTable) row.SetFacing(null);
            DirectionNote = "Connect to KSP to see which way each port faces right now.";
            return;
        }
        try
        {
            var live = await _link.PortDirectionsAsync(_stack.Id);
            if (live is not null && !_namesSent) await SendNamesAsync();
            foreach (var row in PortTable) row.SetFacing(live?.Ports.GetValueOrDefault(row.PartPersistentId));
            DirectionNote = live is null ? "The station isn't in the game right now, so there's no live direction."
                : live.Held ? $"Live from the game every 5 s. SAS is holding {SasName(live.Sas)}, so these stay put."
                : live.Loaded ? "Live from the game every 5 s. SAS isn't holding an orbit direction, so the station drifts: check again on final approach."
                : "Live from the game every 5 s. On rails the station keeps its attitude, so these turn slowly as it goes round its orbit.";
        }
        catch (Exception ex) when (ex is KRPC.Client.RPCException or InvalidOperationException or System.IO.IOException)
        {
            foreach (var row in PortTable) row.SetFacing(null);
            if (ex is KRPC.Client.RPCException) _noDirections = true; // an older add-on: don't keep asking
            DirectionNote = ex is KRPC.Client.RPCException ? "The add-on in KSP is older than this app: install it again to see live port directions."
                : "Couldn't read the ports from the game: " + ex.Message;
        }
    }

    /// <summary>
    /// Once per page open, while connected: puts the ports' names on their right-click menus in the game, where the
    /// game's name differs from ours (a port no longer open loses its name). Nothing is sent when they already match.
    /// </summary>
    private async Task SendNamesAsync()
    {
        _namesSent = true;
        var changes = _allPorts.Where(p => p.Access is not null && p.GameName != p.Name && p.PartPersistentId.Length > 0)
            .Select(p => (p.PartPersistentId, p.Name)).ToList();
        if (changes.Count == 0 || _link is null) return;
        try { await _link.SetPortNamesAsync(_stack.Id, changes); }
        catch (Exception ex) when (ex is KRPC.Client.RPCException or InvalidOperationException or System.IO.IOException) { }
    }

    private static string SasName(string mode) => mode switch
    {
        "RadialIn" => "radial in", "RadialOut" => "radial out", "Antinormal" => "anti-normal", _ => mode.ToLowerInvariant(),
    };

    private async Task RefuelAsync()
    {
        if (_link is null) return;
        if (!_link.IsConnected)
        {
            SetLive(null);
            OnPropertyChanged(nameof(CanSetAccess));
            OnPropertyChanged(nameof(ShowAccessPicker));
            Status = "Connect to KSP (KSP › Connect) to move fuel. The figures above are from the save.";
            return;
        }
        try
        {
            var live = await _link.RefuelStackAsync(_stack.Id);
            SetLive(live);
            Status = live is null ? "The station isn't in the game right now (another save loaded?)."
                : NoteText;
        }
        catch (Exception ex) when (ex is KRPC.Client.RPCException or InvalidOperationException or System.IO.IOException)
        {
            SetLive(null);
            Status = ex is KRPC.Client.RPCException ? "The add-on in KSP is older than this app: install it again (-p:Install=true) to move fuel from here."
                : "Couldn't read the station from the game: " + ex.Message;
        }
    }

    private void SetLive(RefuelStack? live)
    {
        // Read every 5 s: raise only what changed, and keep the rows, so nothing on screen blinks.
        var before = (IsLive, HasCrafts, Craft: _craft, CraftFuel, IsPumping, AnyPumping, CanStart, JobText, OthersText, BaseText, CanSetAccess, ShowAccessPicker);
        _live = live;

        var pieces = Shown(live);
        if (RefuelPieces.Select(r => r.Name).SequenceEqual(pieces.Select(p => p.Name)))
            for (var i = 0; i < pieces.Count; i++) RefuelPieces[i].Update(pieces[i], i == 0 ? null : _roles.GetValueOrDefault(pieces[i].Name));
        else
        {
            RefuelPieces.Clear();
            for (var i = 0; i < pieces.Count; i++) RefuelPieces.Add(new RefuelPieceRow(this, pieces[i], i == 0 ? null : _roles.GetValueOrDefault(pieces[i].Name)));
        }

        var crafts = pieces.Where(p => !p.IsStation).Select(p => p.Name).ToList();
        if (!crafts.SequenceEqual(Crafts))
        {
            Crafts = crafts;
            OnPropertyChanged(nameof(Crafts));
        }
        if (!Crafts.Contains(_craft)) _craft = live?.Jobs.Select(j => j.Craft).FirstOrDefault(Crafts.Contains) ?? Crafts.FirstOrDefault();

        if (live is not null)
        {
            var gauges = Gauges(live.Station);
            if (!gauges.SequenceEqual(StationFuel))
            {
                StationFuel = gauges;
                OnPropertyChanged(nameof(StationFuel));
            }
        }

        if (before.IsLive != IsLive) OnPropertyChanged(nameof(IsLive));
        if (before.HasCrafts != HasCrafts) OnPropertyChanged(nameof(HasCrafts));
        if (before.Craft != _craft) OnPropertyChanged(nameof(Craft));
        if (!before.CraftFuel.SequenceEqual(CraftFuel)) OnPropertyChanged(nameof(CraftFuel));
        if (before.IsPumping != IsPumping) OnPropertyChanged(nameof(IsPumping));
        if (before.AnyPumping != AnyPumping)
        {
            OnPropertyChanged(nameof(AnyPumping));
            foreach (var row in RefuelPieces) row.PumpingChanged();
        }
        if (before.CanStart != CanStart) OnPropertyChanged(nameof(CanStart));
        if (before.JobText != JobText) OnPropertyChanged(nameof(JobText));
        if (before.OthersText != OthersText) OnPropertyChanged(nameof(OthersText));
        if (before.BaseText != BaseText) OnPropertyChanged(nameof(BaseText));
        if (before.CanSetAccess != CanSetAccess) OnPropertyChanged(nameof(CanSetAccess));
        if (before.ShowAccessPicker != ShowAccessPicker) OnPropertyChanged(nameof(ShowAccessPicker));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>
    /// The rows of the tanks list, as the in-game Refueler has them: the station's core, then every docked vessel, modules
    /// included, each with its own tick.
    /// </summary>
    private static IReadOnlyList<RefuelPiece> Shown(RefuelStack? live) =>
        live is null || live.Pieces.Count == 0 ? [] : [live.Pieces[0] with { Type = "Station" }, .. live.Pieces.Skip(1)];

    private async Task StartAsync()
    {
        if (_link is null || _craft is null) return;
        double keep = 0;
        if (_unload && !double.TryParse(_keepText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out keep))
        {
            Status = "Type the Δv to keep in m/s.";
            return;
        }
        double keepMono = 0;
        if (_unload && !double.TryParse(_keepMonoText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out keepMono))
        {
            Status = "Type the monopropellant to keep, in units.";
            return;
        }
        await Busy(async () =>
        {
            var why = await _link.StartRefuelAsync(_stack.Id, _craft, _unload, Math.Max(0, keep), Math.Max(0, keepMono));
            Status = why;
        });
    }

    private Task StopAsync() => _link is null || _craft is not { } craft ? Task.CompletedTask : Busy(async () => await _link.StopRefuelAsync(_stack.Id, craft));

    /// <summary>Ticks or unticks a piece as one of the station's tanks: in the game for the Refueler, and as its "counts as" in the planner.</summary>
    internal async void SetStationTank(string name, bool station)
    {
        if (_link is null) return;
        await Busy(async () =>
        {
            await _link.SetRefuelMarkAsync(name, station);
            _setChoice?.Invoke(name, !station);
        });
    }

    private async Task Busy(Func<Task> work)
    {
        _busy = true;
        OnPropertyChanged(nameof(CanStart));
        try { await work(); }
        catch (Exception ex) when (ex is KRPC.Client.RPCException or InvalidOperationException or System.IO.IOException)
        {
            Status = "The game didn't take it: " + ex.Message;
        }
        finally
        {
            _busy = false;
        }
        await RefreshAsync();
    }

    // ---------------- Helpers ----------------

    private static StationPortRow PortRow(StationPort p) => new(
        p.Number.ToString(),
        p.Size,
        p.IsDocked ? "■" : p.IsFree ? "□" : p.IsBuiltIn ? "─" : "·",
        p.IsDocked ? p.DockedPiece! : p.IsFree ? "free" : p.IsBuiltIn ? "built in (joined in the editor)" : p.State.ToLowerInvariant(),
        p.Access switch { "CrewSupplies" => "crew & supplies", "Tankers" => "tankers only", "Closed" => "no route craft", null => "", _ => "any craft" },
        p.IsDocked,
        p.Name.Length > 0 ? $"{p.Name} · {p.Heading}" : p.Heading);

    private static FuelLevels FuelOf(SavedVessel craft)
    {
        double Held(string name) => craft.Parts.SelectMany(p => p.Resources).Where(r => r.Name == name).Sum(r => r.Amount);
        double Room(string name) => craft.Parts.SelectMany(p => p.Resources).Where(r => r.Name == name).Sum(r => r.MaxAmount);
        return new FuelLevels(Held("LiquidFuel"), Room("LiquidFuel"), Held("Oxidizer"), Room("Oxidizer"), Held("MonoPropellant"), Room("MonoPropellant"));
    }

    private static FuelLevels Sum(IEnumerable<FuelLevels> all) => all.Aggregate(FuelLevels.None, (a, b) => new FuelLevels(
        a.LiquidFuel + b.LiquidFuel, a.LiquidFuelMax + b.LiquidFuelMax, a.Oxidizer + b.Oxidizer, a.OxidizerMax + b.OxidizerMax, a.Mono + b.Mono, a.MonoMax + b.MonoMax));

    private static IReadOnlyList<FuelGaugeRow> Gauges(FuelLevels f) =>
        new[] { ("Liquid fuel", f.LiquidFuel, f.LiquidFuelMax), ("Oxidizer", f.Oxidizer, f.OxidizerMax), ("Monopropellant", f.Mono, f.MonoMax) }
            .Where(x => x.Item3 > 0)
            .Select(x => new FuelGaugeRow(x.Item1, $"{x.Item2:N0} / {x.Item3:N0}  {x.Item2 / x.Item3:0%}", x.Item2 / x.Item3))
            .ToList();

    /// <summary>"LF 1,200/2,880 · Ox 1,466/3,520 · Mono 40/750"; "no fuel" when it holds none.</summary>
    internal static string Short(FuelLevels f)
    {
        var bits = new List<string>();
        if (f.LiquidFuelMax > 0) bits.Add($"LF {f.LiquidFuel:N0}/{f.LiquidFuelMax:N0}");
        if (f.OxidizerMax > 0) bits.Add($"Ox {f.Oxidizer:N0}/{f.OxidizerMax:N0}");
        if (f.MonoMax > 0) bits.Add($"Mono {f.Mono:N0}/{f.MonoMax:N0}");
        return bits.Count == 0 ? "no fuel" : string.Join(" · ", bits);
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
