using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using KspFlightPlanner.App.ViewModels;
using KspFlightPlanner.Core;

namespace KspFlightPlanner.App.Views;

public partial class FlightListView : UserControl
{
    public const string MissionsGroup = "MISSIONS IN FLIGHT";
    public const string QuickGroup = "QUICK FLIGHTS";

    public FlightListView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bind();
    }

    /// <summary>The flights grouped (missions first) over the view model's list, which stays as it is.</summary>
    private void Bind()
    {
        if (DataContext is not FlightViewModel vm) return;
        var view = new ListCollectionView(vm.Flights);
        var group = new PropertyGroupDescription(null, new FlightGroup());
        group.GroupNames.Add(MissionsGroup);
        group.GroupNames.Add(QuickGroup);
        view.GroupDescriptions.Add(group);
        List.ItemsSource = view;

        // The Fly dropdown under program headings, the quick flight last in its own.
        var choices = new ListCollectionView(vm.SavedMissions);
        choices.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FlyChoice.Group)));
        FlyChoices.ItemsSource = choices;
        vm.QuickFlightRequested -= OpenFromHere;
        vm.QuickFlightRequested += OpenFromHere;
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (((ListBox)sender).IsKeyboardFocusWithin) MainCommands.ShowPane.Execute(Panes.Flight, this);
    }

    private void OpenFromHere() => MainCommands.ShowPane.Execute(Panes.FromHere, this);

    /// <summary>Missions saved since the list was read show up.</summary>
    private void Missions_DropDownOpened(object sender, EventArgs e) => (DataContext as FlightViewModel)?.RefreshSavedMissions();

    private sealed class FlightGroup : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is Flight { Kind: FlightKind.Mission } ? MissionsGroup : QuickGroup;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
    }
}

/// <summary>A flight's line under its name: "Step 3 of 7 · Relay B" for a mission, "Transfer · 4 burns" otherwise.</summary>
public sealed class FlightRowDetail : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not Flight f) return "";
        if (f.Kind == FlightKind.Mission)
        {
            var step = f.StepIndex >= f.Steps.Count ? "All steps flown" : $"Step {f.StepIndex + 1} of {f.Steps.Count}";
            var who = f.Vessels.FirstOrDefault(v => v.Tag == f.VesselTag)?.Name ?? f.Craft?.Name;
            return who is null ? step : $"{step} · {who}";
        }
        return $"{f.Kind} · {f.Burns.Count} burn{(f.Burns.Count == 1 ? "" : "s")}" + (f.Craft is { } c ? $" · {c.Name}" : "");
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}
