using System.IO;
using System.Windows;
using System.Windows.Controls;
using KspFlightPlanner.App.ViewModels;
using Microsoft.Win32;

namespace KspFlightPlanner.App.Views;

public partial class ProgramReportView
{
    public ProgramReportView() => InitializeComponent();

    private ProgramReportViewModel? ViewModel => DataContext as ProgramReportViewModel;

    private void ExportMarkdown(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.Markdown() is not { } markdown) return;
        var dialog = new SaveFileDialog
        {
            Title = "Export the program report",
            FileName = string.Concat(ViewModel.SuggestedFileName.Split(Path.GetInvalidFileNameChars())),
            DefaultExt = ".md",
            Filter = "Markdown (*.md)|*.md|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllText(dialog.FileName, markdown); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"Couldn't save the report: {ex.Message}", "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RegistryDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is DataGrid { SelectedItem: ProgramReportViewModel.RegistryRow row } && ViewModel?.OpenMissionCommand.CanExecute(row) == true)
            ViewModel.OpenMissionCommand.Execute(row);
    }
}
