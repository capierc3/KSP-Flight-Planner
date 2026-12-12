using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// The strip under the menu: game time, the next event across every flight with a T-minus countdown, and the vessel
/// being flown. Bound to what the live link and the save already report; updated every time the game is read. While KSP
/// is warping it stops the warp before that event (unless turned off), for any vessel, not only the one being flown.
/// </summary>
public sealed class MissionClockViewModel : ObservableObject
{
    private readonly SaveSync _sync;
    private readonly FlightViewModel _flight;
    private readonly GameCalendar _calendar = GameCalendar.Kerbin;

    public MissionClockViewModel(SaveSync sync, FlightViewModel flight)
    {
        _sync = sync;
        _flight = flight;
        sync.Link.GameUpdated += _ => Refresh();
        sync.Link.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(KspLink.IsConnected) or nameof(KspLink.InFlight)) Refresh();
        };
        sync.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SaveSync.Save)) Refresh();
        };
        flight.Burns.CollectionChanged += (_, _) => Refresh();
        flight.Flights.CollectionChanged += (_, _) => Refresh();
        _stopWarp = sync.SettingsRepository.LoadStopWarp();
        Refresh();
    }

    /// <summary>"UT Year 1, Day 236, 3:12:05", or the save's time when the game isn't linked.</summary>
    public string TimeText { get; private set; } = "";

    /// <summary>Where the time comes from: "live" or "save" (or empty with neither).</summary>
    public string TimeSource { get; private set; } = "";

    public string NextEventText { get; private set; } = "";
    public string CountdownText { get; private set; } = "";
    public string ActiveVesselText { get; private set; } = "";

    /// <summary>Time warp stops before the next event (a burn of any flight), saved as a setting.</summary>
    public bool StopWarp
    {
        get => _stopWarp;
        set
        {
            if (!SetProperty(ref _stopWarp, value)) return;
            _sync.SettingsRepository.SaveStopWarp(value);
        }
    }

    /// <summary>"warp ×1,000" while KSP is warping; empty otherwise.</summary>
    public string WarpText { get; private set; } = "";

    /// <summary>Game seconds before a burn at which the warp is stopped, however fast it's going: KSP needs a moment to slow down.</summary>
    public const double WarpLeadS = 120;

    private bool _stopWarp;
    private double? _warpStoppedFor; // the event the warp was last stopped for: stopped once, then left to the player
    private bool _stopping;

    private void Refresh()
    {
        var live = _sync.Link.Game;
        var now = _sync.Now;
        TimeText = now is { } t ? "UT " + _calendar.FormatDate(t) : "UT —";
        TimeSource = live is not null ? "live" : now is not null ? "save" : "";

        (NextEventText, CountdownText) = NextEvent(now, live);
        ActiveVesselText = live?.Active?.Name ?? (_sync.Link.IsConnected ? "not in flight" : "—");
        WarpText = live is { WarpRate: > 1 } ? $"warp ×{live.WarpRate:#,0}" : "";
        if (now is { } t2 && live is { WarpRate: > 1 } && _stopWarp) _ = StopWarpBeforeAsync(t2, live.WarpRate);

        foreach (var name in new[] { nameof(TimeText), nameof(TimeSource), nameof(NextEventText), nameof(CountdownText), nameof(ActiveVesselText), nameof(WarpText) })
            OnPropertyChanged(name);
    }

    /// <summary>The next burn of any flight's own craft (not a released satellite's): when, and "Flight · craft: burn".</summary>
    private (double Ut, string Text)? NextBurn(double now)
    {
        var next = _flight.Flights
            .SelectMany(f => f.Burns.Where(b => !b.ByReleasedCraft && b.Ut >= now).Select(b => (Flight: f, Burn: b)))
            .OrderBy(x => x.Burn.Ut)
            .FirstOrDefault(); // not MinBy: on value tuples it throws when no flight has a burn ahead
        if (next.Burn is null) return null;
        var who = next.Flight.Craft is { } craft ? $"{next.Flight.Name} · {craft.Name}" : next.Flight.Name;
        return (next.Burn.Ut, $"{who}: {next.Burn.Title}");
    }

    /// <summary>
    /// Stops KSP's warp when the next burn is closer than the lead (more at high warp: the game moves on that far between
    /// two reads), once per burn, so warping on past it again is the player's choice.
    /// </summary>
    private async Task StopWarpBeforeAsync(double now, double rate)
    {
        if (_stopping || NextBurn(now) is not { Ut: var ut } || ut == _warpStoppedFor) return;
        var lead = Math.Max(WarpLeadS, rate * _sync.Settings.KrpcPollSeconds * 2);
        if (ut - now > lead) return;
        _stopping = true;
        try
        {
            await _sync.Link.StopWarpAsync();
            _warpStoppedFor = ut;
        }
        catch (Exception)
        {
            // Lost the game meanwhile, or KSP refused: the next read tries again.
        }
        finally
        {
            _stopping = false;
        }
    }

    // The next burn of any flight, else the next node on the vessel being flown.
    private (string Text, string Countdown) NextEvent(double? now, LiveGame? live)
    {
        if (now is not { } t) return ("—", "");
        if (NextBurn(t) is { } next) return (next.Text, TMinus(next.Ut - t));
        var node = live?.ActiveNodes.Where(n => n.Ut >= t).MinBy(n => n.Ut);
        if (node is not null) return ("Node on " + (live!.Active?.Name ?? "the craft"), TMinus(node.Ut - t));
        return ("No events planned", "");
    }

    private string TMinus(double seconds) => "T−" + (seconds < 60 ? $"{seconds:0} s" : _calendar.FormatDuration(seconds));
}
