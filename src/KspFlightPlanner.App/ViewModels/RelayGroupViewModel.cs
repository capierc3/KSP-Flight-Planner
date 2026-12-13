using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// One relay in a group's page: its height, tilt, where it is round the orbit, the gap to the next one, how fast it drifts
/// against the group, and its state in Traffic Control's spacing job.
/// </summary>
public sealed record FleetRelayRow(string Name, string Height, string Tilt, string Position, string GapToNext, bool GapIsOff,
    string Drift, bool Drifting, string JobState, RelayCommand Open, RelayCommand? Remove)
{
    public bool CanRemove => Remove is not null;
}

/// <summary>A relay that could join the group: same body, same plane.</summary>
public sealed record RelayCandidate(SavedVessel Vessel, string Label)
{
    public override string ToString() => Label;
}

/// <summary>What a relay group's page can do, given by the fleet list. Each returns why it couldn't, or null.</summary>
public sealed record RelayGroupActions(
    Action<string> Open,
    Func<string, string?>? Rename,
    Func<SavedVessel, string?>? Add,
    Func<SavedVessel, string?>? Remove,
    Func<string?>? Space);

/// <summary>
/// A relay group's page in the fleet list (docs/VESSELS.md "Relay groups"): its name, its state (completed, being spaced by
/// Traffic Control, or needing attention), the relays in it with their spacing and drift, adding and removing relays, and
/// <i>Space with Traffic Control</i>. Changing the name or the relays of a group found by its orbits stores it as a relay group.
/// </summary>
public sealed class RelayGroupViewModel : ObservableObject
{
    private readonly RelayGroupActions _actions;
    private string? _name;
    private string _status = "";
    private RelayCandidate? _candidate;

    public RelayGroupViewModel(FleetRelayGroup group, CelestialBody? body, double ut, RelayGroupStatus? state,
        IReadOnlyList<SavedVessel> candidates, RelayGroupActions actions)
    {
        _actions = actions;
        _name = group.Name;
        IsStored = group.StoredId is not null;
        SuggestedName = RelayGroups.SuggestedName(group.Members) ?? "Relay network";
        var bodyName = group.Members.Select(v => v.Orbit?.BodyName).FirstOrDefault(b => b is not null) ?? "?";
        var bodies = group.Members.Select(v => v.Orbit?.BodyName).Distinct().Count();
        Subtitle = $"{group.Members.Count} relay{(group.Members.Count == 1 ? "" : "s")}" + (bodies == 1 ? $" round {bodyName}" : " (round different bodies)");

        State = state;
        var spacing = body is null || bodies > 1 ? [] : RelayGroups.Spacing(group.Members, ut, body.Mu);
        var even = 360.0 / Math.Max(1, spacing.Count);
        var byVessel = spacing.ToDictionary(s => s.Vessel.Id);
        var order = spacing.Count > 0 ? spacing.Select(s => s.Vessel).Concat(group.Members.Where(v => !byVessel.ContainsKey(v.Id))) : group.Members;
        var canRemove = actions.Remove is not null && group.Members.Count > 1;
        Rows = order.Select(v =>
        {
            var place = byVessel.GetValueOrDefault(v.Id);
            var drift = state?.DriftDegPerDay.TryGetValue(v.Id, out var d) == true ? d : (double?)null;
            var job = state?.Job?.Members.FirstOrDefault(m => m.VesselId == v.PersistentId);
            return new FleetRelayRow(v.Name, Height(v, body), v.Orbit is { } o ? Units.Degrees(Math.Round(o.InclinationDeg, 1)) : "—",
                place is null ? "—" : $"{place.AngleDeg:0}°", place is null ? "—" : $"{place.GapToNextDeg:0}°",
                place is not null && Math.Abs(place.GapToNextDeg - even) > RelayGroups.EvenToleranceDeg,
                drift is null ? "—" : Math.Abs(drift.Value) < 0.0005 ? "none" : $"{drift.Value:+0.000;−0.000}°/day",
                drift is { } x && Math.Abs(x) > RelayGroups.StableDriftDegPerDay,
                job is null ? state?.Job is null ? "" : "not in the job" : job.Note.Length > 0 ? $"{job.State} · {job.Note}" : job.State,
                new RelayCommand(() => actions.Open(v.Id)),
                canRemove ? new RelayCommand(() => Report(actions.Remove!(v))) : null);
        }).ToList();

        SpacingNote = spacing.Count < 2
            ? bodies > 1 ? "They're round different bodies, so there's no spacing to show." : "Where they are round the orbit isn't known."
            : spacing.All(s => Math.Abs(s.GapToNextDeg - even) <= RelayGroups.EvenToleranceDeg)
                ? $"Evenly spread: every gap is within {RelayGroups.EvenToleranceDeg:0}° of {even:0}°."
                : $"Not evenly spread: an even share is {even:0}°, the biggest gap is {spacing.Max(s => s.GapToNextDeg):0}°. Gaps more than {RelayGroups.EvenToleranceDeg:0}° off are marked.";

        Candidates = candidates.Select(v => new RelayCandidate(v, $"{v.Name}  ·  {Height(v, body)}")).ToList();
        AddCommand = new RelayCommand(() => { if (_candidate is { } c && _actions.Add is { } add) Report(add(c.Vessel)); },
            () => _candidate is not null && _actions.Add is not null);
        SpaceCommand = actions.Space is null ? null : new RelayCommand(() => Report(actions.Space()));
    }

    /// <summary>The name shown: the player's, else what the members' names start with, else "Relay network".</summary>
    public string Title => _name ?? SuggestedName;

    public string SuggestedName { get; }

    public string Subtitle { get; }

    /// <summary>Where the group stands; null when it can't be worked out (relays round different bodies).</summary>
    public RelayGroupStatus? State { get; }

    public bool HasState => State is not null;
    public bool CanSpace => SpaceCommand is not null;
    public string StateLabel => State?.Label ?? "";
    public string StateReason => State?.Reason ?? "";
    public bool IsCompleted => State?.State == RelayGroupState.Completed;
    public bool IsInProgress => State?.State == RelayGroupState.InProgress;
    public bool NeedsAttention => State?.State == RelayGroupState.NeedsAttention;

    public bool CanName => _actions.Rename is not null;

    /// <summary>A relay group the player made (here or in the Relay groups pane), not only found by its orbits.</summary>
    public bool IsStored { get; private set; }

    public string StoredNote => IsStored
        ? "A relay group: it keeps exactly these relays, and shows in the Relay groups pane."
        : "Grouped because their orbits match. Naming it, or adding or removing a relay, keeps it as a relay group (it then shows in the Relay groups pane too).";

    /// <summary>The player's name for the group. Leaving a blank box changes nothing.</summary>
    public string Name
    {
        get => _name ?? "";
        set
        {
            var name = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (name is null || name == _name || _actions.Rename is null)
            {
                OnPropertyChanged();
                return;
            }
            // Storing it rebuilds the tree; this page stays as it is.
            if (_actions.Rename(name) is { } problem)
            {
                Status = problem;
                OnPropertyChanged();
                return;
            }
            _name = name;
            Status = "";
            IsStored = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(IsStored));
            OnPropertyChanged(nameof(StoredNote));
        }
    }

    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    public IReadOnlyList<FleetRelayRow> Rows { get; }

    public string SpacingNote { get; }

    /// <summary>Relays round the same body, in the group's plane, not in it yet (a relay in another group moves here).</summary>
    public IReadOnlyList<RelayCandidate> Candidates { get; }
    public bool HasCandidates => Candidates.Count > 0 && _actions.Add is not null;

    public RelayCandidate? Candidate { get => _candidate; set { if (SetProperty(ref _candidate, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); } }

    public RelayCommand AddCommand { get; }

    /// <summary>Opens the Relay groups pane at this group to plan its spacing and send it to Traffic Control (storing it first if need be).</summary>
    public RelayCommand? SpaceCommand { get; }

    public string SpaceNote =>
        "Opens the Relay groups pane at this group: it plans each relay's move from where they are now (connected to the game), " +
        "checks the fuel and a Traffic Controller round the body, and Space in background sends it. That button is the one approval.";

    public string HowGrouped =>
        $"Relays in no group are put together when they fly the same orbit round the same body: sizes within {RelayRing.SmaTolerance:P0}, " +
        $"tilts within {RelayRing.InclinationToleranceDeg:0}° and, unless the orbit is equatorial, the same plane (nodes within " +
        $"{RelayRing.LanToleranceDeg:0}°), the same limits the Relay groups pane uses. A relay counts as one when its role is Relay " +
        "(set it on its page) or KSP calls it a relay. A relay group keeps exactly its relays, wherever they fly. " +
        $"Stable means no relay drifts more than {RelayGroups.StableDriftDegPerDay}° a day against the group; the state is read " +
        "from Traffic Control's record in the save, as of KSP's last save.";

    private static string Km(double m) => (m / 1000).ToString("N1", System.Globalization.CultureInfo.InvariantCulture) + " km";

    private void Report(string? problem) => Status = problem ?? "";

    private static string Height(SavedVessel v, CelestialBody? body)
    {
        if (v.Orbit is not { IsClosed: true } o || body is null) return "—";
        var pe = o.SemiMajorAxisM * (1 - o.Eccentricity) - body.EquatorialRadiusM;
        var ap = o.SemiMajorAxisM * (1 + o.Eccentricity) - body.EquatorialRadiusM;
        return Math.Abs(ap - pe) < 1000 ? Km((pe + ap) / 2) : $"{Km(pe)} – {Km(ap)}";
    }
}
