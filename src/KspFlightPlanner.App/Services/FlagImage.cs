using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KspFlightPlanner.App.Services;

/// <summary>
/// Program flags and mission patches as KSP shows flags: a 256 × 160 PNG (docs/PROGRAMS-AND-MISSIONS.md, "Flags").
/// Any picture is made to fit: cropped from its middle to fill the flag, or shrunk to fit inside it with see-through
/// edges. KSP reads PNGs from any Flags folder under GameData, at start-up.
/// </summary>
public static class FlagImage
{
    public const int Width = 256;
    public const int Height = 160;

    /// <summary>The picture at <paramref name="path"/> as a flag PNG. Throws for a file that isn't a picture.</summary>
    /// <param name="fill">Crop to fill the whole flag (true), or fit the whole picture inside it (false).</param>
    public static byte[] FromFile(string path, bool fill)
    {
        var source = new BitmapImage();
        source.BeginInit();
        source.CacheOption = BitmapCacheOption.OnLoad;
        source.UriSource = new Uri(path, UriKind.Absolute);
        source.EndInit();
        source.Freeze();
        return Render(source, fill);
    }

    /// <summary>A picture drawn into the flag's 256 × 160, as PNG.</summary>
    public static byte[] Render(BitmapSource source, bool fill)
    {
        double w = source.PixelWidth, h = source.PixelHeight;
        var scale = fill ? Math.Max(Width / w, Height / h) : Math.Min(Width / w, Height / h);
        var size = new Size(w * scale, h * scale);
        var at = new Point((Width - size.Width) / 2, (Height - size.Height) / 2);

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, Width, Height)));
            dc.DrawImage(source, new Rect(at, size));
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>A stored flag as an image to show; null for none or a broken one.</summary>
    public static ImageSource? ToImage(byte[]? png)
    {
        if (png is not { Length: > 0 }) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(png);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or InvalidOperationException) { return null; }
    }

    /// <summary>The Flags folder the planner writes to in a KSP install.</summary>
    public static string FlagsFolder(string installPath) => Path.Combine(installPath, "GameData", "KspFlightPlanner", "Flags");

    /// <summary>
    /// Writes a flag where KSP finds it, as GameData/KspFlightPlanner/Flags/&lt;name&gt;.png (replacing one of that name the
    /// planner wrote before), and returns its path. KSP lists it after its next start.
    /// </summary>
    public static string SendToKsp(string installPath, string name, byte[] png)
    {
        if (!Directory.Exists(Path.Combine(installPath, "GameData")))
            throw new DirectoryNotFoundException($"No GameData folder in {installPath}: check the KSP folder in File › Settings.");
        var safe = string.Concat(name.Trim().Split(Path.GetInvalidFileNameChars())).Trim();
        if (safe.Length == 0) safe = "Flag";
        var folder = FlagsFolder(installPath);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, safe + ".png");
        File.WriteAllBytes(path, png);
        return path;
    }
}
