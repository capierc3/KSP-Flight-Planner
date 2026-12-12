using System.IO;
using System.Windows;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.App.ViewModels;
using Microsoft.Win32;

namespace KspFlightPlanner.App.Views;

/// <summary>The flag picker on the Program and Mission reports (DataContext: an <see cref="IFlagOwner"/>).</summary>
public partial class FlagBox
{
    public FlagBox() => InitializeComponent();

    private IFlagOwner? Owner => DataContext as IFlagOwner;
    private Window? Host => Window.GetWindow(this);

    private void Pick(object sender, RoutedEventArgs e)
    {
        if (Owner is not { } owner) return;
        var dialog = new OpenFileDialog
        {
            Title = "Pick a picture for the flag",
            Filter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(Host) != true) return;
        // A picture far from the flag's shape is asked about: crop its middle, or fit all of it with see-through edges.
        var fill = true;
        try
        {
            var probe = FlagImage.ToImage(File.ReadAllBytes(dialog.FileName)) as System.Windows.Media.Imaging.BitmapSource;
            if (probe is not null)
            {
                var aspect = (double)probe.PixelWidth / probe.PixelHeight;
                const double flag = (double)FlagImage.Width / FlagImage.Height;
                if (Math.Abs(aspect / flag - 1) > 0.08)
                {
                    var answer = MessageBox.Show(Host!,
                        $"The picture is {probe.PixelWidth} × {probe.PixelHeight}; KSP flags are 256 × 160.\n\n" +
                        "Yes: crop it to fill the flag (its middle is kept).\nNo: fit all of it inside, with see-through edges.",
                        "Flag", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                    if (answer == MessageBoxResult.Cancel) return;
                    fill = answer == MessageBoxResult.Yes;
                }
            }
            owner.SetFlag(FlagImage.FromFile(dialog.FileName, fill));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            MessageBox.Show(Host!, $"Couldn't use that picture: {ex.Message}", "Flag", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Clear(object sender, RoutedEventArgs e) => Owner?.SetFlag(null);

    private void SendToKsp(object sender, RoutedEventArgs e)
    {
        if (Owner is not { FlagPng: { } png } owner) return;
        if (owner.KspInstallPath is not { } install)
        {
            MessageBox.Show(Host!, "Set the KSP folder in File › Settings first.", "Send to KSP", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var folder = FlagImage.FlagsFolder(install);
        var name = string.Concat(owner.FlagFileName.Split(Path.GetInvalidFileNameChars())).Trim();
        if (name.Length == 0) name = "Flag";
        var replaces = File.Exists(Path.Combine(folder, name + ".png")) ? " (replacing the one sent before)" : "";
        if (MessageBox.Show(Host!, $"Copy the flag into KSP as\n{Path.Combine(folder, name + ".png")}{replaces}?\n\n" +
                                   "KSP lists it among the flags after its next start.", "Send to KSP",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try
        {
            FlagImage.SendToKsp(install, name, png);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Host!, $"Couldn't copy the flag: {ex.Message}", "Send to KSP", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
