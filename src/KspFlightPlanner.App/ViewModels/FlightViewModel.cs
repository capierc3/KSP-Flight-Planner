using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

public enum BurnState { Upcoming, Next, OnCraft, Passed }

/// <summary>A line of the Fly dropdown: a saved mission under its program's heading, or <see cref="Quick"/>.</summary>
public sealed record FlyChoice(SavedMission? Mission, string Group, string Name)
{
    public const string QuickGroup = "QUICK FLIGHT (NO MISSION)";

    /// <summary>A one-off plan from the craft, kept as a quick flight and logged to no mission.</summary>
    public static readonly FlyChoice Quick = new(null, QuickGroup, "Quick flight: plan from the craft in From here");

    public override string ToString() => Name;
}

/// <summary>One burn on the Flight pane: what and when, its node values, and whether it's on the craft yet.</summary>
public sealed class FlightBurnRow(int number, FlightBurn burn) : ObservableObject
{
    private string _countdown = "";
    private string _burnTime = "";
    private BurnState _state;

    public int Number { get; } = number;
    public FlightBurn Burn { get; } = burn;
    public string Title => Burn.Title;
    public string? Note => Burn.Note;
    public bool HasNote => Burn.Note is not null;
    public string When => GameCalendar.Kerbin.FormatDate(Burn.Ut);
    public string DeltaV => Format.Speed0(Burn.DeltaV);

    public string NodeText =>
        $"prograde {Signed(Burn.Burn.Prograde)}   normal {Signed(Burn.Burn.Normal)}   radial {Signed(Burn.Burn.Radial)}   · UT {Burn.Ut.ToString("#,0", CultureInfo.CurrentCulture)} s";

    public string Countdown { get => _countdown; set => SetProperty(ref _countdown, value); }

    /// <summary>How long the engines run for it ("burn 1m 24s"), when the craft's engines are known; else empty.</summary>
    public string BurnTime { get => _burnTime; set { if (SetProperty(ref _burnTime, value)) OnPropertyChanged(nameof(HasBurnTime)); } }

    public bool HasBurnTime => BurnTime.Length > 0;

    public BurnState State
    {
        get => _state;
        set { if (SetProperty(ref _state, value)) OnPropertyChanged(nameof(StateText)); }
    }

    public string StateText => State switch
    {
        BurnState.Next => "Next",
        BurnState.OnCraft => "On the craft",
        BurnState.Passed => "Passed",
        _ => "",
    };

    private static string Signed(double v) =>
        (v >= 0.05 ? "+" : v <= -0.05 ? "−" : "") + Math.Abs(v).ToString("0.0", CultureInfo.CurrentCulture) + " m/s";
}

/// <summary>One step of a mission flight on the Flight pane: what it does, whether it's done, and its plan from where the craft is.</summary>
public sealed record MissionStepRow(int Number, string Title, string StateText, string DeltaV, string When, string? Note, bool IsCurrent, bool IsDone)
{
    public int Index => Number - 1;

    /// <summary>The step can be flown by Traffic Control (a trip, an orbit change, a meeting).</summary>
    public bool CanTraffic { get; init; }

    /// <summary>Set to be flown by Traffic Control rather than by hand.</summary>
    public bool ByTraffic { get; init; }

    /// <summary>Traffic Control is flying it now.</summary>
    public bool IsTrafficFlying { get; init; }

    public string ControlText => ByTraffic ? "Traffic Control" : "By hand";

    public bool HasNote => !string.IsNullOrEmpty(Note);
    public bool HasState => StateText.Length > 0;
    public bool HasWhen => When.Length > 0;
}

/// <summary>
/// The Flight pane: plans handed over from the planning panes, flown against the live game. Shows each burn's countdown
/// and whether it's on the craft, sends burns as maneuver nodes, and re-plans from the craft's real orbit when it has
/// drifted from the plan.
/// </summary>
public sealed partial class FlightViewModel : ObservableObject
{
    /// <summary>Further than this from the planned path lights up Re-plan. docs/MATH.md §8.1.</summary>
    public const double DriftThresholdM = 1_000;

    /// <summary>How long after a burn's node time it counts as flown (about half a long burn comes after the node).</summary>
    public const double SettleS = 90;

    /// <summary>The soonest a re-planned burn (a course correction) is placed: time to turn the craft.</summary>
    public const double CorrectionLeadS = 120;

    private readonly FlightRepository _flights;
    private readonly SaveSync _sync;
    private readonly BodyRotation _rotation;
    private readonly MissionRepository? _missions;
    private readonly PlannerEvents _events;
    private readonly GameCalendar _calendar = GameCalendar.Kerbin;
    private Flight? _selected;
    private string? _status;
    private string _driftText = "";
    private bool _isDrifting;
    private bool _busy;
    private (long Id, double Ut)? _autoTried; // the flight and burn last re-planned after
    private (long Id, int Step)? _heldAt; // a mission stepped back by hand: not moved on by itself from there
    private FlyChoice? _missionToFly;

    public FlightViewModel(FlightRepository flights, SaveSync sync, PlannerEvents events, BodyRotation rotation, MissionRepository? missions = null)
    {
        _flights = flights;
        _sync = sync;
        _rotation = rotation;
        _missions = missions;
        _events = events;
        events.OpenFlightRequested += id =>
        {
            Reload();
            SelectedFlight = Flights.FirstOrDefault(f => f.Id == id);
            // Long escape burns are split for the craft's engines as soon as the flight arrives.
            if (_selected is { } opened && !ReferenceEquals(WithKicks(opened), opened)) Store(opened);
            // A landing sent from a mission comes without burns: plan it now if its craft is already in orbit there.
            if (_selected is { Kind: FlightKind.Landing, Craft: not null, Burns.Count: 0 }) _ = ReplanAsync();
            // A mission comes unplanned: plan it from the craft, or from where it starts.
            if (_selected is { Kind: FlightKind.Mission, StepPlans.Count: 0 }) _ = ReplanAsync();
        };
        events.FlightsChanged += () =>
        {
            Reload();
            RefreshTrafficText();
        };
        events.SaveChanged += () =>
        {
            Reload(); // the open flight closes if it belongs to the last save
            RefreshSavedMissions();
        };
        sync.ShipsFollowed += _ => FollowShips();
        sync.Link.GameUpdated += _ => RefreshLive();
        sync.Link.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(KspLink.IsConnected) or nameof(KspLink.InFlight)) RefreshLive();
        };
        sync.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SaveSync.Save)) RefreshLive();
        };

        InitTraffic();
        UseActiveCraftCommand = new RelayCommand(() => _ = UseActiveCraftAsync(), () => _selected is not null && _sync.ActiveCraft is not null && !_busy);
        ReplanCommand = new RelayCommand(() => _ = ReplanAsync(),
            () => (_selected is { Kind: FlightKind.Mission } || _selected is { Craft: not null } f && CanReplan(f)) && !_busy);
        NextStepCommand = new RelayCommand(() => _ = StepToAsync(+1), () => _selected is { Kind: FlightKind.Mission } f && f.StepIndex < f.Steps.Count && !_busy);
        PreviousStepCommand = new RelayCommand(() => _ = StepToAsync(-1), () => _selected is { Kind: FlightKind.Mission, StepIndex: > 0 } && !_busy);
        FlyMissionCommand = new RelayCommand(() =>
        {
            if (_missionToFly?.Mission is { } mission) _events.RequestFlyMission(mission.Id);
            else QuickFlightRequested?.Invoke();
        }, () => _missionToFly is not null);
        RefreshSavedMissions();
        UseReplanChoiceCommand = new RelayCommand<ReplanChoiceRow>(r =>
        {
            if (_choicesHandOver) _ = PickHandOverAsync(r!);
            else UseReplanChoice(r!);
        }, r => r is { CanUse: true } && !_busy);
        KeepOldBurnsCommand = new RelayCommand(() =>
        {
            var handOver = _choicesHandOver;
            ClearReplanChoices();
            Status = !handOver ? "Kept the old burns." : IsTrafficFlying ? "Traffic Control keeps flying its plan." : "Not handed over.";
        });
        var (dvLimit, hoursLimit) = sync.SettingsRepository.LoadReplanLimits();
        _replanDvLimit = dvLimit ?? ReplanLimits.DefaultDv;
        _replanHoursLimit = hoursLimit ?? ReplanLimits.DefaultHours;
        SendBurnCommand = new RelayCommand<FlightBurnRow>(r => _ = SendAsync([r.Burn], replace: false), r => CanSend && r.State != BurnState.Passed);
        SendNextCommand = new RelayCommand(() => _ = SendAsync([NextOwnBurn()!.Burn], replace: false), () => CanSend && NextOwnBurn() is not null);
        SendAllCommand = new RelayCommand(() => _ = SendAsync(OwnFutureBurns(), replace: true), () => CanSend && OwnFutureBurns().Count > 0);
        DeleteCommand = new RelayCommand(Delete, () => _selected is not null);
        Reload();
        SelectedFlight = Flights.FirstOrDefault();
    }

    public ObservableCollection<Flight> Flights { get; } = [];
    public ObservableCollection<FlightBurnRow> Burns { get; } = [];

    public RelayCommand UseActiveCraftCommand { get; }
    public RelayCommand ReplanCommand { get; }
    public RelayCommand<FlightBurnRow> SendBurnCommand { get; }
    public RelayCommand SendNextCommand { get; }
    public RelayCommand SendAllCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand NextStepCommand { get; }
    public RelayCommand PreviousStepCommand { get; }
    public RelayCommand FlyMissionCommand { get; }

    /// <summary>What Fly starts: saved missions by program, then a quick flight that belongs to no mission.</summary>
    public ObservableCollection<FlyChoice> SavedMissions { get; } = [];

    public bool HasSavedMissions => SavedMissions.Any(c => c.Mission is not null);

    /// <summary>Fly with "Quick flight" picked: the view opens From here, where a plan from the craft is made and flown.</summary>
    public event Action? QuickFlightRequested;

    public FlyChoice? MissionToFly
    {
        get => _missionToFly;
        set { if (SetProperty(ref _missionToFly, value)) CommandManager.InvalidateRequerySuggested(); }
    }

    /// <summary>Reads the saved missions again (the list opens, or another save was chosen), keeping the one picked.</summary>
    public void RefreshSavedMissions()
    {
        if (_missions is null) return;
        var keep = _missionToFly;
        var programs = _missions.GetPrograms().ToDictionary(p => p.Id, p => p.Name);
        SavedMissions.Clear();
        // Records have no route to fly. Missions by program (in-flight ones first), loose missions after them.
        var order = new[] { MissionState.InFlight, MissionState.Ready, MissionState.Draft, MissionState.Done, MissionState.Failed };
        foreach (var m in _missions.GetAll().Where(m => !m.Info.IsRecord)
                     .Select(m => (Mission: m, Program: m.Info.ProgramId is { } id && programs.TryGetValue(id, out var name) ? name : null))
                     .OrderBy(x => x.Program is null).ThenBy(x => x.Program, StringComparer.CurrentCulture)
                     .ThenBy(x => Array.IndexOf(order, x.Mission.Info.State)).ThenBy(x => x.Mission.Info.Number ?? x.Mission.Name, StringComparer.CurrentCulture))
            SavedMissions.Add(new FlyChoice(m.Mission, m.Program?.ToUpperInvariant() ?? "OTHER MISSIONS",
                (m.Mission.Info.Number is { Length: > 0 } number ? number + "  " : "") + m.Mission.Name
                + (m.Mission.Info.State == MissionState.InFlight ? "  · in flight" : "")));
        SavedMissions.Add(FlyChoice.Quick);
        _missionToFly = SavedMissions.FirstOrDefault(c => keep is not null && (c.Mission?.Id == keep.Mission?.Id))
                        ?? SavedMissions.FirstOrDefault(c => c.Mission is not null) ?? FlyChoice.Quick;
        OnPropertyChanged(nameof(MissionToFly));
        OnPropertyChanged(nameof(HasSavedMissions));
    }

    /// <summary>Asks the user a yes/no question; the view supplies the dialog.</summary>
    public Func<string, bool> Confirm { get; set; } = _ => true;

    public Flight? SelectedFlight
    {
        get => _selected;
        set
        {
            if (_storing) return; // the Flights list letting go of the flight being swapped for its re-planned copy
            if (!SetProperty(ref _selected, value)) return;
            Status = null;
            ClearReplanChoices();
            RebuildBurns();
        }
    }

    public bool HasFlight => _selected is not null;
    public bool HasNoFlights => Flights.Count == 0;
    public bool HasNoSelection => _selected is null;

    public string NoSelectionText => Flights.Count == 0
        ? "No flights yet. To fly a whole mission, pick a saved one in the Flights pane (or click Fly this mission in Mission Planning). For a quick burn or a trip from where you are, use the From here pane (Land at a spot lands). Or plan on the Rendezvous, Resonant Orbits or Transfer Planner tool, then click Fly this plan (or window), or Fly this landing on a mission's landing spot."
        : "Pick a flight in the Flights pane to see its burns and send them to KSP.";

    // ---------------- The game ----------------

    /// <summary>The live link, in a line: what's being flown, its orbit and target.</summary>
    public string GameText
    {
        get
        {
            var link = _sync.Link;
            if (!link.IsConnected) return "Not connected to KSP. Use KSP › Connect to KSP to follow the game and send burns.";
            if (!link.InFlight) return "In KSP, but not flying a craft. Switch to one (or launch) to send burns.";
            var game = link.Game;
            var active = game?.Active;
            var target = game?.Target?.Name ?? game?.TargetBody;
            var orbit = active?.Orbit is { IsClosed: true } o && o.BodyName is { } body && Body(body) is { } b ? $" · {OrbitText(o.ToElements(), b)} around {body}" : "";
            return $"Flying {active?.Name ?? "nothing"}{orbit}" + (target is null ? "" : $" · target {target}");
        }
    }

    public string GameTimeText => _sync.Now is { } now ? _calendar.FormatDate(now) + (_sync.Link.IsConnected ? "" : " (when KSP last saved)") : "";

    /// <summary>Burns can go to the game: connected and flying a craft.</summary>
    public bool CanSend => _sync.Link.InFlight && !_busy && !IsTrafficFlying;

    // ---------------- The flight ----------------

    public string KindText => _selected?.Kind switch
    {
        FlightKind.Rendezvous => _selected.Targets.Count == 0 ? "Rendezvous" : $"Rendezvous with {string.Join(", then ", _selected.Targets.Select(t => t.Name))}",
        FlightKind.Resonant => $"Deploy {_selected.SatelliteCount} satellites at {_selected.AltitudeM / 1000:#,0.#} km around {_selected.BodyName}",
        FlightKind.Burns when IsTrip(_selected) => $"To {_selected.DestinationName}, arriving {_selected.AltitudeM / 1000:#,0.#} km up" +
                                                   (_selected.ArrivalInclinationDeg is { } i ? $", inclined {i:0.#}°" : "") +
                                                   ". Re-plan from wherever the craft is on the way.",
        FlightKind.Burns => $"Planned from where the craft was around {_selected.BodyName}. To plan it again, use the From here pane.",
        FlightKind.Landing => $"Land at {_selected.Landing?.Target.Name} on {_selected.BodyName}" +
                              $" ({_selected.Landing?.Target.LatitudeDeg:0.###}°, {_selected.Landing?.Target.LongitudeDeg:0.###}°)" +
                              (_selected.LandSooner ? ", the sooner way" : "") + ". Re-plan from the craft's orbit around " + _selected.BodyName + ".",
        FlightKind.Transfer => $"To {_selected.DestinationName} in the window leaving {_selected.OriginName} {_calendar.FormatDate(_selected.TransferDepartureUt)}, " +
                               $"{_calendar.FormatDuration(_selected.TransferFlightTimeS)} there. Re-plan from wherever the craft is on the way.",
        FlightKind.Mission => _selected.StepIndex >= _selected.Steps.Count
            ? $"Mission flown: all {_selected.Steps.Count} steps."
            : $"Step {_selected.StepIndex + 1} of {_selected.Steps.Count}: {_selected.Steps[_selected.StepIndex].Title}. Each step is planned from the craft's real " +
              "orbit once it gets there, and the steps after it from where it leaves the craft.",
        _ => "",
    };

    // ---------------- A mission ----------------

    public bool HasMission => _selected is { Kind: FlightKind.Mission };

    /// <summary>A mission's steps: the ones flown, the one being flown, and the rest as planned from where it leaves the craft.</summary>
    public ObservableCollection<MissionStepRow> MissionSteps { get; } = [];

    /// <summary>"1,980 m/s still to burn, landing Year 1, Day 12" — what the steps from here add up to.</summary>
    public string MissionTotalText
    {
        get
        {
            if (_selected is not { Kind: FlightKind.Mission } f || f.StepPlans.Count == 0) return "";
            var planned = f.StepPlans.TakeWhile(p => p.IsPlanned).ToList();
            var dv = planned.Sum(p => p.DeltaV);
            var rest = planned.Count < f.StepPlans.Count ? $" for the next {planned.Count} step{(planned.Count == 1 ? "" : "s")}" : "";
            return $"{Format.Speed0(dv)} still to burn{rest}" + (planned.Count > 0 ? $", done {_calendar.FormatDate(planned[^1].EndUt)}" : "");
        }
    }

    private void RebuildMissionSteps()
    {
        MissionSteps.Clear();
        if (_selected is not { Kind: FlightKind.Mission } f) return;
        for (var i = 0; i < f.Steps.Count; i++)
        {
            var step = f.Steps[i];
            var plan = f.StepPlans.FirstOrDefault(p => p.Step == i);
            var done = i < f.StepIndex;
            var current = i == f.StepIndex;
            var flying = current && f.TrafficStep == i;
            var dv = done || plan is not { IsPlanned: true } || step.Kind == MissionStepKind.Event ? ""
                : step.Kind == MissionStepKind.Launch ? "by hand" : Format.Speed0(plan.DeltaV);
            var when = done || plan is not { IsPlanned: true } ? ""
                : plan.Burns.Count > 0 ? $"{_calendar.FormatDate(plan.Burns[0].Ut)} → {_calendar.FormatDate(plan.EndUt)}"
                : step.Kind == MissionStepKind.Launch && plan.Assumed ? $"in orbit about {_calendar.FormatDate(plan.EndUt)}" : "";
            var note = done ? null : plan?.Problem ?? (current ? null : plan?.Note);
            var state = done ? "Done" : flying ? "Traffic Control flying" : current && step.ByTraffic ? "Now · hand over when ready" : current ? "Now" : "";
            MissionSteps.Add(new MissionStepRow(i + 1, step.Title, state, dv, when, note, current, done)
            {
                CanTraffic = MissionTraffic.TrafficCanFly(step),
                ByTraffic = step.ByTraffic,
                IsTrafficFlying = flying,
            });
        }
    }

    public string CraftText => _selected?.Craft is { } craft
        ? $"Flown by {craft.Name}" + (craft.SaveVesselId is null ? " (not in the save yet)" : "")
        : "No craft chosen yet: switch to it in KSP, then click \"Use the craft I'm flying\".";

    public string? Note => _selected?.Note;
    public bool HasNote => !string.IsNullOrEmpty(Note);

    public string PlannedText => _selected is { } f ? $"Planned for {_calendar.FormatDate(f.PlannedUt)}" : "";

    /// <summary>A flight that starts around another body: the Δv map's steps to fly first, until it's re-planned from there.</summary>
    public bool HasApproach => _selected?.Approach is not null;

    public string ApproachTitle => _selected is { Approach: { } a } f
        ? $"First, get to {f.BodyName}'s {a.ParkingAltitudeM / 1000:#,0.#} km orbit · {Format.Speed0(a.DeltaV)}" : "";

    public IReadOnlyList<string> ApproachSteps => _selected?.Approach is { } a
        ? a.Steps.Select((s, i) => $"{i + 1}. {s.Title}   {Format.Speed0(s.DeltaV)}").ToList() : [];

    /// <summary>How far the craft is from where the plan has it now.</summary>
    public string DriftText { get => _driftText; private set => SetProperty(ref _driftText, value); }

    /// <summary>Far enough off the plan that Re-plan is worth it.</summary>
    public bool IsDrifting { get => _isDrifting; private set => SetProperty(ref _isDrifting, value); }

    /// <summary>What the last send or re-plan did, or why it couldn't.</summary>
    public string? Status { get => _status; private set { if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(HasStatus)); } }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    // ---------------- Updating ----------------

    private void Reload()
    {
        var keep = _selected?.Id;
        Flights.Clear();
        foreach (var f in _flights.GetAll()) Flights.Add(f);
        _selected = Flights.FirstOrDefault(f => f.Id == keep) ?? Flights.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedFlight));
        OnPropertyChanged(nameof(HasNoFlights));
        RebuildBurns();
    }

    /// <summary>
    /// Stores a changed flight and keeps showing it. Swapping it into <see cref="Flights"/> makes the Flights list drop its
    /// selection (it writes null back to <see cref="SelectedFlight"/>), which would close the flight: that write is ignored,
    /// and the list is pointed at the new copy.
    /// </summary>
    private void Store(Flight flight)
    {
        // A step Traffic Control flies keeps the add-on's burns as they are.
        if (flight.TrafficStep is null) flight = WithKicks(flight);
        if (Flights.FirstOrDefault(f => f.Id == flight.Id) is { } before) MarkProgress(before, flight);
        _flights.Update(flight);
        var i = Flights.ToList().FindIndex(f => f.Id == flight.Id);
        _selected = flight;
        _storing = true;
        try
        {
            if (i >= 0) Flights[i] = flight;
        }
        finally
        {
            _storing = false;
        }
        OnPropertyChanged(nameof(SelectedFlight));
        RebuildBurns();
    }

    private bool _storing; // swapping a re-planned flight into the list

    /// <summary>
    /// The flight with each long escape burn split into apoapsis-raising kicks on the orbits before (docs/MATH.md §3.12),
    /// for the craft's engines as the save last recorded them; unchanged when none is too long or the engines aren't known.
    /// </summary>
    private Flight WithKicks(Flight f)
    {
        if (f.StartOrbit is not { } start || f.Craft?.SaveVesselId is not { } id || Body(f.BodyName) is not { } around) return f;
        // The live craft when it's the one being flown: its real mass and the engines it has running now. Otherwise the
        // save's, with limiters but every engine on the craft (other stages too), so a guess.
        var live = _sync.ActiveCraft?.SaveVesselId == id && _sync.Link.Game?.ActiveEngine is { MassT: > 0, AvailableThrustKn: > 0, VacuumIspS: > 0 } e
            ? new BurnEngine(e.MassT, e.AvailableThrustKn, e.VacuumIspS)
            : null;
        var engine = live;
        if (engine is null)
        {
            if (_sync.FindVessel(id) is not { } vessel) return f;
            try { engine = VesselAnalysis.Analyze(vessel, _sync.Parts.Catalog) is { ThrustKn: > 0, EffectiveIspS: > 0, WetMassT: > 0 } r
                    ? new BurnEngine(r.WetMassT, r.ThrustKn, r.EffectiveIspS) : null; }
            catch (Exception) { return f; }
            if (engine is null) return f;
        }
        var earliest = Math.Max(start.EpochS, (_sync.Now ?? f.PlannedUt) + f.LeadS);
        var (burns, note) = LongBurns.Split(f.Burns, start, around, _sync.StockBodies().Values, engine, LongBurns.DefaultMaxBurnS, earliest);
        if (note is null) return f;
        if (live is null) note += " Burn lengths are from the save's engines: fly the craft and re-plan for its real thrust.";
        return f with { Burns = burns, Note = f.Note is { Length: > 0 } was ? was + " " + note : note };
    }

    private void RebuildBurns()
    {
        Burns.Clear();
        if (_selected is { } f)
            for (var i = 0; i < f.Burns.Count; i++) Burns.Add(new FlightBurnRow(i + 1, f.Burns[i]));
        RebuildMissionSteps();
        RebuildVesselCards();
        foreach (var name in new[]
                 {
                     nameof(HasFlight), nameof(HasNoSelection), nameof(NoSelectionText), nameof(KindText), nameof(CraftText), nameof(Note), nameof(HasNote), nameof(PlannedText), nameof(HasApproach),
                     nameof(ApproachTitle), nameof(ApproachSteps), nameof(HasMission), nameof(MissionTotalText),
                 })
            OnPropertyChanged(name);
        RefreshLive();
    }

    /// <summary>Countdowns, which burns are on the craft, the drift, and the game line. Runs every time the game is read.</summary>
    private void RefreshLive()
    {
        foreach (var name in new[] { nameof(GameText), nameof(GameTimeText), nameof(CanSend) }) OnPropertyChanged(name);
        var now = _sync.Now;
        var nodes = _sync.Link.Game?.ActiveNodes ?? [];
        var nextSet = false;
        foreach (var row in Burns)
        {
            var ut = row.Burn.Ut;
            row.Countdown = now is not { } t ? "" : ut >= t ? "in " + Duration(ut - t) : Duration(t - ut) + " ago";
            var onCraft = nodes.Any(n => Math.Abs(n.Ut - ut) < 1 && Math.Abs(n.Prograde - row.Burn.Burn.Prograde) < 0.5);
            row.State = now is { } t2 && ut < t2 ? BurnState.Passed : onCraft ? BurnState.OnCraft : !nextSet ? BurnState.Next : BurnState.Upcoming;
            if (row.State is BurnState.Next or BurnState.OnCraft) nextSet = true;
        }
        RefreshNextBurn(now);
        RefreshVesselCards();
        RefreshDrift(now);
        ReplanAfterBurn(now);
        AdvanceMission(now);
        RefreshTrafficText();
        PollTraffic();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>
    /// Once the craft has finished a mission step (in orbit after the launch, around the body a trip goes to, on the
    /// ground…), moves on to the next and plans it, and every step after it, from the craft's real orbit. Only updates
    /// the flight: nothing is sent to KSP.
    /// </summary>
    private void AdvanceMission(double? now)
    {
        // A step Traffic Control flies moves on only when the add-on says it's done (PollTraffic), never from the orbit.
        if (_busy || !_sync.Link.IsConnected || _selected is not { Kind: FlightKind.Mission, Craft: not null, TrafficStep: null } f || now is not { } t
            || _heldAt == (f.Id, f.StepIndex) || Situation(f, t) is not { } here) return;
        if (MissionFlights.Current(f.Steps, f.StepIndex, here, f.StepPlans, _sync.StockBodies(), SettleS) == f.StepIndex) return;
        _ = ReplanMissionAsync(f, advance: true);
    }

    /// <summary>Where the mission's craft is now, for planning; null without a craft, or when it can't be found.</summary>
    private MissionSituation? Situation(Flight f, double now)
    {
        if (f.Craft is not { } craft || _sync.WhereIs(craft) is not var (body, path, landed)) return null;
        // A craft on the ground the game doesn't say the body of: where the step being flown starts.
        body ??= landed ? f.StepPlans.FirstOrDefault(p => p.Step == f.StepIndex)?.StartBodyName ?? f.MissionStart?.BodyName : null;
        if (body is null || !landed && path is null) return null;
        return new MissionSituation(body, path?.ToElements(), landed, now);
    }

    /// <summary>
    /// Plans a mission from its craft (the step being flown from the real orbit, the rest from where each leaves the
    /// craft), or without one from where the mission starts. With <paramref name="advance"/>, first moves past the
    /// steps the craft has finished.
    /// </summary>
    private async Task ReplanMissionAsync(Flight f, bool advance)
    {
        // Without game time (no save, not connected) the mission is still shown planned, from the start of the game.
        var now = _sync.Now ?? 0;
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var bodies = _sync.StockBodies();
            // Landings at a spot need their body's rotation; read it (live, or from the bake) before planning.
            var context = await PlanContextAsync(f, bodies);

            var here = Situation(f, now);
            var from = f.StepIndex;
            if (advance && here is not null) f = f with { StepIndex = MissionFlights.Current(f.Steps, f.StepIndex, here, f.StepPlans, bodies, SettleS) };
            // A step another of the mission's vessels flies: plan it from that vessel's craft.
            var swapped = f.WithStepVessel();
            if (!ReferenceEquals(swapped, f))
            {
                f = swapped;
                here = Situation(f, now);
            }
            var was = f.StepPlans.FirstOrDefault(p => p.Step == f.StepIndex);
            var flight = f;
            // Flying a trip step from the craft's real orbit: three versions (keep the leg's window and arrival, cheapest,
            // soonest), asking when keeping it changes the step a lot (docs/MATH.md §8.9).
            var trip = here is not null && f.StepIndex == from && f.Steps.ElementAtOrDefault(f.StepIndex)?.Kind == MissionStepKind.Trip;
            if (trip)
            {
                var arrival = was is { IsPlanned: true } ? was.EndUt : (double?)null;
                var budget = f.Craft is { } c ? DeltaVBudget(c) : null;
                var keepGoal = arrival is { } a ? CorrectionGoal.Keep(a) : null;
                var versions = await Task.Run(() =>
                {
                    Flight? Version(CorrectionGoal? goal)
                    {
                        try { return WithStepWindow(MissionFlights.Replan(flight, here!, context with { TripGoal = goal, DeltaVBudget = budget })); }
                        catch (ArgumentException) { return null; }
                    }
                    Flight? Planned(Flight? v) => v?.StepPlans.FirstOrDefault(p => p.Step == flight.StepIndex) is { IsPlanned: true } ? v : null;
                    return (Keep: Planned(Version(keepGoal)), Cheapest: Planned(Version(CorrectionGoal.Cheapest(arrival))),
                        Soonest: Planned(Version(CorrectionGoal.Soonest(budget, arrival))));
                });
                if (versions.Keep is not null || versions.Cheapest is not null || versions.Soonest is not null)
                {
                    var shown = versions.Keep ?? versions.Cheapest ?? versions.Soonest!;
                    Offer(f, now, versions.Keep, versions.Cheapest, versions.Soonest, MissionStatus(shown, from, was, true, now));
                    return;
                }
            }
            var planned = await Task.Run(() => here is null ? MissionFlights.PlanFromStart(flight, now, context) : MissionFlights.Replan(flight, here, context));
            Store(planned);
            Status = MissionStatus(planned, from, was, here is not null, now) + NoCraftNote(planned)
                     + (_sync.Now is null ? " No game time yet, so it's planned from Year 1, Day 1: connect to KSP or link a save to plan from now." : "");
        }
        catch (ArgumentException ex)
        {
            Status = $"Couldn't plan the mission: {ex.Message}";
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>
    /// A mission flight with the step being flown keeping the launch window it's now planned through, so the next
    /// re-plan keeps that one (a cheaper or sooner one picked from the choices, or the next good one after a missed window).
    /// </summary>
    private static Flight WithStepWindow(Flight f)
    {
        if (f.StepPlans.FirstOrDefault(p => p.Step == f.StepIndex)?.Window is not { } w || f.StepIndex >= f.Steps.Count) return f;
        var step = f.Steps[f.StepIndex];
        if (step.Window is { } old && Math.Abs(old.DepartureUt - w.DepartureUt) < 1 && Math.Abs(old.FlightTimeS - w.FlightTimeS) < 1) return f;
        var steps = f.Steps.ToList();
        steps[f.StepIndex] = step with { Window = new TransferLeg(step.Window?.EarliestDepartureUt ?? w.DepartureUt, w.DepartureUt, w.FlightTimeS) };
        return f with { Steps = steps };
    }

    /// <summary>What a mission re-plan did, in a line or two: steps finished, what the step being flown costs now.</summary>
    private string MissionStatus(Flight f, int from, MissionStepPlan? was, bool live, double now)
    {
        var parts = new List<string>();
        var done = f.StepIndex - from;
        if (done > 0) parts.Add(done == 1 ? $"Step {from + 1} done." : $"Steps {from + 1}–{f.StepIndex} done.");
        if (f.StepIndex >= f.Steps.Count) return string.Join(" ", parts.Append("That's the whole mission flown."));
        var plan = f.StepPlans.FirstOrDefault(p => p.Step == f.StepIndex);
        var where = live ? $"from {f.Craft!.Name}'s real {(plan?.StartOrbit is null ? "position" : "orbit")}" : "from where the mission starts";
        var step = $"step {f.StepIndex + 1} ({f.Steps[f.StepIndex].Title})";
        if (plan is { IsPlanned: false }) parts.Add($"Couldn't plan {step}: {plan.Problem}");
        else
        {
            var cost = plan is null || plan.Burns.Count == 0 ? "" : $": {Format.Speed0(plan.DeltaV)}" +
                (was is { IsPlanned: true, Burns.Count: > 0 } && Math.Abs(was.DeltaV - plan.DeltaV) >= 1 ? $" (was {Format.Speed0(was.DeltaV)})" : "");
            parts.Add($"Planned {step} {where} at {_calendar.FormatDate(now)}{cost}.");
            var after = f.StepPlans.Count(p => p.Step > f.StepIndex && p.IsPlanned);
            if (after > 0) parts.Add(after == 1 ? "The step after it follows on from there." : $"The {after} steps after it follow on from there.");
        }
        if (!live && f.Craft is null) parts.Add("Switch to the craft in KSP and click \"Use the craft I'm flying\" to plan from its real orbit.");
        return string.Join(" ", parts);
    }

    /// <summary>Moves a mission on a step (or back one) by hand, and plans it from the craft (or from where the mission starts).</summary>
    private async Task StepToAsync(int by)
    {
        if (_selected is not { Kind: FlightKind.Mission } f) return;
        if (IsTrafficFlying)
        {
            if (!Confirm($"Traffic Control is flying step {f.StepIndex + 1} with {f.TrafficVessel}. Stop it there and {(by > 0 ? "move on" : "go back")} a step?")) return;
            try { await _sync.Link.CancelTripAsync(f.TrafficVessel!); }
            catch (Exception) { Status = "Couldn't reach KSP to stop Traffic Control: stop it in the game's Traffic Controller window first."; return; }
            f = f with { TrafficStep = null, TrafficVessel = null };
        }
        var index = Math.Clamp(f.StepIndex + by, 0, f.Steps.Count);
        // Back a step: stay there, even if the craft looks to have finished it, until the player moves on.
        _heldAt = by < 0 ? (f.Id, index) : null;
        await ReplanMissionAsync(f with { StepIndex = index }, advance: false);
    }

    /// <summary>
    /// Once a rendezvous burn has been flown (its node time is <see cref="SettleS"/> behind), re-plans the rest of the leg
    /// from the craft's real orbit, once per burn. Only updates the flight: nothing is sent to KSP.
    /// </summary>
    private void ReplanAfterBurn(double? now)
    {
        if (_busy || !_sync.Link.IsConnected || _selected is not { Kind: FlightKind.Rendezvous, Craft: not null } f || now is not { } t) return;
        var flown = f.Burns.Where(b => !b.ByReleasedCraft && b.Ut > f.PlannedUt && b.Ut + SettleS < t).Select(b => b.Ut).DefaultIfEmpty(double.NaN).Max();
        if (double.IsNaN(flown) || _autoTried == (f.Id, flown) || !f.Burns.Any(b => !b.ByReleasedCraft && b.Ut > t)) return;
        _autoTried = (f.Id, flown);
        ReplanRest(f, t, afterBurn: true);
    }

    /// <summary>
    /// Re-plans the rest of the current rendezvous leg, keeping its steps and meeting time (docs/MATH.md §8.2). False when
    /// the leg hasn't started, so the whole flight is planned again instead.
    /// </summary>
    private bool ReplanRest(Flight f, double now, bool afterBurn)
    {
        if (Body(f.BodyName) is not { } body || f.Craft is not { } craft || _sync.OrbitOf(craft) is not { } orbit || orbit.BodyName != f.BodyName) return false;
        try
        {
            var start = orbit.ToElements();
            var rest = FlightReplan.RendezvousRest(f, body, start, TargetOrbit, now, Math.Min(f.LeadS, CorrectionLeadS));
            if (rest is null) return false;
            Store(f with { Burns = rest.Burns, Targets = rest.Targets, StartOrbit = start, PlannedUt = now });
            var onCraft = _sync.Link.Game?.ActiveNodes.Count > 0 ? " Send all burns to replace the nodes on the craft." : "";
            Status = (afterBurn ? $"Burn flown, so the rest was re-planned from {craft.Name}'s real orbit. " : "Re-planned the rest of this leg. ") + rest.Summary + onCraft;
        }
        catch (ArgumentException ex)
        {
            Status = ex.Message;
        }
        return true;
    }

    /// <summary>A target's orbit now: live while connected, else as planned.</summary>
    private OrbitalElements TargetOrbit(FlightTarget t) =>
        (t.SaveVesselId is { } id ? _sync.OrbitOf(new FlightCraft(t.Name, id))?.ToElements() : null) ?? t.Orbit;

    private void RefreshDrift(double? now)
    {
        IsDrifting = false;
        if (_selected is not { } f || now is not { } t) { DriftText = ""; return; }
        if (f.Craft is not { } craft || IsTrafficFlying) { DriftText = ""; return; }
        if (f.Kind == FlightKind.Mission && MissionDrift(f, craft) is { } text)
        {
            DriftText = text;
            return;
        }
        if (Body(f.BodyName) is not { } body) { DriftText = ""; return; }
        var orbit = _sync.OrbitOf(craft);
        if ((f.Kind == FlightKind.Transfer || IsTrip(f)) && _sync.PathOf(craft)?.BodyName is { } around && around != f.BodyName)
        {
            // On the way: into the parent's sphere after the ejection, or arrived.
            IsDrifting = around != f.DestinationName;
            DriftText = around == f.DestinationName
                ? $"{craft.Name} has reached {around}: capture with the burn above, or Circularize at periapsis in the From here pane."
                : $"{craft.Name} is around {around} now: Re-plan from here to correct the course from its real path.";
            return;
        }
        if (orbit is null || orbit.BodyName != f.BodyName)
        {
            DriftText = f.TripFromBody is not null && orbit?.BodyName is { } on
                ? $"{craft.Name} is around {on}: fly the trip's burns to {f.BodyName}. Re-plan from here corrects them from the real path."
                : f.Approach is not null && orbit?.BodyName is { } there
                ? $"{craft.Name} is around {there}: fly the steps above to {f.BodyName}'s orbit, then Re-plan from here."
                : $"{craft.Name} isn't in orbit around {f.BodyName} right now.";
            return;
        }
        if (f.DriftM(orbit.ToElements(), t, body.Mu) is not { } drift)
        {
            DriftText = "Not in the planned orbit yet.";
            return;
        }
        IsDrifting = drift > DriftThresholdM;
        DriftText = IsDrifting
            ? $"{craft.Name} is {Distance(drift)} off the planned path. " +
              (CanReplan(f) ? "Re-plan to fly the rest from where it really is." : "Plan it again from here in the From here pane.")
            : $"On plan: {Distance(drift)} from the planned path.";
    }

    /// <summary>
    /// What to say about a mission's craft when it isn't simply on (or off) the planned path: the mission is flown, a
    /// launch is still to fly, or the craft is around another body than the step's burns are for. Null otherwise.
    /// </summary>
    private string? MissionDrift(Flight f, FlightCraft craft)
    {
        if (f.StepIndex >= f.Steps.Count) return "The whole mission is flown.";
        var step = f.Steps[f.StepIndex];
        if (_sync.WhereIs(craft) is not var (body, path, landed)) return $"{craft.Name} isn't in the game or the save right now.";
        if (step.Kind == MissionStepKind.Launch)
            return landed ? $"{craft.Name} is on the ground: launch when you're ready. Once it's in orbit, the next step is planned from there."
                : $"Climbing to orbit: once {craft.Name} is in a stable orbit, the next step is planned from it.";
        if (landed) return $"{craft.Name} is on the ground{(body is null ? "" : " on " + body)}.";
        if (body is not null && body != f.BodyName)
        {
            IsDrifting = true;
            return step.Kind == MissionStepKind.Trip
                ? $"{craft.Name} is around {body} on the way to {step.BodyName}: Re-plan from here to correct the course from its real path."
                : $"{craft.Name} is around {body}, but this step's burns are for {f.BodyName}'s orbit: Re-plan from here.";
        }
        return path is null ? $"{craft.Name} isn't on a path the planner can follow right now." : null;
    }

    // ---------------- Commands ----------------

    /// <summary>The craft being flown becomes the flight's craft, and the flight is planned from its orbit.</summary>
    private async Task UseActiveCraftAsync()
    {
        if (_selected is not { } f || _sync.ActiveCraft is not { } craft) return;
        if (f.Craft is { } current && current != craft && !Confirm($"This flight is flown by {current.Name}. Fly it with {craft.Name} instead?")) return;
        Store(f.VesselTag is { } tag && f.Vessels.Count > 0 ? f.WithVesselCraft(tag, craft) : f with { Craft = craft });
        await ReplanAsync();
    }

    /// <summary>Plans the rest of the flight again from where the craft really is, starting at least the lead time from now.</summary>
    private async Task ReplanAsync()
    {
        // Traffic Control flying the step: plan it again from the real orbit and offer to send the new plan in place of its own.
        if (IsTrafficFlying)
        {
            await HandOverAsync(auto: false);
            return;
        }
        if (_selected is { Kind: FlightKind.Mission } mission)
        {
            await ReplanMissionAsync(mission, advance: _heldAt != (mission.Id, mission.StepIndex));
            return;
        }
        if (_selected is not { } f || f.Craft is not { } craft || !CanReplan(f)) return;
        if (Body(f.BodyName) is not { } body) { Status = $"{f.BodyName} isn't in the planner's bodies."; return; }
        if (_sync.Now is not { } now) { Status = "No game time yet: connect to KSP or link a save."; return; }
        if (IsTrip(f))
        {
            await ReplanTripAsync(f, craft, now);
            return;
        }
        if (f.Kind == FlightKind.Transfer)
        {
            await ReplanTransferAsync(f, craft, now);
            return;
        }
        if (f.Kind == FlightKind.Landing)
        {
            await ReplanLandingAsync(f, body, craft, now);
            return;
        }
        var orbit = _sync.OrbitOf(craft);
        // A rendezvous that starts with a trip from another body: plan it again from wherever the craft is on the way.
        if (f is { Kind: FlightKind.Rendezvous, TripFromBody: not null } && orbit?.BodyName is { } around && around != f.BodyName && Body(around) is { } aroundBody)
        {
            _busy = true;
            CommandManager.InvalidateRequerySuggested();
            try
            {
                if (await ReplanRendezvousAsync(f, body, orbit.ToElements(), now, aroundBody) is not { } trip) return;
                Store(trip);
                Status = $"Re-planned the trip from {craft.Name}'s orbit around {around} at {_calendar.FormatDate(now)}.";
            }
            catch (ArgumentException ex)
            {
                Status = $"Couldn't re-plan: {ex.Message}";
            }
            finally
            {
                _busy = false;
                CommandManager.InvalidateRequerySuggested();
            }
            return;
        }
        if (orbit is null || orbit.BodyName != f.BodyName)
        {
            Status = f.Approach is not null && orbit?.BodyName is { } there
                ? $"{craft.Name} is still around {there}. Fly the steps to {f.BodyName}'s orbit first, then re-plan from there."
                : $"{craft.Name} isn't in orbit around {f.BodyName}, so there's nothing to plan from.";
            return;
        }
        // Partway through a rendezvous leg: keep its steps and fix the rest, rather than starting the leg over.
        if (f.Kind == FlightKind.Rendezvous && ReplanRest(f, now, afterBurn: false)) return;

        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var start = orbit.ToElements();
            var replanned = f.Kind switch
            {
                FlightKind.Resonant => ReplanResonant(f, body, start, now),
                _ => await ReplanRendezvousAsync(f, body, start, now),
            };
            if (replanned is null) return;
            Store(replanned);
            Status = $"Re-planned from {craft.Name}'s orbit at {_calendar.FormatDate(now)}.";
        }
        catch (ArgumentException ex)
        {
            Status = $"Couldn't re-plan: {ex.Message}";
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>
    /// Plans a transfer flight again from wherever the craft is: its orbit around the origin (the window's burns), or its
    /// path on the way (a course correction). Three versions — keep the plan, cheapest, soonest — and a choice when the
    /// kept one differs much from the old plan (docs/MATH.md §8.9).
    /// </summary>
    private async Task ReplanTransferAsync(Flight f, FlightCraft craft, double now)
    {
        if (_sync.PathOf(craft) is not { BodyName: { } there } path || Body(there) is not { } around)
        {
            Status = $"{craft.Name} isn't in orbit, so there's nothing to plan from.";
            return;
        }
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var bodies = _sync.StockBodies().Values.ToList();
            var start = path.ToElements();
            var budget = DeltaVBudget(craft);
            var planned = f.PlannedArrivalUt ?? f.TransferDepartureUt + f.TransferFlightTimeS;
            var destination = f.DestinationName is { } name ? Body(name) : null;
            var versions = await Task.Run(() =>
            {
                Flight? Try(Func<Flight> plan) { try { return plan(); } catch (ArgumentException) { return null; } }
                var keep = Try(() => TransferFlights.Plan(f, bodies, around, start, now, f.LeadS, CorrectionGoal.Keep(planned)));
                Flight? cheapest, soonest;
                if (around.Name == f.OriginName && start.Eccentricity < 1 && destination is { } to)
                {
                    // Still around the origin: the other versions are other launch windows.
                    var options = Try2(() => TripPlanner.Options(around, to, start, now + f.LeadS, f.AltitudeM, bodies, deltaVLeft: budget));
                    Flight? Through(TripOption? o) => o?.Window is { } w
                        ? Try(() => TransferFlights.Plan(f with { TransferDepartureUt = w.DepartureUt, TransferFlightTimeS = w.FlightTimeS }, bodies, around, start, now, f.LeadS))
                        : null;
                    cheapest = Through(options?.FirstOrDefault());
                    soonest = Through(options?.Where(o => budget is not { } b || o.DeltaV <= b).MinBy(o => o.ArrivalUt));
                }
                else
                {
                    cheapest = Try(() => TransferFlights.Plan(f, bodies, around, start, now, f.LeadS, CorrectionGoal.Cheapest(planned)));
                    soonest = Try(() => TransferFlights.Plan(f, bodies, around, start, now, f.LeadS, CorrectionGoal.Soonest(budget, planned)));
                }
                return (keep, cheapest, soonest);
            });
            Offer(f, now, versions.keep, versions.cheapest, versions.soonest,
                $"Planned from {craft.Name}'s path around {around.Name} at {_calendar.FormatDate(now)}.");
        }
        catch (ArgumentException ex)
        {
            Status = $"Couldn't re-plan: {ex.Message}";
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private static IReadOnlyList<TripOption>? Try2(Func<IReadOnlyList<TripOption>> plan)
    {
        try { return plan(); }
        catch (ArgumentException) { return null; }
    }

    /// <summary>
    /// Plans a From here trip (Go to a body) again from wherever the craft is: its orbit before it leaves, or once on the
    /// way, a course correction from its real path. Three versions — keep the way picked, cheapest, soonest — and a
    /// choice when the kept one differs much from the old plan (docs/MATH.md §3.8, §8.9).
    /// </summary>
    private async Task ReplanTripAsync(Flight f, FlightCraft craft, double now)
    {
        if (_sync.PathOf(craft) is not { BodyName: { } there } path || Body(there) is not { } around)
        {
            Status = $"{craft.Name} isn't in orbit, so there's nothing to plan from.";
            return;
        }
        if (there == f.DestinationName)
        {
            Status = $"{craft.Name} has reached {there}: capture with the burn above, or Circularize at periapsis in the From here pane.";
            return;
        }
        if (Body(f.DestinationName!) is not { } to)
        {
            Status = $"{f.DestinationName} isn't in the planner's bodies.";
            return;
        }
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var bodies = _sync.StockBodies().Values.ToList();
            var start = path.ToElements();
            var earliest = now + Math.Min(f.LeadS, CorrectionLeadS);
            var budget = DeltaVBudget(craft);
            var planned = f.PlannedArrivalUt ?? f.Burns.LastOrDefault()?.Ut;
            var window = f.TransferFlightTimeS > 0 && now <= f.TransferDepartureUt + TransferFlights.LateFraction * f.TransferFlightTimeS
                ? (f.TransferDepartureUt, f.TransferFlightTimeS)
                : ((double, double)?)null;
            var keepGoal = planned is { } p ? CorrectionGoal.Keep(p) : null;
            var (keep, cheapest, soonest) = await Task.Run(() =>
            {
                IReadOnlyList<TripOption>? Opts(CorrectionGoal? g) =>
                    Try2(() => TripPlanner.Options(around, to, start, earliest, f.AltitudeM, bodies, f.ArrivalInclinationDeg, deltaVLeft: budget, correction: g));
                var cheap = Opts(CorrectionGoal.Cheapest(planned));
                var soon = Opts(CorrectionGoal.Soonest(budget, planned));
                TripOption? kept = null;
                if (window is { } w)
                    try { kept = TripPlanner.Plan(around, to, start, earliest, f.AltitudeM, bodies, w, f.ArrivalInclinationDeg, correction: keepGoal); }
                    catch (ArgumentException) { }
                if (kept is null && Opts(keepGoal) is { } keepOptions && planned is { } at)
                    kept = keepOptions.MinBy(o => Math.Abs(o.ArrivalUt - at));
                return (kept, cheap?.FirstOrDefault(), soon?.Where(o => budget is not { } b || o.DeltaV <= b).MinBy(o => o.ArrivalUt) ?? soon?.FirstOrDefault());
            });
            Flight? AsFlight(TripOption? o) => o is null ? null : f with
            {
                BodyName = around.Name,
                StartOrbit = start,
                Burns = o.Burns,
                PlannedUt = now,
                PlannedArrivalUt = o.ArrivalUt,
                TransferDepartureUt = o.Window?.DepartureUt ?? f.TransferDepartureUt,
                TransferFlightTimeS = o.Window?.FlightTimeS ?? f.TransferFlightTimeS,
                Note = o.Warnings.Count > 0 ? string.Join(" ", o.Warnings) : null,
            };
            var onCraft = _sync.Link.Game?.ActiveNodes.Count > 0 ? " Send all burns to replace the nodes on the craft." : "";
            var corrected = (keep ?? cheapest)?.IsCorrection == true;
            Offer(f, now, AsFlight(keep), AsFlight(cheapest), AsFlight(soonest),
                (corrected ? $"Corrected the course from {craft.Name}'s real path" : $"Planned from {craft.Name}'s orbit around {around.Name}") +
                $" at {_calendar.FormatDate(now)}." + onCraft);
        }
        catch (ArgumentException ex)
        {
            Status = $"Couldn't re-plan: {ex.Message}";
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>The craft's Δv to spend on a re-plan (90 % of what the save last recorded), or null when unknown.</summary>
    private double? DeltaVBudget(FlightCraft craft) => CraftDeltaV(craft) * (1 - TripPlanner.LeaveSoonMargin);

    /// <summary>The craft's whole vacuum Δv as the save last recorded it, or null when unknown.</summary>
    private double? CraftDeltaV(FlightCraft craft)
    {
        if (craft.SaveVesselId is not { } id || _sync.FindVessel(id) is not { } vessel) return null;
        try { return VesselAnalysis.Analyze(vessel, _sync.Parts.Catalog) is { DeltaVVacuum: > 0 } r ? r.DeltaVVacuum : null; }
        catch (Exception) { return null; }
    }

    // ---------------- Re-plan choices ----------------

    /// <summary>One version of a re-plan to pick from.</summary>
    public sealed record ReplanChoiceRow(string Title, string Detail, Flight Flight)
    {
        /// <summary>Why this version can't be used (a hand-over check it fails); null when it can.</summary>
        public string? Problem { get; init; }

        /// <summary>The plan Traffic Control is flying already: shown as Flying now, with nothing to send.</summary>
        public bool IsCurrent { get; init; }

        public bool HasProblem => Problem is not null;
        public bool CanUse => Problem is null && !IsCurrent;
        public bool ShowButton => !IsCurrent;
    }

    /// <summary>The versions of a re-plan that changed the plan a lot, to pick from; empty otherwise.</summary>
    public ObservableCollection<ReplanChoiceRow> ReplanChoices { get; } = [];

    public bool HasReplanChoices => ReplanChoices.Count > 0;

    /// <summary>What changed, above the choices.</summary>
    public string ReplanChoiceText { get => _replanChoiceText; private set => SetProperty(ref _replanChoiceText, value); }
    private string _replanChoiceText = "";

    public ICommand UseReplanChoiceCommand { get; }
    public ICommand KeepOldBurnsCommand { get; }

    /// <summary>A re-plan is applied straight away when it moves the Δv no more than this (m/s)…</summary>
    public string ReplanDvLimitText
    {
        get => _replanDvLimit.ToString("0", System.Globalization.CultureInfo.CurrentCulture);
        set
        {
            if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var v) && v >= 0)
            {
                _replanDvLimit = v;
                _sync.SettingsRepository.SaveReplanLimits(_replanDvLimit, _replanHoursLimit);
            }
            OnPropertyChanged();
        }
    }

    /// <summary>…and the next burn and the arrival no more than this (hours; the arrival also 1 % of the time left).</summary>
    public string ReplanHoursLimitText
    {
        get => _replanHoursLimit.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture);
        set
        {
            if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var v) && v >= 0)
            {
                _replanHoursLimit = v;
                _sync.SettingsRepository.SaveReplanLimits(_replanDvLimit, _replanHoursLimit);
            }
            OnPropertyChanged();
        }
    }

    private double _replanDvLimit = ReplanLimits.DefaultDv, _replanHoursLimit = ReplanLimits.DefaultHours;

    /// <summary>
    /// Applies a re-plan's kept version when it's close to <paramref name="old"/>; otherwise offers it with the cheapest
    /// and soonest versions to pick from (and leaves the old burns until one is picked).
    /// </summary>
    private void Offer(Flight old, double now, Flight? keep, Flight? cheapest, Flight? soonest, string status)
    {
        ClearReplanChoices();
        keep = keep is null ? null : WithKicks(keep);
        cheapest = cheapest is null ? null : WithKicks(cheapest);
        soonest = soonest is null ? null : WithKicks(soonest);
        var was = ReplanLimits.Measure(old, now);
        var limits = new ReplanLimits(_replanDvLimit, _replanHoursLimit * 3600);
        if (keep is not null && (was is null || limits.Close(was.Value, ReplanLimits.Measure(keep, now)!.Value, now)))
        {
            Store(keep);
            var m = ReplanLimits.Measure(keep, now);
            Status = status + (m is { } k ? $" {Format.Speed0(k.DeltaV)} in all, arriving {_calendar.FormatDate(k.ArrivalUt)}." : "");
            return;
        }
        var versions = new List<(string Title, Flight Flight)>();
        if (keep is not null) versions.Add(("Keep the plan", keep));
        if (cheapest is not null) versions.Add(("Cheapest", cheapest));
        if (soonest is not null) versions.Add(("Soonest arrival", soonest));
        // The same plan twice (within 10 m/s and an hour) shows once, under its first name.
        var shown = new List<(string Title, Flight Flight, ReplanLimits.Shape Shape)>();
        foreach (var (title, flight) in versions)
        {
            if (ReplanLimits.Measure(flight, now) is not { } shape) continue;
            var same = shown.FindIndex(x => Math.Abs(x.Shape.DeltaV - shape.DeltaV) < 10 && Math.Abs(x.Shape.ArrivalUt - shape.ArrivalUt) < 3600);
            if (same >= 0) { shown[same] = (shown[same].Title + " · " + title.ToLowerInvariant(), shown[same].Flight, shown[same].Shape); continue; }
            shown.Add((title, flight, shape));
        }
        if (shown.Count == 0)
        {
            Status = "Couldn't re-plan: no way there from here.";
            return;
        }
        foreach (var (title, flight, shape) in shown) ReplanChoices.Add(new ReplanChoiceRow(title, Describe(shape, was, now), flight));
        ReplanChoiceText = keep is null
            ? "The plan can't be kept from here (its window has gone, or no correction reaches it). Pick a new one:"
            : $"Keeping the plan now changes it by more than {Format.Speed0(_replanDvLimit)} or {ReplanHoursLimitText} h. Pick one, or keep the old burns:";
        OnPropertyChanged(nameof(HasReplanChoices));
        Status = status;
    }

    private string Describe(ReplanLimits.Shape shape, ReplanLimits.Shape? was, double now)
    {
        string Signed(double dv) => (dv >= 0 ? "+" : "−") + Format.Speed0(Math.Abs(dv));
        string Shift(double s) => Math.Abs(s) < 60 ? "same time" : (s >= 0 ? "+" : "−") + _calendar.FormatDuration(Math.Abs(s));
        var parts = new List<string>
        {
            Format.Speed0(shape.DeltaV) + (was is { } w ? $" ({Signed(shape.DeltaV - w.DeltaV)})" : ""),
            $"next burn {_calendar.FormatDate(shape.NextBurnUt)}" + (was is { } w1 ? $" ({Shift(shape.NextBurnUt - w1.NextBurnUt)})" : ""),
            $"arrives {_calendar.FormatDate(shape.ArrivalUt)}" + (was is { } w2 ? $" ({Shift(shape.ArrivalUt - w2.ArrivalUt)})" : ""),
        };
        return string.Join(" · ", parts);
    }

    private void UseReplanChoice(ReplanChoiceRow row)
    {
        ClearReplanChoices();
        Store(row.Flight);
        var onCraft = _sync.Link.Game?.ActiveNodes.Count > 0 ? " Send all burns to replace the nodes on the craft." : "";
        Status = $"Using {row.Title.ToLowerInvariant()}: {row.Detail}." + onCraft;
    }

    private void ClearReplanChoices()
    {
        var wasHandOver = _choicesHandOver;
        _choicesHandOver = false;
        if (ReplanChoices.Count == 0 && !wasHandOver) return;
        ReplanChoices.Clear();
        RefreshChoiceButtons();
    }

    /// <summary>Plans a landing again from the craft's orbit around the landing body. docs/MATH.md §2.9.</summary>
    private async Task ReplanLandingAsync(Flight f, CelestialBody body, FlightCraft craft, double now)
    {
        if (_sync.OrbitOf(craft) is not { } orbit || orbit.BodyName != body.Name)
        {
            Status = $"{craft.Name} isn't in orbit around {body.Name}. Get there first (the From here pane's Go to…), then re-plan.";
            return;
        }
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            if (await _rotation.InitialRotationDegAsync(body) is not { } theta0)
            {
                Status = BodyRotation.Missing(body);
                return;
            }
            var bake = _rotation.Bake(body.Name);
            var start = orbit.ToElements();
            var planned = await Task.Run(() => LandingFlights.Plan(f, body, start, now, theta0, bake));
            Store(planned);
            Status = $"Planned from {craft.Name}'s orbit at {_calendar.FormatDate(now)}: {Format.Speed0(planned.Burns.Sum(b => b.DeltaV))} in all.";
        }
        catch (ArgumentException ex)
        {
            Status = $"Couldn't plan the landing: {ex.Message}";
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private Flight? ReplanResonant(Flight f, CelestialBody body, OrbitalElements start, double now)
    {
        var released = f.SatellitesReleased + f.Burns.Count(b => b.ByReleasedCraft && b.Ut < now);
        var left = f.SatelliteCount - released;
        if (left <= 0)
        {
            Status = "Every satellite has been released.";
            return null;
        }
        var carrier = ResonantOrbitCalculator.Calculate(new ResonantOrbitRequest(body, f.SatelliteCount, f.AltitudeM, f.PreferDiveOrbit));
        // Once one is out, the rest must follow on the very next passes, however soon, to keep the spacing.
        var plan = ResonantDeployment.Plan(body, carrier, start, left, now + f.LeadS, released + 1, released > 0 ? now : null);
        return f with
        {
            StartOrbit = plan.StartOrbit,
            Burns = plan.Burns,
            PlannedUt = now,
            SatellitesReleased = released,
            Note = plan.Warnings.Count > 0 ? string.Join(" ", plan.Warnings) : null,
        };
    }

    /// <param name="from">The body the craft is around when that isn't <paramref name="body"/>: the trip there comes first (§4.6).</param>
    private async Task<Flight?> ReplanRendezvousAsync(Flight f, CelestialBody body, OrbitalElements start, double now, CelestialBody? from = null)
    {
        var left = f.Targets.Where(t => t.ArrivalUt > now).ToList();
        if (left.Count == 0)
        {
            Status = "Every target has been reached.";
            return null;
        }
        // Targets on their current orbits (live while connected), else as planned.
        var targets = left.Select(t => new RendezvousTarget(t.Name,
            (t.SaveVesselId is { } id ? _sync.OrbitOf(new FlightCraft(t.Name, id))?.ToElements() : null) ?? t.Orbit)).ToList();
        var request = new RendezvousRequest(body, targets, now + f.LeadS, f.StayS, new RendezvousTarget(f.Craft!.Name, start),
            DeorbitPeriapsisAltitudeM: f.DeorbitPeriapsisAltitudeM)
        {
            ClimbPeriapsisAltitudeM = f.ClimbPeriapsisAltitudeM,
            From = from is null ? null : new TripStart(from, _sync.StockBodies().Values.ToList()),
        };
        var plan = await Task.Run(() => Rendezvous.Plan(request, new RendezvousChoices()));
        return f with
        {
            StartOrbit = start,
            Burns = RendezvousBurns(plan),
            Targets = left.Zip(plan.Legs, (t, leg) => t with { Orbit = leg.Target.Orbit, ArrivalUt = leg.ArrivalUt }).ToList(),
            PlannedUt = now,
            Note = RendezvousViewModel.SkippedCrossingNote(request, plan, now, "the flight's", canLower: false),
            Approach = null, // planned from around the body, so the way there is flown
            TripFromBody = from?.Name, // once around the body, the trip is done
        };
    }

    /// <summary>A rendezvous plan's burns as flight burns, titled with the craft they're for.</summary>
    public static List<FlightBurn> RendezvousBurns(RendezvousPlan plan) => RendezvousFlights.Burns(plan);

    /// <summary>The flight craft's own burns still to come (not the released satellites').</summary>
    private List<FlightBurn> OwnFutureBurns() =>
        Burns.Where(r => !r.Burn.ByReleasedCraft && r.State != BurnState.Passed).Select(r => r.Burn).ToList();

    private FlightBurnRow? NextOwnBurn() =>
        Burns.FirstOrDefault(r => !r.Burn.ByReleasedCraft && r.State is BurnState.Next or BurnState.Upcoming);

    /// <summary>
    /// Puts burns on the craft being flown as maneuver nodes: added to its nodes, or replacing them. Asks first when it
    /// looks like the wrong craft (the flight's craft for its own burns, a released satellite for the satellites').
    /// </summary>
    private async Task SendAsync(IReadOnlyList<FlightBurn> burns, bool replace)
    {
        if (_selected is not { } f || burns.Count == 0) return;
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            if (await _sync.Link.ActiveVesselNodesAsync() is not var (vessel, nodes))
            {
                Status = "Switch to the craft in KSP's flight view first.";
                return;
            }

            var active = _sync.ActiveCraft;
            var questions = new List<string>();
            if (f.Craft is null)
                questions.Add($"This flight has no craft yet, so its burns may not fit {vessel}'s orbit. \"Use the craft I'm flying\" plans it from {vessel}.");
            else if (burns.All(b => b.ByReleasedCraft) && _sync.IsSameCraft(active, f.Craft))
                questions.Add($"This burn is for a released satellite, but you're flying the carrier, {vessel}.");
            else if (burns.Any(b => !b.ByReleasedCraft) && !_sync.IsSameCraft(active, f.Craft))
                questions.Add($"You're flying {vessel}, but this flight is flown by {f.Craft.Name}.");
            if (burns.Any(b => !b.ByReleasedCraft) && active is not null && _sync.OrbitOf(active)?.BodyName is { } there
                && there != f.BodyName && there != f.TripFromBody) // a trip's first burns are around the body it starts from
                questions.Add($"{vessel} is around {there}, but these burns are for {f.BodyName}'s orbit." +
                              (f.Approach is null ? "" : $" Fly to {f.BodyName} first, then Re-plan from here."));
            if (replace && nodes > 0) questions.Add($"{vessel}'s {(nodes == 1 ? "maneuver node" : $"{nodes} maneuver nodes")} will be replaced.");
            var what = burns.Count == 1 ? "the node" : $"{burns.Count} nodes";
            if (questions.Count > 0 && !Confirm(string.Join("\n\n", questions) + $"\n\nSend {what} to {vessel}?")) return;

            var sent = await _sync.Link.SendNodesAsync(burns.Select(b => (b.Ut, b.Burn)).ToList(), replace);
            Status = (sent.Count == 1 ? $"Sent 1 node to {sent.Vessel}." : $"Sent {sent.Count} nodes to {sent.Vessel}.")
                     + (sent.Skipped == 0 ? "" : $" {sent.Skipped} burn time{(sent.Skipped == 1 ? " has" : "s have")} already passed; re-plan for those.");
            // A meeting: the craft these burns go to meet becomes KSP's target (by save id, as debris share names).
            if (burns.Any(b => !b.ByReleasedCraft) && f.Targets.FirstOrDefault(t => t.ArrivalUt >= burns.Min(b => b.Ut) - 1) is { SaveVesselId: { } id } meet)
                Status += await _sync.SetTargetAsync(id) is { } name ? $" {name} is KSP's target now." : $" Couldn't make {meet.Name} KSP's target: it may not be loaded in the game.";
        }
        catch (Exception ex) when (ex is System.InvalidOperationException or KRPC.Client.RPCException)
        {
            Status = ex.Message;
        }
        catch (Exception)
        {
            Status = "Lost the connection to KSP.";
        }
        finally
        {
            _busy = false;
            RefreshLive();
        }
    }

    private void Delete()
    {
        if (_selected is not { } f || !Confirm($"Delete the flight \"{f.Name}\"? Nodes already on your craft stay in KSP.")) return;
        _flights.Delete(f.Id);
        var i = Flights.IndexOf(f);
        Flights.Remove(f);
        SelectedFlight = Flights.Count == 0 ? null : Flights[Math.Min(i, Flights.Count - 1)];
        OnPropertyChanged(nameof(HasNoFlights));
    }

    // ---------------- Helpers ----------------

    private CelestialBody? Body(string name) => _sync.StockBodies().GetValueOrDefault(name);

    /// <summary>A From here trip (Go to a body): one-off burns that know where they're going, so they can be planned again.</summary>
    private static bool IsTrip(Flight f) => f.Kind == FlightKind.Burns && f.DestinationName is not null;

    /// <summary>Every flight but one-off burns (other than a trip) keeps what it needs to be planned again.</summary>
    private static bool CanReplan(Flight f) => f.Kind != FlightKind.Burns || IsTrip(f);

    private string Duration(double seconds) => seconds < 60 ? $"{seconds:0} s" : _calendar.FormatDuration(seconds);

    private static string Distance(double metres) => metres < 1000 ? $"{metres:0} m" : $"{metres / 1000:#,0.#} km";

    internal static string OrbitText(OrbitalElements orbit, CelestialBody body)
    {
        var pe = orbit.SemiMajorAxisM * (1 - orbit.Eccentricity) - body.EquatorialRadiusM;
        if (orbit.Eccentricity >= 1) return $"a {pe / 1000:#,0.#} km pass, escaping";
        var ap = orbit.SemiMajorAxisM * (1 + orbit.Eccentricity) - body.EquatorialRadiusM;
        return Math.Abs(ap - pe) < 2_000 ? $"{pe / 1000:#,0.#} km" : $"{pe / 1000:#,0.#} × {ap / 1000:#,0.#} km";
    }
}
