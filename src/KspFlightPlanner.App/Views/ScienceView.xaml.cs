using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App.Views;

public partial class ScienceView : UserControl
{
    /// <summary>Narrower than this, the spot picked goes under the map instead of beside it.</summary>
    private const double SideBySideWidth = 820;

    public ScienceView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width >= SideBySideWidth);
    }

    private void Arrange(bool sideBySide)
    {
        PickColumn.Width = new GridLength(sideBySide ? 320 : 0);
        Grid.SetColumn(PickPanel, sideBySide ? 1 : 0);
        Grid.SetRow(PickPanel, sideBySide ? 0 : 1);
        PickPanel.Margin = sideBySide ? new Thickness(12, 0, 0, 0) : new Thickness(0, 10, 0, 0);
    }

    private void Map_MouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(MapArea);
        (DataContext as ScienceViewModel)?.HoverAt(p.X / MapArea.ActualWidth, p.Y / MapArea.ActualHeight);
    }

    private void Map_MouseLeave(object sender, MouseEventArgs e) => (DataContext as ScienceViewModel)?.HoverEnd();

    private void Map_Click(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(MapArea);
        (DataContext as ScienceViewModel)?.PickAt(p.X / MapArea.ActualWidth, p.Y / MapArea.ActualHeight);
    }
}
