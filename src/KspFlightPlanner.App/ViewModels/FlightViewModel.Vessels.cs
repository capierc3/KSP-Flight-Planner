using System.Collections.ObjectModel;
using System.Windows.Input;
using KspFlightPlanner.Core;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// One of a mission flight's vessels on the Flight document: the craft it is in the game, the step it flies next, and
/// buttons to switch KSP to it or to say the craft being flown is it.
/// </summary>
public sealed class FlightVesselCard(string tag, string name) : ObservableObject
{
    private string _craftText = "";
    private string _stepText = "";
    private bool _isFlying;
    private bool _isActiveInKsp;

    public string Tag { get; } = tag;
    public string Name { get; } = name;

    /// <summary>"Mun 1 · being flown in KSP", "Relay B (in the save)", "Not chosen yet".</summary>
    public string CraftText { get => _craftText; set => SetProperty(ref _craftText, value); }

    /// <summary>"Flying step 3: Trip to Mun", "Next: step 5, Land on Mun", "No steps left".</summary>
    public string StepText { get => _stepText; set => SetProperty(ref _stepText, value); }

    /// <summary>It flies the step being flown now.</summary>
    public bool IsFlying { get => _isFlying; set => SetProperty(ref _isFlying, value); }

    /// <summary>It's the craft KSP is flying.</summary>
    public bool IsActiveInKsp { get => _isActiveInKsp; set => SetProperty(ref _isActiveInKsp, value); }

    public ICommand? SwitchCommand { get; init; }
    public ICommand? UseActiveCommand { get; init; }
}

public sealed partial class FlightViewModel
{
    private string _nextBurnTitle = "";
    private string _nextBurnCountdown = "";
    private string _nextBurnDetail = "";

    /// <summary>A mission flight's vessels, when it has more than one.</summary>
    public ObservableCollection<FlightVesselCard> VesselCards { get; } = [];

    public bool HasVesselCards => VesselCards.Count > 1;

    /// <summary>The big readout: the flight's next burn of its own craft.</summary>
    public string NextBurnTitle { get => _nextBurnTitle; private set => SetProperty(ref _nextBurnTitle, value); }

    /// <summary>"T−1 h 12 m", or "on the craft" figures in <see cref="NextBurnDetail"/>.</summary>
    public string NextBurnCountdown { get => _nextBurnCountdown; private set => SetProperty(ref _nextBurnCountdown, value); }

    /// <summary>"412 m/s · Year 1, Day 23, 4:05:10 · burn 1 m 20 s · on the craft".</summary>
    public string NextBurnDetail { get => _nextBurnDetail; private set => SetProperty(ref _nextBurnDetail, value); }

    public bool HasNextBurn => NextBurnTitle.Length > 0;

    private void RefreshNextBurn(double? now)
    {
        var row = NextOwnBurn() ?? Burns.FirstOrDefault(r => !r.Burn.ByReleasedCraft && r.State == BurnState.OnCraft);
        if (row is null)
        {
            NextBurnTitle = NextBurnCountdown = NextBurnDetail = "";
        }
        else
        {
            NextBurnTitle = row.Title;
            NextBurnCountdown = now is { } t && row.Burn.Ut >= t ? "T−" + Duration(row.Burn.Ut - t) : "";
            NextBurnDetail = string.Join(" · ", new[]
            {
                row.DeltaV, row.When, row.HasBurnTime ? "burn " + row.BurnTime : "", row.State == BurnState.OnCraft ? "on the craft" : "",
            }.Where(x => x.Length > 0));
        }
        OnPropertyChanged(nameof(HasNextBurn));
    }

    private void RebuildVesselCards()
    {
        VesselCards.Clear();
        if (_selected is { Kind: FlightKind.Mission } f)
            foreach (var v in f.Vessels)
                VesselCards.Add(new FlightVesselCard(v.Tag, v.Name)
                {
                    SwitchCommand = new RelayCommand(() => _ = SwitchToAsync(v.Tag), () => CraftOf(v.Tag)?.SaveVesselId is not null && _sync.Link.InFlight && !_busy),
                    UseActiveCommand = new RelayCommand(() => _ = UseActiveForAsync(v.Tag), () => _sync.ActiveCraft is not null && !_busy),
                });
        OnPropertyChanged(nameof(HasVesselCards));
        RefreshVesselCards();
    }

    private void RefreshVesselCards()
    {
        if (_selected is not { } f) return;
        var active = _sync.ActiveCraft?.SaveVesselId;
        foreach (var card in VesselCards)
        {
            var craft = CraftOf(card.Tag);
            card.IsActiveInKsp = craft?.SaveVesselId is { } id && id == active;
            card.CraftText = craft is null ? "No craft yet: switch to it in KSP, then click \"It's this one\""
                : craft.Name + (card.IsActiveInKsp ? " · being flown in KSP" : craft.SaveVesselId is null ? " (not in the save yet)" : "");
            var next = Enumerable.Range(f.StepIndex, Math.Max(0, f.Steps.Count - f.StepIndex)).FirstOrDefault(i => f.TagOfStep(i) == card.Tag, -1);
            card.IsFlying = next == f.StepIndex && next >= 0;
            card.StepText = next < 0 ? "No steps left"
                : card.IsFlying ? $"Flying step {next + 1}: {f.Steps[next].Title}" : $"Next: step {next + 1}, {f.Steps[next].Title}";
        }
    }

    /// <summary>The craft a mission vessel is in the game: the flight's own for the vessel flying now.</summary>
    private FlightCraft? CraftOf(string tag) =>
        _selected is not { } f ? null : tag == f.VesselTag ? f.Craft : f.Vessels.FirstOrDefault(v => v.Tag == tag)?.Craft;

    /// <summary>
    /// A mission flight's craft that has gone from the save under its id (it docked or undocked) takes the id its mission's
    /// vessel has now. Checked after each reading, so one skipped while a plan is being made is caught by the next.
    /// </summary>
    private void FollowShips()
    {
        if (_missions is null || _busy) return;
        bool Lost(FlightCraft? c) => c?.SaveVesselId is { } id && _sync.FindVessel(id) is null;
        var changed = false;
        foreach (var f in Flights.Where(f => f.MissionId is not null && (Lost(f.Craft) || f.Vessels.Any(v => Lost(v.Craft)))).ToList())
        {
            if (_missions.Get(f.MissionId!.Value) is not { } mission) continue;
            var now = f.Follow(mission.Definition.AllVessels.Where(v => v.SaveVesselId is { } id && _sync.FindVessel(id) is not null).ToDictionary(v => v.Tag, v => v.SaveVesselId!), Lost);
            if (ReferenceEquals(now, f)) continue;
            _flights.Update(now);
            changed = true;
        }
        if (changed) Reload();
    }

    private async Task SwitchToAsync(string tag)
    {
        if (CraftOf(tag)?.SaveVesselId is not { } id) return;
        Status = await _sync.SwitchToAsync(id) ?? $"KSP is flying {CraftOf(tag)!.Name} now.";
    }

    /// <summary>The craft being flown in KSP is this mission vessel: stored, and the mission planned again when it's the one flying.</summary>
    private async Task UseActiveForAsync(string tag)
    {
        if (_selected is not { } f || _sync.ActiveCraft is not { } craft) return;
        if (CraftOf(tag) is { } current && current != craft && !Confirm($"Vessel {tag} is {current.Name}. Make it {craft.Name} instead?")) return;
        Store(f.WithVesselCraft(tag, craft));
        if (tag == f.VesselTag) await ReplanAsync();
        else RebuildVesselCards();
    }

    /// <summary>" Step 3 is flown by Relay B: …" when the vessel flying the step being flown has no craft yet.</summary>
    private static string NoCraftNote(Flight f) =>
        f.Craft is null && f.Vessels.Count > 1 && f.StepIndex < f.Steps.Count && f.VesselTag != f.Vessels[0].Tag
        && f.Steps[f.StepIndex].Kind != MissionStepKind.Event
        && f.Vessels.FirstOrDefault(v => v.Tag == f.VesselTag) is { } v
            ? $" Step {f.StepIndex + 1} is flown by {v.Name}: switch to it in KSP and click \"It's this one\" on its card."
            : "";

    /// <summary>
    /// A mission flight moved on: the stops whose steps are all behind it now are marked flown on the saved mission (a
    /// stop ticked by hand keeps its mark), and the Mission pane hears of it.
    /// </summary>
    private void MarkProgress(Flight before, Flight after)
    {
        if (_missions is null || after is not { Kind: FlightKind.Mission, MissionId: { } id } || after.StepIndex <= before.StepIndex) return;
        // A stop is flown once every leg step into it is behind (its events are ticked on their own).
        var ahead = after.Steps.Skip(after.StepIndex).Where(s => s.EventIndex is null).Select(s => s.StopIndex).ToHashSet();
        var passed = after.Steps.Take(after.StepIndex).Skip(before.StepIndex).ToList();
        var flown = after.Steps.Take(after.StepIndex).Where(s => s.EventIndex is null).Select(s => s.StopIndex).Where(i => !ahead.Contains(i)).Distinct().ToList();
        var events = passed.Where(s => s.EventIndex is not null).Select(s => (s.StopIndex, s.EventIndex!.Value)).ToList();
        if (flown.Count == 0 && events.Count == 0) return;
        _missions.MarkFlown(id, flown, _sync.Now, events);
        _events.RaiseMissionProgressed(id);
    }
}
