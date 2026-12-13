using Launchpad.Model;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Numerics;
using System.Runtime.CompilerServices;
using Windows.Foundation;
using Windows.UI;

namespace Launchpad.Pad;

/// <summary>Draws an item's icon: on its plate, plain, or a folder's frosted plate of four.</summary>
internal static class Plates
{
    private static readonly Dictionary<string, BitmapImage> Pictures = new();

    /// <summary>The pictures asked for while an icon is being made, folders' small icons included (see <see cref="Make"/>).</summary>
    private static readonly List<string> Making = new();

    public static Color Rgb(uint rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static Color White(double alpha) => Color.FromArgb((byte)(alpha * 255), 255, 255, 255);

    /// <summary>The trimmed PNG, decoded at the size it is shown and shared by every place that shows it.</summary>
    private static BitmapImage Picture(string file, int pixels)
    {
        // Rounded up to steps of 16 px, so a small change in size doesn't decode the file again.
        int step = Math.Max(16, (pixels + 15) / 16 * 16);
        string key = file + "|" + step;
        Making.Add(key);
        if (!Pictures.TryGetValue(key, out BitmapImage? image))
        {
            image = new BitmapImage { DecodePixelWidth = step, DecodePixelType = DecodePixelType.Physical, UriSource = new Uri(file) };
            Pictures[key] = image;
        }
        return image;
    }

    public static void Forget() => Pictures.Clear();

    /// <summary>
    /// Lets go of every decoded picture that no icon in <paramref name="used"/> shows (see <see cref="Make"/>): those
    /// of items hidden, removed or drawn anew, and each size the icon editor's Size slider passed through, were kept
    /// until Launchpad ended (7 Dec 2026). A picture still on screen stays with its icon even if let go here; only a
    /// new icon would then decode it again, and every icon kept anywhere is in <paramref name="used"/>.
    /// </summary>
    public static int Keep(IEnumerable<string> used)
    {
        HashSet<string> keep = new(used);
        int gone = 0;
        foreach (string key in Pictures.Keys)
            if (!keep.Contains(key) && Pictures.Remove(key)) gone++;
        return gone;
    }

    /// <summary>The pictures the icon made last by <see cref="Make"/> on this thread shows, for whoever keeps it (see <see cref="Keep"/>).</summary>
    public static string[] LastKeys { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// An icon <paramref name="size"/> units square. <paramref name="scale"/> is screen pixels per unit.
    /// <paramref name="decodeAs"/> decodes the picture as if it were that size, so a smaller copy
    /// (a search result) shares the grid's decoded picture instead of keeping one of its own.
    /// The pictures it shows are in <see cref="LastKeys"/> afterwards.
    /// </summary>
    public static FrameworkElement Make(Board board, Item item, double size, bool plain, double scale, double? decodeAs = null)
    {
        Making.Clear();
        try
        {
            return MakeOne(board, item, size, plain, scale, decodeAs);
        }
        finally
        {
            LastKeys = Making.ToArray();
        }
    }

    /// <summary>What a folder's icon shows (see <see cref="Folder"/>), so its tile knows to draw again; "" for anything else.</summary>
    public static string FolderKey(Board board, Item item)
    {
        if (item.Kind != ItemKind.Folder) return "";
        // Written straight into one pooled buffer: only the key itself is made.
        DefaultInterpolatedStringHandler key = new(0, 0);
        int n = 0;
        foreach (string id in board.Folder(item.Id)?.Items ?? [])
        {
            if (n == InFolderIcon) break;
            if (board.Get(id) is not { } child) continue;
            key.AppendFormatted(id);
            key.AppendFormatted(child.Icon?.File);
            key.AppendFormatted(board.LookKey(id));
            key.AppendFormatted(board.HasOwnPicture(id));
            key.AppendLiteral(",");
            n++;
        }
        return key.ToStringAndClear();
    }

    private static FrameworkElement MakeOne(Board board, Item item, double size, bool plain, double scale, double? decodeAs)
    {
        if (item.Kind == ItemKind.Folder) return Folder(board, item, size, plain, scale, decodeAs);
        double d = decodeAs ?? size;
        double radius = size * 0.225;
        // One of the finished icons from the icon review: it is a whole tile, so it takes the plate's place.
        // Changing the app in the icon editor (a picture of its own, or any adjustment) shows that instead.
        if (!plain && item.Kind == ItemKind.App && board.Look(item.Id) == null && !board.HasOwnPicture(item.Id)
            && AppIcons.File(item.Id) is { } finished)
        {
            return new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(radius),
                Background = new ImageBrush { ImageSource = Picture(finished, (int)(d * scale)), Stretch = Stretch.UniformToFill },
            };
        }
        IconInfo? icon = item.Icon;
        if (icon == null)
        {
            // Not built yet, or nothing to show: an empty frosted plate keeps the grid even.
            Border empty = new() { Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = PadBrushes.Empty };
            if (item.Kind == ItemKind.Url)
                empty.Child = new FontIcon { Glyph = "", FontSize = size * 0.42, Foreground = PadBrushes.Text };
            return empty;
        }
        int largest = Math.Max(icon.Width, icon.Height);
        if (board.Look(item.Id) is { } look) return Adjusted(icon, look, size, plain, scale, d);
        // A folder from the PC shows Windows' own folder icon, as Explorer does, with no plate (Gu, 10 Dec 2026).
        if (plain || item.Kind == ItemKind.Dir)
        {
            // No plate: margins are already trimmed, so every icon is evened to the same size, never more than twice its source.
            double box = Math.Min(size * 0.92, 2.0 * largest / scale);
            Image image = new() { Source = Picture(icon.File, (int)(Math.Min(d * 0.92, 2.0 * largest / scale) * scale)), Width = box, Height = box, Stretch = Stretch.Uniform };
            return new Grid { Width = size, Height = size, Children = { image } };
        }
        Border plate = new() { Width = size, Height = size, CornerRadius = new CornerRadius(radius) };
        bool fills = icon.Kind == IconKind.Square && size * scale <= 2.0 * largest + 1;
        if (fills)
        {
            plate.Background = new ImageBrush { ImageSource = Picture(icon.File, (int)(Math.Min(d, (2.0 * largest + 1) / scale) * scale)), Stretch = Stretch.UniformToFill };
            return plate;
        }
        plate.Background = new SolidColorBrush(Rgb(icon.Plate));
        double inner = Math.Min(size * 0.70, 2.0 * largest / scale);
        plate.Child = new Image
        {
            Source = Picture(icon.File, (int)(Math.Min(d * 0.70, 2.0 * largest / scale) * scale)),
            Width = inner,
            Height = inner,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        return plate;
    }

    /// <summary>
    /// An icon with the icon editor's adjustments. The picture is the plate's own image brush, scaled
    /// and moved inside it, so wherever it is moved it stays inside the plate's rounded square; the
    /// plate's colour or gradient sits behind. With every adjustment at its usual value it looks
    /// exactly like the plain or plated icon drawn by <see cref="Make"/>.
    /// </summary>
    private static FrameworkElement Adjusted(IconInfo icon, IconLook look, double size, bool plain, double scale, double decodeAs)
    {
        int largest = Math.Max(icon.Width, icon.Height);
        double radius = plain ? 0 : size * 0.225;
        // Share of the plate the picture takes before the user's own scale: square pictures fill the
        // plate, others sit at 70% (92% with no plate), and none is shown more than twice its size.
        bool fills = !plain && icon.Kind == IconKind.Square && size * scale <= 2.0 * largest + 1;
        double usual = fills ? 1 : Math.Min(plain ? 0.92 : 0.70, 2.0 * largest / (size * scale));
        double share = usual * look.Scale;
        int pixels = (int)Math.Min(decodeAs * scale * share, 2.0 * largest * Math.Max(1, look.Scale));
        ImageBrush picture = new()
        {
            ImageSource = Picture(icon.File, Math.Max(16, pixels)),
            Stretch = fills ? Stretch.UniformToFill : Stretch.Uniform,
            RelativeTransform = new CompositeTransform { CenterX = 0.5, CenterY = 0.5, ScaleX = share, ScaleY = share, TranslateX = look.X, TranslateY = look.Y },
        };
        Border drawn = new() { Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = picture };
        if (plain) return drawn;
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = PlateBrush(icon, look), Child = drawn };
    }

    /// <summary>The plate's colour, or its gradient, for an icon with adjustments.</summary>
    public static Brush PlateBrush(IconInfo icon, IconLook look)
    {
        Color from = Rgb(look.Plate ?? icon.Plate);
        if (look.Plate2 is not { } second) return new SolidColorBrush(from);
        // As in CSS: 0° runs bottom to top, 90° left to right.
        double a = look.Angle * Math.PI / 180, dx = Math.Sin(a) / 2, dy = -Math.Cos(a) / 2;
        return new LinearGradientBrush
        {
            StartPoint = new Point(0.5 - dx, 0.5 - dy),
            EndPoint = new Point(0.5 + dx, 0.5 + dy),
            GradientStops = { new GradientStop { Color = from, Offset = 0 }, new GradientStop { Color = Rgb(second), Offset = 1 } },
        };
    }

    /// <summary>How many of its items a folder's icon shows.</summary>
    public const int InFolderIcon = 9;

    /// <summary>
    /// A frosted plate showing the folder's first nine items, three to a row, as macOS draws it: each
    /// 16.2% of the plate, 26.5% apart, on white at half strength (measured, 1 Dec 2026).
    /// </summary>
    private static FrameworkElement Folder(Board board, Item item, double size, bool plain, double scale, double? decodeAs)
    {
        double mini = size * 0.162, pitch = size * 0.265, first = (size - 2 * pitch - mini) / 2;
        double? miniDecode = decodeAs is { } full ? full * 0.162 : null;
        Canvas items = new();
        int n = 0;
        foreach (string id in board.Folder(item.Id)?.Items ?? new())
        {
            if (n == InFolderIcon) break;
            if (board.Get(id) is not { } child) continue;
            FrameworkElement small = MakeOne(board, child, mini, plain, scale, miniDecode);
            Canvas.SetLeft(small, first + n % 3 * pitch);
            Canvas.SetTop(small, first + n / 3 * pitch);
            items.Children.Add(small);
            n++;
        }
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size * 0.225),
            Background = PadBrushes.Frost,
            Child = items,
        };
    }
}

/// <summary>
/// One item on the grid: its icon with its name in white under it, on one line. Only the icon and
/// label take clicks; the space around them belongs to the background, where a click closes.
/// </summary>
internal sealed partial class Tile : Grid
{
    /// <summary>The sizes at Windows' usual text size on a screen like this laptop's; <see cref="TileText"/> scales them.</summary>
    public const double LabelSize = TileText.LabelSize, LabelHeight = TileText.LabelHeight, Gap = TileText.Gap0, Pad = TileText.Pad0;

    /// <summary>The text and spacing this tile was last built with.</summary>
    public TileText Text { get; private set; } = TileText.Usual;

    public string Id { get; }
    public Grid Block { get; } = new() { Background = PadBrushes.Clear, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    public Grid PlateHost { get; } = new() { HorizontalAlignment = HorizontalAlignment.Center };
    public TextBlock Label { get; } = new()
    {
        FontSize = LabelSize,
        Foreground = PadBrushes.Text,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    // Made the first time they are needed: most tiles never need them, and on 140 tiles these
    // held about 6 MB (measured 1 Dec 2026).
    /// <summary>The chosen tile's highlight.</summary>
    private Border? _highlight;
    /// <summary>
    /// White at 10% under the pointer, over exactly the area that takes the click. Drawn by the
    /// compositor in an empty part of the tile: as an element made on the first hover, it made WinUI
    /// lay the tile out again, and a page sliding under the pointer lost a frame now and then.
    /// </summary>
    private SpriteVisual? _hover;
    private readonly Grid _under = new() { IsHitTestVisible = false };
    private bool _hovered;
    /// <summary>The frosted plate behind an icon that another is about to make a folder with.</summary>
    private Border? _target;
    /// <summary>Black over the icon while it is pressed, dragged or opened.</summary>
    private SpriteVisual? _dark;
    private bool _pressed, _plain;
    private double _scale = 1;
    /// <summary>The name of the folder a search result is in.</summary>
    private TextBlock? _sub;
    private readonly StackPanel _stack = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private double _icon;

    /// <summary>
    /// Everything <see cref="Build"/> and the icon it draws read: a tile is drawn again only when this changes. Every
    /// change of the layout asks each tile, so it is plain values, compared without making text (14 Dec 2026).
    /// </summary>
    private readonly record struct Drawn(double CellW, double CellH, double Icon, double LabelW, bool Plain, double Scale, string? FolderName,
        double? DecodeAs, TileText Text, bool Dark, string Name, string? File, string Look, bool Own, bool Missing, bool New, string Folder);

    private Drawn? _drawn;

    /// <summary>The page the grid put the tile on and its place there, kept here so a layout that moves nothing needn't ask WinUI where each tile is.</summary>
    public Canvas? Page;
    public Point At;

    public Tile(string id)
    {
        Id = id;
        _stack.Children.Add(PlateHost);
        _stack.Children.Add(Label);
        Block.Children.Add(_under);
        Block.Children.Add(_stack);
        Children.Add(Block);
        ElementCompositionPreview.SetIsTranslationEnabled(this, true);
        Block.PointerEntered += (_, _) => Hovered = true;
        Block.PointerExited += (_, _) => Hovered = false;
        Block.PointerCanceled += (_, _) => Hovered = false;
    }

    /// <summary>Shows or hides the hover highlight, fading over 120 ms.</summary>
    public bool Hovered
    {
        get => _hovered;
        set
        {
            if (value == _hovered) return;
            _hovered = value;
            if (_hover == null)
            {
                if (!value) return;
                Compositor c = ElementCompositionPreview.GetElementVisual(_under).Compositor;
                _hover = c.CreateSpriteVisual();
                _hover.Brush = c.CreateColorBrush(PadColors.Hover);
                _hover.Opacity = 0;
                SizeHover();
                ElementCompositionPreview.SetElementChildVisual(_under, _hover);
            }
            Motion2.Fade(_hover, value ? 1 : 0, 120);
        }
    }

    /// <summary>The block's size, with corners of 10.</summary>
    private void SizeHover()
    {
        if (_hover == null) return;
        float width = (float)Block.Width, height = (float)Block.Height;
        _hover.Size = new Vector2(width, height);
        Vector2 corner = new(10, 10);
        _hover.Clip = _hover.Compositor.CreateRectangleClip(0, 0, width, height, corner, corner, corner, corner);
    }

    /// <summary>Clears the highlight at once, for a Launchpad that was hidden with the pointer over a tile.</summary>
    public void ResetHover()
    {
        if (!_hovered) return;
        _hovered = false;
        if (_hover != null) Motion2.Fade(_hover, 0, 0);
    }

    /// <summary>The icon is gone while the folder it stands for is open: the panel grew out of it. It comes back as the panel lands in it.</summary>
    public void ShowPlate(bool on, int ms = 0, int delay = 0) => Motion2.Fade(PlateHost, on ? 1 : 0, ms, delay: delay, even: true);

    /// <summary>The name fades out while this tile and another are about to become a folder, so the two names don't overlap.</summary>
    public void ShowLabel(bool on)
    {
        Motion2.Fade(Label, on ? 1 : 0, 120, exit: !on);
        if (_sub != null) Motion2.Fade(_sub, on ? 1 : 0, 120, exit: !on);
    }

    /// <summary>Lays the tile out for a cell of this size and draws its icon, unless nothing it shows has changed since the last time.</summary>
    public void Build(Board board, Item item, double cellWidth, double cellHeight, double icon, double labelWidth, bool plain, double scale, string? folderName = null, double? decodeAs = null, TileText? text = null)
    {
        TileText t = text ?? TileText.Usual;
        Drawn drawn = new(cellWidth, cellHeight, icon, labelWidth, plain, scale, folderName, decodeAs, t, AppIcons.Dark, item.Name, item.Icon?.File,
            board.LookKey(item.Id), board.HasOwnPicture(item.Id), item.Missing, board.IsNew(item.Id), Plates.FolderKey(board, item));
        if (drawn == _drawn) return;
        _drawn = drawn;
        Text = t;
        Width = cellWidth;
        Height = cellHeight;
        _icon = icon;
        // A folder has a plate in the plain style too.
        _plain = plain && item.Kind != ItemKind.Folder;
        _scale = scale;
        PlateHost.Children.Clear();
        PlateHost.Width = icon;
        PlateHost.Height = icon;
        // The plate for a folder about to be made stays, behind the icon.
        if (_target != null)
        {
            SizeTarget();
            PlateHost.Children.Add(_target);
        }
        PlateHost.Children.Add(Plates.Make(board, item, icon, plain, scale, decodeAs));
        PictureKeys = Plates.LastKeys;
        SizeDark();
        ShowName(item.Name, board.IsNew(item.Id));
        Label.Width = labelWidth;
        Label.FontSize = t.Size;
        Label.Margin = new Thickness(0, t.Gap, 0, 0);
        if (folderName != null && _sub == null)
        {
            _sub = new TextBlock { Foreground = PadBrushes.Muted, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center };
            _stack.Children.Add(_sub);
        }
        if (_sub != null)
        {
            _sub.FontSize = 12 * t.Size / LabelSize;
            _sub.Text = folderName ?? "";
            _sub.Width = labelWidth;
            _sub.Visibility = folderName == null ? Visibility.Collapsed : Visibility.Visible;
        }
        _stack.Padding = new Thickness(t.Pad);
        double textHeight = folderName == null ? t.Line : t.Line + 16 * t.Line / LabelHeight;
        Block.Width = labelWidth + 2 * t.Pad;
        Block.Height = icon + t.Gap + textHeight + 2 * t.Pad;
        SizeHover();
        // Placed as a tile without a folder's name would be, so every icon in a row is on one line;
        // the folder's name below takes room downwards (centred, a result inside a folder sat 8 px higher).
        Block.VerticalAlignment = VerticalAlignment.Top;
        Block.Margin = new Thickness(0, Math.Max(0, (cellHeight - (icon + t.Gap + t.Line + 2 * t.Pad)) / 2), 0, 0);
        Opacity = item.Missing ? 0.4 : 1;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Block, item.Name);
    }

    /// <summary>The next <see cref="Build"/> draws the tile again, though nothing it reads has changed: its icon was built anew in the same file.</summary>
    public void DrawAgain() => _drawn = null;

    /// <summary>The name, after a blue dot while the app is new, as on macOS; centred and cut short together.</summary>
    private void ShowName(string name, bool isNew)
    {
        if (!isNew)
        {
            Label.Text = name;
            return;
        }
        Label.Inlines.Clear();
        Label.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "\u25CF ", Foreground = PadBrushes.NewDot });
        Label.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = name });
    }

    public void RefreshIcon(Board board, Item item, bool plain, double scale)
    {
        if (PlateHost.Children.Count == 0) return;
        PlateHost.Children[^1] = Plates.Make(board, item, _icon, plain, scale);
        PictureKeys = Plates.LastKeys;
    }

    /// <summary>The decoded pictures this tile's icon shows (see <see cref="Plates.Keep"/>).</summary>
    public string[] PictureKeys { get; private set; } = Array.Empty<string>();

    public bool Selected
    {
        set
        {
            if (_highlight == null)
            {
                if (!value) return;
                _highlight = new Border { CornerRadius = new CornerRadius(10) };
                // Over the hover highlight, under the icon and the name.
                Block.Children.Insert(1, _highlight);
            }
            _highlight.Background = value ? PadBrushes.Selected : null;
        }
    }

    /// <summary>Another item held over this one for 0.4 s: a frosted plate 22% larger grows behind its icon, and the name fades out, as on macOS.</summary>
    public void SetTarget(bool on)
    {
        if (on && _target == null)
        {
            _target = new Border { Background = PadBrushes.Frost, IsHitTestVisible = false };
            SizeTarget();
            PlateHost.Children.Insert(0, _target);
            ElementCompositionPreview.GetElementVisual(_target).Opacity = 0;
            _target.UpdateLayout();
        }
        if (_target != null)
        {
            if (on && Motion2.Shown(_target) == 0) Motion2.Scale(_target, 0.82f, 0);
            Motion2.Scale(_target, on ? 1f : 0.82f, 200);
            Motion2.Fade(_target, on ? 1 : 0, on ? 120 : 200);
        }
        ShowLabel(!on);
    }

    private void SizeTarget()
    {
        _target!.CornerRadius = new CornerRadius(_icon * 1.22 * 0.225);
        _target.Margin = new Thickness(-_icon * 0.11);
    }

    /// <summary>
    /// Darkens the icon, at once, while it is pressed, dragged or opened; letting go fades it back. A
    /// compositor visual over the plate, made when first needed, like the hover highlight. An icon of
    /// the plain style has no plate to darken, so it fades to 60%.
    /// </summary>
    public bool Pressed
    {
        set
        {
            if (value == _pressed) return;
            _pressed = value;
            int ms = value ? 0 : 150;
            if (_plain)
            {
                Motion2.Fade(PlateHost, value ? 0.6f : 1, ms);
                return;
            }
            if (_dark == null)
            {
                if (!value) return;
                Compositor c = ElementCompositionPreview.GetElementVisual(PlateHost).Compositor;
                _dark = c.CreateSpriteVisual();
                _dark.Brush = c.CreateColorBrush(Color.FromArgb(102, 0, 0, 0));
                _dark.Opacity = 0;
                SizeDark();
                ElementCompositionPreview.SetElementChildVisual(PlateHost, _dark);
            }
            Motion2.Fade(_dark, value ? 1 : 0, ms);
        }
    }

    private void SizeDark()
    {
        if (_dark == null) return;
        // The plate is laid out in whole screen pixels, so the dark over it is as well.
        float size = (float)(Math.Round(_icon * _scale, MidpointRounding.AwayFromZero) / _scale), r = size * 0.225f;
        _dark.Size = new Vector2(size, size);
        Vector2 corner = new(r, r);
        _dark.Clip = _dark.Compositor.CreateRectangleClip(0, 0, size, size, corner, corner, corner, corner);
    }
}
