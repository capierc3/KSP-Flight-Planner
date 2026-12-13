using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App.Views;

public partial class VesselListView : UserControl
{
    public VesselListView() => InitializeComponent();

    private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is not VesselsViewModel vm) return;
        // Only a pick by the user brings a report forward, not a refresh of the tree: its own tab if it's kept in one,
        // else the Report tab.
        if (!_userInput && !((TreeView)sender).IsKeyboardFocusWithin) vm.Select(e.NewValue as VesselTreeItem);
        else if (!vm.Pick(e.NewValue as VesselTreeItem)) MainCommands.ShowPane.Execute(Panes.Vessel, this);
    }

    // A click or key on the list: the selection change that follows is the player's pick (focus may still be on a report).
    private bool _userInput;

    private void Tree_UserInput(object sender, InputEventArgs e)
    {
        _userInput = true;
        Dispatcher.BeginInvoke(() => _userInput = false, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    // Double-click a row: its report in a tab of its own, to keep it open beside others.
    private void Tree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        for (var node = e.OriginalSource as DependencyObject; node is not null and not TreeView; node = VisualTreeHelper.GetParent(node))
            if (node is TreeViewItem { DataContext: VesselTreeItem { Key: not null } item })
            {
                (DataContext as VesselsViewModel)?.OpenInNewTab(item);
                e.Handled = true;
                return;
            }
    }

    private void OpenInNewTab_Click(object sender, RoutedEventArgs e) =>
        (DataContext as VesselsViewModel)?.OpenInNewTab((sender as FrameworkElement)?.DataContext as VesselTreeItem);
}
