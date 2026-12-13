namespace KspFlightPlanner.App.ViewModels;

/// <summary>Lets the screens tell each other about changes (e.g. a custom location edited on the Locations pane).</summary>
public sealed class PlannerEvents
{
    /// <summary>Custom locations were added, edited or deleted. The argument is the screen that made the change.</summary>
    public event Action<object>? LocationsChanged;

    /// <summary>
    /// Another KSP save was chosen: its locations, missions, flights and constellations replace the last save's.
    /// Raised after <see cref="LocationsChanged"/>.
    /// </summary>
    public event Action? SaveChanged;

    /// <summary>A body's surface bake was saved (KSP › Bake Surface Data); the argument is the body's name.</summary>
    public event Action<string>? SurfaceDataChanged;

    /// <summary>A planning pane handed a plan to the Flight pane; the argument is the new flight's id.</summary>
    public event Action<long>? OpenFlightRequested;

    /// <summary>Fly mode asked to fly a saved mission; the argument is the mission's id. The Mission pane makes the flight.</summary>
    public event Action<long>? FlyMissionRequested;

    /// <summary>Flights were added or changed outside Fly mode (missions in flight given one): Fly mode reads them again.</summary>
    public event Action? FlightsChanged;

    public void RaiseFlightsChanged() => FlightsChanged?.Invoke();

    public void RaiseLocationsChanged(object sender) => LocationsChanged?.Invoke(sender);
    public void RaiseSurfaceDataChanged(string bodyName) => SurfaceDataChanged?.Invoke(bodyName);
    public void RaiseSaveChanged() => SaveChanged?.Invoke();
    public void RequestOpenFlight(long flightId) => OpenFlightRequested?.Invoke(flightId);

    /// <summary>A saved mission's state or done marks changed outside the Mission pane (flying it): the pane shows them.</summary>
    public event Action<long>? MissionProgressed;

    public void RaiseMissionProgressed(long missionId) => MissionProgressed?.Invoke(missionId);
    public void RequestFlyMission(long missionId) => FlyMissionRequested?.Invoke(missionId);
}
