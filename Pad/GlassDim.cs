using System.Runtime.InteropServices;

namespace Launchpad.Pad;

/// <summary>
/// How dark the layer over Glass must be for white names to read at 4.5:1, from what the glass shows
/// (4 Dec 2026). The glass used to be darkened the same whatever was behind: by Windows' acrylic to
/// about 56% and by a third black on top, so a white window came out at 38% and a dark one nearly
/// black (Gu: "completely dark"). Now the acrylic blurs, and the black is just what the
/// brightest part needs: none over dark windows, about two thirds over a white one. (The acrylic keeps
/// a little of its own darkening, 13% at white, for the depth of glass.)
///
/// The screen is read once per open, off the window thread, while the Launchpad is still all but
/// see-through: reading the screen takes Windows about 33 ms at any size, too long to wait for.
/// </summary>
internal static class GlassDim
{
    /// <summary>The darkest the layer goes, and its strength until the first reading.</summary>
    public const double Most = 0.85, First = 0.33;

    /// <summary>
    /// How much of the screen's values the Acrylic keeps (measured: white 255 became 221, red 220 202,
    /// blue 220 199). The screen is read before the blur has faded in, so this is allowed for: read
    /// without it, a white window came out at 102 instead of 119, darker than names need.
    /// </summary>
    public const double AcrylicKeeps = 0.87;

    /// <summary>Samples across the area, few enough to count in well under a millisecond.</summary>
    private const int Across = 96, Down = 60;

    /// <summary>The layer's strength for the area of the screen given (pixels), or null when the screen couldn't be read.</summary>
    public static double? Read(int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0) return null;
        nint screen = GetDC(0);
        if (screen == 0) return null;
        nint memory = CreateCompatibleDC(screen);
        nint bitmap = CreateCompatibleBitmap(screen, Across, Down);
        nint old = SelectObject(memory, bitmap);
        try
        {
            // Single pixels, not averages: averaging made Windows take 41 ms instead of 33.
            SetStretchBltMode(memory, 3);
            if (!StretchBlt(memory, 0, 0, Across, Down, screen, x, y, width, height, 0x00CC0020)) return null;
            SelectObject(memory, old);
            old = 0;
            Launchpad.Model.Native.BitmapInfoHeader header = new() { biSize = Marshal.SizeOf<Launchpad.Model.Native.BitmapInfoHeader>(), biWidth = Across, biHeight = -Down, biPlanes = 1, biBitCount = 32 };
            byte[] pixels = new byte[Across * Down * 4];
            if (Launchpad.Model.Native.GetDIBits(memory, bitmap, 0, Down, pixels, ref header, 0) == 0) return null;
            return For(pixels, AcrylicKeeps);
        }
        finally
        {
            if (old != 0) SelectObject(memory, old);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    /// <summary>
    /// From pixels in Windows' order (blue, green, red, then a byte unused): the black's strength that
    /// keeps white at 4.5:1 against the brightest 5% of them, as with the wallpaper (Wallpaper.DimFor).
    /// The black is laid over in the screen's own values, so it scales them, not their light.
    /// </summary>
    public static double For(ReadOnlySpan<byte> bgra, double keeps = 1)
    {
        int count = bgra.Length / 4;
        if (count == 0) return First;
        // Each value's light worked out once, not with Math.Pow for every pixel.
        Span<double> linear = stackalloc double[256];
        for (int v = 0; v < 256; v++) linear[v] = Linear(v * keeps);
        double[] light = new double[count];
        for (int i = 0; i < count; i++)
            light[i] = 0.2126 * linear[bgra[i * 4 + 2]] + 0.7152 * linear[bgra[i * 4 + 1]] + 0.0722 * linear[bgra[i * 4]];
        double bright = Launchpad.Model.Wallpaper.Nth<double>(light, Math.Min(count - 1, (int)(count * 0.95)));
        // White on it at 4.5:1: 1.05 / (L + 0.05) >= 4.5.
        const double most = 1.05 / 4.5 - 0.05;
        if (bright <= most) return 0;
        // Scaling the screen's values by k scales their light by about k^2.2.
        double keep = Math.Pow(most / bright, 1 / 2.2);
        return Math.Clamp(1 - keep, 0, Most);
    }

    private static double Linear(double value)
    {
        double c = value / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint thing);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(nint dc, int mode);

    [DllImport("gdi32.dll")]
    private static extern bool StretchBlt(nint dest, int x, int y, int width, int height, nint source, int sx, int sy, int sw, int sh, uint rop);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint thing);
}
