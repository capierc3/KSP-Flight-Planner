using KspFlightPlanner.Core.Dispatch;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.Services;

/// <summary>
/// Keeps the game's copy of the Jobs, their rules and the automations the same as the planner's (docs/DISPATCHER.md "The game gets a copy"):
/// asks for its stamp every few seconds while connected, and sends them when it differs. That covers connecting, a change
/// here, and a quickload that brought an older copy back. Nothing is sent unless KSP is known to be playing the chosen save.
/// </summary>
public sealed class JobSync
{
    private static readonly TimeSpan AskEvery = TimeSpan.FromSeconds(5);

    private readonly JobRepository _jobs;
    private readonly AutomationRepository _automations;
    private readonly VesselProfileRepository _profiles;
    private readonly SaveSync _sync;
    private readonly KspLink _link;
    private DateTime _askedAt;
    private bool _busy;

    public JobSync(JobRepository jobs, AutomationRepository automations, VesselProfileRepository profiles, SaveSync sync, KspLink link)
    {
        _jobs = jobs;
        _automations = automations;
        _profiles = profiles;
        _sync = sync;
        _link = link;
        link.GameUpdated += OnGameUpdated;
    }

    /// <summary>Sends at the next update from the game (something was just changed here).</summary>
    public void Soon() => _askedAt = default;

    private async void OnGameUpdated(LiveGame? game)
    {
        if (game is null || _busy || !_link.AddOnsRunHere || !_sync.LiveSaveChecked || _sync.PlayingOtherSave || DateTime.UtcNow - _askedAt < AskEvery) return;
        _busy = true;
        _askedAt = DateTime.UtcNow;
        try
        {
            if (await _link.JobsStampAsync() is not { } stamp) return;
            var sheet = _jobs.GetSheet();
            if (stamp != sheet.Stamp) await _link.SendJobsAsync(sheet);
            if (await _link.AutomationsStampAsync() is not { } had) return;
            var automations = AutomationSheet.Of(_automations.GetAll(), _profiles.GetAll().SelectMany(p => p.CargoTanks ?? []));
            if (had != automations.Stamp) await _link.SendAutomationsAsync(automations);
        }
        catch (Exception)
        {
            // No add-on, an older one, or the connection went: nothing to do (the link says so itself).
        }
        finally
        {
            _busy = false;
        }
    }
}
