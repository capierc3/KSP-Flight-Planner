using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App.Views;

/// <summary>
/// The Vessel page. For a vessel in the save it's a report: the picture can be pasted, added from a file or dropped on it,
/// and the whole report can be copied or saved as an image.
/// </summary>
public partial class VesselsView : UserControl
{
    /// <summary>Pictures bigger than this are stored as JPEG instead.</summary>
    private const int MaxPictureBytes = 15 * 1024 * 1024;

    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff"];

    public VesselsView() => InitializeComponent();

    private void KeepOpen_Click(object sender, RoutedEventArgs e) => (DataContext as VesselsViewModel)?.OpenSelectedInNewTab();

    private static VesselDetailViewModel? Report(object sender) => (sender as FrameworkElement)?.DataContext as VesselDetailViewModel;

    // ---------------- Picture ----------------

    private void PastePicture_Click(object sender, RoutedEventArgs e) => Paste(sender);

    private void PastePicture_Executed(object sender, ExecutedRoutedEventArgs e) => Paste(sender);

    private void CanEditProfile_CanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = Report(sender) is { CanEditProfile: true };

    /// <summary>Clicking the page away from a field lets Ctrl+V paste a picture.</summary>
    private void ReportRoot_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not (TextBox or ComboBox) && Keyboard.FocusedElement is not TextBox) ((IInputElement)sender).Focus();
    }

    private void Paste(object sender)
    {
        if (Report(sender) is not { } report) return;
        var (data, name) = FromClipboard();
        if (data is null)
        {
            Say(sender, "Nothing to paste: copy a screenshot first (Win+Shift+S, or open one and copy it).");
            return;
        }
        Say(sender, report.SetPicture(Fit(data), name) ? "Picture pasted." : "The clipboard's picture couldn't be read.");
    }

    /// <summary>An image on the clipboard: PNG data if there is some (keeps the colours right), a copied file, or a bitmap.</summary>
    private static (byte[]? Data, string Name) FromClipboard()
    {
        try
        {
            if (Clipboard.GetData("PNG") is MemoryStream png) return (png.ToArray(), "Pasted screenshot.png");
            if (Clipboard.ContainsFileDropList()
                && Clipboard.GetFileDropList().Cast<string>().FirstOrDefault(IsImageFile) is { } file)
                return (File.ReadAllBytes(file), Path.GetFileName(file));
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } bitmap)
                // Bitmaps from the clipboard often come with an empty alpha channel: drop it, or they paste as nothing.
                return (Encode(new PngBitmapEncoder(), new FormatConvertedBitmap(bitmap, PixelFormats.Bgr32, null, 0)), "Pasted screenshot.png");
        }
        catch (Exception ex) when (ex is COMException or ExternalException or IOException or UnauthorizedAccessException)
        {
        }
        return (null, "");
    }

    private void AddPicture_Click(object sender, RoutedEventArgs e)
    {
        if (Report(sender) is not { } report) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"Picture of {report.Title}",
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*",
        };
        // KSP's F1 screenshots land in <KSP>/Screenshots.
        if ((DataContext as IReportHost)?.ScreenshotsFolder is { } folder && Directory.Exists(folder)) dialog.InitialDirectory = folder;
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        Load(sender, report, dialog.FileName);
    }

    private void Picture_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = Report(sender) is { CanEditProfile: true } && DroppedFile(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Picture_Drop(object sender, DragEventArgs e)
    {
        if (Report(sender) is { CanEditProfile: true } report && DroppedFile(e) is { } file) Load(sender, report, file);
    }

    private static string? DroppedFile(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] files ? files.FirstOrDefault(IsImageFile) : null;

    private void Load(object sender, VesselDetailViewModel report, string file)
    {
        try
        {
            Say(sender, report.SetPicture(Fit(File.ReadAllBytes(file)), Path.GetFileName(file))
                ? $"Picture set: {Path.GetFileName(file)}."
                : $"{Path.GetFileName(file)} isn't an image the planner can read.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(sender, $"Couldn't read {Path.GetFileName(file)}: {ex.Message}");
        }
    }

    private void RemovePicture_Click(object sender, RoutedEventArgs e)
    {
        if (Report(sender) is not { HasPicture: true } report) return;
        if (MessageBox.Show(Window.GetWindow(this), $"Remove the picture of {report.Title}?", "Remove picture",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        report.RemovePicture();
    }

    /// <summary>Shows the picture full size in its own window.</summary>
    private void Picture_Click(object sender, MouseButtonEventArgs e)
    {
        if (Report(sender) is not { Picture: { } picture } report) return;
        new Window
        {
            Title = report.PictureName ?? report.Title,
            Owner = Window.GetWindow(this),
            Width = Math.Min(picture.PixelWidth + 40, 1400),
            Height = Math.Min(picture.PixelHeight + 60, 900),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brushes.Black,
            Content = new Image { Source = picture, Stretch = Stretch.Uniform },
        }.Show();
    }

    // ---------------- Refuelling ----------------

    /// <summary>The station's refuel panel reads the game while it's shown, and stops when the page goes.</summary>
    private void Refuel_Loaded(object sender, RoutedEventArgs e) => ((sender as FrameworkElement)?.DataContext as StationViewModel)?.Activate();

    private void Refuel_Unloaded(object sender, RoutedEventArgs e) => ((sender as FrameworkElement)?.DataContext as StationViewModel)?.Deactivate();

    /// <summary>The Crew section reads the game while it's shown: on connecting and every 30 s (who's on duty, moves made in KSP).</summary>
    private void Crew_Loaded(object sender, RoutedEventArgs e) => ((sender as FrameworkElement)?.DataContext as CrewAboardViewModel)?.Activate();

    private void Crew_Unloaded(object sender, RoutedEventArgs e) => ((sender as FrameworkElement)?.DataContext as CrewAboardViewModel)?.Deactivate();

    // A report rebuilt while it's shown (the save written again, a live update) keeps its page and swaps in new view
    // models, so Loaded doesn't come again: the new ones start reading the game here, and the old ones stop.

    private void Refuel_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        (e.OldValue as StationViewModel)?.Deactivate();
        if ((sender as FrameworkElement)?.IsLoaded == true) (e.NewValue as StationViewModel)?.Activate();
    }

    private void Crew_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        (e.OldValue as CrewAboardViewModel)?.Deactivate();
        if ((sender as FrameworkElement)?.IsLoaded == true) (e.NewValue as CrewAboardViewModel)?.Activate();
    }

    // ---------------- Role ----------------

    /// <summary>A role picked from the list is stored at once, not only when the field loses focus.</summary>
    private void Role_DropDownClosed(object? sender, EventArgs e) =>
        BindingOperations.GetBindingExpression((ComboBox)sender!, ComboBox.TextProperty)?.UpdateSource();

    private void Role_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) BindingOperations.GetBindingExpression((ComboBox)sender, ComboBox.TextProperty)?.UpdateSource();
    }

    // ---------------- The report as an image ----------------

    private void CopyReport_Click(object sender, RoutedEventArgs e)
    {
        if (Capture(sender) is not { } image) return;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                // PNG too, so apps that read it keep the exact colours; the bitmap for everything else.
                var data = new DataObject();
                data.SetImage(image);
                data.SetData("PNG", new MemoryStream(Encode(new PngBitmapEncoder(), image)));
                Clipboard.SetDataObject(data, copy: true);
                Say(sender, "Report copied as an image.");
                return;
            }
            catch (COMException) when (attempt < 3)
            {
                Thread.Sleep(50); // another app has the clipboard open
            }
            catch (COMException)
            {
                Say(sender, "The clipboard is busy; try again.");
                return;
            }
        }
    }

    private void SaveReport_Click(object sender, RoutedEventArgs e)
    {
        if (Report(sender) is not { } report) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save report as PNG",
            Filter = "PNG image|*.png",
            FileName = report.ReportFileName,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true || Capture(sender) is not { } image) return;
        try
        {
            File.WriteAllBytes(dialog.FileName, Encode(new PngBitmapEncoder(), image));
            Say(sender, $"Saved {Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(sender, $"Couldn't save: {ex.Message}");
        }
    }

    /// <summary>
    /// Draws the report (the element tagged VesselReport) on the theme's background at twice the screen's resolution, with
    /// the role and notes as text instead of fields.
    /// </summary>
    private BitmapSource? Capture(object sender)
    {
        if (Report(sender) is not { } report || FindReport(sender as DependencyObject) is not { } element) return null;
        report.IsSnapshot = true;
        try
        {
            element.UpdateLayout();
            // The trigger-driven changes are laid out; let images and the orbit sketch render before drawing.
            Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            const double pad = 28, scale = 2;
            var size = new Size(element.ActualWidth, element.ActualHeight);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var background = TryFindResource("SolidBackgroundFillColorBaseBrush") as Brush ?? Brushes.Black;
                dc.DrawRectangle(background, null, new Rect(0, 0, size.Width + 2 * pad, size.Height + 2 * pad));
                dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                    null, new Rect(pad, pad, size.Width, size.Height));
            }
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling((size.Width + 2 * pad) * scale), (int)Math.Ceiling((size.Height + 2 * pad) * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
        finally
        {
            report.IsSnapshot = false;
        }
    }

    /// <summary>The report element on the page the button is on: up to the page, then down to the element tagged VesselReport.</summary>
    private static FrameworkElement? FindReport(DependencyObject? from)
    {
        while (from is not null && from is not DockPanel { DataContext: VesselDetailViewModel })
            from = VisualTreeHelper.GetParent(from);
        return from is null ? null : Find(from);

        static FrameworkElement? Find(DependencyObject node)
        {
            if (node is FrameworkElement { Tag: "VesselReport" } found) return found;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                if (Find(VisualTreeHelper.GetChild(node, i)) is { } hit) return hit;
            return null;
        }
    }

    // ---------------- Helpers ----------------

    private static bool IsImageFile(string path) => ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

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

    /// <summary>A short line in the page's toolbar about what just happened.</summary>
    private static void Say(object sender, string text)
    {
        DependencyObject? node = sender as DependencyObject;
        while (node is not null && node is not DockPanel { DataContext: VesselDetailViewModel }) node = VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node);
        if (node is DockPanel page && FindStatus(page) is { } status) status.Text = text;

        static TextBlock? FindStatus(DependencyObject n)
        {
            if (n is TextBlock { Name: "CopyStatus" } t) return t;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(n); i++)
                if (FindStatus(VisualTreeHelper.GetChild(n, i)) is { } hit) return hit;
            return null;
        }
    }
}
