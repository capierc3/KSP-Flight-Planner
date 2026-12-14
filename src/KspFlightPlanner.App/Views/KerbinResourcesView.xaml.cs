using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App.Views;

/// <summary>
/// The Kerbin Resources window: posts by SOI, and the picked post's staffing and duty calendar (month, week or kerbal day).
/// A click on a kerbal's hour starts a shift there, or moves a shift to the next job; right-click takes it off. Holding the
/// button and moving along the row starts shifts at the same hour on the days passed (or takes them off).
/// </summary>
public partial class KerbinResourcesView : UserControl
{
    /// <summary>What's being dragged along a row while a button is held.</summary>
    private KerbinResourcesViewModel.Paint? _paint;
    private bool _changed;

    public KerbinResourcesView() => InitializeComponent();

    private KerbinResourcesViewModel? Vm => DataContext as KerbinResourcesViewModel;

    private void View_Loaded(object sender, RoutedEventArgs e) => Vm?.Activate();

    private void View_Unloaded(object sender, RoutedEventArgs e) => Vm?.Deactivate();

    private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e) => Vm?.Select(e.NewValue as ManagerNode);

    private void SoiPosts_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is SoiPostRow row) Vm?.SelectPost(row.Post);
    }

    private void MonthBox_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MonthBox { IsBlank: false } box) Vm?.OpenDay(box.Day);
    }

    private void KerbalName_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && (sender as FrameworkElement)?.DataContext is KerbalTrack track) Vm?.OpenKerbal(track.Name);
    }

    private static KerbalTrack? TrackOf(DependencyObject cell)
    {
        for (var d = cell; d is not null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            if (d is ItemsControl { Tag: KerbalTrack track }) return track;
        return null;
    }

    private void Hour_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Vm is not { } vm || sender is not FrameworkElement { DataContext: KerbalHour cell } el || TrackOf(el) is not { } track) return;
        if (cell.IsPast) return;
        _paint = vm.Press(track, cell, e.ChangedButton == MouseButton.Right);
        _changed = true;
        if (_paint is null) EndPaint();
        e.Handled = true;
    }

    private void Hour_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_paint is null || Vm is not { } vm) return;
        if (e.LeftButton != MouseButtonState.Pressed && e.RightButton != MouseButtonState.Pressed)
        {
            EndPaint();
            return;
        }
        if (sender is FrameworkElement { DataContext: KerbalHour cell } el && TrackOf(el) is { } track) vm.Drag(_paint, track, cell);
    }

    private void View_MouseUp(object sender, MouseButtonEventArgs e) => EndPaint();

    private void View_MouseLeave(object sender, MouseEventArgs e) => EndPaint();

    private void EndPaint()
    {
        _paint = null;
        if (!_changed) return;
        _changed = false;
        Vm?.EditDone();
    }
}
