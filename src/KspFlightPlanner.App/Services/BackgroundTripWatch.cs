using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App.Services;

/// <summary>
/// Follows one background trip after a pane hands it to the game: every few seconds while linked it reads the add-on's
/// trip list (PlannerTraffic.Routes) and reports the trip's line as it is now, or that it's gone (cancelled or cleared in
/// the game's Traffic Controller window). Before this the pane kept saying "The game is flying it" after a cancel.
/// </summary>
public sealed class BackgroundTripWatch
{
    private static readonly TimeSpan AskEvery = TimeSpan.FromSeconds(5);

    private readonly KspLink _link;
    private string? _vessel;
    private DateTime _askedAt;
    private bool _busy;

    public BackgroundTripWatch(KspLink link)
    {
        _link = link;
        link.GameUpdated += OnGameUpdated;
    }

    /// <summary>The trip's status now, in a line for the pane (raised on the UI thread).</summary>
    public event Action<string>? Changed;

    /// <summary>Starts following <paramref name="vessel"/>'s trip (the one just started).</summary>
    public void Watch(string vessel)
    {
        _vessel = vessel;
        _askedAt = DateTime.UtcNow;
    }

    /// <summary>Stops following (the pane moved on to another plan).</summary>
    public void Stop() => _vessel = null;

    private async void OnGameUpdated(LiveGame? game)
    {
        if (game is null || _vessel is not { } vessel || _busy || DateTime.UtcNow - _askedAt < AskEvery) return;
        if (!_link.AddOnsRunHere) return; // VAB/SPH: the add-on lists no trips there, which isn't the trip ending
        _busy = true;
        _askedAt = DateTime.UtcNow;
        try
        {
            var lines = await _link.BackgroundTripsAsync();
            if (_vessel != vessel) return; // moved on meanwhile
            // The add-on's lines start "Ship → Target: …" (Route.Summary); the last one for a ship is its trip now.
            var line = lines.LastOrDefault(l => l.StartsWith(vessel + " → ", StringComparison.Ordinal));
            if (line is null)
            {
                _vessel = null;
                Changed?.Invoke($"{vessel}'s trip isn't in the game any more: it was cancelled or cleared there.");
            }
            else Changed?.Invoke($"In the game: {line}.");
        }
        catch (Exception)
        {
            // No add-on, an older one, or the link went: keep the last status (the link says why itself).
        }
        finally
        {
            _busy = false;
        }
    }
}
