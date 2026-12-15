using System.Windows.Input;
using KspFlightPlanner.Core;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// A launch from a landed craft on a body without air, flown by Traffic Control (docs/SURFACE-TRAFFIC.md): the lift-off
/// picked is handed to the game's add-on, which lifts off on time toward its heading, circularises, and then has the
/// planner plan the meeting with the first target from the orbit it's really in.
/// </summary>
public sealed partial class RendezvousViewModel
{
    private string? _liftOffStatus;
    private bool _liftBusy;
    private RelayCommand? _liftOffCommand;

    /// <summary>The launch picked starts from a landed craft on a body without air, and the game is connected.</summary>
    public bool CanLiftOffHere =>
        SelectedSpot is { Source: "Landed craft" } spot && !spot.Body.HasAtmosphere && _plan?.Launch is not null && _request?.Ascent is not null && _request.Targets.Count > 0;

    public string? LiftOffStatus { get => _liftOffStatus; private set { if (SetProperty(ref _liftOffStatus, value)) OnPropertyChanged(nameof(HasLiftOffStatus)); } }
    public bool HasLiftOffStatus => !string.IsNullOrEmpty(LiftOffStatus);

    public RelayCommand LiftOffCommand => _liftOffCommand ??= new RelayCommand(() => _ = LiftOffAsync(), () => !_liftBusy && CanLiftOffHere && _sync.Link.IsConnected);

    private async Task LiftOffAsync()
    {
        if (SelectedSpot is not { } spot || _plan?.Launch is not { } launch || _request is not { Ascent: { } ascent } request || request.Targets.Count == 0) return;
        var target = request.Targets[0].Name;
        _liftBusy = true;
        CommandManager.InvalidateRequerySuggested();
        LiftOffStatus = "Starting it in KSP…";
        try
        {
            var summary = await _sync.Link.StartLiftOffAsync(spot.Name, launch.LiftoffUt, launch.HeadingDeg, ascent.ParkingAltitudeM, target, "Lift off to meet");
            LiftOffStatus = $"Traffic Control has it: {summary}. Once round, the planner plans the meeting with {target} and it flies on to dock. " +
                            "Near it, you see it flown; anywhere else it's made on rails at its time.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KRPC.Client.RPCException)
        {
            LiftOffStatus = "Not started: " + FromHereViewModel.AddOnReason(ex.Message);
        }
        catch (Exception)
        {
            LiftOffStatus = "Lost the connection to KSP.";
        }
        finally
        {
            _liftBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
