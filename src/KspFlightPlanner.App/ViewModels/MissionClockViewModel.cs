using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// The strip under the menu: game time, the next event with a T-minus countdown, and the vessel being flown. Bound to what
/// the live link and the save already report; updated every time the game is read.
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
        Refresh();
    }

    /// <summary>"UT Year 1, Day 236, 3:12:05", or the save's time when the game isn't linked.</summary>
    public string TimeText { get; private set; } = "";

    /// <summary>Where the time comes from: "live" or "save" (or empty with neither).</summary>
    public string TimeSource { get; private set; } = "";

    public string NextEventText { get; private set; } = "";
    public string CountdownText { get; private set; } = "";
    public string ActiveVesselText { get; private set; } = "";

    private void Refresh()
    {
        var live = _sync.Link.Game;
        var now = _sync.Now;
        TimeText = now is { } t ? "UT " + _calendar.FormatDate(t) : "UT —";
        TimeSource = live is not null ? "live" : now is not null ? "save" : "";

        (NextEventText, CountdownText) = NextEvent(now, live);
        ActiveVesselText = live?.Active?.Name ?? (_sync.Link.IsConnected ? "not in flight" : "—");

        foreach (var name in new[] { nameof(TimeText), nameof(TimeSource), nameof(NextEventText), nameof(CountdownText), nameof(ActiveVesselText) })
            OnPropertyChanged(name);
    }

    // The open flight's next burn, else the next node on the vessel being flown.
    private (string Text, string Countdown) NextEvent(double? now, LiveGame? live)
    {
        if (now is not { } t) return ("—", "");
        var burn = _flight.Burns.Where(b => b.Burn.Ut >= t).MinBy(b => b.Burn.Ut);
        if (burn is not null) return (burn.Title, TMinus(burn.Burn.Ut - t));
        var node = live?.ActiveNodes.Where(n => n.Ut >= t).MinBy(n => n.Ut);
        if (node is not null) return ("Node on " + (live!.Active?.Name ?? "the craft"), TMinus(node.Ut - t));
        return ("No events planned", "");
    }

    private string TMinus(double seconds) => "T−" + (seconds < 60 ? $"{seconds:0} s" : _calendar.FormatDuration(seconds));
}
