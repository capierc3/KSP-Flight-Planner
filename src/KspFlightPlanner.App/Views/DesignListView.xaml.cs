using System.Windows;
using System.Windows.Controls;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App.Views;

public partial class DesignListView : UserControl
{
    public DesignListView() => InitializeComponent();

    private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is not DesignsViewModel vm) return;
        vm.Select(e.NewValue as VesselTreeItem);
        // Only a pick by the user brings the report forward, not a refresh of the list.
        if (((TreeView)sender).IsKeyboardFocusWithin) MainCommands.ShowPane.Execute(Panes.Design, this);
    }
}
