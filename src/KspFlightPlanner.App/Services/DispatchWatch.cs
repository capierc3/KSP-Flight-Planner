using KRPC.Client;
using KspFlightPlanner.App.ViewModels;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Dispatch;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App.Services;

/// <summary>
/// The planner's side of a running automation (docs/DISPATCHER.md "Who does what"): every few seconds while connected it
/// reads how each is going, and plans the trips the add-on asks for (<see cref="TripDesk"/>), handing them to Traffic Control
/// or, with <i>Ask me before each trip</i>, back for the player's yes.
/// </summary>
public sealed class DispatchWatch
{
    private static readonly TimeSpan AskEvery = TimeSpan.FromSeconds(2);

    /// <summary>A proposed trip stands at least this long (game s): saying yes plans it afresh anyway.</summary>
    private const double StandsS = 1800;

    private readonly SaveSync _sync;
    private readonly KspLink _link;
    private readonly BodyRotation _rotation;
    private DateTime _askedAt;
    private bool _busy;
    private bool _planning;

    public DispatchWatch(SaveSync sync, KspLink link, BodyRotation rotation)
    {
        _sync = sync;
        _link = link;
        _rotation = rotation;
        link.GameUpdated += OnGameUpdated;
    }

    /// <summary>How the automations are going, as last read; null when the game or the add-on can't say.</summary>
    public IReadOnlyList<RunStatus>? Status { get; private set; }

    /// <summary>Why there's no status, for the pane.</summary>
    public string? Trouble { get; private set; } = "Not connected to KSP.";

    /// <summary>Raised on the UI thread after each reading.</summary>
    public event Action? Changed;

    /// <summary>Reads again at the next update from the game (a button was pressed).</summary>
    public void Soon() => _askedAt = default;

    private void Set(IReadOnlyList<RunStatus>? status, string? trouble)
    {
        if (status is null && Status is null && trouble == Trouble) return;
        (Status, Trouble) = (status, trouble);
        Changed?.Invoke();
    }

    private async void OnGameUpdated(LiveGame? game)
    {
        if (_busy || DateTime.UtcNow - _askedAt < AskEvery) return;
        if (game is null || !_link.AddOnsRunHere)
        {
            Set(null, game is null ? "Not connected to KSP." : "Go to flight, the tracking station or the space centre in KSP.");
            return;
        }
        if (!_sync.LiveSaveChecked || _sync.PlayingOtherSave)
        {
            Set(null, _sync.PlayingOtherSave ? "KSP is playing a different save from the one chosen here." : "Checking which save KSP is playing…");
            return;
        }
        _busy = true;
        _askedAt = DateTime.UtcNow;
        try
        {
            Set(await _link.AutomationStatusAsync(), null);
            if (!_planning && await _link.TripRequestsAsync() is { Count: > 0 } requests) _ = PlanAsync(requests);
            else if (!_planning && await _link.TripForecastRequestsAsync() is { Count: > 0 } coming) _ = ForecastAsync(coming);
        }
        catch (RPCException)
        {
            Set(null, "The add-on in KSP doesn't have the Dispatcher: install the one that came with this planner.");
        }
        catch (Exception)
        {
            Set(null, "Lost the connection to KSP.");
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task PlanAsync(IReadOnlyList<TripRequest> requests)
    {
        _planning = true;
        try
        {
            foreach (var r in requests) await PlanAsync(r);
        }
        catch (Exception)
        {
            // The connection went: the game asks again.
        }
        finally
        {
            _planning = false;
        }
    }

    /// <summary>Works out how long trips to come will take, for the steps' times. One that can't be planned has none.</summary>
    private async Task ForecastAsync(IReadOnlyList<TripRequest> coming)
    {
        _planning = true;
        try
        {
            foreach (var r in coming)
            {
                double end = 0;
                try
                {
                    end = (await WorkOutAsync(r)).EndUt;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                }
                await _link.TripForecastAsync(r, end);
            }
        }
        catch (Exception)
        {
            // The connection went: the game asks again.
        }
        finally
        {
            _planning = false;
        }
    }

    private async Task<TripPlan> WorkOutAsync(TripRequest r)
    {
        var bodies = _sync.StockBodies();
        if (r.Kind == TripKind.Sweep)
        {
            var debris = await _link.DebrisToSweepAsync(r);
            return await Task.Run(() => TripDesk.Sweep(r, debris, bodies, RouteWatch.LeadS));
        }
        var ground = r.Kind != TripKind.Meet && bodies.TryGetValue(r.ToBody, out var body) ? body : null;
        var rotation = ground is null ? null : await _rotation.InitialRotationDegAsync(ground);
        var bake = ground is null ? null : _rotation.Bake(ground.Name);
        return await Task.Run(() => TripDesk.Plan(r, bodies, RouteWatch.LeadS, rotation, bake));
    }

    private async Task PlanAsync(TripRequest r)
    {
        try
        {
            var plan = await WorkOutAsync(r);
            if (!r.Go)
            {
                await _link.TripProposedAsync(r, plan.Text, Math.Max(plan.StartUt - 60, r.Now + StandsS));
                await _link.TripExpectAsync(r, plan.EndUt);
                return;
            }
            if (await _link.ClaimTripAsync(r) is { Length: > 0 }) return; // it has moved on: it asks again if it still needs one
            await StartAsync(r, plan);
            await _link.TripStartedAsync(r);
            await _link.TripExpectAsync(r, plan.EndUt);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or RPCException)
        {
            await _link.TripProblemAsync(r, FromHereViewModel.AddOnReason(ex.Message));
        }
    }

    private static string TitleOf(Maneuver m) => m.Kind switch
    {
        ManeuverKind.PlaneChange => "Match planes",
        ManeuverKind.Phasing => "Phasing orbit",
        ManeuverKind.Transfer => "Transfer burn",
        ManeuverKind.MatchVelocity => "Match velocity",
        _ => m.Kind.ToString(),
    };

    private Task<string> StartAsync(TripRequest r, TripPlan plan)
    {
        if (plan.LiftOff is { } lift)
            return _link.StartLiftOffAsync(r.Craft, lift.Launch.LiftoffUt, lift.Launch.HeadingDeg, lift.ApoapsisM, r.Target, "Lift off to meet");
        if (plan.Landing is { } landing)
        {
            // The braking is the add-on's own to fly.
            var brake = landing.Burns[^1];
            var down = landing.Burns.Take(landing.Burns.Count - 1).Select(b => (b.Ut, b.Burn, b.Title)).ToList();
            return _link.StartLandingAsync(r.Craft, down, brake.Ut, brake.DeltaV, r.Ground.LatitudeDeg, r.Ground.LongitudeDeg, landing.Label);
        }
        if (plan.Sweep is { } sweep)
        {
            var body = _sync.StockBodies()[r.FromBody];
            var leg = sweep.Meeting.Leg;
            return _link.StartBackgroundSweepAsync(r.Craft, sweep.Piece.Id, leg.Maneuvers.Select(m => (m.Ut, m.Burn, $"{TitleOf(m)}: {sweep.Piece.Name}")).ToList(), leg.ArrivalUt,
                DebrisSweep.DeorbitPeriapsisAltitudeM(body), DebrisSweep.ClimbPeriapsisAltitudeM(body), sweep.Label);
        }
        var trip = plan.Meeting!;
        return _link.StartBackgroundTripAsync(r.Craft, r.Target, trip.Burns.Where(b => !b.ByReleasedCraft).Select(b => (b.Ut, b.Burn, b.Title)).ToList(), trip.MeetUt, trip.Way);
    }
}
