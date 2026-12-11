using System.Windows.Controls;
using System.Windows.Input;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App.Views;

public partial class MissionControlView : UserControl
{
    public MissionControlView() => InitializeComponent();

    private void MissionsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MissionControlViewModel vm && MissionsGrid.SelectedItem is ControlMissionRow row && vm.OpenMissionCommand.CanExecute(row))
            vm.OpenMissionCommand.Execute(row);
    }
}
