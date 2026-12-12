using System.Globalization;
using System.Windows;
using System.Windows.Data;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App;

public partial class ProgramWizardWindow : Window
{
    public ProgramWizardWindow(ProgramWizardViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.Close = () => DialogResult = true;
        Loaded += (_, _) => NameBox.Focus();
    }
}

/// <summary>Shows an enum value as words: OnHold → "On hold", EnterSoi → "Enter soi" fixed up to "Enter SOI".</summary>
public sealed class EnumWordsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        Core.MilestoneEvent.EnterSoi => "Enter sphere of influence",
        Core.MilestoneEvent.ReturnFrom => "Return from",
        Core.MilestoneEvent.FirstScience => "First science from",
        Core.MilestoneEvent.PlantFlag => "Plant a flag on",
        Core.MilestoneEvent.Land => "Land on",
        Core.MilestoneEvent.Orbit => "Stable orbit of",
        Core.RouteAction.FlyBy => "Fly by",
        Core.RouteAction.Orbit => "Orbit (low)",
        Core.RouteAction.Land => "Land",
        Core.MissionType.SampleReturn => "Sample return",
        Core.MissionType.CrewTransport => "Crew transport",
        Core.MissionType.StationBuild => "Station build",
        Core.MissionType.BaseBuild => "Base build",
        Core.MissionType.TechDemo => "Tech demo",
        null => "",
        _ => ProgramWizardViewModel.Words(value.ToString() ?? ""),
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
