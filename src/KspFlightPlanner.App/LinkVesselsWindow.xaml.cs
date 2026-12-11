using System.Windows;
using System.ComponentModel;
using System.Windows.Data;
using KspFlightPlanner.App.ViewModels;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App;

/// <summary>Picks save vessels for a mission: search, tick, and optionally show vessels other missions already use.</summary>
public partial class LinkVesselsWindow : Window
{
    private readonly IReadOnlyList<LinkVesselRow> _rows;
    private readonly ICollectionView _view;

    public LinkVesselsWindow(IReadOnlyList<LinkVesselRow> rows)
    {
        InitializeComponent();
        _rows = rows;
        _view = CollectionViewSource.GetDefaultView(rows);
        _view.Filter = o => o is LinkVesselRow row && (row.IsChecked || (ShowUsed.IsChecked == true || !row.IsUsed)
            && (Search.Text.Length == 0 || row.Name.Contains(Search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)));
        List.ItemsSource = _view;
        Loaded += (_, _) => Search.Focus();
    }

    /// <summary>The vessels ticked, once Link is clicked.</summary>
    public IReadOnlyList<SavedVessel> Chosen { get; private set; } = [];

    private void Filter_Changed(object sender, RoutedEventArgs e) => _view.Refresh();

    private void Link_Click(object sender, RoutedEventArgs e)
    {
        Chosen = _rows.Where(r => r.IsChecked).Select(r => r.Vessel).ToList();
        DialogResult = true;
    }
}
