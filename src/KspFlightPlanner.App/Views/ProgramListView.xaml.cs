using System.Windows.Controls;
using System.Windows.Input;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App.Views;

public partial class ProgramListView : UserControl
{
    public ProgramListView() => InitializeComponent();

    private void Tree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double-click on an item, not on the expander arrow or empty space.
        if (FindItem(e.OriginalSource as System.Windows.DependencyObject) is null) return;
        if (Open()) e.Handled = true;
    }

    private void Tree_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Open()) e.Handled = true;
    }

    private bool Open()
    {
        if (DataContext is not MissionControlViewModel vm) return false;
        switch (Tree.SelectedItem)
        {
            case ControlMissionRow mission when vm.OpenMissionCommand.CanExecute(mission):
                vm.OpenMissionCommand.Execute(mission);
                return true;
            case ControlProgramRow { Id: { } id }:
                vm.OpenProgram(id);
                return true;
            default:
                return false;
        }
    }

    private static TreeViewItem? FindItem(System.Windows.DependencyObject? node)
    {
        // Text pieces (Run, Hyperlink) aren't visuals: VisualTreeHelper throws on them, so step out through their logical parent.
        while (node is not null and not TreeViewItem)
            node = node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(node)
                : System.Windows.LogicalTreeHelper.GetParent(node);
        return node as TreeViewItem;
    }
}
