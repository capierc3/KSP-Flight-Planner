using System.Windows;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App;

/// <summary>The import wizard: what a .kspmission file holds and the fixes for anything that won't import as meant.</summary>
public partial class ImportWizardWindow : Window
{
    public ImportWizardWindow(ImportWizardViewModel wizard)
    {
        InitializeComponent();
        DataContext = wizard;
    }

    private void Import_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
