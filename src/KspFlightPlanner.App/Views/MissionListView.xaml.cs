using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App.Views;

public partial class MissionListView : UserControl
{
    public MissionListView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            // A new program: put its name in front to type over.
            if (e.NewValue is MissionBuilderViewModel vm) vm.ProgramAdded += _ => Dispatcher.BeginInvoke(() =>
            {
                ProgramNameBox.Focus();
                ProgramNameBox.SelectAll();
            });
        };
    }

    private MissionBuilderViewModel? ViewModel => DataContext as MissionBuilderViewModel;

    // TreeView.SelectedItem is read-only, so the view model hears of the selection from here.
    private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e) => ViewModel?.TreeSelected(e.NewValue);

    private void Tree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Tree.SelectedItem is SavedMissionItem) OpenSelected();
    }

    private void Tree_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Tree.SelectedItem is not SavedMissionItem) return;
        OpenSelected();
        e.Handled = true;
    }

    private void OpenSelected()
    {
        if (ViewModel is { } vm && vm.OpenMissionCommand.CanExecute(vm.SelectedSavedMission))
            vm.OpenMissionCommand.Execute(vm.SelectedSavedMission);
    }
}
