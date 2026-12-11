using System.Windows;
using System.Windows.Input;
using KspFlightPlanner.Core;

namespace KspFlightPlanner.App.Views;

/// <summary>One thing the palette can open: its name, what it is ("Mission", "Tool · Mission Planning"), and how.</summary>
public sealed record PaletteItem(string Title, string Kind, Action Open);

/// <summary>The Ctrl+K palette (docs/UI-OVERHAUL.md phase 7).</summary>
public partial class PaletteWindow : Window
{
    private readonly IReadOnlyList<PaletteItem> _items;
    private bool _closing;

    public PaletteWindow(IReadOnlyList<PaletteItem> items)
    {
        _items = items;
        InitializeComponent();
        Show(PaletteSearch.Rank("", _items, i => i.Title, i => i.Kind));
        Loaded += (_, _) => Query.Focus();
    }

    private void Show(IReadOnlyList<PaletteItem> results)
    {
        Results.ItemsSource = results;
        Results.SelectedIndex = results.Count > 0 ? 0 : -1;
    }

    private void Query_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        Show(PaletteSearch.Rank(Query.Text, _items, i => i.Title, i => i.Kind));

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Finish(null);
                e.Handled = true;
                break;
            case Key.Enter:
                Finish(Results.SelectedItem as PaletteItem);
                e.Handled = true;
                break;
            case Key.Down or Key.Up when Results.Items.Count > 0:
                var next = Results.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                Results.SelectedIndex = Math.Clamp(next, 0, Results.Items.Count - 1);
                Results.ScrollIntoView(Results.SelectedItem);
                e.Handled = true;
                break;
        }
    }

    private void Results_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Finish(Results.SelectedItem as PaletteItem);

    // Clicking elsewhere closes it, like a menu.
    private void Window_Deactivated(object? sender, EventArgs e) => Finish(null);

    private void Finish(PaletteItem? item)
    {
        if (_closing) return;
        _closing = true;
        Close();
        item?.Open();
    }
}
