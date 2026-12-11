using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

public sealed record Fact(string Label, string Value);

/// <summary>Formatted details of one transfer leg (outbound or return).</summary>
public sealed record LegSummary(
    string Title,
    string Departure,
    string WaitLabel,
    string Wait,
    string Arrival,
    string FlightTime,
    string PhaseAngle,
    string EjectionPoint,
    string EjectionInclination,
    string EjectionDv,
    string CaptureLabel,
    string CaptureDv,
    string TransferDv,
    string DepartureDay = "",
    string ArrivalDay = "")
{
    /// <summary>"Wait from earliest: 23d 4h 59m", under the departure day on the answer card.</summary>
    public string WaitLine => $"{WaitLabel}: {Wait}";
}

/// <summary>
/// A mission leg the Transfer Planner is choosing the window for: the bodies and orbits come from the leg, and every
/// window picked is saved back into the mission through <see cref="Save"/>.
/// </summary>
/// <param name="Owner">The mission stop the leg arrives at, to find the link again when the route changes.</param>
public sealed record TransferLegLink(object Owner, string Title, TransferSpan Span, TransferLeg? Choice, Action<TransferLeg> Save)
    : LegLink(Owner, Title)
{
    /// <summary>When the mission reaches the start of the leg, if known: a new window is searched from then.</summary>
    public double? EarliestUt { get; init; }
}

/// <summary>A way to leave soon on the Leave soon list: how long it takes and the Δv it needs.</summary>
public sealed record SoonTripRow(string Title, string Detail, TransferWindow Window, bool Fits = true);

public sealed class TransferPlannerViewModel : LegToolViewModel<TransferLegLink>
{
    private readonly BodyRepository _bodies;
    private readonly CustomLocationRepository _locations;
    private readonly SaveSync? _sync;
    private readonly FlightRepository? _flights;
    private readonly PlannerEvents _events;
    private readonly GameCalendar _calendar = GameCalendar.Kerbin;
    private Dictionary<long, CelestialBody> _byId = [];

    /// <summary>Custom locations by their stand-in body id (negative), to tell planned from placed.</summary>
    private Dictionary<long, CustomLocation> _custom = [];

    private StarSystem? _selectedSystem;
    private CelestialBody? _selectedOrigin;
    private CelestialBody? _selectedDestination;
    private string _parkingAltitudeText = "";
    private string _arrivalAltitudeText = "";
    private int _earliestYear = 1;
    private int _earliestDay = 1;
    private ArrivalMode _arrivalMode = ArrivalMode.Circularize;
    private bool _includeLanding = true;

    private bool _planReturn = true;
    private int _minimumStayDays;
    private ArrivalMode _returnArrivalMode = ArrivalMode.Aerobrake;
    private bool _showReturnPlot;

    private int _busyCount;
    private string? _errorText;
    private int _version;
    private int _returnVersion;
    private bool _suspendRecalculate;

    private TransferRequest? _request;
    private TransferPlan? _plan;
    private TransferWindow? _selectedWindow;

    private TransferLeg? _pendingChoice;

    private string _leaveWithinDaysText = "2";
    private string _haveDvText = "";
    private int _soonVersion;
    private SoonTripRow? _selectedSoonTrip;

    private TransferRequest? _returnRequest;
    private TransferPlan? _returnPlan;
    private TransferWindow? _returnWindow;

    public TransferPlannerViewModel(BodyRepository bodies, CustomLocationRepository locations, PlannerEvents events, SaveSync? sync = null,
        FlightRepository? flights = null)
    {
        _bodies = bodies;
        _locations = locations;
        _sync = sync;
        _flights = flights;
        _events = events;
        FlyCommand = new RelayCommand(() => _ = FlyAsync(_request!, _selectedWindow!), () => CanFly && !IsBusy);
        FlyReturnCommand = new RelayCommand(() => _ = FlyAsync(_returnRequest!, _returnWindow!), () => CanFlyReturn && !IsBusy);
        UseGameDateCommand = new RelayCommand(UseGameDate, () => _sync?.Save is not null);
        events.LocationsChanged += _ => ReloadBodies();
        ResetToBestCommand = new RelayCommand(() => SelectedWindow = _plan?.BestWindow, () => IsCustomSelection);
        ResetReturnToBestCommand = new RelayCommand(() => ReturnWindow = _returnPlan?.BestWindow, () => IsCustomReturnSelection);
        BackToBestCommand = new RelayCommand(
            () => { if (ShowReturnPlot) ReturnWindow = _returnPlan?.BestWindow; else SelectedWindow = _plan?.BestWindow; }, () => ShownIsCustom);
        FlyShownCommand = new RelayCommand(
            () => { if (ShowReturnPlot) FlyReturnCommand.Execute(null); else FlyCommand.Execute(null); },
            () => ShowReturnPlot ? FlyReturnCommand.CanExecute(null) : FlyCommand.CanExecute(null));

        // Only systems with orbital data can plan transfers.
        foreach (var system in bodies.GetSystems())
            if (bodies.GetBodies(system.Id).Count(b => b.Orbit is not null) >= 2) Systems.Add(system);
        SelectedSystem = Systems.FirstOrDefault();
    }

    public ObservableCollection<StarSystem> Systems { get; } = [];
    public ObservableCollection<CelestialBody> Origins { get; } = [];
    public ObservableCollection<CelestialBody> Destinations { get; } = [];
    public ObservableCollection<BudgetLine> BudgetLines { get; } = [];
    public IReadOnlyList<ArrivalMode> ArrivalModes { get; } = Enum.GetValues<ArrivalMode>();
    public IReadOnlyList<ArrivalMode> ReturnArrivalModes { get; } = [ArrivalMode.Aerobrake, ArrivalMode.Circularize];

    public RelayCommand ResetToBestCommand { get; }

    /// <summary>Earliest departure = today in the game (live while connected to KSP, else the save's date).</summary>
    public RelayCommand UseGameDateCommand { get; }
    public RelayCommand ResetReturnToBestCommand { get; }

    // ---------------- Leg mode ----------------

    /// <summary>The trip (bodies, orbits, arrival, return) can be changed: not while it comes from a mission leg.</summary>
    public bool IsTripEditable => Leg is null;

    /// <summary>
    /// Chooses the window for a mission leg: sets the trip from the leg and shows its saved window (or picks the best one
    /// and saves it). Every window picked afterwards, on the porkchop plot or by changing the earliest date, is saved too.
    /// </summary>
    public override void EditLeg(TransferLegLink link)
    {
        var span = link.Span;
        Leg = null; // don't save anything while the trip is being set up
        if (Systems.FirstOrDefault(s => s.Id == span.Origin.SystemId) is { } system) SelectedSystem = system;
        SelectedOrigin = Origins.FirstOrDefault(b => b.Id == span.Origin.Id);
        _suspendRecalculate = true;
        SelectedDestination = Destinations.FirstOrDefault(b => b.Id == span.Destination.Id);
        ParkingAltitudeText = Km(span.ParkingAltitudeM);
        ArrivalAltitudeText = Km(span.ArrivalAltitudeM ?? span.Destination.DefaultParkingAltitudeM);
        SelectedArrivalMode = span.Captures ? ArrivalMode.Circularize : ArrivalMode.Flyby;
        PlanReturn = false;
        // The earliest date is kept to the day, so the window is never before the mission gets there.
        var earliest = link.Choice?.EarliestDepartureUt
            ?? (link.EarliestUt is { } arrival ? RoundUp(arrival, _calendar.SecondsPerDay) : (double?)null)
            ?? (_sync?.Save is { } save ? save.Ut : _calendar.ToUniversalTime(EarliestYear, EarliestDay));
        SetEarliest(earliest);
        _suspendRecalculate = false;

        Leg = link;
        _pendingChoice = link.Choice;
        NotifyLegChanged();
        Recalculate();
    }

    /// <summary>
    /// Shows a trip between two stock bodies searched from <paramref name="earliestUt"/> (the Transfer windows list), with
    /// the default orbits. Leaves a mission leg being edited first.
    /// </summary>
    public void PlanTrip(long originId, long destinationId, double earliestUt)
    {
        if (Leg is not null) StopEditingLeg();
        if (Systems.FirstOrDefault(s => s.Name == BodyRepository.StockSystemName) is { } stock) SelectedSystem = stock;
        if (Origins.FirstOrDefault(b => b.Id == originId) is not { } origin) return;
        _suspendRecalculate = true;
        SelectedOrigin = origin;
        _suspendRecalculate = true; // the origin turns it off again
        if (Destinations.FirstOrDefault(b => b.Id == destinationId) is { } destination) SelectedDestination = destination;
        SetEarliest(earliestUt);
        _suspendRecalculate = false;
        Recalculate();
    }

    /// <summary>Back to using the planner on its own; the mission keeps the window last chosen.</summary>
    public override void StopEditingLeg()
    {
        _pendingChoice = null;
        base.StopEditingLeg();
    }

    protected override IEnumerable<string> LegProperties => [.. base.LegProperties, nameof(IsTripEditable)];

    protected override TransferLegLink? FindLink(MissionBuilderViewModel mission, object owner) => mission.TransferLinkFor(owner);

    protected override bool LegMoved(TransferLegLink shown, TransferLegLink current) => current.Span != shown.Span;

    // ---------------- Adding to the mission ----------------

    /// <summary>Hands the chosen outbound window to the Flight pane as burns from the craft's orbit.</summary>
    public RelayCommand FlyCommand { get; }

    /// <summary>Hands the chosen return window to the Flight pane, the same way.</summary>
    public RelayCommand FlyReturnCommand { get; }

    /// <summary>The window can be flown: a planet or moon to another with the same parent, in the stock system.</summary>
    public bool CanFly => Flyable(_request, _selectedWindow);

    public bool CanFlyReturn => _planReturn && Flyable(_returnRequest, _returnWindow);

    private bool Flyable(TransferRequest? request, TransferWindow? window) =>
        _flights is not null && request is not null && window is not null && SelectedSystem?.Name == BodyRepository.StockSystemName
        && request.Origin is { IsCustomLocation: false, Orbit: not null } && request.Destination is { IsCustomLocation: false, Orbit: not null };

    public string FlyHint => CanFly ? FlyText(_request!) : "Pick a planet or moon to go to (not a custom location) to fly a window";

    public string FlyReturnHint => CanFlyReturn ? FlyText(_returnRequest!) : "Pick a planet or moon to go to (not a custom location) to fly its return";

    private static string FlyText(TransferRequest request) =>
        "Plan this window's burns (ejection, course correction, capture) from the craft you're flying if it's around " +
        $"{request.Origin.Name}, else from a round {Km(request.ParkingAltitudeM)} km orbit, and open them in the Flight pane";

    /// <summary>
    /// Makes the window a flight (docs/MATH.md §3.8): planned from the craft being flown when it's around the origin,
    /// otherwise from a round equatorial orbit at the parking height, to be planned again from the real orbit once the
    /// craft is up. Opens it in the Flight pane.
    /// </summary>
    private async Task FlyAsync(TransferRequest request, TransferWindow window)
    {
        if (!Flyable(request, window) || SelectedSystem is not { } system) return;
        var origin = request.Origin;
        var flight = new Flight
        {
            Name = $"{origin.Name} → {request.Destination.Name}",
            Kind = FlightKind.Transfer,
            BodyName = origin.Name,
            OriginName = origin.Name,
            DestinationName = request.Destination.Name,
            TransferDepartureUt = window.DepartureUt,
            TransferFlightTimeS = window.FlightTimeS,
            Arrival = request.Arrival,
            AltitudeM = request.ArrivalAltitudeM,
        };

        // The craft being flown, if it's around the origin; else a round orbit at the parking height.
        string? assumed = null;
        OrbitalElements orbit;
        double now;
        if (_sync is { ActiveCraft: { } craft, Now: { } t } && _sync.PathOf(craft) is { } path && path.BodyName == origin.Name)
        {
            (orbit, now) = (path.ToElements(), t);
            flight = flight with { Craft = craft };
        }
        else
        {
            now = Math.Min(_sync?.Now ?? request.EarliestDepartureUt, window.DepartureUt);
            orbit = new OrbitalElements(origin.EquatorialRadiusM + request.ParkingAltitudeM, 0, 0, 0, 0, 0, now);
            assumed = $"Planned from a round equatorial {Km(request.ParkingAltitudeM)} km orbit around {origin.Name}. Once you're in orbit there, switch to the " +
                      "craft in KSP and click \"Use the craft I'm flying\" to plan it from its real orbit.";
        }

        SetBusy(+1);
        ErrorText = null;
        try
        {
            var bodies = _bodies.GetBodies(system.Id);
            var planned = await Task.Run(() => TransferFlights.Plan(flight, bodies, origin, orbit, now, flight.LeadS));
            if (assumed is not null) planned = planned with { Note = assumed + (planned.Note is { } n ? " " + n : "") };
            _events.RequestOpenFlight(_flights!.Add(planned));
        }
        catch (ArgumentException ex)
        {
            ErrorText = $"Couldn't fly this window: {ex.Message}";
        }
        finally
        {
            SetBusy(-1);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Chooses a window for a leg to add: from the planet the mission is at, on the stock system.</summary>
    public override void StartAdding()
    {
        StopEditingLeg();
        PlanReturn = false;
        if (Systems.FirstOrDefault(s => s.Name == BodyRepository.StockSystemName) is { } stock && SelectedSystem != stock) SelectedSystem = stock;
        if (Mission?.TransferOrigin is { } origin && Origins.FirstOrDefault(b => b.Name == origin) is { } body && body != SelectedOrigin)
            SelectedOrigin = body;
        if (_sync?.Save is not null) UseGameDate();
        NotifyLegChanged();
    }

    /// <summary>The trip leaves the planet the mission is at, to a planet or moon (not a custom location), and has a window.</summary>
    private bool AddFits => Mission?.TransferOrigin is { } origin && SelectedOrigin?.Name == origin && SelectedSystem?.Name == BodyRepository.StockSystemName
        && SelectedDestination is { IsCustomLocation: false };

    public override bool CanAddToMission => ShowsAddToMission && AddFits && _request is not null && SelectedWindow is not null;

    public override string AddToMissionText => Mission is null ? ""
        : Mission.TransferOrigin is not { } origin ? $"The mission is around the star after {Mission.AddAfterText}: no planet to leave from."
        : SelectedOrigin?.Name != origin || SelectedSystem?.Name != BodyRepository.StockSystemName ? $"The mission is at {origin} after {Mission.AddAfterText}: set From to {origin} to add this window."
        : SelectedDestination is not { IsCustomLocation: false } dest ? "Pick a planet or moon to go to; custom locations are added as stops instead."
        : SelectedArrivalMode == ArrivalMode.Flyby ? $"Adds a flyby of {dest.Name} after {Mission.AddAfterText}, flown in the window picked."
        : $"Adds a stop in {dest.Name}'s {ArrivalAltitudeText} km orbit after {Mission.AddAfterText}, flown in the window picked.";

    protected override StopViewModel? AddLegToMission() =>
        _request is { } request && SelectedWindow is { } window
            ? Mission!.AddTransferStop(request.Destination, request.Arrival == ArrivalMode.Flyby, request.ArrivalAltitudeM,
                new TransferLeg(request.EarliestDepartureUt, window.DepartureUt, window.FlightTimeS))
            : null;

    private void SetEarliest(double ut)
    {
        var year = (int)Math.Floor(ut / _calendar.SecondsPerYear);
        var day = (int)Math.Floor((ut - year * _calendar.SecondsPerYear) / _calendar.SecondsPerDay);
        _earliestYear = year + 1;
        _earliestDay = day + 1;
        OnPropertyChanged(nameof(EarliestYear));
        OnPropertyChanged(nameof(EarliestDay));
    }

    // ---------------- Inputs ----------------

    public StarSystem? SelectedSystem
    {
        get => _selectedSystem;
        set
        {
            if (!SetProperty(ref _selectedSystem, value) || value is null) return;
            LoadBodies(value);
            SelectedOrigin = Origins.FirstOrDefault(b => b.IsDefault) ?? Origins.FirstOrDefault();
        }
    }

    public CelestialBody? SelectedOrigin
    {
        get => _selectedOrigin;
        set
        {
            if (!SetProperty(ref _selectedOrigin, value)) return;
            _suspendRecalculate = true;
            Destinations.Clear();
            if (value is not null)
            {
                foreach (var b in Siblings(value)) Destinations.Add(b);
                ParkingAltitudeText = value.IsCustomLocation ? "" : Km(value.DefaultParkingAltitudeM);
                ReturnArrivalMode = value.HasAtmosphere ? ArrivalMode.Aerobrake : ArrivalMode.Circularize;
                OnPropertyChanged(nameof(IsParkingAltitudeEnabled));
            }
            SelectedDestination = Destinations.FirstOrDefault(b => b.Name == "Duna") ?? Destinations.FirstOrDefault();
            _suspendRecalculate = false;
            Recalculate();
        }
    }

    public CelestialBody? SelectedDestination
    {
        get => _selectedDestination;
        set
        {
            if (!SetProperty(ref _selectedDestination, value)) return;
            if (value is not null)
            {
                ArrivalAltitudeText = value.IsCustomLocation ? "" : Km(value.DefaultParkingAltitudeM);
                if (value.IsCustomLocation || (_arrivalMode == ArrivalMode.Aerobrake && !value.HasAtmosphere))
                    SelectedArrivalMode = ArrivalMode.Circularize;
                OnPropertyChanged(nameof(IsArrivalAltitudeEnabled));
            }
            OnPropertyChanged(nameof(StayLabel));
            Recalculate();
        }
    }

    /// <summary>Custom locations are the orbit themselves: there is no parking or arrival orbit to choose.</summary>
    public bool IsParkingAltitudeEnabled => SelectedOrigin is not { IsCustomLocation: true };
    public bool IsArrivalAltitudeEnabled => SelectedDestination is not { IsCustomLocation: true };

    /// <summary>Shown instead of the porkchop when there's no window to find.</summary>
    public string? AnyTimeNote => CurrentPlotIsAnyTime && (ShowReturnPlot ? _returnRequest : _request) is { } r
        ? $"No launch window to wait for: {(IsPlanned(r.Destination) ? r.Destination.Name : r.Origin.Name)} is planned, so it will be " +
          "wherever you arrive. The plan departs at the earliest date on the ideal Hohmann transfer. Mark it as placed on the " +
          "Locations pane (with its position) once it exists to get real launch windows."
        : null;
    public bool HasPlot => CurrentPlot is not null;
    private bool CurrentPlotIsAnyTime => (ShowReturnPlot ? _returnPlan : _plan)?.IsAnyTime == true;

    /// <summary>Parking orbit altitude at the origin, in km.</summary>
    public string ParkingAltitudeText
    {
        get => _parkingAltitudeText;
        set { if (SetProperty(ref _parkingAltitudeText, value)) Recalculate(); }
    }

    /// <summary>Target orbit altitude at the destination, in km.</summary>
    public string ArrivalAltitudeText
    {
        get => _arrivalAltitudeText;
        set { if (SetProperty(ref _arrivalAltitudeText, value)) Recalculate(); }
    }

    private void UseGameDate()
    {
        if (_sync?.Save is not { } save) return;
        SetEarliest(save.Ut);
        Recalculate();
    }

    public int EarliestYear
    {
        get => _earliestYear;
        set { if (SetProperty(ref _earliestYear, Math.Max(1, value))) Recalculate(); }
    }

    public int EarliestDay
    {
        get => _earliestDay;
        set { if (SetProperty(ref _earliestDay, Math.Clamp(value, 1, _calendar.DaysPerYear))) Recalculate(); }
    }

    public ArrivalMode SelectedArrivalMode
    {
        get => _arrivalMode;
        set { if (SetProperty(ref _arrivalMode, value)) Recalculate(); }
    }

    public bool IncludeLanding
    {
        get => _includeLanding;
        set { if (SetProperty(ref _includeLanding, value)) RefreshBudget(); }
    }

    public bool PlanReturn
    {
        get => _planReturn;
        set
        {
            if (!SetProperty(ref _planReturn, value)) return;
            if (!value) ShowReturnPlot = false;
            RecalculateReturn();
        }
    }

    /// <summary>Minimum time to spend at the destination before heading home, in days.</summary>
    public int MinimumStayDays
    {
        get => _minimumStayDays;
        set { if (SetProperty(ref _minimumStayDays, Math.Max(0, value))) RecalculateReturn(); }
    }

    public string StayLabel => $"Minimum stay at {SelectedDestination?.Name ?? "destination"} (days)";

    public ArrivalMode ReturnArrivalMode
    {
        get => _returnArrivalMode;
        set { if (SetProperty(ref _returnArrivalMode, value)) RecalculateReturn(); }
    }

    public bool ShowReturnPlot
    {
        get => _showReturnPlot;
        set
        {
            if (!SetProperty(ref _showReturnPlot, value)) return;
            OnPropertyChanged(nameof(ShowOutboundPlot));
            RefreshPlotOutputs();
        }
    }

    public bool ShowOutboundPlot
    {
        get => !_showReturnPlot;
        set => ShowReturnPlot = !value;
    }

    // ---------------- State ----------------

    public bool IsBusy => _busyCount > 0;

    public string? ErrorText
    {
        get => _errorText;
        private set => SetProperty(ref _errorText, value);
    }

    public TransferWindow? SelectedWindow
    {
        get => _selectedWindow;
        private set
        {
            if (!SetProperty(ref _selectedWindow, value)) return;
            var soon = SoonTrips.FirstOrDefault(r => r.Window == value);
            if (soon != _selectedSoonTrip) { _selectedSoonTrip = soon; OnPropertyChanged(nameof(SelectedSoonTrip)); }
            Outbound = value is null ? null : Summarize(_request!, value,
                soon is not null ? "Leave soon" : IsCustomSelection ? "Picked on the plot" : "Best window",
                "Wait from earliest", value.DepartureUt - _request!.EarliestDepartureUt);
            if (value is not null && Leg is not null)
                Leg.Save(new TransferLeg(_request!.EarliestDepartureUt, value.DepartureUt, value.FlightTimeS));
            OnPropertyChanged(nameof(IsCustomSelection));
            OnPropertyChanged(nameof(CanFly));
            OnPropertyChanged(nameof(CanFlyReturn));
            OnPropertyChanged(nameof(FlyReturnHint));
            OnPropertyChanged(nameof(FlyHint));
            OnPropertyChanged(nameof(CanAddToMission));
            OnPropertyChanged(nameof(AddToMissionText));
            RefreshPlotOutputs();
            RefreshBudget();
            RecalculateReturn();
        }
    }

    public TransferWindow? ReturnWindow
    {
        get => _returnWindow;
        private set
        {
            if (!SetProperty(ref _returnWindow, value)) return;
            Return = value is null || _selectedWindow is null ? null : Summarize(_returnRequest!, value,
                IsCustomReturnSelection ? "Return picked on the plot" : "Best return window",
                $"Time at {_returnRequest!.Origin.Name}", value.DepartureUt - _selectedWindow.ArrivalUt);
            OnPropertyChanged(nameof(IsCustomReturnSelection));
            OnPropertyChanged(nameof(CanFlyReturn));
            OnPropertyChanged(nameof(FlyReturnHint));
            RefreshPlotOutputs();
            RefreshBudget();
        }
    }

    public LegSummary? Outbound { get; private set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(ShownLeg)); } }
    public LegSummary? Return { get; private set { field = value; OnPropertyChanged(); OnPropertyChanged(nameof(ShownLeg)); } }

    // ---------------- The answer card: the leg the Outbound / Return switch shows (the plot shows the same) ----------------

    public LegSummary? ShownLeg => ShowReturnPlot ? Return : Outbound;

    public bool ShownIsCustom => ShowReturnPlot ? IsCustomReturnSelection : IsCustomSelection;

    public string ShownFlyHint => ShowReturnPlot ? FlyReturnHint : FlyHint;

    /// <summary>Back to the best window of the leg shown.</summary>
    public RelayCommand BackToBestCommand { get; }

    /// <summary>Flies the leg shown.</summary>
    public RelayCommand FlyShownCommand { get; }

    /// <summary>The Leave soon trips, marked on the outbound plot.</summary>
    public IReadOnlyList<IPorkchopPoint> SoonMarks => ShowReturnPlot ? [] : SoonTrips.Select(r => (IPorkchopPoint)r.Window).ToList();

    public bool IsCustomSelection => _plan is not null && _selectedWindow is not null && _plan.BestWindow != _selectedWindow;
    public bool IsCustomReturnSelection => _returnPlan is not null && _returnWindow is not null && _returnPlan.BestWindow != _returnWindow;

    /// <summary>Called when the user clicks a point on the porkchop plot currently shown.</summary>
    public void SelectPoint(double departureUt, double flightTimeS)
    {
        if (ShowReturnPlot)
        {
            if (_returnRequest is not null && TransferPlanner.Evaluate(_returnRequest, departureUt, flightTimeS) is { } w)
                ReturnWindow = w;
        }
        else if (SoonTrips.FirstOrDefault(r => Math.Abs(r.Window.DepartureUt - departureUt) < 1 && Math.Abs(r.Window.FlightTimeS - flightTimeS) < 1) is { } row)
        {
            SelectedSoonTrip = row;
        }
        else if (_request is not null && TransferPlanner.Evaluate(_request, departureUt, flightTimeS) is { } w)
        {
            SelectedWindow = w;
        }
    }

    // ---------------- Leave soon (docs/MATH.md §3.11) ----------------

    /// <summary>The ways to go leaving within <see cref="LeaveWithinDaysText"/> of the earliest date: cheapest first, then faster for more Δv.</summary>
    public ObservableCollection<SoonTripRow> SoonTrips { get; } = [];

    public bool HasSoonTrips => SoonTrips.Count > 0;

    public string? SoonNote { get; private set { field = value; OnPropertyChanged(); } }

    /// <summary>How many game days after the earliest date the trip may leave.</summary>
    public string LeaveWithinDaysText
    {
        get => _leaveWithinDaysText;
        set { if (SetProperty(ref _leaveWithinDaysText, value)) RecalculateSoon(); }
    }

    /// <summary>Optional: the Δv the craft will have for the transfer (leaving + capture), for the soonest trip it can afford.</summary>
    public string HaveDvText
    {
        get => _haveDvText;
        set { if (SetProperty(ref _haveDvText, value)) RecalculateSoon(); }
    }

    /// <summary>Picking a row makes it the outbound window, so the summary and the mission budget show what it needs.</summary>
    public SoonTripRow? SelectedSoonTrip
    {
        get => _selectedSoonTrip;
        set
        {
            if (!SetProperty(ref _selectedSoonTrip, value) || value is null) return;
            if (value.Window != _selectedWindow) SelectedWindow = value.Window;
        }
    }

    private async void RecalculateSoon()
    {
        var version = ++_soonVersion;
        SoonTrips.Clear();
        _selectedSoonTrip = null;
        OnPropertyChanged(nameof(SelectedSoonTrip));
        OnPropertyChanged(nameof(HasSoonTrips));
        OnPropertyChanged(nameof(SoonMarks));
        SoonNote = null;
        if (_request is not { } request || _plan is not { IsAnyTime: false }) return;
        if (!double.TryParse(LeaveWithinDaysText.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var days) || days < 0)
        {
            SoonNote = "Enter how many days it may wait (0 to leave on the earliest day).";
            return;
        }
        double? have = null;
        var dvText = HaveDvText.Trim().Replace("m/s", "").Trim();
        if (dvText.Length > 0)
        {
            if (!double.TryParse(dvText, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var dv) || dv <= 0)
            {
                SoonNote = "Enter the Δv in m/s, or leave it empty.";
                return;
            }
            have = dv;
        }

        var leaveBy = request.EarliestDepartureUt + days * _calendar.SecondsPerDay;
        SetBusy(+1);
        try
        {
            var (options, afford) = await Task.Run(() =>
            {
                var o = TransferPlanner.LeaveSoonOptions(request, leaveBy);
                var a = have is { } h ? TransferPlanner.Soonest(request, leaveBy, h) : null;
                return (o, a);
            });
            if (version != _soonVersion || request != _request) return;
            if (options.Count == 0) { SoonNote = "No way found leaving that soon."; return; }

            var cheapest = options[0];
            var best = _plan.BestWindow;
            foreach (var (w, i) in options.Select((w, i) => (w, i)))
                SoonTrips.Add(Row(i == 0 ? "Cheapest leaving soon" : $"{w.TotalDv / cheapest.TotalDv:0.##}× the Δv", w, have));
            if (afford is not null && !options.Any(o => Math.Abs(o.ArrivalUt - afford.ArrivalUt) < 3600))
                SoonTrips.Add(Row($"Soonest for {Format.Speed0(have!.Value)}", afford, have));
            var sorted = SoonTrips.OrderBy(r => r.Window.TotalDv).ToList();
            SoonTrips.Clear();
            foreach (var r in sorted) SoonTrips.Add(r);

            var waitDays = (best.DepartureUt - request.EarliestDepartureUt) / _calendar.SecondsPerDay;
            SoonNote = string.Join(" ", new[]
            {
                waitDays > days
                    ? $"Best window in {waitDays:N0} d ({Format.Speed0(best.TotalDv)}); leaving now costs +{Format.Speed0(cheapest.TotalDv - best.TotalDv)}."
                    : null,
                have is { } hv && afford is null ? $"{Format.Speed0(hv)} is too little: it needs {Format.Speed0(cheapest.TotalDv)} at least." : null,
                request.Arrival == ArrivalMode.Aerobrake ? "Fast trips arrive fast: check the aerobrake." : null,
            }.OfType<string>());
            _selectedSoonTrip = SoonTrips.FirstOrDefault(r => r.Window == _selectedWindow);
            OnPropertyChanged(nameof(SelectedSoonTrip));
            OnPropertyChanged(nameof(SoonMarks));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            if (version == _soonVersion) SoonNote = ex.Message;
        }
        finally
        {
            SetBusy(-1);
            OnPropertyChanged(nameof(HasSoonTrips));
        }
    }

    private SoonTripRow Row(string title, TransferWindow w, double? have)
    {
        var speed = _request!.Arrival == ArrivalMode.Circularize ? "" : $" · arrives at {w.ArrivalVInf / 1000:0.0} km/s";
        var leaves = w.DepartureUt - _request.EarliestDepartureUt < 3600 ? "leaves on the day" : $"leaves in {ShortDays(w.DepartureUt - _request.EarliestDepartureUt)}";
        return new SoonTripRow(
            $"{_calendar.FormatDuration(w.FlightTimeS)} · {Format.Speed0(w.TotalDv)} · {leaves}{speed}",
            $"{title}: {Format.Speed0(w.EjectionDv)} to leave + {Format.Speed0(w.CaptureDv)} to capture. Arrives {_calendar.FormatDay(w.ArrivalUt)}.",
            w,
            have is not { } h || w.TotalDv <= h + 0.5);
    }

    // ---------------- Outputs ----------------

    public string BudgetTotalLabel => Return is not null ? "Total (round trip)" : "Total (one way)";
    public string BudgetTotalText => BudgetLines.Count > 0 ? Format.Speed0(MissionBudget.Total(BudgetLines)) : "—";

    public string HohmannPhaseText => _plan is { } p ? Deg(p.Hohmann.PhaseAngleDeg) : "—";
    public string HohmannTimeText => _plan is { } p ? _calendar.FormatDuration(p.Hohmann.TransferTimeS) : "—";
    public string HohmannEjectionText => _plan is { } p ? Format.Speed(p.Hohmann.EjectionDv) : "—";
    public string HohmannEjectionAngleText => _plan is { } p ? p.Hohmann.Ejection.ToString() : "—";
    public string HohmannCaptureText => _plan is { } p ? Format.Speed(p.Hohmann.CaptureDv) : "—";
    public string SynodicText => _plan is { } p ? _calendar.FormatDuration(p.Hohmann.SynodicPeriodS) : "—";

    public PorkchopPlot? CurrentPlot => ShowReturnPlot ? _returnPlan?.Porkchop : _plan?.Porkchop;
    public TransferWindow? CurrentPlotSelection => ShowReturnPlot ? _returnWindow : _selectedWindow;
    public string PlotTitle => ShowReturnPlot && _returnRequest is { } r ? $"Porkchop plot — return ({r.Origin.Name} → {r.Destination.Name})"
        : _request is { } o ? $"Porkchop plot — outbound ({o.Origin.Name} → {o.Destination.Name})" : "Porkchop plot";
    public string PorkchopStartLabel => CurrentPlot is { } p ? _calendar.FormatDay(p.DepartureStartUt) : "";
    public string PorkchopEndLabel => CurrentPlot is { } p ? _calendar.FormatDay(p.DepartureEndUt) : "";
    public string PorkchopMinFlightLabel => CurrentPlot is { } p ? $"{p.FlightTimeMinS / _calendar.SecondsPerDay:0} d" : "";
    public string PorkchopMaxFlightLabel => CurrentPlot is { } p ? $"{p.FlightTimeMaxS / _calendar.SecondsPerDay:0} d" : "";
    public string LegendMinText => CurrentPlot is { } p ? Format.Speed0(p.TotalDv.Where(double.IsFinite).DefaultIfEmpty(0).Min()) : "";
    public string LegendMaxText => CurrentPlot is { } p ? Format.Speed0(p.TotalDv.Where(double.IsFinite).DefaultIfEmpty(0).Min() * Controls.PorkchopPlotView.ScaleMultiple) + "+" : "";

    public string PorkchopScaleLabel => CurrentPlot is { } p ? $"{Format.Speed(p.TotalDv.Where(double.IsFinite).Min())} → 3×" : "";

    // ---------------- Logic ----------------

    /// <summary>
    /// Bodies of the system plus the user's custom locations as gravity-free stand-ins (CustomLocationOrbits.ToBody),
    /// so they can be origins and destinations like any planet.
    /// </summary>
    private void LoadBodies(StarSystem system)
    {
        var all = _bodies.GetBodies(system.Id).ToList();
        var byName = all.ToDictionary(b => b.Name);
        var home = all.FirstOrDefault(b => b.IsDefault);
        var star = home?.ParentId is { } sid ? all.FirstOrDefault(b => b.Id == sid) : null;
        _custom = [];
        foreach (var location in _locations.GetAll())
        {
            if (!byName.TryGetValue(location.BodyName, out var body)) continue;
            try
            {
                var stand = CustomLocationOrbits.ToBody(location, body, home, star);
                all.Add(stand);
                _custom[stand.Id] = location;
            }
            catch (ArgumentException)
            {
                // Position inputs invalid; fix it on the Locations pane.
            }
        }
        _byId = all.ToDictionary(b => b.Id);
        Origins.Clear();
        foreach (var b in all.Where(b => b.Orbit is not null && Siblings(b).Any())) Origins.Add(b);
    }

    /// <summary>Custom locations changed on the Locations pane: reload, keeping the current choices where they still exist.</summary>
    private void ReloadBodies()
    {
        if (SelectedSystem is not { } system) return;
        var originId = SelectedOrigin?.Id;
        var destinationId = SelectedDestination?.Id;
        _suspendRecalculate = true;
        LoadBodies(system);
        _selectedOrigin = null;
        SelectedOrigin = Origins.FirstOrDefault(b => b.Id == originId) ?? Origins.FirstOrDefault(b => b.IsDefault) ?? Origins.FirstOrDefault();
        if (Destinations.FirstOrDefault(b => b.Id == destinationId) is { } dest) SelectedDestination = dest;
        _suspendRecalculate = false;
        Recalculate();
    }

    /// <summary>A planned custom location has no fixed position yet, so any departure time works.</summary>
    private bool IsPlanned(CelestialBody body) => _custom.TryGetValue(body.Id, out var l) && !l.IsPlaced;

    private TransferPlan PlanFor(TransferRequest request) =>
        IsPlanned(request.Origin) || IsPlanned(request.Destination)
            ? TransferPlanner.PlanAnyTime(request)
            : TransferPlanner.Plan(request);

    private IEnumerable<CelestialBody> Siblings(CelestialBody body) =>
        _byId.Values.Where(b => b.Id != body.Id && b.Orbit is not null && b.ParentId == body.ParentId && body.ParentId is not null);

    private async void Recalculate()
    {
        if (_suspendRecalculate) return;
        var version = ++_version;
        ErrorText = null;

        var request = BuildRequest(out var error);
        if (request is null)
        {
            ErrorText = error;
            _request = null;
            _plan = null;
            SelectedWindow = null;
            RefreshHohmannOutputs();
            RecalculateSoon();
            return;
        }

        SetBusy(+1);
        try
        {
            var plan = await Task.Run(() => PlanFor(request));
            if (version != _version) return;
            _request = request;
            _plan = plan;
            RefreshHohmannOutputs();
            _selectedWindow = null; // force refresh even if the window is unchanged
            // A mission leg reopened: show the window it was saved with, if it's still a window of this trip.
            var saved = _pendingChoice is { } c && c.EarliestDepartureUt == request.EarliestDepartureUt
                ? TransferPlanner.Evaluate(request, c.DepartureUt, c.FlightTimeS)
                : null;
            _pendingChoice = null;
            SelectedWindow = saved ?? plan.BestWindow;
            RecalculateSoon();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            if (version == _version) ErrorText = ex.Message;
        }
        finally
        {
            SetBusy(-1);
        }
    }

    private async void RecalculateReturn()
    {
        var version = ++_returnVersion;
        if (!PlanReturn || _request is null || _selectedWindow is null)
        {
            _returnRequest = null;
            _returnPlan = null;
            ReturnWindow = null;
            RefreshPlotOutputs();
            return;
        }

        // Debounce: dragging on the outbound porkchop changes the arrival date many times a second.
        await Task.Delay(150);
        if (version != _returnVersion) return;

        var request = _request.Reverse(_selectedWindow.ArrivalUt + MinimumStayDays * _calendar.SecondsPerDay, ReturnArrivalMode);
        SetBusy(+1);
        try
        {
            var plan = await Task.Run(() => PlanFor(request));
            if (version != _returnVersion) return;
            _returnRequest = request;
            _returnPlan = plan;
            _returnWindow = null; // force refresh even if the window is unchanged
            ReturnWindow = plan.BestWindow;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            if (version == _returnVersion) ErrorText = $"Return trip: {ex.Message}";
        }
        finally
        {
            SetBusy(-1);
        }
    }

    private TransferRequest? BuildRequest(out string? error)
    {
        error = null;
        if (SelectedOrigin is not { } origin || SelectedDestination is not { } dest) return null;
        if (origin.ParentId is not { } parentId || !_byId.TryGetValue(parentId, out var parent)) return null;
        // Custom locations have no gravity or parking orbit; a nominal 1 m keeps the formulas well-defined.
        var parking = 1.0;
        var arrival = 1.0;
        if (!origin.IsCustomLocation && !TryKm(ParkingAltitudeText, out parking)) { error = "Enter the parking orbit altitude in km."; return null; }
        if (!dest.IsCustomLocation && !TryKm(ArrivalAltitudeText, out arrival)) { error = "Enter the arrival orbit altitude in km."; return null; }
        if (parking >= origin.SoiAltitudeM) { error = $"Parking orbit is outside {origin.Name}'s sphere of influence."; return null; }
        if (arrival >= dest.SoiAltitudeM) { error = $"Arrival orbit is outside {dest.Name}'s sphere of influence."; return null; }

        return new TransferRequest(origin, dest, parent, parking, arrival,
            _calendar.ToUniversalTime(EarliestYear, EarliestDay), SelectedArrivalMode);
    }

    private LegSummary Summarize(TransferRequest request, TransferWindow w, string title, string waitLabel, double waitS) => new(
        Title: title,
        Departure: _calendar.FormatDate(w.DepartureUt),
        WaitLabel: waitLabel,
        Wait: _calendar.FormatDuration(waitS),
        Arrival: _calendar.FormatDate(w.ArrivalUt),
        FlightTime: _calendar.FormatDuration(w.FlightTimeS),
        PhaseAngle: double.IsNaN(w.PhaseAngleDeg) ? "Any (planned location)" : Deg(w.PhaseAngleDeg),
        EjectionPoint: w.Ejection.ToString(),
        EjectionInclination: Deg(w.Ejection.InclinationDeg),
        EjectionDv: Format.Speed(w.EjectionDv),
        CaptureLabel: request.Arrival switch
        {
            ArrivalMode.Aerobrake => "Capture Δv (aerobrake)",
            ArrivalMode.Flyby => "Capture Δv (flyby)",
            _ => "Capture Δv",
        },
        CaptureDv: Format.Speed(w.CaptureDv),
        TransferDv: Format.Speed0(w.TotalDv),
        DepartureDay: _calendar.FormatDay(w.DepartureUt),
        ArrivalDay: _calendar.FormatDay(w.ArrivalUt));

    private void RefreshBudget()
    {
        BudgetLines.Clear();
        if (_request is not null && _selectedWindow is { } w)
        {
            var returnLeg = _returnRequest is not null && _returnWindow is { } rw ? (_returnRequest, rw) : ((TransferRequest, TransferWindow)?)null;
            foreach (var line in MissionBudget.Build(_request, w, IncludeLanding, returnLeg)) BudgetLines.Add(line);
        }
        OnPropertyChanged(nameof(BudgetTotalText));
        OnPropertyChanged(nameof(BudgetTotalLabel));
    }

    private void RefreshHohmannOutputs()
    {
        foreach (var name in HohmannProperties) OnPropertyChanged(name);
    }

    private void RefreshPlotOutputs()
    {
        foreach (var name in PlotProperties) OnPropertyChanged(name);
    }

    private void SetBusy(int delta)
    {
        _busyCount += delta;
        OnPropertyChanged(nameof(IsBusy));
    }

    private static readonly string[] HohmannProperties =
    [
        nameof(HohmannPhaseText), nameof(HohmannTimeText), nameof(HohmannEjectionText), nameof(HohmannEjectionAngleText),
        nameof(HohmannCaptureText), nameof(SynodicText),
    ];

    private static readonly string[] PlotProperties =
    [
        nameof(CurrentPlot), nameof(CurrentPlotSelection), nameof(PlotTitle), nameof(AnyTimeNote), nameof(HasPlot), nameof(PorkchopStartLabel),
        nameof(PorkchopEndLabel), nameof(PorkchopMinFlightLabel), nameof(PorkchopMaxFlightLabel), nameof(PorkchopScaleLabel),
        nameof(ShownLeg), nameof(ShownIsCustom), nameof(ShownFlyHint), nameof(SoonMarks), nameof(LegendMinText), nameof(LegendMaxText),
    ];

    private static string Km(double metres) => (metres / 1000).ToString("0.###", CultureInfo.CurrentCulture);

    private static bool TryKm(string text, out double metres)
    {
        var ok = double.TryParse(text.Trim().TrimEnd('k', 'K', 'm', 'M').Trim(),
            NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var km);
        metres = km * 1000;
        return ok && km > 0;
    }

    private static string Deg(double deg) => $"{deg:0.0}°";

    private string ShortDays(double seconds) => seconds < _calendar.SecondsPerDay
        ? $"{seconds / 3600:0} h"
        : $"{seconds / _calendar.SecondsPerDay:0.#} d";
}
