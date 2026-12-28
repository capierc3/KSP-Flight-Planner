using System.Windows;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App;

public partial class CleanUpImportsWindow : Window
{
    public CleanUpImportsWindow(CleanUpImportsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.Close = () => DialogResult = true;
        viewModel.Confirm = message => MessageBox.Show(this, message, "Clean up old imports", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }
}
