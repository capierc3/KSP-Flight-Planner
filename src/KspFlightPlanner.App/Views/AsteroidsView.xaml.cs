using System.Windows.Controls;
using System.Windows.Input;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App.Views;

public partial class AsteroidsView : UserControl
{
    public AsteroidsView() => InitializeComponent();

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is AsteroidsViewModel vm) vm.Picked = Grid.SelectedItems.OfType<AsteroidRow>().ToList();
    }

    // Double-click a row: its report.
    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is AsteroidsViewModel vm && vm.OpenReportCommand.CanExecute(null)) vm.OpenReportCommand.Execute(null);
    }
}
