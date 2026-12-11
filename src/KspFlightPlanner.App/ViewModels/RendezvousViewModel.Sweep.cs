using System.Collections.ObjectModel;
using System.Windows.Input;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A pick offered by Nearest debris: "Balanced: Debris 15 · 81 m/s · meets in 36m".</summary>
public sealed class SweepRow(SweepPick pick, string title, string detail) : ObservableObject
{
    private bool _isApplied;
    public SweepPick Pick { get; } = pick;
    public string Title { get; } = title;
    public string Detail { get; } = detail;

    /// <summary>The pick the plan is made for now.</summary>
    public bool IsApplied
    {
        get => _isApplied;
        set => SetProperty(ref _isApplied, value);
    }
}

/// <summary>
/// Debris sweep (docs/DEBRIS-SWEEP.md): "Nearest debris" under the target list finds the best next piece for the craft
/// picked to start from, makes it the target and plans the burns; the sweep finish (klaw, deorbit, let go, climb back)
/// replaces "Deorbit the last target"; and the plan can be handed to the game to fly in the background.
/// </summary>
public sealed partial class RendezvousViewModel
{
    private bool _sweep;
    private PhasingChoice? _sweepPhasing; // the phasing of the pick just applied, used by the next plan
    private string _msPerHourText = DebrisSweep.DefaultMsPerHour.ToString("0.#");
    private string _sweepStatus = "";
    private string _backgroundStatus = "";
    private bool _searching;
    private CancellationTokenSource? _searchCancel;

    private void InitSweep()
    {
        FindDebrisCommand = new RelayCommand(() => _ = FindDebrisAsync(), () => CanFindDebris && !_searching);
        ApplySweepRowCommand = new RelayCommand<SweepRow>(r => { if (r is not null) Apply(r); });
        FlyInBackgroundCommand = new RelayCommand(() => _ = FlyInBackgroundAsync(), () => CanFlyInBackground && !_sending);
    }

    public RelayCommand FindDebrisCommand { get; private set; } = null!;
    public RelayCommand<SweepRow> ApplySweepRowCommand { get; private set; } = null!;
    public RelayCommand FlyInBackgroundCommand { get; private set; } = null!;

    /// <summary>The picks of the last Nearest debris search.</summary>
    public ObservableCollection<SweepRow> SweepRows { get; } = [];
    public bool HasSweepRows => SweepRows.Count > 0;

    /// <summary>What the last search found (or why it found nothing), or that one is running.</summary>
    public string SweepStatus
    {
        get => _sweepStatus;
        private set => SetProperty(ref _sweepStatus, value);
    }

    /// <summary>How much Δv an hour of waiting is worth for the Balanced pick (m/s).</summary>
    public string MsPerHourText
    {
        get => _msPerHourText;
        set => SetProperty(ref _msPerHourText, value);
    }

    /// <summary>The debris around the starting craft's body: from the save, with their ids (live-only pieces can't be swept in the background).</summary>
    private List<CraftChoice> DebrisAround(CraftChoice chaser) =>
        Crafts.Where(c => c.Vessel is { Type: "Debris" } v && _sync.InGame(v.Id) && DebrisSweep.Graspable(v, _sync.Parts.Catalog) && c.Body.Name == chaser.Body.Name && c.Key != chaser.Key).ToList();

    /// <summary>Nearest debris can be asked: planning from a craft picked by hand (not a mission leg), with debris round its body.</summary>
    public bool CanFindDebris => StartFromCraft && !_startFromMission && Leg is null && SelectedChaser is { } chaser && DebrisAround(chaser).Count > 0;

    public string FindDebrisHint => !StartFromCraft || _startFromMission || Leg is not null
        ? "Start from a craft in orbit (the sweeper) to find the nearest debris."
        : SelectedChaser is { } chaser && DebrisAround(chaser).Count == 0 ? $"No debris round {chaser.Body.Name} in the save." : "";

    private async Task FindDebrisAsync()
    {
        if (SelectedChaser is not { } chaser || _sync.Save is not { } save) return;
        var bodies = _sync.StockBodies();
        if (!bodies.TryGetValue(chaser.Body.Name, out var body)) return;
        if (!TryNumber(MsPerHourText, out var msPerHour) || msPerHour < 0)
        {
            SweepStatus = "Enter how much Δv an hour of waiting is worth, in m/s (0 for the cheapest).";
            return;
        }
        double start;
        if (FollowSaveTime) start = save.Ut + LeadMinutes * 60;
        else if (TryClock(StartTimeText, out var hours)) start = _calendar.ToUniversalTime(StartYear, StartDay, hours);
        else { SweepStatus = "Enter the start time as h:mm or h:mm:ss."; return; }

        var debris = DebrisAround(chaser).Select(c => (c.Key, new RendezvousTarget(c.Name, c.Orbit))).ToList();
        _searchCancel?.Cancel();
        var cancel = _searchCancel = new CancellationTokenSource();
        _searching = true;
        SweepStatus = $"Checking {debris.Count} pieces of debris round {body.Name}…";
        CommandManager.InvalidateRequerySuggested();
        SetBusy(+1);
        try
        {
            var orbit = chaser.Orbit;
            var search = await Task.Run(() => DebrisSweep.Nearest(body, orbit, debris, start, msPerHour, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested) return;
            SweepRows.Clear();
            foreach (var pick in search.Picks)
            {
                var c = pick.Candidate;
                SweepRows.Add(new SweepRow(pick, $"{pick.Label}: {c.Target.Name}",
                    $"{Format.Speed0(c.DeltaV)} · meets {Wait(c.ArrivalUt - start)} · {_calendar.FormatDate(c.ArrivalUt)}"));
            }
            SweepStatus = search.Picks.Count == 0
                ? $"None of the {search.Checked} pieces round {body.Name} can be met from {chaser.Name}'s orbit" +
                  (search.Unreachable > 0 ? $" ({search.Unreachable} already dip into the air or couldn't be reached)." : ".")
                : $"Checked all {search.Checked}: {search.Planned} planned in full, {search.RuledOut} ruled out by their plane change alone" +
                  (search.Unreachable > 0 ? $", {search.Unreachable} can't be met (already dipping into the air, or no way there)" : "") + ".";
            OnPropertyChanged(nameof(HasSweepRows));
            if (SweepRows.Count > 0) Apply(SweepRows[0]);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            SetBusy(-1);
            if (_searchCancel == cancel) _searching = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Makes a pick the target, planned with the same phasing it was found with, and turns the sweep finish on.</summary>
    private void Apply(SweepRow row)
    {
        if (Crafts.FirstOrDefault(c => c.Key == row.Pick.Candidate.Key) is not { } craft) return;
        foreach (var r in SweepRows) r.IsApplied = r == row;
        _suspend = true;
        Targets.Clear();
        Targets.Add(craft);
        _sweep = true;
        _suspend = false;
        OnPropertyChanged(nameof(Sweep));
        OnPropertyChanged(nameof(CanSetDeorbit));
        _sweepPhasing = row.Pick.Candidate.Phasing;
        TargetsChanged(); // plans it (InputsChanged takes the phasing above)
    }

    /// <summary>The last target is debris: the sweep finish can be flown.</summary>
    public bool CanSweep => StartFromCraft && Targets.Count > 0 && Targets[^1].Vessel is { Type: "Debris" } && IsStartEditable;

    /// <summary>
    /// The sweep finish: klaw on, fuel taken, deorbit (to 22 km on Kerbin), let go and climb back (periapsis 75 km). Replaces
    /// "Deorbit the last target" while it's on.
    /// </summary>
    public bool Sweep
    {
        get => _sweep && CanSweep;
        set
        {
            if (!SetProperty(ref _sweep, value)) return;
            OnPropertyChanged(nameof(CanSetDeorbit));
            InputsChanged();
        }
    }

    /// <summary>"Deorbit the last target" can be ticked: not while the sweep (which deorbits it anyway) is on.</summary>
    public bool CanSetDeorbit => !Sweep;

    public string SweepLabel => CanSweep && Targets[^1].Body is var b
        ? $"Sweep {Targets[^1].Name}: klaw, deorbit to {Km(DebrisSweep.DeorbitPeriapsisAltitudeM(b))} km, let go, climb to {Km(DebrisSweep.ClimbPeriapsisAltitudeM(b))} km"
        : "Sweep the debris";

    /// <summary>The deorbit and climb heights when sweeping (null when not).</summary>
    private (double Deorbit, double Climb)? SweepHeights(CelestialBody body) =>
        Sweep ? (DebrisSweep.DeorbitPeriapsisAltitudeM(body), DebrisSweep.ClimbPeriapsisAltitudeM(body)) : null;

    /// <summary>Hands the start's craft the plan's own phasing pick after a Nearest debris pick; forgets it after one use.</summary>
    private void TakeSweepPhasing()
    {
        if (_sweepPhasing is not { } p) return;
        _phasing.Add(p);
        _sweepPhasing = null;
    }

    private void SweepTargetsChanged()
    {
        if (!CanSweep) _sweep = false;
        foreach (var name in new[] { nameof(CanSweep), nameof(Sweep), nameof(CanSetDeorbit), nameof(SweepLabel), nameof(CanFindDebris), nameof(FindDebrisHint), nameof(CanFlyInBackground) })
            OnPropertyChanged(name);
        // A target picked by hand: the picks no longer describe the plan.
        var applied = Targets.Count == 1 ? Targets[0].Key : null;
        foreach (var r in SweepRows) r.IsApplied = r.IsApplied && r.Pick.Candidate.Key == applied;
    }

    // ---------------- The sweep's fuel ----------------

    /// <summary>The fuel side of the sweep (what the klaw takes, whose engine deorbits, Δv after), or empty.</summary>
    public string SweepNote { get; private set; } = "";
    public bool HasSweepNote => SweepNote.Length > 0;

    public StepRow? ClimbStep { get; private set; }
    public bool HasClimb => ClimbStep is not null;

    private void RefreshSweepNote()
    {
        SweepNote = "";
        if (_plan is { Deorbit: { } d, Climb: { } c } && SelectedChaser?.Vessel is { } sweeper && Targets.LastOrDefault()?.Vessel is { } debris)
        {
            var catalog = _sync.Parts.Catalog;
            var fuel = DebrisSweep.Fuel(VesselAnalysis.Analyze(sweeper, catalog), VesselAnalysis.Analyze(debris, catalog), catalog, d.DeltaV, c.DeltaV);
            var take = fuel.Taken.Count == 0
                ? $"{debris.Name} has nothing {sweeper.Name}'s engines burn (or its tanks are full)."
                : $"Through the klaw, take {string.Join(", ", fuel.Taken.Select(t => $"{t.Units:0} {t.DisplayName}"))} from {debris.Name}.";
            var who = fuel.DebrisDeorbits
                ? $" Its own {fuel.DebrisEngine} can make the deorbit burn for both ({fuel.JoinedMassT:0.0} t): leave it {fuel.DeorbitFuelT * 1000:0} kg of propellant."
                : $" {sweeper.Name}'s engine makes the deorbit burn, pushing both ({fuel.JoinedMassT:0.0} t, {fuel.DeorbitFuelT * 1000:0} kg of propellant).";
            var after = fuel.RunsDry
                ? $" {sweeper.Name} runs dry before it has climbed back: don't sweep this one without more fuel."
                : $" {sweeper.Name}: {Format.Speed0(fuel.SweeperDvBefore)} at the meeting, {Format.Speed0(fuel.SweeperDvAfter)} after climbing back.";
            SweepNote = take + who + after + " Burn gently: low thrust keeps the klaw and the debris steady.";
        }
        OnPropertyChanged(nameof(SweepNote));
        OnPropertyChanged(nameof(HasSweepNote));
    }

    // ---------------- Flying it in the background ----------------

    private bool _sending;
    private BackgroundTripWatch? _tripWatch;

    /// <summary>Follows the sweep handed to the game, so a cancel (or the sweep's end) there shows here. Made on first use.</summary>
    private BackgroundTripWatch TripWatch
    {
        get
        {
            if (_tripWatch is null)
            {
                _tripWatch = new BackgroundTripWatch(_sync.Link);
                _tripWatch.Changed += s => BackgroundStatus = s;
            }
            return _tripWatch;
        }
    }

    /// <summary>What happened when the plan was last handed to the game.</summary>
    public string BackgroundStatus
    {
        get => _backgroundStatus;
        private set => SetProperty(ref _backgroundStatus, value);
    }

    /// <summary>A sweep of one piece, from a craft in the save, with the game linked: the add-on can fly it.</summary>
    public bool CanFlyInBackground => IsLinked && Sweep && Targets.Count == 1 && SelectedChaser?.Vessel is not null && _plan is { Climb: not null };

    public string FlyInBackgroundText => SelectedChaser is { } c && Targets.Count == 1
        ? $"Send {c.Name} to sweep {Targets[0].Name} on its own: the game flies the burns, grabs it with the klaw, takes its fuel, deorbits it and climbs back."
        : "";

    /// <summary>
    /// Hands the meeting's burns to the planner's add-on in KSP with the sweep after it. The add-on makes the sweep itself
    /// when it gets there (on rails, or flown with the klaw near you), so only the meeting's burns are sent.
    /// </summary>
    private async Task FlyInBackgroundAsync()
    {
        if (_plan is not { } plan || _request is not { } request || SelectedChaser is not { Vessel: not null } chaser || Targets.Count != 1
            || Targets[0].Vessel is not { } debris || SweepHeights(request.Body) is not var (deorbitPe, climbPe)) return;
        var leg = plan.Legs[0];
        var burns = leg.Maneuvers.Where(m => m.Ut > (_sync.Now ?? 0)).Select(m => (m.Ut, m.Burn, $"{KindTitle(m)}: {debris.Name}")).ToList();
        _sending = true;
        BackgroundStatus = "Starting it in KSP…";
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var summary = await _sync.Link.StartBackgroundSweepAsync(chaser.Name, debris.Id, burns, leg.ArrivalUt, deorbitPe, climbPe,
                SweepRows.FirstOrDefault(r => r.IsApplied)?.Pick.Label ?? "");
            BackgroundStatus = $"The game is flying it: {summary}. It meets {debris.Name} {_calendar.FormatDate(leg.ArrivalUt)}, then sweeps it.";
            TripWatch.Watch(chaser.Name);
        }
        catch (KRPC.Client.RPCException ex)
        {
            BackgroundStatus = ex.Message.Contains("PlannerTraffic", StringComparison.Ordinal) || ex.Message.Contains("procedure", StringComparison.OrdinalIgnoreCase)
                ? "The planner's add-on in KSP is missing or too old: build mod/ again (it installs itself), then restart KSP. " + ex.Message
                : FromHereViewModel.AddOnReason(ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            BackgroundStatus = "Not started: " + FromHereViewModel.AddOnReason(ex.Message);
        }
        catch (Exception)
        {
            BackgroundStatus = "Lost the connection to KSP.";
        }
        finally
        {
            _sending = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
