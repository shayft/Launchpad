using System.Runtime.InteropServices;
using Windows.Graphics;

namespace Launchpad.Pad;

/// <summary>
/// A plain black window of Launchpad's own, the Launchpad's size, directly behind it while it is open
/// and faded in. The Launchpad's window is see-through to Windows, so that it can fade in over the
/// desktop; left like that, Windows' compositor draws every window behind it again on every frame
/// the Launchpad changes, and every frame one of them changes, though none of them show once the
/// wallpaper picture covers them (a review's finding, 27 Nov 2026). With something solid behind, the
/// compositor leaves them out.
///
/// It is made when the fade-in has finished and destroyed once the Launchpad has closed, so it holds
/// nothing while the Launchpad is closed; it has no timer and draws once. It is hidden before the
/// fade-out starts, as the desktop has to show through then. Not used with Glass, which shows the
/// windows behind. It never takes the keyboard, has no taskbar button, and is one pixel short of the
/// monitor like the Launchpad, so Windows doesn't count it as a full-screen app.
///
/// It must never be what is seen: it is hidden whenever the Launchpad's window is minimised, hidden
/// or the displays change (see <c>PadWindow.OnWindowMessage</c>), and at the first mouse message of its
/// own, which it can only get when the Launchpad isn't in front of it.
/// </summary>
internal sealed class Backing
{
    private const int WsPopup = unchecked((int)0x80000000), WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    private const uint WmMouseActivate = 0x0021, WmSetCursor = 0x0020, WmMouseFirst = 0x0200, WmMouseLast = 0x020E;
    /// <summary>Windows holds on to these for the life of the app.</summary>
    private static WndProc? _proc;
    private static Backing? _shown;
    private nint _window;

    /// <summary>Shows it at <paramref name="area"/>, just behind the window <paramref name="front"/>, without taking the keyboard.</summary>
    public void Show(RectInt32 area, nint front)
    {
        if (_window == 0)
        {
            nint instance = GetModuleHandle(null);
            if (_proc == null)
            {
                _proc = OnMessage;
                WindowClass cls = new()
                {
                    Size = Marshal.SizeOf<WindowClass>(),
                    Proc = Marshal.GetFunctionPointerForDelegate(_proc),
                    Instance = instance,
                    Background = GetStockObject(4), // black
                    ClassName = "Launchpad.Backing",
                };
                RegisterClassEx(ref cls);
            }
            _window = CreateWindowEx(WsExToolWindow | WsExNoActivate, "Launchpad.Backing", "", WsPopup, 0, 0, 1, 1, 0, 0, instance, 0);
            if (_window == 0) return;
            // Windows' own show and hide animations would fade it.
            int noTransitions = 1;
            DwmSetWindowAttribute(_window, 3, ref noTransitions, sizeof(int));
        }
        _shown = this;
        // Shown, without activating.
        SetWindowPos(_window, front, area.X, area.Y, area.Width, area.Height, 0x0010 | 0x0040);
    }

    /// <summary>The Launchpad starts to fade out, or isn't in front of it any more: what is behind shows through again.</summary>
    public void Hide()
    {
        if (_window != 0) ShowWindow(_window, 0);
    }

    /// <summary>The Launchpad has closed: the window goes, and with it what Windows kept for it.</summary>
    public void Release()
    {
        if (_window == 0) return;
        DestroyWindow(_window);
        _window = 0;
    }

    private static nint OnMessage(nint window, uint message, nint wParam, nint lParam)
    {
        // Under the pointer: nothing of the Launchpad is in front here, so it must not be seen.
        if (message is WmSetCursor or (>= WmMouseFirst and <= WmMouseLast)) _shown?.Hide();
        return message == WmMouseActivate ? 3 : DefWindowProc(window, message, wParam, lParam);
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WindowClass cls);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(int exStyle, string className, string name, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);

    [DllImport("gdi32.dll")]
    private static extern nint GetStockObject(int kind);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
