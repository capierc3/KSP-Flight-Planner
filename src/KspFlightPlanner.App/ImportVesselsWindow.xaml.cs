using System.Windows;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App;

public partial class ImportVesselsWindow : Window
{
    public ImportVesselsWindow(ImportVesselsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.Close = () => DialogResult = true;
    }

    /// <summary>The player asked for the clean-up window instead: this one closes and the main window opens it.</summary>
    public bool WantsCleanUp { get; private set; }

    private void CleanUp_Click(object sender, RoutedEventArgs e)
    {
        WantsCleanUp = true;
        DialogResult = false;
    }
}
