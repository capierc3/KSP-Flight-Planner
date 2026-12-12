using System.IO;
using System.Windows;
using KspFlightPlanner.App.ViewModels;
using KspFlightPlanner.Data;
using Microsoft.Win32;

namespace KspFlightPlanner.App;

/// <summary>Picks how much to export (Brief, Plan, Full), then where.</summary>
public partial class ExportMissionWindow : Window
{
    private readonly PackageExportChoice _choice;

    public ExportMissionWindow(PackageExportChoice choice)
    {
        InitializeComponent();
        _choice = choice;
        What.Text = "Export " + choice.What + " to a .kspmission file to share or keep.";
        FullNote.Text = "Plan, plus the program and mission flags and each vessel's craft file" +
                        (choice.CraftFiles == 0 ? " (none of the designs here is a craft file on this PC)." : $" ({choice.CraftFiles} here).");
        Brief.IsChecked = choice.Level == PackageLevel.Brief;
        Full.IsChecked = choice.Level == PackageLevel.Full;
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        _choice.Level = Brief.IsChecked == true ? PackageLevel.Brief : Full.IsChecked == true ? PackageLevel.Full : PackageLevel.Plan;
        var dialog = new SaveFileDialog
        {
            Title = "Export",
            FileName = string.Concat(_choice.SuggestedFileName.Split(Path.GetInvalidFileNameChars())),
            DefaultExt = MissionPackage.Extension,
            Filter = _choice.Level == PackageLevel.Full
                ? $"Mission files (*{MissionPackage.Extension})|*{MissionPackage.Extension}"
                : $"Mission files (*{MissionPackage.Extension})|*{MissionPackage.Extension}|One JSON file, readable and editable (*.json)|*.json",
        };
        if (dialog.ShowDialog(this) != true) return;
        _choice.Path = dialog.FileName;
        DialogResult = true;
    }
}
