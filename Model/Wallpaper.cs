using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Launchpad.Model;

/// <summary>
/// The Launchpad's background: the wallpaper as Windows shows it on that monitor, blurred once and
/// kept at a quarter of the screen's resolution, in the tone macOS's Launchpad gives it, and darkened
/// further only where white labels need it. It is rebuilt only when the wallpaper, its position or
/// the screen changes.
/// </summary>
internal static partial class Wallpaper
{
    public sealed record Picture(int Width, int Height, byte[] Pixels, string Signature, double Dim);

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    internal partial interface IDesktopWallpaper
    {
        void SetWallpaper(string? monitorId, string wallpaper);
        string GetWallpaper(string? monitorId);
        string GetMonitorDevicePathAt(uint index);
        uint GetMonitorDevicePathCount();
        Rect GetMonitorRECT(string monitorId);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(int position);
        int GetPosition();
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    private static readonly Guid DesktopWallpaperClass = new("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD");

    /// <summary>
    /// What decides the picture: the file, its date, how it is placed and the screen's size. Cheap to
    /// read on every open. Null when Windows couldn't say, so the picture already shown stays.
    /// </summary>
    public static string? Signature(RectInt32 monitor) => Read(monitor) is { } read ? SignatureOf(read, monitor) : null;

    private static string SignatureOf((string? File, int Position, uint Color) read, RectInt32 monitor)
    {
        long stamp = 0;
        try
        {
            if (read.File != null && File.Exists(read.File)) stamp = File.GetLastWriteTimeUtc(read.File).Ticks;
        }
        catch (IOException)
        {
        }
        return $"{read.File}|{stamp}|{read.Position}|{read.Color}|{monitor.Width}x{monitor.Height}";
    }

    /// <summary>Set as desktop background, as Explorer's command does: on every monitor. Runs on the shell thread.</summary>
    public static void Set(string file)
    {
        IDesktopWallpaper desktop = (IDesktopWallpaper)Com.Create(DesktopWallpaperClass, new Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"));
        try
        {
            desktop.SetWallpaper(null, file);
        }
        finally
        {
            Com.Release(desktop);
        }
    }

    /// <summary>
    /// The wallpaper Windows shows on this monitor, or null when it couldn't be read. Windows also
    /// lists monitors that were connected once and aren't now; asking where one of those sits fails
    /// ("unspecified error"), so such a monitor is passed over.
    /// </summary>
    private static (string? File, int Position, uint Color)? Read(RectInt32 monitor)
    {
        IDesktopWallpaper? desktop = null;
        try
        {
            desktop = (IDesktopWallpaper)Com.Create(DesktopWallpaperClass, new Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"));
            string? id = null;
            uint count = desktop.GetMonitorDevicePathCount();
            for (uint i = 0; i < count && id == null; i++)
            {
                string path = desktop.GetMonitorDevicePathAt(i);
                try
                {
                    Rect r = desktop.GetMonitorRECT(path);
                    if (r.Left == monitor.X && r.Top == monitor.Y) id = path;
                }
                catch (COMException)
                {
                }
            }
            string file = id != null ? desktop.GetWallpaper(id) : desktop.GetWallpaper(null);
            int position = desktop.GetPosition();
            uint color = desktop.GetBackgroundColor();
            return (string.IsNullOrEmpty(file) ? null : file, position, color);
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"wallpaper: {e.Message}");
            return null;
        }
        finally
        {
            Com.Release(desktop);
        }
    }

    /// <summary>
    /// Builds the blurred, darkened picture for a monitor of this many screen pixels. Off the window's
    /// thread. Null when Windows couldn't say what the wallpaper is.
    /// </summary>
    public static async Task<Picture?> BuildAsync(RectInt32 monitor)
    {
        // Windows is asked once: its answer is both the picture and its signature.
        if (Read(monitor) is not { } read) return null;
        string signature = SignatureOf(read, monitor);
        (string? file, int position, uint colorRef) = read;
        int tw = Math.Max(16, monitor.Width / 4), th = Math.Max(16, monitor.Height / 4);
        byte[] pixels = new byte[tw * th * 4];
        // COLORREF is 0x00BBGGRR.
        byte br = (byte)colorRef, bg = (byte)(colorRef >> 8), bb = (byte)(colorRef >> 16);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = bb;
            pixels[i + 1] = bg;
            pixels[i + 2] = br;
            pixels[i + 3] = 255;
        }
        if (file != null && File.Exists(file))
        {
            try
            {
                await Draw(file, position, tw, th, monitor.Width, pixels);
            }
            catch (Exception e)
            {
                PersonalApps.ThisApp.Log($"wallpaper not drawn: {e.Message}");
            }
        }
        Blur(pixels, tw, th, Math.Max(4, tw / 48));
        Tone(pixels);
        double dim = DimFor(pixels);
        double keep = 1 - dim;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = (byte)(pixels[i] * keep);
            pixels[i + 1] = (byte)(pixels[i + 1] * keep);
            pixels[i + 2] = (byte)(pixels[i + 2] * keep);
        }
        return new Picture(tw, th, pixels, signature, dim);
    }

    // Positions from DESKTOP_WALLPAPER_POSITION: center, tile, stretch, fit, fill, span.
    private static async Task Draw(string file, int position, int tw, int th, int screenWidth, byte[] target)
    {
        using IRandomAccessStream stream = await FileRandomAccessStream.OpenAsync(file, Windows.Storage.FileAccessMode.Read);
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
        double iw = decoder.OrientedPixelWidth, ih = decoder.OrientedPixelHeight;
        double scale = position switch
        {
            0 or 1 => tw / (double)screenWidth, // natural size, at a quarter like the screen
            3 => Math.Min(tw / iw, th / ih),
            2 => 0,
            _ => Math.Max(tw / iw, th / ih),
        };
        uint sw = position == 2 ? (uint)tw : (uint)Math.Max(1, Math.Round(iw * scale));
        uint sh = position == 2 ? (uint)th : (uint)Math.Max(1, Math.Round(ih * scale));
        BitmapTransform transform = new() { ScaledWidth = sw, ScaledHeight = sh, InterpolationMode = BitmapInterpolationMode.Fant };
        PixelDataProvider data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        byte[] src = data.DetachPixelData();
        int w = (int)sw, h = (int)sh;
        if (position == 1)
        {
            for (int y = 0; y < th; y++)
            for (int x = 0; x < tw; x++)
                System.Buffer.BlockCopy(src, ((y % h) * w + (x % w)) * 4, target, (y * tw + x) * 4, 4);
            return;
        }
        // Centred: for fill this crops the middle, for fit and centre it leaves the colour round it.
        int ox = (tw - w) / 2, oy = (th - h) / 2;
        for (int y = 0; y < th; y++)
        {
            int sy = y - oy;
            if (sy < 0 || sy >= h) continue;
            int x0 = Math.Max(0, ox), x1 = Math.Min(tw, ox + w);
            if (x1 <= x0) continue;
            System.Buffer.BlockCopy(src, (sy * w + (x0 - ox)) * 4, target, (y * tw + x0) * 4, (x1 - x0) * 4);
        }
    }

    /// <summary>
    /// macOS's tone, measured from macOS 15's Launchpad and desktop pictures (1 Dec 2026): the
    /// brightness comes closer together, 14.4 + 0.54 of itself, while the colour stays. Bright places
    /// get calmer, dark ones a little lighter, and it looks more colourful than one darkened with black.
    /// It fits the measured picture to within 0.7 of 255.
    /// </summary>
    private static void Tone(byte[] px)
    {
        for (int i = 0; i < px.Length; i += 4)
        {
            double b = px[i], g = px[i + 1], r = px[i + 2];
            double y = 0.2126 * r + 0.7152 * g + 0.0722 * b, light = 14.4 + 0.54 * y;
            px[i] = (byte)Math.Clamp(light + 0.985 * (b - y) + 0.5, 0, 255);
            px[i + 1] = (byte)Math.Clamp(light + 0.985 * (g - y) + 0.5, 0, 255);
            px[i + 2] = (byte)Math.Clamp(light + 0.985 * (r - y) + 0.5, 0, 255);
        }
    }

    /// <summary>Three box blurs, which together look like a Gaussian blur (about 62 px on a 2880 px screen; macOS's is 60).</summary>
    private static void Blur(byte[] px, int w, int h, int radius)
    {
        byte[] tmp = new byte[px.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            BoxLine(px, tmp, w, h, radius, horizontal: true);
            BoxLine(tmp, px, w, h, radius, horizontal: false);
        }
    }

    private static void BoxLine(byte[] src, byte[] dst, int w, int h, int r, bool horizontal)
    {
        int lines = horizontal ? h : w, length = horizontal ? w : h;
        int step = horizontal ? 4 : w * 4;
        double norm = 1.0 / (2 * r + 1);
        Parallel.For(0, lines, line =>
        {
            int start = horizontal ? line * w * 4 : line * 4;
            for (int c = 0; c < 3; c++)
            {
                int sum = 0;
                for (int k = -r; k <= r; k++) sum += src[start + Math.Clamp(k, 0, length - 1) * step + c];
                for (int i = 0; i < length; i++)
                {
                    dst[start + i * step + c] = (byte)(sum * norm + 0.5);
                    int add = Math.Min(length - 1, i + r + 1), drop = Math.Max(0, i - r);
                    sum += src[start + add * step + c] - src[start + drop * step + c];
                }
            }
            for (int i = 0; i < length; i++) dst[start + i * step + 3] = 255;
        });
    }

    /// <summary>
    /// The least black, laid over the picture, that keeps white text at 4.5:1 against its brightest 5%.
    /// Usually none after macOS's tone; about 20% on a white wallpaper.
    /// </summary>
    private static double DimFor(byte[] px)
    {
        int n = px.Length / 4;
        float[] lum = new float[n];
        for (int i = 0; i < n; i++) lum[i] = (float)Luminance(px, i);
        // The pixel whose luminance is the 95th percentile.
        float wanted = Nth<float>(lum, Math.Clamp((int)(n * 0.95), 0, n - 1));
        int pick = 0;
        for (int i = 0; i < n; i++)
        {
            if (Math.Abs(Luminance(px, i) - wanted) < 0.002) { pick = i; break; }
        }
        double r = px[pick * 4 + 2] / 255.0, g = px[pick * 4 + 1] / 255.0, b = px[pick * 4] / 255.0;
        double lo = 0, hi = 0.95;
        if (Contrast(Luminance(r, g, b)) >= 4.5) return 0;
        for (int i = 0; i < 20; i++)
        {
            double mid = (lo + hi) / 2;
            double k = 1 - mid;
            if (Contrast(Luminance(r * k, g * k, b * k)) >= 4.5) hi = mid;
            else lo = mid;
        }
        return hi;
    }

    /// <summary>
    /// The value sorting would put at <paramref name="k"/>, found without sorting them all (Hoare's selection: 2 ms
    /// for a picture's 324,000 where sorting took 22). The values are left in another order.
    /// </summary>
    internal static T Nth<T>(Span<T> values, int k) where T : System.Numerics.IComparisonOperators<T, T, bool>
    {
        int lo = 0, hi = values.Length - 1;
        while (lo < hi)
        {
            T pivot = values[(lo + hi) >>> 1];
            int i = lo, j = hi;
            while (i <= j)
            {
                while (values[i] < pivot) i++;
                while (values[j] > pivot) j--;
                if (i > j) break;
                (values[i], values[j]) = (values[j], values[i]);
                i++;
                j--;
            }
            if (k <= j) hi = j;
            else if (k >= i) lo = i;
            else break;
        }
        return values[k];
    }

    private static double Contrast(double background) => 1.05 / (background + 0.05);

    private static double Luminance(double r, double g, double b) => 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);

    /// <summary>The luminance of pixel <paramref name="i"/>, the same as the one above from its channels.</summary>
    private static double Luminance(byte[] px, int i) => 0.2126 * LinearOf[px[i * 4 + 2]] + 0.7152 * LinearOf[px[i * 4 + 1]] + 0.0722 * LinearOf[px[i * 4]];

    /// <summary>Each channel value's linear light, worked out once: for every pixel, Math.Pow took most of a picture's 75 ms.</summary>
    private static readonly double[] LinearOf = Enumerable.Range(0, 256).Select(v => Linear(v / 255.0)).ToArray();

    private static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
}
