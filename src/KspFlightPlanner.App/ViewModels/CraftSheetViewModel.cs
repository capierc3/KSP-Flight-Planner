using System.ComponentModel;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>One cell of the craft sheet's needs strip: what, how it stands, and whether that's good.</summary>
public sealed record NeedCell(string Label, string Text, bool? Good);

/// <summary>
/// Engineering's craft sheet (docs/UI-OVERHAUL.md phase 6): the design taken apart in tabs (propulsion, engine
/// chart, power &amp; heat, comms) under a strip of what the open mission needs of it.
/// </summary>
public sealed class CraftSheetViewModel : ObservableObject
{
    private int _tab;

    public CraftSheetViewModel(EngineeringViewModel engineering, EngineChartViewModel engineChart, PowerBudgetViewModel power,
        CommNetViewModel comms, MissionBuilderViewModel mission)
    {
        Engineering = engineering;
        EngineChart = engineChart;
        Power = power;
        Comms = comms;
        Mission = mission;
        PropertyChangedEventHandler refresh = (_, _) => RefreshNeeds();
        engineering.PropertyChanged += refresh;
        power.PropertyChanged += refresh;
        comms.PropertyChanged += refresh;
        mission.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MissionBuilderViewModel.DesignVerdict) or nameof(MissionBuilderViewModel.DesignStatus)
                or nameof(MissionBuilderViewModel.MissionName) or nameof(MissionBuilderViewModel.SurfaceChecks) or nameof(MissionBuilderViewModel.HasDesign))
                RefreshNeeds();
        };
        RefreshNeeds();
    }

    public EngineeringViewModel Engineering { get; }
    public EngineChartViewModel EngineChart { get; }
    public PowerBudgetViewModel Power { get; }
    public CommNetViewModel Comms { get; }
    public MissionBuilderViewModel Mission { get; }

    /// <summary>The tab in front: 0 Propulsion, 1 Engine chart, 2 Power &amp; heat, 3 Comms.</summary>
    public int Tab { get => _tab; set => SetProperty(ref _tab, value); }

    /// <summary>"For “Relays” · checking “Carrier Mk2”", or how to get a check.</summary>
    public string NeedsTitle { get; private set; } = "";

    public IReadOnlyList<NeedCell> Needs { get; private set; } = [];

    private void RefreshNeeds()
    {
        var name = string.IsNullOrWhiteSpace(Mission.MissionName) ? "the open mission" : $"“{Mission.MissionName}”";
        var checks = Mission.SelectedDesign?.Title;
        NeedsTitle = Mission.HasDesign && checks is not null
            ? $"For {name} · checking “{checks}”" + (Engineering.MissionChecksThis ? "" : " (not the design shown here)")
            : $"For {name} · no design checked: pick one under Propulsion › Check this design against the mission";

        var cells = new List<NeedCell>();
        if (Mission.HasDesign)
        {
            var dv = Mission.DesignVerdict.Split('\n')[0];
            cells.Add(new NeedCell("Δv", dv, Mission.DesignStatus is { } s ? s == Coverage.Comfortable ? true : s == Coverage.Short ? false : null : null));
            var surfaces = Mission.SurfaceChecks;
            var worst = surfaces.OrderBy(t => t.Rating == TwrRating.TooLow ? 0 : t.Rating == TwrRating.Low ? 1 : 2).FirstOrDefault();
            cells.Add(surfaces.Count == 0
                ? new NeedCell("TWR", "No landings or lift-offs after launch", true)
                : worst!.Rating == TwrRating.Good
                    ? new NeedCell("TWR", $"Good at all {surfaces.Count} landings and lift-offs", true)
                    : new NeedCell("TWR", $"{worst.Twr} for {worst.Title.ToLowerInvariant()}", worst.Rating == TwrRating.TooLow ? false : null));
        }
        cells.Add(new NeedCell("Power", string.IsNullOrEmpty(Power.Verdict) ? "Set up under Power & heat" : Power.Verdict, Power.VerdictGood));
        cells.Add(new NeedCell("Comms", string.IsNullOrEmpty(Comms.Summary) ? "Set up under Comms" : Comms.Summary, null));
        Needs = cells;
        OnPropertyChanged(nameof(NeedsTitle));
        OnPropertyChanged(nameof(Needs));
    }
}
