using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App.Views;

/// <summary>
/// The Astronaut report: the kerbal picked in the Crew pane. Their picture can be pasted (Ctrl+V), added from a file or
/// dropped on the portrait.
/// </summary>
public partial class AstronautView : UserControl
{
    /// <summary>Pictures bigger than this are stored as JPEG instead.</summary>
    private const int MaxPictureBytes = 4 * 1024 * 1024;

    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff"];

    public AstronautView()
    {
        InitializeComponent();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, (_, _) => Paste(), (_, e) =>
            e.CanExecute = Keyboard.FocusedElement is not TextBox && Astronaut is not null));
    }

    private AstronautViewModel? Astronaut => (DataContext as CrewViewModel)?.Astronaut;

    private void View_Loaded(object sender, RoutedEventArgs e) => (DataContext as CrewViewModel)?.Activate();

    private void View_Unloaded(object sender, RoutedEventArgs e) => (DataContext as CrewViewModel)?.Deactivate();

    private void PastePicture_Click(object sender, RoutedEventArgs e) => Paste();

    private void Paste()
    {
        if (Astronaut is not { } a) return;
        var (data, name) = FromClipboard();
        if (data is null)
        {
            Say("Nothing to paste: copy a picture first (Win+Shift+S, or open one and copy it).");
            return;
        }
        if (!a.SetPicture(Fit(data), name)) Say("The clipboard's picture couldn't be read.");
    }

    private void AddPicture_Click(object sender, RoutedEventArgs e)
    {
        if (Astronaut is not { } a) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"Picture of {a.Name}",
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Load(a, dialog.FileName);
    }

    private void RemovePicture_Click(object sender, RoutedEventArgs e)
    {
        if (Astronaut is not { HasPicture: true } a) return;
        if (MessageBox.Show(Window.GetWindow(this), $"Remove the picture of {a.Name}?", "Remove picture",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) a.RemovePicture();
    }

    private void Picture_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = Astronaut is not null && DroppedFile(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Picture_Drop(object sender, DragEventArgs e)
    {
        if (Astronaut is { } a && DroppedFile(e) is { } file) Load(a, file);
    }

    /// <summary>Shows the picture full size in its own window.</summary>
    private void Picture_Click(object sender, MouseButtonEventArgs e)
    {
        if (Astronaut is not { Picture: { } picture } a) return;
        new Window
        {
            Title = a.PictureName ?? a.Name,
            Owner = Window.GetWindow(this),
            Width = Math.Min(picture.PixelWidth + 40, 1200),
            Height = Math.Min(picture.PixelHeight + 60, 900),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brushes.Black,
            Content = new Image { Source = picture, Stretch = Stretch.Uniform },
        }.Show();
    }

    private void Load(AstronautViewModel a, string file)
    {
        try
        {
            if (!a.SetPicture(Fit(File.ReadAllBytes(file)), Path.GetFileName(file))) Say($"{Path.GetFileName(file)} isn't an image the planner can read.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say($"Couldn't read {Path.GetFileName(file)}: {ex.Message}");
        }
    }

    private void Say(string text) => MessageBox.Show(Window.GetWindow(this), text, "Picture", MessageBoxButton.OK, MessageBoxImage.Information);

    private static string? DroppedFile(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] files ? files.FirstOrDefault(IsImageFile) : null;

    private static bool IsImageFile(string path) => ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>An image on the clipboard: PNG data if there is some (keeps the colours right), a copied file, or a bitmap.</summary>
    private static (byte[]? Data, string Name) FromClipboard()
    {
        try
        {
            if (Clipboard.GetData("PNG") is MemoryStream png) return (png.ToArray(), "Pasted picture.png");
            if (Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList().Cast<string>().FirstOrDefault(IsImageFile) is { } file)
                return (File.ReadAllBytes(file), Path.GetFileName(file));
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } bitmap)
                return (Encode(new PngBitmapEncoder(), new FormatConvertedBitmap(bitmap, PixelFormats.Bgr32, null, 0)), "Pasted picture.png");
        }
        catch (Exception ex) when (ex is COMException or ExternalException or IOException or UnauthorizedAccessException)
        {
        }
        return (null, "");
    }

    /// <summary>Keeps a picture under the size limit by storing it as JPEG when it's too big.</summary>
    private static byte[] Fit(byte[] data)
    {
        if (data.Length <= MaxPictureBytes || CustomLocationEditorViewModel.Decode(data) is not { } bitmap) return data;
        return Encode(new JpegBitmapEncoder { QualityLevel = 90 }, new FormatConvertedBitmap(bitmap, PixelFormats.Bgr32, null, 0));
    }

    private static byte[] Encode(BitmapEncoder encoder, BitmapSource image)
    {
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
