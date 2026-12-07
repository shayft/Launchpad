using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;

namespace PersonalApps;

/// <summary>
/// Floating windows: the tray panel, bubble, launcher and mini window. Each is a small window of its
/// own with no title bar. Windows draws its rounded corners and shadow. It stays on top and never
/// shows in the taskbar or Alt+Tab.
///
/// The ones that close by themselves (panel, bubble, launcher, menus) are frosted glass. A mini
/// window stays open, so it is solid: glass is redrawn whenever what is behind it changes, and
/// over a game or a video that would cost battery for hours.
/// </summary>
public static class Floating
{
    /// <summary>The space kept between a floating window and the screen's edge or the pointer, in the design's units.</summary>
    public const double Gap = 12;

    private static Window? _menuHost;
    private static Grid? _menuRoot;

    /// <summary>
    /// Call once, in the window's constructor. <paramref name="root"/> is the top element of its content;
    /// leave it without a background when <paramref name="glass"/> is true.
    /// </summary>
    public static void Setup(Window window, FrameworkElement root, bool glass, bool closeOnClickAway)
    {
        AppWindow app = window.AppWindow;
        app.IsShownInSwitchers = false;
        if (app.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
            // A thin border and no title bar: Windows still gives it rounded corners and a shadow.
            presenter.SetBorderAndTitleBar(true, false);
        }
        NoTaskbarButton(Handle(window));
        int round = 2;
        DwmSetWindowAttribute(Handle(window), 33, ref round, sizeof(int));
        // Windows turns the glass solid by itself when transparency effects are off or battery saver is on.
        if (glass) window.SystemBackdrop = new DesktopAcrylicBackdrop();

        root.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            app.Hide();
        };
        if (closeOnClickAway)
        {
            window.Activated += (_, e) =>
            {
                if (e.WindowActivationState == WindowActivationState.Deactivated) app.Hide();
            };
        }
    }

    public static nint Handle(Window window) => WinRT.Interop.WindowNative.GetWindowHandle(window);

    /// <summary>
    /// Makes it a tool window, which the taskbar never gives a button. IsShownInSwitchers alone takes the
    /// button away once, through the taskbar: a taskbar that Explorer starts again (after a crash) gives every
    /// shown window without this style a button, cloaked ones too. A window kept shown and cloaked between uses
    /// then showed as the app's running window with nothing on screen, and a click on its pinned icon switched
    /// to that instead of starting the app (Launchpad's search bar, Gu, 7 Dec 2026).
    /// </summary>
    private static void NoTaskbarButton(nint handle)
    {
        nint ex = GetWindowLongPtr(handle, -20);
        if ((ex & 0x80) != 0) return;
        SetWindowLongPtr(handle, -20, ex | 0x80);
        // Frame changed, without moving, sizing, reordering or activating.
        SetWindowPos(handle, 0, 0, 0, 0, 0, 0x0020 | 0x0001 | 0x0002 | 0x0004 | 0x0010);
    }

    /// <summary>How many screen pixels one design unit is, on the screen the window is on.</summary>
    public static double Scale(Window window) => GetDpiForWindow(Handle(window)) / 96.0;

    public static PointInt32 Pointer()
    {
        GetCursorPos(out PointInt32 point);
        return point;
    }

    /// <summary>Sizes the window to its content at a set width, between a least and a most height. All in design units.</summary>
    public static void Fit(Window window, FrameworkElement root, double width, double minHeight, double maxHeight)
    {
        Size available = new(width, double.PositiveInfinity);
        try
        {
            root.Measure(available);
        }
        catch (COMException)
        {
            // A Slider throws the first time it is measured in a window that has never been shown.
            // The second time works.
            root.Measure(available);
        }
        Resize(window, width, Math.Clamp(root.DesiredSize.Height, minHeight, maxHeight));
    }

    /// <summary>
    /// Gives the window's inside an exact size, in design units. Use it when the size is known without
    /// measuring: a list in a window that hasn't been shown yet measures its rows too short.
    /// </summary>
    public static void Resize(Window window, double width, double height)
    {
        double scale = Scale(window);
        int w = (int)Math.Round(width * scale), h = (int)Math.Round(height * scale);
        AppWindow app = window.AppWindow;
        app.ResizeClient(new SizeInt32(w, h));
        // With the title bar taken away, ResizeClient still leaves room for one. Ask Windows how big the
        // inside really is and take off the difference.
        GetClientRect(Handle(window), out RectInt32 inside);
        if (inside.Width != w || inside.Height != h)
            app.Resize(new SizeInt32(app.Size.Width - (inside.Width - w), app.Size.Height - (inside.Height - h)));
    }

    /// <summary>Below and to the right of the pointer, or above it when there's no room below. For a bubble.</summary>
    public static void PlaceByPointer(Window window, PointInt32 pointer)
    {
        int gap = (int)Math.Round(Gap * Scale(window));
        RectInt32 area = DisplayArea.GetFromPoint(pointer, DisplayAreaFallback.Nearest).WorkArea;
        SizeInt32 size = window.AppWindow.Size;
        int x = Math.Clamp(pointer.X + gap, area.X + gap, Math.Max(area.X + gap, area.X + area.Width - size.Width - gap));
        int y = pointer.Y + gap;
        if (y + size.Height > area.Y + area.Height - gap) y = Math.Max(area.Y + gap, pointer.Y - gap - size.Height);
        window.AppWindow.Move(new PointInt32(x, y));
    }

    /// <summary>The bottom right corner of the screen, just above the taskbar. For a tray panel.</summary>
    public static void PlaceAboveTray(Window window, PointInt32 pointer)
    {
        int gap = (int)Math.Round(Gap * Scale(window));
        RectInt32 area = DisplayArea.GetFromPoint(pointer, DisplayAreaFallback.Nearest).WorkArea;
        SizeInt32 size = window.AppWindow.Size;
        window.AppWindow.Move(new PointInt32(area.X + area.Width - size.Width - gap, area.Y + area.Height - size.Height - gap));
    }

    /// <summary>Centered left to right, a fifth of the way down the screen. For a launcher.</summary>
    public static void PlaceUpperMiddle(Window window, PointInt32 pointer)
    {
        RectInt32 area = DisplayArea.GetFromPoint(pointer, DisplayAreaFallback.Nearest).WorkArea;
        SizeInt32 size = window.AppWindow.Size;
        window.AppWindow.Move(new PointInt32(area.X + (area.Width - size.Width) / 2, area.Y + area.Height / 5));
    }

    /// <summary>The top right corner of the screen. Where a mini window first appears.</summary>
    public static void PlaceTopRight(Window window, PointInt32 pointer)
    {
        int gap = (int)Math.Round(Gap * Scale(window));
        RectInt32 area = DisplayArea.GetFromPoint(pointer, DisplayAreaFallback.Nearest).WorkArea;
        SizeInt32 size = window.AppWindow.Size;
        window.AppWindow.Move(new PointInt32(area.X + area.Width - size.Width - gap, area.Y + gap));
    }

    /// <summary>Shows the window in the app's theme and gives it the keyboard. <paramref name="arriving"/> gets the arrival motion.</summary>
    public static void Show(Window window, FrameworkElement root, UIElement? arriving = null)
    {
        Look.ApplyTo(root);
        window.Activate();
        SetForegroundWindow(Handle(window));
        if (arriving != null) Motion.Arrive(new[] { arriving });
    }

    /// <summary>
    /// Lets a window with no title bar be dragged by any empty part of it. For a mini window.
    /// Buttons inside it keep working, because they handle the press before this sees it.
    /// </summary>
    public static void DragAnywhere(Window window, UIElement root)
    {
        root.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(root).Properties.IsLeftButtonPressed) return;
            // Tells Windows the press was on a title bar, so Windows does the dragging.
            ReleaseCapture();
            SendMessage(Handle(window), 0x00A1, 2, 0);
        };
    }

    /// <summary>
    /// Shows a menu at the pointer when the app has no window there: a tray icon's right-click menu.
    /// The menu needs something to hang from, so a window one pixel in size is put under the pointer
    /// for as long as the menu is open.
    /// </summary>
    public static void ShowMenuAtPointer(MenuFlyout menu)
    {
        if (_menuHost == null)
        {
            _menuRoot = new Grid();
            _menuHost = new Window { Content = _menuRoot, Title = ThisApp.Name };
            // Closed for real (Alt+F4 while it held the keyboard): the next menu gets a new one, rather than a window that's gone.
            Window made = _menuHost;
            made.Closed += (_, _) =>
            {
                if (_menuHost == made) _menuHost = null;
            };
            _menuHost.AppWindow.IsShownInSwitchers = false;
            if (_menuHost.AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = false;
                presenter.IsMaximizable = false;
                presenter.IsMinimizable = false;
                presenter.IsAlwaysOnTop = true;
                presenter.SetBorderAndTitleBar(false, false);
            }
            // A plain popup window with no frame at all. With a frame, Windows won't let a window be
            // smaller than about 135 by 37, and that would show as an empty box beside the menu.
            nint handle = Handle(_menuHost);
            SetWindowLongPtr(handle, -16, unchecked((nint)0x80000000));
            NoTaskbarButton(handle);
            int square = 1, none = unchecked((int)0xFFFFFFFE);
            DwmSetWindowAttribute(handle, 33, ref square, sizeof(int));
            DwmSetWindowAttribute(handle, 34, ref none, sizeof(int));
        }
        Window host = _menuHost;
        Grid root = _menuRoot!;
        PointInt32 pointer = Pointer();
        host.AppWindow.MoveAndResize(new RectInt32(pointer.X, pointer.Y, 1, 1));
        Look.ApplyTo(root);
        host.Activate();
        // Without this the menu stays open after a click somewhere else.
        SetForegroundWindow(Handle(host));

        void Closed(object? sender, object e)
        {
            menu.Closed -= Closed;
            // Null once the app is quitting and the window has gone.
            host.AppWindow?.Hide();
        }
        menu.Closed += Closed;

        void Open() => menu.ShowAt(root, new FlyoutShowOptions { Position = new Point(0, 0) });
        if (root.IsLoaded) Open();
        else
        {
            void Loaded(object sender, RoutedEventArgs e)
            {
                root.Loaded -= Loaded;
                Open();
            }
            root.Loaded += Loaded;
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointInt32 point);

    // Fills X and Y with 0 and Width and Height with the far corner, which for this call is the size.
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint window, out RectInt32 rect);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
