using System.Windows;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App;

/// <summary>The New Mission wizard (docs/PROGRAMS-AND-MISSIONS.md).</summary>
public partial class MissionWizardWindow : Window
{
    public MissionWizardWindow(MissionWizardViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.Close = () => DialogResult = true;
        Loaded += (_, _) => NameBox.Focus();
    }
}
