using System.Windows;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App;

/// <summary>Shows what a .kspmission file holds; picks the program its missions join and whether craft files are copied.</summary>
public partial class ImportMissionWindow : Window
{
    private readonly PackageImportChoice _choice;

    public ImportMissionWindow(PackageImportChoice choice)
    {
        InitializeComponent();
        _choice = choice;
        var p = choice.Package;
        Summary.Text = p.Summary + (p.AppVersion is { Length: > 0 } v ? $"  ·  made with version {v}" : "");
        Missions.ItemsSource = choice.MissionLines;
        Target.ItemsSource = choice.Targets;
        Target.SelectedItem = choice.Target;
        CopyCrafts.Visibility = choice.HasCrafts ? Visibility.Visible : Visibility.Collapsed;
        CopyCrafts.IsEnabled = choice.CanCopyCrafts;
        CopyCrafts.IsChecked = choice.CopyCrafts;
        CopyText.Text = choice.CopyCraftsText;
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (Target.SelectedItem is PackageImportChoice.Option target) _choice.Target = target;
        _choice.CopyCrafts = _choice.CanCopyCrafts && CopyCrafts.IsChecked == true;
        DialogResult = true;
    }
}
