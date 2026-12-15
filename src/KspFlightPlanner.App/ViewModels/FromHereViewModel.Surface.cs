using System.Globalization;
using System.Windows.Input;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// Lift-offs and landings flown by Traffic Control (docs/SURFACE-TRAFFIC.md): a landing planned with Land at a spot,
/// handed to the game's add-on to fly down; and a lift-off into orbit for the landed craft being flown.
/// </summary>
public sealed partial class FromHereViewModel
{
    private string _liftHeadingText = "90";
    private string _liftApoapsisText = "";
    private string _liftDelayText = "10";
    private string? _liftStatus;
    private RelayCommand? _liftOffCommand;

    /// <summary>The craft being flown is on the ground of a body without air: it can be lifted off into orbit by Traffic Control.</summary>
    public bool CanLiftOff => LiftBody() is not null;

    public string LiftTitle => LiftBody() is { } body ? $"Lift off into orbit round {body.Name} (Traffic Control)" : "";

    public string LiftHeadingText { get => _liftHeadingText; set => SetProperty(ref _liftHeadingText, value); }
    public string LiftApoapsisText { get => _liftApoapsisText; set => SetProperty(ref _liftApoapsisText, value); }
    public string LiftDelayText { get => _liftDelayText; set => SetProperty(ref _liftDelayText, value); }
    public string? LiftStatus { get => _liftStatus; private set { if (SetProperty(ref _liftStatus, value)) OnPropertyChanged(nameof(HasLiftStatus)); } }
    public bool HasLiftStatus => !string.IsNullOrEmpty(LiftStatus);

    public RelayCommand LiftOffCommand => _liftOffCommand ??= new RelayCommand(() => _ = LiftOffAsync(), () => !_busy && CanLiftOff);

    /// <summary>The body the craft being flown is landed on, when it has no air; null otherwise.</summary>
    private CelestialBody? LiftBody()
    {
        if (Picking || _sync.Link.Game?.Active is not { Situation: "LANDED" or "PRELAUNCH" } active) return null;
        return active.Orbit?.BodyName is { } name && _sync.StockBodies().GetValueOrDefault(name) is { HasAtmosphere: false } body ? body : null;
    }

    /// <summary>Kept current with the game: the section shows for a landed craft, with the body's parking height filled in.</summary>
    private void RefreshLiftOff()
    {
        OnPropertyChanged(nameof(CanLiftOff));
        OnPropertyChanged(nameof(LiftTitle));
        if (_liftApoapsisText.Length == 0 && LiftBody() is { } body)
            LiftApoapsisText = (body.DefaultParkingAltitudeM / 1000).ToString("0.#", CultureInfo.CurrentCulture);
    }

    private async Task LiftOffAsync()
    {
        if (ShipName() is not { } vessel || LiftBody() is not { } body || _sync.Now is not { } now) return;
        var culture = CultureInfo.CurrentCulture;
        if (!double.TryParse(_liftHeadingText.Trim().TrimEnd('°'), NumberStyles.Float, culture, out var heading) || heading < 0 || heading > 360)
        {
            LiftStatus = "Enter a compass heading, 0 to 360° (90 is east).";
            return;
        }
        if (!double.TryParse(_liftApoapsisText.Trim(), NumberStyles.Float, culture, out var apKm) || apKm <= 0)
        {
            LiftStatus = "Enter the orbit's height in km.";
            return;
        }
        if (!double.TryParse(_liftDelayText.Trim(), NumberStyles.Float, culture, out var delay) || delay < 0)
        {
            LiftStatus = "Enter how many seconds from now to lift off.";
            return;
        }
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        LiftStatus = "Starting it in KSP…";
        try
        {
            var summary = await _sync.Link.StartLiftOffAsync(vessel, now + delay, heading, apKm * 1000, null, "Lift off");
            LiftStatus = $"Traffic Control has it: {summary}. Stay near it: lift-offs are flown only with physics on for now.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KRPC.Client.RPCException)
        {
            LiftStatus = "Not started: " + AddOnReason(ex.Message);
        }
        catch (Exception)
        {
            LiftStatus = "Lost the connection to KSP.";
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>A landing is on show (Land at a spot, a way picked): it can be handed to Traffic Control.</summary>
    private bool LandingPicked => _plannedLanding is not null && SelectedTrip?.Landing is not null;

    /// <summary>
    /// Hands the landing on show to the game: the burns down (deorbit, swinging the track), not the braking, which the
    /// add-on flies itself onto the spot.
    /// </summary>
    private async Task LandInBackgroundAsync(string vessel, LandingOption option)
    {
        var brake = option.Burns[^1];
        var down = option.Burns.Take(option.Burns.Count - 1).Where(b => b.Ut > (_sync.Now ?? 0)).Select(b => (b.Ut, b.Burn, b.Title)).ToList();
        var spot = option.Site.Target;
        var summary = await _sync.Link.StartLandingAsync(vessel, down, brake.Ut, brake.DeltaV, spot.LatitudeDeg, spot.LongitudeDeg, SelectedTrip?.Label ?? "");
        BackgroundStatus = $"Traffic Control has it: {summary}. Stay near it: landings are flown only with physics on for now. " +
                           $"It comes down at {spot.Name} about {_calendar.FormatDate(option.LandingUt)}.";
        _tripWatch.Watch(vessel);
    }
}
