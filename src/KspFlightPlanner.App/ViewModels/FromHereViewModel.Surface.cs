using System.Globalization;
using System.Windows.Input;
using KspFlightPlanner.Core;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Core.Ksp;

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

    /// <summary>The body the craft planned for (flown, or picked under Ship) is landed on, when it has no air; null otherwise.</summary>
    private CelestialBody? LiftBody()
    {
        string? name;
        if (Picking)
        {
            if (PickedShip is not { Situation: "LANDED" or "PRELAUNCH" } picked) return null;
            name = picked.Orbit?.BodyName;
        }
        else
        {
            if (_sync.Link.Game?.Active is not { Situation: "LANDED" or "PRELAUNCH" } active) return null;
            name = active.BodyName;
        }
        return name is not null && _sync.StockBodies().GetValueOrDefault(name) is { HasAtmosphere: false } body ? body : null;
    }

    /// <summary>Where the craft lifting off sits, as the save has it: the picked one, else the stack being flown.</summary>
    private SavedVessel? LiftCraft() => Picking ? PickedShip : _sync.ActiveStack;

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
            LiftStatus = $"Traffic Control has it: {summary}. Near it, you see it flown; anywhere else it's made on rails at its time.";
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

    // ---------------- Lift off to meet the target (Rendezvous with the target, on the ground) ----------------

    private LaunchOption? _plannedLift;
    private readonly Dictionary<LaunchOption, (double Climb, double? Meet, double? MeetUt)> _liftCosts = [];
    private (string Target, double ApoapsisM) _liftMeet;

    /// <summary>A lift-off to meet the target is on show: it can be handed to Traffic Control.</summary>
    private bool LiftPicked => _plannedLift is not null && SelectedTrip?.Launch is not null;

    /// <summary>
    /// The lift-offs that meet the targeted craft from where the craft sits (MATH.md §4.5, as the Rendezvous pane's launch
    /// from a landed craft): each time the spot passes under its orbit's plane, and due east timed for the shortest wait.
    /// Traffic Control flies the one picked into a low orbit, then the planner plans the meeting from there.
    /// </summary>
    private async Task PlanLiftOffMeetAsync(CelestialBody body, double now)
    {
        if (TargetOrbit(body, craftOnly: true) is not (var targetName, var targetOrbit, _)) return;
        if (LiftCraft() is not { } here || !double.IsFinite(here.LatitudeDeg) || !double.IsFinite(here.LongitudeDeg))
        {
            Status = "Where the craft sits isn't in the save yet: quicksave in KSP, then plan again.";
            return;
        }
        _busy = true;
        Status = $"Working out when to lift off to meet {targetName}…";
        CommandManager.InvalidateRequerySuggested();
        try
        {
            if (await _rotation.InitialRotationDegAsync(body) is not { } theta0)
            {
                Status = BodyRotation.Missing(body);
                return;
            }
            var ascent = AscentProfile.Typical(body);
            // Parked below the target, so it catches up from underneath.
            var targetLow = targetOrbit.SemiMajorAxisM * (1 - targetOrbit.Eccentricity) - body.EquatorialRadiusM;
            if (ascent.ParkingAltitudeM > targetLow - LiftBelowTargetM)
                ascent = ascent with { ParkingAltitudeM = Math.Max(body.HighestElevationM ?? 0, 0) + LiftClearM < targetLow - LiftBelowTargetM ? targetLow - LiftBelowTargetM : ascent.ParkingAltitudeM };
            var site = new LaunchSite(ShipName() ?? here.Name, body.Name, here.LatitudeDeg, here.LongitudeDeg, theta0);
            var options = Rendezvous.LaunchOptions(site, body, ascent, targetOrbit, now + LeadS);
            _plannedLift = options.FirstOrDefault();
            _liftMeet = (targetName, ascent.ParkingAltitudeM);
            // What each costs: the climb to orbit (the Δv map's surface-to-low-orbit), and the meeting from the orbit it
            // reaches, planned as the planner will plan it once it's there.
            var climb = body.SurfaceToLowOrbitDv ?? Math.Sqrt(body.Mu / (body.EquatorialRadiusM + ascent.ParkingAltitudeM));
            var chaser = ShipName() ?? here.Name;
            var costs = await Task.Run(() => options.Select(o =>
            {
                try
                {
                    var meet = Rendezvous.Plan(new RendezvousRequest(body, [new RendezvousTarget(targetName, targetOrbit)], o.InsertionUt, 0, new RendezvousTarget(chaser, o.ParkingOrbit)));
                    return (Dv: (double?)meet.OrbitalDv, Docked: (double?)meet.Legs[^1].ArrivalUt);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    return (Dv: (double?)null, Docked: (double?)null);
                }
            }).ToList());
            _liftCosts.Clear();
            Status = null;
            for (var i = 0; i < options.Count; i++)
            {
                var o = options[i];
                var (meetDv, docked) = costs[i];
                _liftCosts[o] = (climb, meetDv, docked);
                var cost = meetDv is { } m ? $" · {Format.Speed0(climb + m)} (climb {Format.Speed0(climb)}, meet {Format.Speed0(m)})" : "";
                var there = docked is { } d ? $" · meets in {Duration(d - now)}" : "";
                TripOptions.Add(new TripOptionRow(LaunchLabel(o.Kind), $"lifts off in {Duration(o.LiftoffUt - now)} · heading {o.HeadingDeg:0}°{cost}{there}", Launch: o));
            }
            OnPropertyChanged(nameof(HasTripOptions));
            if (TripOptions.Count > 0) SelectedTrip = TripOptions[0];
        }
        catch (ArgumentException ex)
        {
            Status = ex.Message;
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private static string LaunchLabel(LaunchKind kind) => kind switch
    {
        LaunchKind.AscendingPass => "Into its plane, going north",
        LaunchKind.DescendingPass => "Into its plane, going south",
        _ => "Due east, shortest wait",
    };

    /// <summary>A lift-off picked: when, which way, the orbit it climbs to, and what happens after.</summary>
    private void ShowLaunch(LaunchOption option)
    {
        Burns.Clear();
        _plannedLift = option;
        var (target, apM) = _liftMeet;
        var cost = _liftCosts.TryGetValue(option, out var c) && c.Meet is { } meet
            ? $"About {Format.Speed0(c.Climb + meet)} in all: {Format.Speed0(c.Climb)} to climb, {Format.Speed0(meet)} to meet" +
              (c.MeetUt is { } at ? $", alongside {target} {_calendar.FormatDate(at)}" : "") + ". "
            : "";
        ResultText = cost + $"Lift off {_calendar.FormatDate(option.LiftoffUt)} heading {option.HeadingDeg:0}°, into a {apM / 1000:0.#} km orbit; " +
                     $"once round, the planner plans the meeting with {target} from the orbit it's really in, and Traffic Control flies on to dock.";
        Status = option.Kind == LaunchKind.DueEast
            ? $"Due east leaves its orbit tilted from {target}'s: the meeting fixes the plane in orbit, which costs more than lifting off into it."
            : null;
        OnPropertyChanged(nameof(HasBurns));
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task LiftOffToMeetAsync(string vessel, LaunchOption option)
    {
        var (target, apM) = _liftMeet;
        BackgroundStatus = "Starting it in KSP…";
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var summary = await _sync.Link.StartLiftOffAsync(vessel, option.LiftoffUt, option.HeadingDeg, apM, target, "Lift off to meet");
            BackgroundStatus = $"Traffic Control has it: {summary}. Once round, the planner plans the meeting with {target} and it flies on to dock " +
                               "(keep the planner running). Near it, you see it flown; anywhere else it's made on rails at its time.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KRPC.Client.RPCException)
        {
            BackgroundStatus = "Not started: " + AddOnReason(ex.Message);
        }
        catch (Exception)
        {
            BackgroundStatus = "Lost the connection to KSP.";
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>The lift-off's orbit sits this far under the target's low point (m), and over the highest ground by <see cref="LiftClearM"/>.</summary>
    private const double LiftBelowTargetM = 3_000, LiftClearM = 1_000;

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
        BackgroundStatus = $"Traffic Control has it: {summary}. Near it, you see it flown; anywhere else it's made on rails. " +
                           $"It comes down at {spot.Name} about {_calendar.FormatDate(option.LandingUt)}.";
        _tripWatch.Watch(vessel);
    }
}
