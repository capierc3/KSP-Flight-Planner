using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App.Views;

/// <summary>The Crew pane: the roster; a double-click (or Open file) brings the kerbal's Astronaut report forward.</summary>
public partial class CrewListView : UserControl
{
    public CrewListView() => InitializeComponent();

    private void View_Loaded(object sender, RoutedEventArgs e) => (DataContext as CrewViewModel)?.Activate();

    private void View_Unloaded(object sender, RoutedEventArgs e) => (DataContext as CrewViewModel)?.Deactivate();

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is CrewRow) (DataContext as CrewViewModel)?.RequestReport();
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e) => (DataContext as CrewViewModel)?.RequestReport();
}
