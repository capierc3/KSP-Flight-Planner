using System.Windows.Input;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// Mission steps flown by a Traffic Controller in the game (docs/ROCKETS-AND-MISSIONS.md, "Steps flown by Traffic
/// Control"). Each step is By hand or Traffic Control. A Traffic Control step after one the player flew starts only
/// when the player clicks Hand over: it's planned again from the craft's real orbit then, checked, and confirmed. One
/// after a step Traffic Control flew carries on by itself, with the same checks, and stops to ask when one fails or the
/// plan moved a lot. The step moves on only when the add-on says the trip is over, never from the craft's orbit.
/// </summary>
public sealed partial class FlightViewModel
{
    private static readonly TimeSpan TrafficAskEvery = TimeSpan.FromSeconds(5);
    private DateTime _trafficAskedAt;
    private bool _trafficAsking;
    private string _trafficText = "";

    public RelayCommand<MissionStepRow> ToggleTrafficCommand { get; private set; } = null!;
    public RelayCommand HandOverCommand { get; private set; } = null!;
    public RelayCommand TakeBackCommand { get; private set; } = null!;

    private void InitTraffic()
    {
        ToggleTrafficCommand = new RelayCommand<MissionStepRow>(r => ToggleTraffic(r!), r => r is { CanTraffic: true, IsDone: false, IsTrafficFlying: false } && !_busy);
        HandOverCommand = new RelayCommand(() => _ = HandOverAsync(auto: false), () => CanHandOver && !_busy);
        TakeBackCommand = new RelayCommand(() => _ = TakeBackAsync(), () => IsTrafficFlying && _sync.Link.IsConnected && !_busy);
    }

    /// <summary>The step being flown is set to Traffic Control.</summary>
    public bool IsTrafficStep => _selected is { Kind: FlightKind.Mission } f && f.Steps.ElementAtOrDefault(f.StepIndex) is { ByTraffic: true };

    /// <summary>A Traffic Controller is flying the step being flown now.</summary>
    public bool IsTrafficFlying => _selected is { Kind: FlightKind.Mission, TrafficStep: { } s } f && s == f.StepIndex;

    /// <summary>The Hand over button shows: the step being flown is Traffic Control's and nobody has it yet.</summary>
    public bool ShowHandOver => IsTrafficStep && !IsTrafficFlying;

    /// <summary>The step being flown is Traffic Control's and waits for the player to hand it over.</summary>
    public bool CanHandOver => IsTrafficStep && !IsTrafficFlying && _sync.Link.IsConnected;

    /// <summary>What the Traffic Control line says: waiting to be handed over, or the add-on's trip line.</summary>
    public string TrafficText
    {
        get => _trafficText;
        private set { if (SetProperty(ref _trafficText, value)) OnPropertyChanged(nameof(HasTrafficText)); }
    }

    private void RefreshTrafficText()
    {
        if (_selected is not { Kind: FlightKind.Mission } f || !IsTrafficStep && !IsTrafficFlying) TrafficText = "";
        else if (IsTrafficFlying)
        {
            if (TrafficText.Length == 0) TrafficText = $"Traffic Control is flying step {f.StepIndex + 1} with {f.TrafficVessel}.";
        }
        else if (!_sync.Link.IsConnected) TrafficText = $"Step {f.StepIndex + 1} is Traffic Control's: connect to KSP to hand it over.";
        else TrafficText = $"Step {f.StepIndex + 1} is Traffic Control's. When you're done flying and the craft is settled, click Hand over: " +
                           "it's planned again from where the craft really is and checked before the game takes it.";
        foreach (var name in new[] { nameof(IsTrafficStep), nameof(IsTrafficFlying), nameof(CanHandOver), nameof(ShowHandOver), nameof(HasTrafficText) }) OnPropertyChanged(name);
    }

    public bool HasTrafficText => TrafficText.Length > 0;

    /// <summary>Sets a step to Traffic Control or back to By hand.</summary>
    private void ToggleTraffic(MissionStepRow row)
    {
        if (_selected is not { Kind: FlightKind.Mission } f || f.Steps.ElementAtOrDefault(row.Index) is not { } step || !MissionTraffic.TrafficCanFly(step)) return;
        var steps = f.Steps.ToList();
        steps[row.Index] = step with { ByTraffic = !step.ByTraffic };
        Store(f with { Steps = steps });
        Status = steps[row.Index].ByTraffic
            ? $"Step {row.Index + 1} will be flown by Traffic Control once you hand it over (or straight after a step Traffic Control flies)."
            : $"Step {row.Index + 1} is flown by hand.";
    }

    /// <summary>
    /// Plans the step being flown again from its craft's real orbit, checks it can be handed over, and gives it to the
    /// add-on. Asked by the player (Hand over, or Re-plan from here while Traffic Control flies it), a trip is planned three
    /// ways (keep the leg's window, cheapest, soonest arrival) and shown as a choice card when they differ; otherwise the
    /// player confirms. Carrying on from a step Traffic Control flew (<paramref name="auto"/>), it keeps the leg's window
    /// and only stops to ask if something's off. While Traffic Control flies the step, the pick replaces its trip.
    /// </summary>
    private async Task HandOverAsync(bool auto)
    {
        if (_selected is not { Kind: FlightKind.Mission } f0 || f0.Steps.ElementAtOrDefault(f0.StepIndex) is not { ByTraffic: true } step) return;
        var stepNo = f0.StepIndex + 1;
        var replacing = IsTrafficFlying;
        string Stop(string why) => auto ? $"Step {stepNo} wasn't handed to Traffic Control by itself: {why} Check it, then click Hand over."
            : replacing ? $"Traffic Control's plan wasn't changed: {why}" : $"Not handed over: {why}";
        if (!_sync.Link.IsConnected) { Status = Stop("connect to KSP first."); return; }
        if (_sync.Now is not { } now) { Status = Stop("no game time yet."); return; }
        var f = f0.WithStepVessel();
        if (f.Craft is not { } craft)
        {
            Status = Stop($"no craft is chosen for {VesselLabel(f)} yet: switch to it in KSP and click \"It's this one\" (or \"Use the craft I'm flying\").");
            if (!ReferenceEquals(f, f0)) Store(f);
            return;
        }
        if (Situation(f, now) is not { } here) { Status = Stop($"{craft.Name} isn't in the game or the save right now."); return; }
        var bodies = _sync.StockBodies();
        if (bodies.GetValueOrDefault(here.BodyName) is not { } around || bodies.GetValueOrDefault(step.BodyName) is not { } destination)
        {
            Status = Stop($"the planner doesn't know {here.BodyName}.");
            return;
        }

        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        var started = false;
        try
        {
            ClearReplanChoices();
            var was = f.StepPlans.FirstOrDefault(p => p.Step == f.StepIndex);
            // The Δv it can burn: KSP's own figure for its burning stage from the add-on when it can say (the save's whole
            // craft can count stages and docked craft it won't burn), else the save's.
            var (fuel, fuelFrom) = await BurnableDeltaV(craft);
            var budget = fuel * (1 - TripPlanner.LeaveSoonMargin);
            var context = await PlanContextAsync(f, bodies);
            var arrival = step.Kind == MissionStepKind.Trip && was is { IsPlanned: true } ? was.EndUt : (double?)null;
            var goals = new List<(string Title, CorrectionGoal? Goal)> { (step.Kind == MissionStepKind.Trip ? "Planned window" : "As planned", arrival is { } a ? CorrectionGoal.Keep(a) : null) };
            if (step.Kind == MissionStepKind.Trip && !auto)
            {
                goals.Add(("Cheapest", CorrectionGoal.Cheapest(arrival)));
                goals.Add(("Soonest arrival", CorrectionGoal.Soonest(budget, arrival)));
            }
            var flight = f;
            var versions = await Task.Run(() => goals.Select(g =>
            {
                try { return (g.Title, Flight: (Flight?)WithStepWindow(MissionFlights.Replan(flight, here, context with { TripGoal = g.Goal, DeltaVBudget = budget }))); }
                catch (ArgumentException) { return (g.Title, Flight: (Flight?)null); }
            }).ToList());
            var thrust = _sync.IsSameCraft(_sync.ActiveCraft, craft) ? _sync.Link.Game?.ActiveThrustKn : null;
            var checkedVersions = versions.Where(v => v.Flight is not null).Select(v =>
            {
                var kicked = WithKicks(v.Flight!);
                var plan = kicked.StepPlans.First(p => p.Step == kicked.StepIndex);
                return (v.Title, Flight: kicked, Plan: plan, Check: MissionTraffic.Check(step, plan with { Burns = kicked.Burns }, here, around, destination, thrust, fuel));
            }).ToList();
            if (checkedVersions.Count == 0) { Status = Stop($"couldn't plan it from {craft.Name}'s orbit."); return; }
            // The same plan twice (within 10 m/s and an hour) shows once, under its first name; one that can be handed over wins.
            var shown = new List<(string Title, Flight Flight, MissionStepPlan Plan, TrafficCheck Check)>();
            foreach (var v in checkedVersions.OrderBy(v => v.Check.CanStart ? 0 : 1).ThenBy(v => checkedVersions.IndexOf(v)))
            {
                var same = shown.FindIndex(x => Math.Abs(x.Plan.DeltaV - v.Plan.DeltaV) < 10 && Math.Abs(x.Plan.EndUt - v.Plan.EndUt) < 3600);
                if (same >= 0) shown[same] = (shown[same].Title + " · " + v.Title.ToLowerInvariant(), shown[same].Flight, shown[same].Plan, shown[same].Check);
                else shown.Add(v);
            }
            shown = shown.OrderBy(v => checkedVersions.FindIndex(c => ReferenceEquals(c.Flight, v.Flight))).ToList();
            var orbit = here.Orbit is { } o ? $" ({OrbitText(o, around)} around {around.Name})" : "";

            if (auto)
            {
                // Carrying on from a step Traffic Control flew: the leg's window, only when nothing's off.
                var only = shown[0];
                var moved = Moved(was, only.Plan);
                Store(only.Flight);
                var summary = $"Planned just now from {craft.Name}'s real orbit{orbit}: {VersionText(only.Plan, only.Flight, was)}.";
                if (!only.Check.CanStart) { Status = Stop(string.Join(" ", only.Check.Problems)); return; }
                if (only.Check.Warnings.Count > 0 || moved is not null)
                {
                    Status = Stop(string.Join(" ", only.Check.Warnings.Prepend(moved ?? "").Where(x => x.Length > 0)) + " " + summary);
                    return;
                }
                started = true;
                await StartTrafficAsync(only.Flight, step, craft, Stop);
                return;
            }

            // Asked by the player: every version on the card (in the pane, not a dialog), each with what it costs, its
            // warnings, and why it can't be handed over when a check fails.
            if (!replacing) Store(shown[0].Flight); // the fresh plan is shown
            foreach (var v in shown)
            {
                var detail = VersionText(v.Plan, v.Flight, was) + "." + string.Concat(v.Check.Warnings.Select(w => " " + w));
                if (Moved(was, v.Plan) is { } m && ReferenceEquals(v.Flight, checkedVersions[0].Flight)) detail += " " + m;
                ReplanChoices.Add(new ReplanChoiceRow(v.Title, detail, v.Flight)
                {
                    Problem = v.Check.CanStart ? null : "Can't hand this one over: " + string.Join(" ", v.Check.Problems),
                    IsCurrent = replacing && SameAsFlying(f0, v.Flight),
                });
            }
            _choicesHandOver = true;
            var ask = shown.Count == 1
                ? replacing ? $"Send this new plan for step {stepNo} to Traffic Control, in place of its own?" : $"Hand step {stepNo} to Traffic Control?"
                : replacing ? "Pick one to send to Traffic Control in place of its plan:" : "Pick how it goes, and Traffic Control takes it:";
            var fuelText = fuel is { } dvNow ? $" It can burn about {Format.Speed0(dvNow)} ({fuelFrom})." : " Its Δv isn't known.";
            ReplanChoiceText = $"Step {stepNo} ({step.Title}) planned just now from {craft.Name}'s real orbit{orbit}.{fuelText} {ask}\n{HandOverNote(step)}";
            RefreshChoiceButtons();
            Status = shown.All(v => !v.Check.CanStart) ? Stop("no version passes the checks: see the card.")
                : replacing ? "Traffic Control keeps flying its plan until you pick one." : $"Step {stepNo} isn't handed over until you pick one.";
        }
        finally
        {
            if (!started) _busy = false;
            RefreshTrafficText();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>
    /// The Δv the craft can burn now and where that comes from: the add-on's reading (KSP's own figure for the stage it
    /// burns on, when loaded), else the save's whole craft.
    /// </summary>
    private async Task<(double? DeltaV, string From)> BurnableDeltaV(FlightCraft craft)
    {
        if (craft.SaveVesselId is { } id && _sync.Link.IsConnected)
            try
            {
                if (await _sync.Link.BurnableDeltaVAsync(id) is { DeltaV: > 0 } live)
                    return (live.DeltaV, live.Source == "stage" ? "its current stage, as KSP shows it" : "its engine and tanks, as the add-on counts them");
            }
            catch (Exception) { /* an add-on without BurnableDeltaV: the save's below */ }
        return (CraftDeltaV(craft), "the whole craft, from the save");
    }

    /// <summary>A version that's the plan Traffic Control is flying already: the same Δv (within 10 m/s) and done within an hour of it.</summary>
    private static bool SameAsFlying(Flight flying, Flight version)
    {
        var a = flying.Burns.Where(b => !b.ByReleasedCraft).ToList();
        var b = version.Burns.Where(x => !x.ByReleasedCraft).ToList();
        return a.Count > 0 && b.Count > 0 && Math.Abs(a.Sum(x => x.DeltaV) - b.Sum(x => x.DeltaV)) < 10 && Math.Abs(a[^1].Ut - b[^1].Ut) < 3600;
    }

    private static string HandOverNote(MissionStep step) =>
        "The game flies it on rails from here, and the mission moves on when it reports the step done. " +
        (step.Kind == MissionStepKind.Rendezvous ? "Traffic Control docks at the craft it meets when it can. " : "") +
        "Maneuver nodes on the craft aren't used.";

    /// <summary>"1,157 m/s (was 1,080 m/s), 4 burns from Year 1, Day 246, 3:10:00 (in 25m), done Year 1, Day 252, 1:10:00".</summary>
    private string VersionText(MissionStepPlan plan, Flight f, MissionStepPlan? was)
    {
        var own = f.Burns.Where(b => !b.ByReleasedCraft).ToList();
        var first = own.Count > 0 && _sync.Now is { } now ? $" (in {_calendar.FormatDuration(Math.Max(0, own[0].Ut - now))})" : "";
        return $"{Format.Speed0(plan.DeltaV)}" + (was is { IsPlanned: true, Burns.Count: > 0 } ? $" (was {Format.Speed0(was.DeltaV)})" : "") +
               (own.Count > 0 ? $", {own.Count} burn{(own.Count == 1 ? "" : "s")} from {_calendar.FormatDate(own[0].Ut)}{first}" : "") +
               $", done {_calendar.FormatDate(plan.EndUt)}";
    }

    /// <summary>A hand-over version picked on the choice card: checked again now (time has passed, the engines may be lit), then started.</summary>
    private async Task PickHandOverAsync(ReplanChoiceRow row)
    {
        var replacing = IsTrafficFlying;
        ClearReplanChoices();
        if (_selected is not { Kind: FlightKind.Mission } current || row.Flight.Steps.ElementAtOrDefault(row.Flight.StepIndex) is not { } step
            || current.StepIndex != row.Flight.StepIndex || row.Flight.Craft is not { } craft) return;
        string Stop(string why) => replacing ? $"Traffic Control's plan wasn't changed: {why}" : $"Not handed over: {why}";
        var own = row.Flight.Burns.Where(b => !b.ByReleasedCraft).ToList();
        if (_sync.Now is { } now && own.Count > 0 && own[0].Ut - now < MissionTraffic.MinLeadS)
        {
            Status = Stop("that version's first burn is under a minute away now. Click Hand over (or Re-plan from here) again.");
            return;
        }
        if (_sync.IsSameCraft(_sync.ActiveCraft, craft) && _sync.Link.Game?.ActiveThrustKn is > MissionTraffic.RunningKn)
        {
            Status = Stop("its engines are running: finish the burn and cut the throttle first, then pick again.");
            return;
        }
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        await StartTrafficAsync(row.Flight with { TrafficStep = current.TrafficStep, TrafficVessel = current.TrafficVessel, TrafficVesselId = current.TrafficVesselId },
            step, craft, Stop, row.Title);
    }

    /// <summary>Hands <paramref name="planned"/>'s step to the add-on (replacing any trip the ship had) and keeps it as Traffic Control's. Clears the busy flag.</summary>
    private async Task StartTrafficAsync(Flight planned, MissionStep step, FlightCraft craft, Func<string, string> stop, string? version = null)
    {
        var stepNo = planned.StepIndex + 1;
        try
        {
            var plan = planned.StepPlans.First(p => p.Step == planned.StepIndex);
            var name = craft.SaveVesselId is { } id && _sync.FindVessel(id)?.Name is { Length: > 0 } saved ? saved : craft.Name;
            if (planned.TrafficVessel is { Length: > 0 } flying) name = flying; // the name the game has now (it follows renames)
            var burns = planned.Burns.Where(b => !b.ByReleasedCraft).Select(b => (b.Ut, b.Burn, b.Title)).ToList();
            // The way a background re-plan keeps (RouteReplan matches it by its last word): cheapest or soonest; else the default.
            var way = version is null ? "" : version.StartsWith("Cheapest", StringComparison.Ordinal) ? "Cheapest"
                : version.StartsWith("Soonest", StringComparison.Ordinal) ? "Soonest" : "";
            string started;
            if (step.Kind == MissionStepKind.Rendezvous)
            {
                var target = step.Target!;
                var targetName = target.SaveVesselId is { } tid && _sync.FindVessel(tid)?.Name is { Length: > 0 } t ? t : target.Name;
                started = await _sync.Link.StartBackgroundTripAsync(name, targetName, burns, plan.EndUt, way);
            }
            else started = await _sync.Link.StartBackgroundOrbitTripAsync(name, plan.EndBodyName, burns, plan.EndOrbit!, way);
            var replaced = planned.TrafficStep is not null;
            Store(planned with { TrafficStep = planned.StepIndex, TrafficVessel = name, TrafficVesselId = craft.SaveVesselId });
            TrafficText = $"In the game: {started}.";
            _trafficAskedAt = DateTime.UtcNow;
            Status = (replaced ? $"Sent the new plan for step {stepNo} to Traffic Control" : $"Traffic Control is flying step {stepNo} with {name}") +
                     (version is null ? "" : $" ({version.ToLowerInvariant()})") + ". Watch from the tracking station; the mission moves on when it's done.";
        }
        catch (KRPC.Client.RPCException ex)
        {
            Status = stop(ex.Message.Contains("PlannerTraffic", StringComparison.Ordinal) || ex.Message.Contains("service", StringComparison.OrdinalIgnoreCase)
                ? "the planner's add-on in KSP is missing or too old: install it from mod/, then restart KSP. " + ex.Message
                : ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Status = stop(FromHereViewModel.AddOnReason(ex.Message));
        }
        catch (Exception)
        {
            Status = stop("lost the connection to KSP.");
        }
        finally
        {
            _busy = false;
            RefreshTrafficText();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    // ---------------- The choice card in hand-over mode ----------------

    private bool _choicesHandOver; // the re-plan choices are hand-over versions: picking one gives it to Traffic Control

    /// <summary>The choice card's button: "Use this", or "Hand over this one" / "Send this one" for Traffic Control.</summary>
    public string ChoiceButtonText => !_choicesHandOver ? "Use this" : IsTrafficFlying ? "Send this one" : "Hand over this one";

    /// <summary>The choice card's way out: keep the old burns, or don't hand over / keep Traffic Control's plan.</summary>
    public string KeepChoiceText => !_choicesHandOver ? "Keep the old burns" : IsTrafficFlying ? "Leave it as it is" : "Don't hand over";

    private void RefreshChoiceButtons()
    {
        OnPropertyChanged(nameof(HasReplanChoices));
        OnPropertyChanged(nameof(ChoiceButtonText));
        OnPropertyChanged(nameof(KeepChoiceText));
    }

    /// <summary>What changed between the step as last planned and planned now, when it's over the re-plan limits; else null.</summary>
    private string? Moved(MissionStepPlan? was, MissionStepPlan now)
    {
        if (was is not { IsPlanned: true, Burns.Count: > 0 }) return null;
        var dv = now.DeltaV - was.DeltaV;
        var end = now.EndUt - was.EndUt;
        if (Math.Abs(dv) <= _replanDvLimit && Math.Abs(end) <= _replanHoursLimit * 3600) return null;
        var parts = new List<string>();
        if (Math.Abs(dv) > _replanDvLimit) parts.Add($"{(dv >= 0 ? "+" : "−")}{Format.Speed0(Math.Abs(dv))}");
        if (Math.Abs(end) > _replanHoursLimit * 3600) parts.Add($"done {(end >= 0 ? "later" : "sooner")} by {_calendar.FormatDuration(Math.Abs(end))}");
        return $"From where the craft really is, the step changed by more than your re-plan limits: {string.Join(", ", parts)}.";
    }

    /// <summary>Stops Traffic Control's trip: the craft stays on the orbit it's on, and the player flies the step (or hands it over again).</summary>
    private async Task TakeBackAsync()
    {
        if (_selected is not { Kind: FlightKind.Mission, TrafficVessel: { } vessel } f) return;
        if (!Confirm($"Stop Traffic Control flying step {f.StepIndex + 1}? {vessel} stays on the orbit it's on now, and you fly the rest (or hand it over again).")) return;
        try { await _sync.Link.CancelTripAsync(vessel); }
        catch (Exception) { Status = "Couldn't reach KSP to stop it: stop it in the game's Traffic Controller window."; return; }
        Store(f with { TrafficStep = null, TrafficVessel = null, TrafficVesselId = null });
        TrafficText = "";
        Status = $"Took step {f.StepIndex + 1} back from Traffic Control. Re-plan from here to fly it yourself, or click Hand over to give it back.";
        RefreshTrafficText();
    }

    /// <summary>
    /// Every few seconds while Traffic Control flies a step: reads the add-on's trip, found by the ship's save id so a
    /// rename doesn't lose it (by name with an older add-on). The add-on's burns become the step's (a course correction
    /// in the game plans them again). Done (in orbit, docked or parked beside the craft met) moves the mission on and
    /// plans the next step from the real orbit, carrying on with it when it's Traffic Control's too; stopped or gone hands
    /// the step back to the player.
    /// </summary>
    private async void PollTraffic()
    {
        if (_selected is not { Kind: FlightKind.Mission, TrafficStep: { } s, TrafficVessel: { } vessel } f0 || _trafficAsking || _busy
            || !_sync.Link.IsConnected || !_sync.Link.AddOnsRunHere || DateTime.UtcNow - _trafficAskedAt < TrafficAskEvery) return;
        _trafficAsking = true;
        _trafficAskedAt = DateTime.UtcNow;
        try
        {
            var id = f0.TrafficVesselId ?? f0.Craft?.SaveVesselId;
            string? line = null;
            IReadOnlyList<(FlightBurn Burn, bool Done)>? burns = null;
            var byId = false;
            if (id is not null)
                try
                {
                    var trip = await _sync.Link.TripOfAsync(id);
                    (line, burns, byId) = (trip?.Summary, trip?.Burns, true);
                }
                catch (KRPC.Client.RPCException) { /* an add-on without RouteOf: by name below */ }
            if (!byId)
                line = (await _sync.Link.BackgroundTripsAsync()).LastOrDefault(l => l.StartsWith(vessel + " → ", StringComparison.Ordinal));
            if (_selected is not { Kind: FlightKind.Mission } f || f.TrafficStep != s || f.TrafficVessel != vessel || _busy) return;

            var arrow = line?.IndexOf(" → ", StringComparison.Ordinal) ?? -1;
            var state = line is null ? "" : line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..];
            if (line is null || state.StartsWith("stopped", StringComparison.Ordinal))
            {
                Store(f with { TrafficStep = null, TrafficVessel = null, TrafficVesselId = null });
                TrafficText = "";
                Status = line is null
                    ? $"{vessel}'s trip isn't in the game any more (cancelled or cleared there): step {s + 1} is yours to fly, or click Hand over again."
                    : $"Traffic Control stopped step {s + 1}: {state}. It's yours to fly, or Re-plan from here and click Hand over again.";
                RefreshTrafficText();
                return;
            }

            // Renamed in the game, or planned again there: keep up with it.
            var name = arrow > 0 ? line[..arrow] : vessel;
            var updated = f with { TrafficVessel = name };
            // Found by its id, so the same ship: its craft takes the new name too (the save catches up when KSP next saves).
            if (byId && f.Craft is { } craft && craft.Name != name)
                updated = f.VesselTag is { } tag && f.Vessels.Count > 0 ? updated.WithVesselCraft(tag, craft with { Name = name }) : updated with { Craft = craft with { Name = name } };
            if (burns is { Count: > 0 } && !SameBurns(f.Burns, burns.Select(b => b.Burn).ToList()))
            {
                var real = burns.Select(b => b.Burn).ToList();
                updated = updated with
                {
                    Burns = real,
                    StepPlans = f.StepPlans.Select(p => p.Step == s ? p with { Burns = real } : p).ToList(),
                };
                Status = $"Traffic Control planned step {s + 1} again in the game ({real.Count} burns): the burns below are the ones it's flying.";
            }
            if (updated.TrafficVessel != f.TrafficVessel || updated.Craft?.Name != f.Craft?.Name || !ReferenceEquals(updated.Burns, f.Burns)) Store(updated);
            f = _selected!;

            var done = state is "arrived in orbit" or "docked" or "docking" || state.StartsWith("parked beside it", StringComparison.Ordinal);
            if (!done)
            {
                TrafficText = $"In the game: {line}.";
                return;
            }
            Store(f with { TrafficStep = null, TrafficVessel = null, TrafficVesselId = null });
            TrafficText = "";
            // Docked: the docking steps straight after it (this ship with another at the same stop) are done too.
            var after = s + 1;
            var shipTag = f.TagOfStep(s);
            if (state == "docked")
                while (f.Steps.ElementAtOrDefault(after) is { Kind: MissionStepKind.Event, Event: { Kind: StopEventKind.Dock } e } dock
                       && dock.StopIndex == f.Steps[s].StopIndex && e.Vessel == shipTag)
                    after++;
            await ReplanMissionAsync(_selected! with { StepIndex = after }, advance: false);
            if (_selected is { Kind: FlightKind.Mission } next && next.Steps.ElementAtOrDefault(next.StepIndex) is { ByTraffic: true })
                await HandOverAsync(auto: true);
            Status = $"Traffic Control finished step {s + 1} ({state}). " + Status;
            RefreshTrafficText();
        }
        catch (Exception)
        {
            // No add-on, or the link went: keep the last line and ask again later.
        }
        finally
        {
            _trafficAsking = false;
        }
    }

    /// <summary>
    /// Copies the burns the add-on is flying into every mission flight whose step Traffic Control has (open or not), so
    /// Coming up and the flight show them, offline too. The open one is kept up by <see cref="PollTraffic"/>, which also
    /// moves a mission on when its trip is done; here only the burns are copied. Asked by Mission Control's regular read.
    /// </summary>
    public async Task CopyTrafficBurnsAsync()
    {
        if (!_sync.Link.IsConnected || !_sync.Link.AddOnsRunHere || _busy) return;
        var changed = false;
        foreach (var f in Flights.Where(f => f is { Kind: FlightKind.Mission, TrafficStep: not null } && f.Id != _selected?.Id).ToList())
        {
            if ((f.TrafficVesselId ?? f.Craft?.SaveVesselId) is not { } id) continue;
            IReadOnlyList<FlightBurn> real;
            try
            {
                if (await _sync.Link.TripOfAsync(id) is not { Burns.Count: > 0 } trip) continue;
                real = trip.Burns.Select(b => b.Burn).ToList();
            }
            catch (Exception) { return; } // an add-on without RouteOf, or the link went
            if (SameBurns(f.Burns, real)) continue;
            var s = f.TrafficStep!.Value;
            _flights.Update(f with { Burns = real, StepPlans = f.StepPlans.Select(p => p.Step == s ? p with { Burns = real } : p).ToList() });
            changed = true;
        }
        if (changed) Reload();
    }

    /// <summary>The same burns: as many, each at the same time (within a second) and of the same size (within 0.1 m/s).</summary>
    private static bool SameBurns(IReadOnlyList<FlightBurn> a, IReadOnlyList<FlightBurn> b) =>
        a.Count(x => !x.ByReleasedCraft) == b.Count
        && a.Where(x => !x.ByReleasedCraft).Zip(b).All(p => Math.Abs(p.First.Ut - p.Second.Ut) < 1 && Math.Abs(p.First.DeltaV - p.Second.DeltaV) < 0.1);

    /// <summary>What planning a mission needs beyond its steps: landing bodies' rotations, bakes, targets' live orbits.</summary>
    private async Task<MissionPlanContext> PlanContextAsync(Flight f, IReadOnlyDictionary<string, CelestialBody> bodies)
    {
        var rotations = new Dictionary<string, double?>();
        foreach (var name in f.Steps.Skip(f.StepIndex).Where(s => s is { Kind: MissionStepKind.Land, Landing: not null }).Select(s => s.BodyName).Distinct())
            if (bodies.GetValueOrDefault(name) is { } body) rotations[name] = await _rotation.InitialRotationDegAsync(body);
        return new MissionPlanContext(bodies, f.LeadS, rotations.GetValueOrDefault, _rotation.Bake,
            t => t.SaveVesselId is { } id ? _sync.OrbitOf(new FlightCraft(t.Name, id))?.ToElements() : null);
    }

    private static string VesselLabel(Flight f) =>
        f.Vessels.FirstOrDefault(v => v.Tag == f.VesselTag) is { } v ? $"{v.Tag} {v.Name}" : "this step's vessel";
}
