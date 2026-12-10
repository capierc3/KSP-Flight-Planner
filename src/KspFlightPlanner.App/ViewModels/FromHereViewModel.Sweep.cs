using System.Windows.Input;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// Debris sweep in From here (docs/DEBRIS-SWEEP.md). Rendezvous's target list adds "Nearest debris", which finds the
/// best piece to go to next, and the pieces round the same body. A debris target gets the sweep finish (klaw, deorbit,
/// let go, climb back), and Fly it in the background hands it to the add-on's sweep. A piece picked here is the
/// planner's own pick, never KSP's target: debris often share a name, so it's kept by save id.
/// </summary>
public sealed partial class FromHereViewModel
{
    /// <summary>The target list's entry that runs the search.</summary>
    private const string NearestDebrisName = "\u0001nearest debris";

    private SavedVessel? _pickedDebris;
    private string? _plannedSweepId; // the debris the plan shown sweeps
    private PhasingChoice? _sweepPhasing; // the phasing a pick was found with, for planning it the same way
    private double _sweepFrom; // the start the search planned from
    private string? _sweepFound; // what the search checked, for the status
    private CancellationTokenSource? _debrisSearch;

    /// <summary>The picked piece as the save has it now (in flight, its live orbit).</summary>
    private SavedVessel? PickedDebris => _pickedDebris is { } p ? _sync.FindVessel(p.Id) ?? p : null;

    /// <summary>
    /// The debris in orbit round <paramref name="body"/>, from the save (the background sweep needs their ids). Pieces whose
    /// periapsis is below the lowest safe pass (a piece just deorbited) are left out: they're coming down by themselves. So
    /// are pieces the live game no longer has (came down or swept since KSP last wrote the save).
    /// </summary>
    private List<SavedVessel> DebrisAround(string? body) =>
        body is null || _sync.StockBodies().GetValueOrDefault(body) is not { } b ? [] :
        _sync.Craft.Where(v => v.Type == "Debris" && v.DockedInId is null && _sync.InGame(v.Id) && DebrisSweep.Graspable(v, _sync.Parts.Catalog) && v.Orbit is { IsClosed: true } o && o.BodyName == body
                               && Kepler.PeriapsisRadius(o.ToElements()) >= Rendezvous.LowestPassRadiusM(b)).ToList();

    /// <summary>For Rendezvous: "Nearest debris", then each piece round this body (with its height, as names repeat).</summary>
    private List<TargetCraftOption> DebrisOptions()
    {
        if (_action.Action != QuickAction.Rendezvous || Here() is not (var body, _)) return [];
        var pieces = DebrisAround(body.Name);
        if (pieces.Count == 0) return [];
        var list = new List<TargetCraftOption> { new(NearestDebrisName, 0, $"Nearest debris (finds the best of {pieces.Count} to sweep)") };
        list.AddRange(pieces
            .Select(v => (v, e: v.Orbit!.ToElements()))
            .OrderBy(p => p.v.Name, StringComparer.CurrentCulture).ThenBy(p => p.e.SemiMajorAxisM)
            .Select(p => new TargetCraftOption(p.v.Name, 0,
                $"{p.v.Name} (debris, {Km(p.e.SemiMajorAxisM * (1 - p.e.Eccentricity) - body.EquatorialRadiusM)} × " +
                $"{Km(p.e.SemiMajorAxisM * (1 + p.e.Eccentricity) - body.EquatorialRadiusM)})", p.v.Id)));
        return list;
    }

    /// <summary>A pick from the target list that's about debris: the search, or a piece. False for a craft.</summary>
    private bool PickDebris(TargetCraftOption value)
    {
        if (value.Name == NearestDebrisName)
        {
            _ = FindNearestDebrisAsync();
            return true;
        }
        if (value.DebrisId is not { } id)
        {
            _pickedDebris = null;
            return false;
        }
        _pickedDebris = _sync.FindVessel(id);
        Clear();
        Status = null;
        TargetPicked();
        return true;
    }

    private void TargetPicked()
    {
        RefreshDestinations();
        OnPropertyChanged(nameof(SelectedTargetCraft));
        OnPropertyChanged(nameof(CraftText));
    }

    /// <summary>The target is debris in the save: the plan sweeps it.</summary>
    private bool IsDebris(FlightCraft? craft) => craft?.SaveVesselId is { } id && _sync.FindVessel(id)?.Type == "Debris";

    /// <summary>
    /// Checks every piece round the craft's body (docs/DEBRIS-SWEEP.md), lists the picks under "Debris to sweep" and
    /// plans the Balanced one.
    /// </summary>
    private async Task FindNearestDebrisAsync()
    {
        Clear();
        if (Here() is not (var body, var orbit) || _sync.Now is not { } now)
        {
            Status = "Pick the sweeper first: it must be in orbit.";
            OnPropertyChanged(nameof(SelectedTargetCraft));
            return;
        }
        var pieces = DebrisAround(body.Name);
        var debris = pieces.Select(v => (v.Id, new RendezvousTarget(v.Name, v.Orbit!.ToElements()))).ToList();
        _debrisSearch?.Cancel();
        var cancel = _debrisSearch = new CancellationTokenSource();
        _busy = true;
        Status = $"Checking {debris.Count} pieces of debris round {body.Name}…";
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var after = now + LeadS;
            var search = await Task.Run(() => DebrisSweep.Nearest(body, orbit, debris, after, DebrisSweep.DefaultMsPerHour, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested) return;
            if (search.Picks.Count == 0)
            {
                Status = $"None of the {search.Checked} pieces round {body.Name} can be met from here" +
                         (search.Unreachable > 0 ? $" ({search.Unreachable} already dip into the air or couldn't be reached)." : ".");
                OnPropertyChanged(nameof(SelectedTargetCraft));
                return;
            }
            _sweepFrom = after;
            _sweepFound = $"Checked all {search.Checked} pieces round {body.Name}: {search.Planned} planned in full, {search.RuledOut} ruled out by their plane change alone" +
                          (search.Unreachable > 0 ? $", {search.Unreachable} can't be met" : "") +
                          $". Balanced counts an hour of waiting as {DebrisSweep.DefaultMsPerHour:0} m/s.";
            foreach (var pick in search.Picks)
            {
                var c = pick.Candidate;
                TripOptions.Add(new TripOptionRow($"{pick.Label}: {c.Target.Name}",
                    $"{Format.Speed0(c.DeltaV)} to meet it · meets in {Duration(c.ArrivalUt - now)}", Sweep: pick));
            }
            OnPropertyChanged(nameof(HasTripOptions));
            OnPropertyChanged(nameof(OptionsTitle));
            SelectedTrip = TripOptions[0];
        }
        catch (OperationCanceledException)
        {
        }
        catch (ArgumentException ex)
        {
            Status = ex.Message;
        }
        finally
        {
            if (_debrisSearch == cancel) _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Makes a pick the target and shows its sweep, planned with the phasing it was found with.</summary>
    private void ShowSweep(SweepPick pick)
    {
        if (_sync.FindVessel(pick.Candidate.Key) is not { } piece || Here() is not (var body, var orbit) || _sync.Now is not { } now) return;
        _pickedDebris = piece;
        TargetPicked();
        Burns.Clear();
        _tripWatch.Stop();
        BackgroundStatus = null;
        _sweepPhasing = pick.Candidate.Phasing ?? PhasingChoice.None;
        try
        {
            if (PlanRendezvous(body, orbit, Math.Max(_sweepFrom, now + 1)) is not { } burns) return;
            ShowBurns(body, orbit, now, burns);
            Status = string.Join(" ", new[] { _sweepFound, SweepNote(), Status }.Where(s => !string.IsNullOrEmpty(s)));
        }
        catch (ArgumentException ex)
        {
            ResultText = "";
            OnPropertyChanged(nameof(HasBurns));
            Status = $"{pick.Candidate.Target.Name}: {ex.Message}";
        }
        finally
        {
            _sweepPhasing = null;
        }
    }

    /// <summary>Lists burns planned from <paramref name="orbit"/>, with the total and where they leave the craft.</summary>
    private void ShowBurns(CelestialBody body, OrbitalElements orbit, double now, List<FlightBurn> burns)
    {
        (_plannedBody, _plannedFrom, _plannedUt) = (body, orbit, now);
        for (var i = 0; i < burns.Count; i++) Burns.Add(new FlightBurnRow(i + 1, burns[i]));
        var end = burns.Aggregate(orbit, (o, b) => Rendezvous.OrbitAfter(b.Ut, b.Burn, o, body.Mu));
        ResultText = $"{Format.Speed0(burns.Sum(b => b.DeltaV))} in all · leaves you in {FlightViewModel.OrbitText(end, body)} around {body.Name}";
        OnPropertyChanged(nameof(HasBurns));
        Status = FuelNote();
        RefreshLive();
    }

    /// <summary>
    /// The sweep's fuel: what the klaw takes, whose engine deorbits, and the sweeper's Δv after. Null when it isn't a sweep
    /// or the save doesn't have both craft.
    /// </summary>
    private string? SweepNote()
    {
        if (_plannedRendezvous is not { Deorbit: { } d, Climb: { } c } || _plannedSweepId is not { } id || _sync.FindVessel(id) is not { } debris) return null;
        var sweeper = Picking ? PickedShip : _sync.ActiveCraft?.SaveVesselId is { } activeId ? _sync.FindVessel(activeId) : null;
        if (sweeper is null) return null;
        var catalog = _sync.Parts.Catalog;
        var fuel = DebrisSweep.Fuel(VesselAnalysis.Analyze(sweeper, catalog), VesselAnalysis.Analyze(debris, catalog), catalog, d.DeltaV, c.DeltaV);
        var take = fuel.Taken.Count == 0
            ? $"{debris.Name} has nothing {sweeper.Name}'s engines burn (or its tanks are full)."
            : $"Through the klaw, take {string.Join(", ", fuel.Taken.Select(t => $"{t.Units:0} {t.DisplayName}"))}.";
        var who = fuel.DebrisDeorbits
            ? $" Its own {fuel.DebrisEngine} can make the deorbit burn for both ({fuel.JoinedMassT:0.0} t): leave it {fuel.DeorbitFuelT * 1000:0} kg of propellant."
            : $" {sweeper.Name}'s engine makes the deorbit burn, pushing both ({fuel.JoinedMassT:0.0} t).";
        var after = fuel.RunsDry
            ? $" {sweeper.Name} runs dry before it has climbed back: don't sweep this one without more fuel."
            : $" {sweeper.Name}: {Format.Speed0(fuel.SweeperDvAfter)} left after climbing back.";
        return take + who + after;
    }

    /// <summary>Hands a sweep to the add-on: the meeting's burns go, and the add-on makes the sweep itself when it gets there.</summary>
    private async Task FlySweepInBackgroundAsync(string vessel, RendezvousPlan plan, string debrisId)
    {
        if (_plannedBody is not { } body) return;
        var leg = plan.Legs[0];
        var burns = Burns.Where(b => b.State != BurnState.Passed && b.Burn.Ut <= leg.ArrivalUt + 1).Select(b => (b.Burn.Ut, b.Burn.Burn, b.Burn.Title)).ToList();
        var summary = await _sync.Link.StartBackgroundSweepAsync(vessel, debrisId, burns, leg.ArrivalUt,
            DebrisSweep.DeorbitPeriapsisAltitudeM(body), DebrisSweep.ClimbPeriapsisAltitudeM(body), SelectedTrip?.Sweep?.Label ?? "");
        BackgroundStatus = $"The game is flying it: {summary}. It meets {leg.Target.Name} {_calendar.FormatDate(leg.ArrivalUt)}, then grabs it with the klaw, " +
                           "takes its fuel, deorbits it and climbs back.";
        _tripWatch.Watch(vessel);
    }
}
