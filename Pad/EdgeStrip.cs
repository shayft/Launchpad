using System.Runtime.InteropServices;
using Windows.Graphics;

namespace Launchpad.Pad;

/// <summary>
/// The screen's bottom row of pixels while the Launchpad is open, as a small window of its own.
/// Windows counts a window that covers the whole monitor as a full-screen app and turns on Do not
/// disturb while it is in front, so the Launchpad stops one pixel short of the bottom. This strip
/// covers that row with a copy of the row above it, so nothing shows, and takes the pointer, so the
/// taskbar underneath can't be hovered or clicked. It never takes the keyboard. Plain Win32: it
/// costs one tiny window and a 1-pixel-high bitmap. With the wallpaper background its row is drawn
/// from the wallpaper picture; with Glass, which shows the windows behind, it is copied off the screen.
/// </summary>
internal sealed class EdgeStrip
{
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExTopmost = 0x8, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    private const uint WmPaint = 0x000F, WmEraseBkgnd = 0x0014, WmMouseActivate = 0x0021;

    private readonly WndProc _proc;
    private readonly nint _window;
    private nint _memory, _bitmap, _oldBitmap;
    private RectInt32 _rect;
    private byte[] _row = Array.Empty<byte>();

    /// <summary>Shown over the bottom row now.</summary>
    public bool Showing { get; private set; }

    public EdgeStrip(nint owner)
    {
        _proc = OnMessage;
        nint instance = GetModuleHandle(null);
        WindowClass cls = new()
        {
            Size = Marshal.SizeOf<WindowClass>(),
            Proc = Marshal.GetFunctionPointerForDelegate(_proc),
            Instance = instance,
            Cursor = LoadCursor(0, 32512),
            ClassName = "Launchpad.EdgeStrip",
        };
        RegisterClassEx(ref cls);
        _window = CreateWindowEx(WsExTopmost | WsExToolWindow | WsExNoActivate, "Launchpad.EdgeStrip", "", WsPopup, 0, 0, 1, 1, owner, 0, instance, 0);
    }

    /// <summary>Copies the row just above <paramref name="row"/> from the screen and shows it there, above the Launchpad.</summary>
    public void Show(RectInt32 row)
    {
        if (_window == 0) return;
        if (!row.Equals(_rect) || _memory == 0) MakeBitmap(row);
        nint screen = GetDC(0);
        BitBlt(_memory, 0, 0, row.Width, 1, screen, row.X, row.Y - 1, 0x00CC0020);
        ReleaseDC(0, screen);
        Place(row);
    }

    /// <summary>
    /// Shows at <paramref name="row"/> a picture's bottom row (BGRA, <paramref name="width"/> pixels),
    /// stretched to the row's width as the picture is stretched over the window. Reading the screen
    /// instead took 5 to 14 ms on the window thread after every open, and made Windows read the screen
    /// back from the graphics chip (measured 24 Nov 2026).
    /// </summary>
    public void ShowRow(RectInt32 row, byte[] source, int width)
    {
        if (_window == 0 || width <= 0 || source.Length < width * 4) return;
        if (!row.Equals(_rect) || _memory == 0) MakeBitmap(row);
        if (_row.Length != row.Width * 4) _row = new byte[row.Width * 4];
        for (int x = 0; x < row.Width; x++)
        {
            double u = Math.Clamp((x + 0.5) * width / row.Width - 0.5, 0, width - 1);
            int a = (int)u, b = Math.Min(a + 1, width - 1);
            double f = u - a;
            for (int c = 0; c < 3; c++) _row[x * 4 + c] = (byte)(source[a * 4 + c] * (1 - f) + source[b * 4 + c] * f + 0.5);
            _row[x * 4 + 3] = 255;
        }
        BitmapInfoHeader header = new() { Size = 40, Width = row.Width, Height = -1, Planes = 1, BitCount = 32 };
        SetDIBitsToDevice(_memory, 0, 0, (uint)row.Width, 1, 0, 0, 0, 1, _row, ref header, 0);
        Place(row);
    }

    private void Place(RectInt32 row)
    {
        // HWND_TOPMOST, shown, without activating.
        SetWindowPos(_window, -1, row.X, row.Y, row.Width, 1, 0x0010 | 0x0040);
        InvalidateRect(_window, 0, false);
        Showing = true;
    }

    public void Hide()
    {
        if (_window != 0) ShowWindow(_window, 0);
        Showing = false;
    }

    private void MakeBitmap(RectInt32 row)
    {
        nint screen = GetDC(0);
        if (_memory == 0) _memory = CreateCompatibleDC(screen);
        nint bitmap = CreateCompatibleBitmap(screen, row.Width, 1);
        ReleaseDC(0, screen);
        nint previous = SelectObject(_memory, bitmap);
        if (_oldBitmap == 0) _oldBitmap = previous;
        if (_bitmap != 0) DeleteObject(_bitmap);
        _bitmap = bitmap;
        _rect = row;
    }

    private nint OnMessage(nint window, uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WmMouseActivate:
                return 3; // MA_NOACTIVATE: a click here leaves the keyboard with the Launchpad.
            case WmEraseBkgnd:
                return 1;
            case WmPaint:
                nint dc = BeginPaint(window, out PaintStruct paint);
                if (_memory != 0) BitBlt(dc, 0, 0, _rect.Width, 1, _memory, 0, 0, 0x00CC0020);
                EndPaint(window, ref paint);
                return 0;
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    private delegate nint WndProc(nint window, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public int Size;
        public uint Style;
        public nint Proc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string ClassName;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public nint Dc;
        public int Erase;
        public int Left, Top, Right, Bottom;
        public int Restore, IncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Reserved;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WindowClass cls);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(int exStyle, string className, string name, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);

    [DllImport("user32.dll")]
    private static extern nint LoadCursor(nint instance, nint name);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(nint window, nint rect, bool erase);

    [DllImport("user32.dll")]
    private static extern nint BeginPaint(nint window, out PaintStruct paint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(nint window, ref PaintStruct paint);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint dc, int w, int h);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint obj);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(nint dest, int x, int y, int w, int h, nint source, int sx, int sy, uint rop);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ClrUsed, ClrImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern int SetDIBitsToDevice(nint dc, int x, int y, uint w, uint h, int sx, int sy, uint startScan, uint lines, byte[] bits, ref BitmapInfoHeader info, uint usage);
}
