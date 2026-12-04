using Windows.Foundation;

namespace Launchpad.Pad;

/// <summary>Sizes worked out from the screen: where the search field, the grid and the dots go, and how big an icon is.</summary>
internal readonly record struct Metrics(double W, double H, double Scale, int Cols, int Rows, double GridLeft, double GridTop,
    double CellW, double CellH, double Icon, double LabelW, double SearchTop, double DotsTop, TileText Text, double TextScale, double SearchRow)
{
    public int Capacity => Cols * Rows;

    public Point Cell(int slot) => new(GridLeft + slot % Cols * CellW, GridTop + slot / Cols * CellH);

    /// <summary>The screen height (in units) at which icons reach 96, this laptop's: taller screens grow them in step.</summary>
    public const double FullAt = 1029;

    /// <summary>
    /// Every size from the window's size (units), the grid's columns and rows and Windows' text size as WinUI
    /// applies it (1 at 100%). Icons are as large as fit their cell with their name and as much room again,
    /// up to 96 on a screen this laptop's height and in step with the height on a taller one, so a 4K monitor
    /// at 100% has icons of about 200 rather than 96 (2 Dec 2026, Gu: as on macOS). Names, gaps and room
    /// grow with them; a larger text size makes the names' line taller and the icons a little smaller.
    /// </summary>
    public static Metrics For(double w, double h, double scale, int cols, int rows, double textScale = 1)
    {
        textScale = Math.Max(1, textScale);
        double searchRow = Math.Max(36, Math.Round(30 * textScale) + 6);
        double searchTop = Math.Round(Math.Max(24, h * 0.04));
        double gridTop = searchTop + searchRow + Math.Max(24, h * 0.04);
        double dotsTop = h - Math.Max(20, h * 0.035) - 8;
        double gridBottom = dotsTop - Math.Max(16, h * 0.025);
        double gridLeft = Math.Round(w * 0.08);
        double cellW = (w - 2 * gridLeft) / cols, cellH = (gridBottom - gridTop) / rows;
        double most = Math.Max(96, Math.Floor(96 * h / FullAt));
        double Fit(TileText t) => Math.Floor(Math.Min(most, Math.Min(cellH - 2 * t.Line - t.Gap - 2 * t.Pad, cellW * 0.62)));
        // First at the usual sizes, then with names grown as far as the icons did.
        TileText text = TileText.For(1, textScale);
        double grow = Math.Max(1, Fit(text) / 96);
        if (grow > 1) text = TileText.For(grow, textScale);
        double icon = Math.Max(24, Fit(text));
        double label = Math.Min(cellW - 8, Math.Max(icon * 1.7, 112 * grow));
        return new Metrics(w, h, scale, cols, rows, gridLeft, gridTop, cellW, cellH, icon, label, searchTop, dotsTop, text, textScale, searchRow);
    }
}

/// <summary>
/// A tile's name and spacing: the name's size and the height of its line, the gap above it and the room
/// around it. Larger on a screen whose icons grow past 96 units, and the line taller when Windows' text
/// size is larger (2 Dec 2026; the line was a fixed 19, and larger text was cut off).
/// </summary>
internal readonly record struct TileText(double Size, double Line, double Gap, double Pad)
{
    /// <summary>At Windows' usual text size on a screen this laptop's height: a 14-point name on a line of 19, 8 above it, 6 round the tile.</summary>
    public const double LabelSize = 14, LabelHeight = 19, Gap0 = 8, Pad0 = 6;

    public static readonly TileText Usual = new(LabelSize, LabelHeight, Gap0, Pad0);

    /// <summary>Grown by <paramref name="grow"/> (icons larger than 96), the line taller by <paramref name="textScale"/> (Windows' text size, as WinUI applies it).</summary>
    public static TileText For(double grow, double textScale) =>
        new(LabelSize * grow, Math.Ceiling(LabelHeight * grow * textScale), Gap0 * grow, Pad0 * grow);
}
