using Launchpad.Model;
using Launchpad.Search;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using PersonalApps;
using PersonalApps.Controls;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using Windows.UI;

namespace Launchpad.Pad;

/// <summary>
/// The Launchpad: one borderless window covering the monitor under the pointer, never in the
/// taskbar or Alt+Tab. It is made once at start and only shown and hidden after that, so opening
/// it is quick. Nothing in it moves or redraws while nobody touches it.
/// </summary>
internal sealed partial class PadWindow : Window
{
    private readonly Board _board;
    private readonly Grid _root = new() { Background = new SolidColorBrush(Colors.Black) };
    private readonly Image _wall = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    /// <summary>A new wallpaper fades in here, over the old one, while the Launchpad is open.</summary>
    private readonly Image _wallNext = new() { Stretch = Stretch.Fill, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Rectangle _tint = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Grid _stage = new();
    /// <summary>Holds the pages, each the size of the window; the window's edge hides the ones beside the one shown.</summary>
    private readonly Canvas _pagesHost = new() { Background = new SolidColorBrush(Colors.Transparent) };
    private readonly List<Canvas> _pages = new();
    private readonly Canvas _overlay = new();
    private readonly Border _searchBox = new();
    private readonly TextBox _search = new();
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    private readonly ToastHost _toast = new();
    private readonly Dictionary<string, Tile> _tiles = new(StringComparer.OrdinalIgnoreCase);
    private Metrics _m;
    private int _page;
    private bool _closing;
    private int _keepOpen;
    private long _closedByFocusAt;
    private string _wallSignature = "";
    /// <summary>A wallpaper check is asking Windows: one at a time.</summary>
    private bool _wallChecking;
    private RectInt32 _bounds;
    /// <summary>Covers the monitor's last row of pixels while open; see <see cref="ApplyPresenter"/>.</summary>
    private readonly EdgeStrip _strip;
    private RectInt32 _stripRow;
    /// <summary>The bottom row of the wallpaper picture showing (BGRA), for the strip; and its width in pixels.</summary>
    private byte[]? _wallRow;
    private int _wallRowWidth;
    private bool _coversMonitor;
    private string? _selected;
    private bool _hadFocus;
    /// <summary>The window that had the keyboard before the Launchpad opened.</summary>
    private nint _previous;
    /// <summary>The window that had the keyboard before the Launchpad opened.</summary>
    internal nint Previous => _previous;

    public bool IsOpen { get; private set; }

    public nint Handle { get; }

    public PadWindow(Board board)
    {
        _board = board;
        Title = "Launchpad";
        Content = _root;
        Handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        _strip = new EdgeStrip(Handle);
        AppWindow.IsShownInSwitchers = false;
        AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        NoFrame();

        SetUpPages();

        BuildSearchBox();
        _stage.Children.Add(_pagesHost);
        _stage.Children.Add(_dots);
        _stage.Children.Add(BuildResults());
        _stage.Children.Add(BuildFolderLayer());
        _stage.Children.Add(_searchBox);
        _stage.Children.Add(BuildEditLayer());
        _stage.Children.Add(_overlay);

        _toast.Margin = new Thickness(0, 0, 0, 72);
        _toast.Tag = "solid";
        _root.Children.Add(_wall);
        _root.Children.Add(_wallNext);
        _root.Children.Add(_tint);
        _root.Children.Add(_stage);
        _root.Children.Add(_toast);

        // Fully see-through until it fades in, so the frame Windows keeps for the first open is see-through too.
        ElementCompositionPreview.GetElementVisual(_root).Opacity = ClosedOpacity;
        _root.SizeChanged += (_, _) => Relayout();
        AcceptOutsideDrops();
        _root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnRootPressed), true);
        _root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnRootReleasedAny), true);
        _root.AddHandler(UIElement.RightTappedEvent, new RightTappedEventHandler(OnRootRightTapped), true);
        _root.PointerMoved += OnRootMoved;
        _root.PointerReleased += OnRootReleased;
        _root.PointerCaptureLost += OnRootCaptureLost;
        _root.PreviewKeyDown += OnKeyDown;
        _root.PreviewKeyUp += OnKeyUp;
        _search.GotFocus += (_, _) => MatchModifiers();

        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated)
            {
                _hadFocus = true;
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, KeyboardInside);
                return;
            }
            // Its own menus, tooltips and the rename box stay inside the window; the file picker sets _keepOpen.
            // A Launchpad that Windows didn't let come forward never had the keyboard, so losing it means nothing:
            // it stays until clicked, Esc, or the shortcut.
            if (!IsOpen || _closing || _keepOpen > 0 || !_hadFocus) return;
            Steps.Note("another window in front");
            _closedByFocusAt = Environment.TickCount64;
            Close(returnFocus: false);
        };
        _board.Changed += () => Relayout(animate: true);
        ApplyLook();
        ApplyBackground();
        ApplyPresenter(force: true);
    }

    /// <summary>
    /// Shows the window once and leaves it shown but cloaked. A cloaked window isn't drawn by Windows,
    /// takes no clicks, and other apps count it as hidden; unlike a hidden one, it keeps everything
    /// WinUI has prepared for it. While cloaked, every page is visited once, so the first slide to a
    /// page doesn't stall while WinUI prepares it (that stalled two to four frames, again after every
    /// hide). (A window left shown and merely see-through made the Claude app stutter.)
    /// </summary>
    public void Prepare()
    {
        nint before = GetForegroundWindow();
        Cloak(true);
        AppWindow.Show(false);
        SettleOnTop();
        // Showing must not take the keyboard from whatever had it.
        if (GetForegroundWindow() == Handle && before != 0) Native.SetForegroundWindow(before);
        AfterFrames(2, () => VisitPages(LastPage));
    }

    /// <summary>
    /// The window has been shown and put on the always-on-top layer after that: from then on, finding it off that layer
    /// is a real loss, worth a line in frames.log. Before, WinUI hadn't settled it there yet, and every start wrote a
    /// line about a second in, and another at the first open (7 Dec 2026).
    /// </summary>
    private bool _topSettled;

    /// <summary>Puts the window that has just been shown on the always-on-top layer, quietly: showing takes it off once.</summary>
    private void SettleOnTop()
    {
        if ((GetWindowLongPtr(Handle, -20) & 0x8) == 0) SetWindowPos(Handle, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        _topSettled = true;
    }

    /// <summary>Puts each page in view for a couple of frames, last to first, while nobody can see it.</summary>
    private void VisitPages(int page, int tries = 0)
    {
        if (IsOpen || page < 0) return;
        if (_m.W <= 0 || _pages.Count == 0)
        {
            // Not laid out yet.
            if (tries < 60) AfterFrames(5, () => VisitPages(LastPage, tries + 1));
            return;
        }
        SetPos(page);
        AfterFrames(3, () =>
        {
            if (page > 0) VisitPages(page - 1);
            else if (!IsOpen)
            {
                SetPos(0);
                GiveBackLater();
                StartTimes.Mark("pages visited");
            }
        });
    }

    /// <summary>
    /// A closed Launchpad isn't fully see-through, only nearly (it is cloaked as well, so nothing shows).
    /// Content at no opacity at all is no longer drawn, and what WinUI had prepared for it was thrown
    /// away: the first slide to each page after opening then stalled for two to four frames.
    /// </summary>
    private const float ClosedOpacity = 1 / 255f;
    private const int OpenMs = 250, CloseMs = 200;

    private (ElementTheme Theme, string Hue)? _appliedLook;

    /// <summary>
    /// Gives the window the theme and color chosen in Settings, only when they changed. Applying them
    /// switches the theme to the other one and back, which makes WinUI prepare every element again;
    /// done on every open, it made the first slide to each page stall for two to four frames.
    /// </summary>
    private void ApplyLook()
    {
        // The Launchpad's own theme (Settings → Appearance; System as Windows has it), not the Settings window's.
        ElementTheme theme = AppIcons.Dark ? ElementTheme.Dark : ElementTheme.Light;
        (ElementTheme, string) now = (theme, Look.Hue);
        if (_appliedLook == now) return;
        _appliedLook = now;
        // The window's content root is always dark. A WinUI window shown again is filled with its root's theme
        // background before its content is drawn, and only black is see-through there: in the light theme the
        // screen went white for about 60 ms as the fade began. So the theme goes one level in, to the stage
        // (pages, search, folders) and the toast; a menu takes the theme of the element it opens on. A theme
        // set on the menu's presenter alone gave dark text on the dark root's menu background.
        _root.RequestedTheme = ElementTheme.Dark;
        _stage.RequestedTheme = theme;
        _toast.RequestedTheme = theme;
    }

    private void Cloak(bool on)
    {
        int value = on ? 1 : 0;
        Native.DwmSetWindowAttribute(Handle, 13, ref value, sizeof(int));
    }

    /// <summary>The pinned icon, the tray icon or the shortcut. A click on the taskbar that just closed it doesn't open it again.</summary>
    public void Toggle(bool fromSecondCopy)
    {
        if (IsOpen && !_closing)
        {
            Close();
            return;
        }
        if (fromSecondCopy && Environment.TickCount64 - _closedByFocusAt < 1000) return;
        Open();
    }

    /// <summary>
    /// Fades in over the desktop in 250 ms, blurred wallpaper and all, while the icons come in from
    /// 104.5%, as on macOS. It always opens on the first page. Opened again while it fades out, it turns
    /// back from where it is, with everything as it was.
    /// </summary>
    public void Open(string? search = null)
    {
        // Quitting: the window is already closed.
        if (AppWindow is null) return;
        if (IsOpen && !_closing) return;
        // Not for good, should closing the panel have failed.
        if (_dismissingPanel && Environment.TickCount64 - _dismissedAt < 3000) return;
        // Start, search or another of Windows' own panels in front: Windows keeps them above every app
        // and doesn't let one come forward over them, so the Launchpad showed under Start without the
        // keyboard (Gu, 24 Nov 2026). The panel is closed first, with Esc as by hand, and the Launchpad
        // opens once it has gone.
        bool panelTried = _panelTried;
        _panelTried = false;
        if (!_closing && !Soaking && !panelTried && ShellPanelInFront())
        {
            DismissShellPanel(search);
            return;
        }
        bool fadingOut = _closing;
        Steps.Note(fadingOut ? "open again while closing" : "open");
        _closing = false;
        nint before = GetForegroundWindow();
        if (before != Handle && before != 0) _previous = before;
        ApplyLook();
        if (!fadingOut) ApplyPresenter(force: false);
        // Asking Windows for the wallpaper waits until the window is showing: it isn't needed for the first frame.
        DispatcherQueue.Post(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, CheckWallpaper);
        if (!fadingOut) ResetState();
        // The icon of what was opened stays dark until the Launchpad has closed.
        else Press(null);
        _searchWord.Text = Strings.Get("Search");
        IsOpen = true;
        _hadFocus = false;
        if (!Soaking && !fadingOut) FrameLog.Watch("open", 300, Handle);
        if (!fadingOut)
        {
            Motion2.Fade(_root, ClosedOpacity, 0);
            if (!AppWindow.IsVisible || IsIconic(Handle))
            {
                // Never shown yet (a test run), or minimised by Show desktop.
                Cloak(true);
                bool first = !AppWindow.IsVisible;
                AppWindow.Show(true);
                if (IsIconic(Handle)) ShowWindow(Handle, 9);
                if (first) SettleOnTop();
            }
            // The soak test opens and closes thousands of times while you may be using the PC: it stays cloaked and never takes the keyboard.
            if (!Soaking)
            {
                Cloak(false);
                DimGlass();
            }
            _glass?.Show(true);
        }
        if (!Soaking)
        {
            Activate();
            Native.SetForegroundWindow(Handle);
            KeepAboveTaskbar(true);
            // The Windows key on its own closes the Launchpad instead of opening Start over it.
            _winKeys ??= new WinKeyGuard(() => DispatcherQueue.Post(() =>
            {
                if (IsOpen && !_closing) Close();
            }));
            _winKeys.Start();
            // Started once the first frame is on its way (it took 3-5 ms of each open): until the fade
            // ends, the fade itself keeps the display drawing. (Started before the window showed, 7 Dec 2026, the
            // first change came about 15 ms later and the fade's first frames were no smoother.)
            AfterFrames(2, () =>
            {
                if (IsOpen && !_closing) KeepDisplayAwake(true);
            });
        }
        // The search field has the keyboard the whole time it is open, so the input method is
        // connected to it: Shift, Caps Lock and switching keyboards work before anything is typed.
        _search.Focus(FocusState.Programmatic);
        if (search != null) _search.Text = search;
        // An uncloaked window shows nothing of its own for its first frames (see-through, thanks to
        // the glass frame): its first frame reaches the screen a little after the fade's clock starts.
        // The fade waits that long, so it starts from the beginning instead of part way.
        int delay = fadingOut ? 0 : FirstFrameMs;
        // In as much time as there is left to fade in.
        int ms = fadingOut ? (int)(OpenMs * (1 - Motion2.Shown(_root))) : OpenMs;
        FadeIn(ms, delay);
        Motion2.Arrive(_stage, ms, delay, turned: fadingOut);
    }

    /// <summary>Watches the Windows key while the Launchpad is open (see WinKeyGuard); made on the first open.</summary>
    private WinKeyGuard? _winKeys;

    /// <summary>Windows' own panels that stay above every app: Start and search, notifications and the calendar, Quick Settings.</summary>
    private static readonly string[] ShellPanels = { "SearchHost.exe", "StartMenuExperienceHost.exe", "ShellExperienceHost.exe", "ShellHost.exe" };

    /// <summary>While a panel of Windows' own is being closed for an open: a second open request waits for that one.</summary>
    private bool _dismissingPanel;
    private long _dismissedAt;
    /// <summary>The panel was sent Esc already: the open goes ahead even if it is still there.</summary>
    private bool _panelTried;

    private static bool ShellPanelInFront()
    {
        nint front = GetForegroundWindow();
        if (front == 0) return false;
        GetWindowThreadProcessId(front, out uint pid);
        nint process = OpenProcess(0x1000, false, pid);
        if (process == 0) return false;
        try
        {
            System.Text.StringBuilder path = new(512);
            int size = path.Capacity;
            if (!QueryFullProcessImageName(process, 0, path, ref size)) return false;
            string file = System.IO.Path.GetFileName(path.ToString());
            return ShellPanels.Any(name => name.Equals(file, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>
    /// Esc to the panel in front, then the open once it has gone (checked every 15 ms, at most 0.6 s).
    /// The Esc waits until Ctrl, Shift, Alt and Win are all up: the shortcut that opens the Launchpad
    /// is usually still held, and Ctrl+Shift+Esc is Task Manager's own shortcut (a test brought Task
    /// Manager forward that way). Held for over 0.8 s, no Esc is sent and the Launchpad opens anyway.
    /// </summary>
    private void DismissShellPanel(string? search)
    {
        _dismissingPanel = true;
        long start = _dismissedAt = Environment.TickCount64;
        long until = 0;
        Microsoft.UI.Dispatching.DispatcherQueueTimer timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(15);
        timer.OnTick(_ =>
        {
            long now = Environment.TickCount64;
            if (until == 0)
            {
                bool held = ModifierHeld();
                if (held && now - start < 800) return;
                if (!held && ShellPanelInFront())
                {
                    keybd_event(0x1B, 0, 0, 0);
                    keybd_event(0x1B, 0, 2, 0);
                    until = now + 600;
                    return;
                }
            }
            else if (ShellPanelInFront() && now < until) return;
            timer.Stop();
            _dismissingPanel = false;
            _panelTried = true;
            Open(search);
        });
        timer.Start();
    }

    /// <summary>Ctrl, Shift, Alt or either Windows key down on the keyboard.</summary>
    private static bool ModifierHeld() =>
        new[] { 0x11, 0x10, 0x12, 0x5B, 0x5C }.Any(key => (GetAsyncKeyState(key) & 0x8000) != 0);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, nint extra);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, uint id);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(nint process, int flags, System.Text.StringBuilder path, ref int size);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    /// <summary>How much later than the fade's clock starting the window's first frame reaches the screen, on this laptop.</summary>
    private const int FirstFrameMs = 25;

    /// <summary>Counts fades in and out, so the end of one that was overtaken by another shows nothing.</summary>
    private int _fades;

    /// <summary>A solid window behind the faded-in Launchpad, so Windows needn't draw the windows it covers (see <see cref="Backing"/>).</summary>
    private readonly Backing _backing = new();

    private void FadeIn(int ms, int delay)
    {
        int fade = ++_fades;
        // The strip copies the screen, so it waits a few frames for the last step of the fade to reach it.
        Motion2.Fade(_root, 1, ms, delay: delay, even: true, done: () => AfterFrames(3, () =>
        {
            if (fade != _fades) return;
            Steps.Note("opened");
            ShowBacking();
            ShowStrip();
        }));
    }

    private Heartbeat? _heartbeat;

    /// <summary>The dark layer's strength over Glass: the last one measured.</summary>
    private double _glassDim = GlassDim.First;
    private int _glassReadings;

    /// <summary>
    /// With Glass, the screen behind is read off the window thread as the Launchpad appears (still all
    /// but see-through, so the reading is of the glass and what is behind it), and the dark layer takes
    /// the strength white names need there, starting from the last open's.
    /// </summary>
    private void DimGlass()
    {
        if (_board.Settings.Background != "glass" || PadColors.High) return;
        int reading = ++_glassReadings;
        RectInt32 area = _bounds;
        Task.Run(() => GlassDim.Read(area.X, area.Y, area.Width, area.Height)).ContinueWith(done =>
        {
            if (done.IsFaulted || done.Result is not double dim) return;
            DispatcherQueue.Post(() =>
            {
                if (reading != _glassReadings || !IsOpen || _closing || _board.Settings.Background != "glass") return;
                if (Math.Abs(dim - _glassDim) < 0.02) return;
                _glassDim = dim;
                // At once while the Launchpad is still mostly see-through, as it is when the reading comes
                // (about 35 ms in): easing it over the fade-in cost a refresh in each open (measured).
                Motion2.Fade(_tint, (float)dim, Motion2.Shown(_root) < 0.5 ? 0 : 150, even: true);
            });
        }, TaskScheduler.Default);
    }

    /// <summary>
    /// While open over the taskbar, twice a second: if the taskbar has come above the Launchpad, the
    /// Launchpad goes back on top, without taking the keyboard. Gu saw the taskbar over it after opening
    /// with the shortcut (4 Dec 2026); tests didn't show it, so each time goes to frames.log.
    /// </summary>
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _onTop;

    private void KeepAboveTaskbar(bool on)
    {
        if (!on || !_board.Settings.CoverTaskbar || Soaking)
        {
            _onTop?.Stop();
            return;
        }
        if (_onTop == null)
        {
            _onTop = DispatcherQueue.CreateTimer();
            _onTop.Interval = TimeSpan.FromMilliseconds(500);
            _onTop.OnTick(_ => RaiseAboveTaskbar());
        }
        RaiseAboveTaskbar();
        _onTop.Start();
    }

    private void RaiseAboveTaskbar()
    {
        if (!IsOpen || _closing)
        {
            _onTop?.Stop();
            return;
        }
        // The windows above the Launchpad, nearest first: a taskbar among them covers its bottom.
        nint above = Handle;
        System.Text.StringBuilder name = new(32);
        for (int i = 0; i < 100; i++)
        {
            above = GetWindow(above, 3);
            if (above == 0) return;
            if (!IsWindowVisible(above)) continue;
            name.Clear();
            GetClassName(above, name, name.Capacity);
            if (name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") break;
        }
        if (above == 0) return;
        // HWND_TOPMOST, without moving, sizing or activating.
        SetWindowPos(Handle, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        FrameLog.Event("the taskbar was above the Launchpad: put back under it");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetClassName(nint window, System.Text.StringBuilder name, int size);

    /// <summary>While open, the display is kept at its full refresh rate, so a slide or swipe starts at once (see <see cref="Heartbeat"/>).</summary>
    private void KeepDisplayAwake(bool on)
    {
        if (on) (_heartbeat ??= new Heartbeat(Handle, 30) { Fingers = TouchpadFingers }).Start(_bounds);
        else _heartbeat?.Stop();
    }

    /// <summary>Input of any kind while open keeps the display awake.</summary>
    private void InputSeen() => _heartbeat?.Input();

    /// <summary>Once faded in, with the wallpaper picture covering the whole window: the solid window goes behind it.</summary>
    private void ShowBacking()
    {
        if (!IsOpen || _closing || Soaking || (_board.Settings.Background == "glass" && !PadColors.High) || (_wall.Source == null && !PadColors.High)) return;
        _backing.Show(new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height), Handle);
    }

    /// <summary>Once faded in, the strip shows the Launchpad's lowest row in the row it leaves free: drawn from the wallpaper picture, or with Glass copied off the screen.</summary>
    private void ShowStrip()
    {
        if (!IsOpen || _closing || Soaking || !_coversMonitor) return;
        if (_board.Settings.Background != "glass" && !PadColors.High && _wall.Source != null && _wallRow != null) _strip.ShowRow(_stripRow, _wallRow, _wallRowWidth);
        else _strip.Show(_stripRow);
    }

    /// <summary>Something changed in the bottom row while the strip covers it (a new wallpaper or background): it copies the row again.</summary>
    private void RecopyStrip()
    {
        if (_strip.Showing) ShowStrip();
    }

    /// <summary>Runs something after this many frames have been drawn.</summary>
    private static void AfterFrames(int frames, Action run)
    {
        int left = frames;
        void Frame(object? sender, object e)
        {
            if (--left > 0) return;
            CompositionTarget.Rendering -= Frame;
            run();
        }
        CompositionTarget.Rendering += Frame;
    }

    /// <summary>
    /// Everything fades out over the desktop in 200 ms while the icons leave towards 104.5%, the
    /// opening backwards (sooner when it wasn't fully there yet); then the window is cloaked again. A cloaked
    /// window keeps the keyboard, so it is handed back to the window that had it before, unless
    /// <paramref name="returnFocus"/> is false because something just opened that comes forward itself.
    /// </summary>
    public void Close(bool animate = true, bool returnFocus = true)
    {
        // Quitting: WinUI takes the windows down, and the Launchpad hears that it lost the front. Closing
        // it then reached into a window being destroyed, and .NET crashed (5 Dec 2026, see AllowQuit).
        if (!IsOpen || _closing || AllowQuit) return;
        Steps.Note(animate ? "close" : "close at once");
        _closing = true;
        _fades++;
        _winKeys?.Stop();
        // Before the fade-out starts: the desktop shows through the Launchpad again.
        _backing.Hide();
        FrameLog.Interrupt();
        _strip.Hide();
        _glass?.Show(false);
        // The display is kept awake until the fade-out has ended (below): stopped here, it slowed down during the
        // fade, which held a frame in most closings (7 Dec 2026).
        KeepAboveTaskbar(false);
        CancelDrag();
        EndRename(save: true);
        int ms = animate ? (int)(CloseMs * Motion2.Shown(_root)) : 0;
        if (animate) Motion2.Depart(_stage, ms);
        Motion2.Fade(_root, ClosedOpacity, ms, even: true, done: () =>
        {
            if (!_closing) return;
            _closing = false;
            IsOpen = false;
            ResetState();
            // One more frame, so the see-through frame is the one kept for next time.
            AfterFrames(1, () =>
            {
                if (IsOpen) return;
                Steps.Note("closed");
                Cloak(true);
                KeepDisplayAwake(false);
                _backing.Release();
                if (Soaking) return;
                // Not at once: what was just opened is starting.
                if (_rewarmLater) After(2000, Rewarm);
                else GiveBackLater();
                if (returnFocus) ReturnFocus();
                // Something was opened but never came forward: the keyboard goes back after 2 s.
                else After(2000, () =>
                {
                    if (!IsOpen) ReturnFocus();
                });
            });
        });
    }

    /// <summary>Gives the keyboard back to the window that had it before opening, or to the desktop, if Launchpad still has it.</summary>
    private void ReturnFocus()
    {
        if (GetForegroundWindow() != Handle) return;
        nint to = _previous;
        if (to == 0 || !IsWindow(to) || !IsWindowVisible(to) || IsIconic(to) || IsCloaked(to)) to = GetShellWindow();
        Native.SetForegroundWindow(to);
    }

    /// <summary>What .NET had handed out when its spare memory was last given back.</summary>
    private long _handedOut;

    /// <summary>
    /// 5 s after starting, closing, waking or the first read of the Apps folder, while closed: .NET keeps
    /// the memory a busy moment took (a search reads thousands of results), 8 to 16 MB more than it uses.
    /// It is handed back to Windows when 8 MB or more was used since the last time (some 20 ms, which
    /// nobody sees while closed).
    /// </summary>
    internal void GiveBackLater() => After(5000, () =>
    {
        if (!AtRest || Soaking) return;
        // Decoded pictures no icon shows any more go too (see Plates.Keep).
        int letGo = Plates.Keep(PictureKeysInUse().Concat(App.Bar?.PictureKeysInUse() ?? Enumerable.Empty<string>()));
        if (letGo > 0 || GC.GetTotalAllocatedBytes() - _handedOut >= 8_000_000)
        {
            App.TrimMemory();
            _handedOut = GC.GetTotalAllocatedBytes();
            StartTimes.Mark("memory given back");
        }
        FreshStart.Watch(DispatcherQueue);
    });

    /// <summary>The decoded pictures the Launchpad's icons show, or keep for later: the grid's, a folder's and its spare tiles', the results' and the icon editor's.</summary>
    private IEnumerable<string> PictureKeysInUse() =>
        _tiles.Values.Concat(_folderTiles.Values).Concat(_spareFolderTiles.Values.Select(s => s.Tile)).Concat(_resultTiles.Values)
            .SelectMany(t => t.PictureKeys).Concat(_editPreviewKeys);

    /// <summary>Closed, with no dialog of its own open.</summary>
    public bool AtRest => !IsOpen && !_closing && _keepOpen == 0;

    public bool ScreenOff => _screenWasOff;

    private static bool IsCloaked(nint window) => DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    /// <summary>While a picker or dialog of Windows' own is open over the Launchpad, losing focus doesn't close it.</summary>
    public IDisposable KeepOpen()
    {
        _keepOpen++;
        return new Releaser(() =>
        {
            _keepOpen--;
            // The front taken back as an open does: Windows' copy engine, run on its own thread, hands the front to
            // the window behind when its hidden progress window goes (seen after a rename, 10 Dec 2026), and
            // Activate alone left the Launchpad shown without the keyboard.
            if (IsOpen)
            {
                Activate();
                Native.SetForegroundWindow(Handle);
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, KeyboardInside);
            }
        });
    }

    /// <summary>
    /// The keyboard inside the window, where its handlers hear it. Back in front after Windows' Open dialog (minimised
    /// and restored meanwhile, 10 Dec 2026), Windows' keyboard focus stayed on the outer window, not WinUI's input
    /// window inside it, so keys reached no handler and Esc did nothing; then the search field takes it, as at an open.
    /// </summary>
    private void KeyboardInside()
    {
        if (!IsOpen || _closing || Soaking || GetForegroundWindow() != Handle) return;
        nint focus = Native.GetFocus();
        if (focus != 0 && focus != Handle) return;
        nint bridge = Native.FindWindowEx(Handle, 0, "Microsoft.UI.Content.DesktopChildSiteBridge", null);
        nint input = bridge != 0 ? Native.FindWindowEx(bridge, 0, "InputSiteWindowClass", null) : 0;
        if (input != 0 || bridge != 0) Native.SetFocus(input != 0 ? input : bridge);
        if (_root.XamlRoot != null && FocusManager.GetFocusedElement(_root.XamlRoot) == null) FocusSearch();
        else GiveSearchKeyboard();
    }

    /// <summary>
    /// Releases once, however often it is disposed: Show more options let go of its KeepOpen twice when the Launchpad
    /// closed while Windows' menu was up, the count went below 0, and from then on dialogs closed the Launchpad behind
    /// them and it was never at rest (no memory given back, no quiet restart).
    /// </summary>
    private sealed class Releaser(Action release) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) release();
        }
    }

    private void ResetState()
    {
        CloseEditor(animate: false);
        if (_search.Text.Length > 0) _search.Text = "";
        CloseFolder(animate: false);
        SelectTile(null);
        ShowResults(false, animate: false);
        // Always back on the first page, with nothing under the pointer highlighted.
        _swipe = null;
        _glide = null;
        _slidingTo = -1;
        _page = 0;
        SetPos(0);
        foreach (Tile tile in _tiles.Values) tile.ResetHover();
        Press(null);
        Motion2.Still(_stage);
    }

    /// <summary>
    /// Windows 11 draws a thin border around every window and rounds its corners, which showed as a
    /// 1 px frame at the screen's edges. Both are turned off for this window.
    /// </summary>
    private void NoFrame()
    {
        // The borderless presenter still leaves a 3 px dialog frame around the content, and puts the
        // style back if it is taken away. Answering Windows' frame-size question with "none" makes
        // the content cover every pixel of the window.
        // Windows also repaints the title bar it thinks the window has when the window is activated
        // or deactivated, which showed as a white box at the top while the fade was see-through: those
        // paints are skipped (activation itself still happens).
        if (_noFrameProc == null)
        {
            _noFrameProc = OnWindowMessage;
            SetWindowSubclass(Handle, _noFrameProc, 1, 0);
            // Sleep and wake are announced to this window too, on PCs that never fully sleep as well.
            RegisterSuspendResumeNotification(Handle, 0);
            // The screen turning on, and signing in at the lock screen: the Launchpad warms up again (see Rewarm).
            Guid displayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
            RegisterPowerSettingNotification(Handle, ref displayState, 0);
            WTSRegisterSessionNotification(Handle, 0);
        }
        // A tool window, which never gets a taskbar button. WinUI's IsShownInSwitchers takes the button
        // away once, through the taskbar; a taskbar that Explorer starts again (after a crash or a
        // restart) gave the hidden Launchpad a button again, and its Close ended the app.
        nint ex = GetWindowLongPtr(Handle, -20);
        if ((ex & 0x80) == 0) SetWindowLongPtr(Handle, -20, ex | 0x80);
        // Frame changed, without moving, sizing, reordering or activating.
        SetWindowPos(Handle, 0, 0, 0, 0, 0, 0x0020 | 0x0001 | 0x0002 | 0x0004 | 0x0010);
        int none = unchecked((int)0xFFFFFFFE);
        Native.DwmSetWindowAttribute(Handle, 34, ref none, sizeof(int));
        int square = 1;
        Native.DwmSetWindowAttribute(Handle, 33, ref square, sizeof(int));
        // Windows' own show and hide animations: the Launchpad does its own fade.
        int noTransitions = 1;
        Native.DwmSetWindowAttribute(Handle, 3, ref noTransitions, sizeof(int));
        // Should Windows still draw a title bar, it is black, which the glass frame below makes see-through,
        // and no Windows material is drawn behind the window.
        int black = 0;
        Native.DwmSetWindowAttribute(Handle, 35, ref black, sizeof(int));
        int noMaterial = 1;
        Native.DwmSetWindowAttribute(Handle, 38, ref noMaterial, sizeof(int));
        // The window's plain surface, under WinUI's content, is painted black and shows for a frame
        // whenever the window appears; with the frame extended over all of it, black is see-through.
        Margins glass = new() { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(Handle, ref glass);
    }

    /// <summary>Back from sleep: the app takes its shortcut again and looks for apps that changed meanwhile.</summary>
    public event Action? Resumed;

    /// <summary>Windows announced a change of colours, which is how it says light or dark changed.</summary>
    public event Action? ThemeChanged;

    /// <summary>Set by Quit: the window may close for real, ending the app. Until then a close request only closes the Launchpad.</summary>
    public bool AllowQuit { get; set; }

    private nint OnWindowMessage(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        try
        {
            if (Answer(window, message, wParam, lParam) is { } answer) return answer;
        }
        catch (Exception e)
        {
            // Out of a window procedure it would end the app (see Safe).
            Safe.Report(e, $"window message 0x{message:X}");
        }
        return DefSubclassProc(window, message, wParam, lParam);
    }

    /// <summary>The answer to a message, or null when WinUI and Windows are to answer it.</summary>
    private nint? Answer(nint window, uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case 0x0083 when wParam != 0: return 0; // WM_NCCALCSIZE
            case 0x0085: return 0; // WM_NCPAINT
            case 0x0086: return DefSubclassProc(window, message, wParam, -1); // WM_NCACTIVATE, without repainting
            case 0x00AE or 0x00AF: return 0; // the theme's own caption and frame paints
            // WM_CLOSE from outside (Alt+F4, or a taskbar button's Close): the Launchpad closes as by Esc;
            // only Quit ends the app. Closing this window used to end it, as it is the app's main window.
            case 0x0010 when !AllowQuit:
                DispatcherQueue.Post(() => Close(returnFocus: true));
                return 0;
            // Windows announced a new wallpaper: it is blurred in the background, ready for the next open.
            case 0x001A when wParam == 0x14:
                DispatcherQueue.Post(() => After(300, CheckWallpaper));
                break;
            // High contrast turned on or off: every color of the Launchpad changes (see PadColors), so it starts
            // again as soon as it and Settings are closed.
            case 0x001A when wParam == 0x43:
                DispatcherQueue.Post(() =>
                {
                    if (PadColors.Changed && !ThisApp.IsTestRun) FreshStart.WhenAtRest(DispatcherQueue, "fresh start: high contrast changed");
                });
                break;
            // Windows' colours changed, perhaps between light and dark: the finished icons follow the theme.
            case 0x001A when lParam != 0 && System.Runtime.InteropServices.Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet":
                DispatcherQueue.Post(() => ThemeChanged?.Invoke());
                break;
            // Minimised (Show desktop, with a dialog of Windows' own keeping the Launchpad open) or hidden:
            // the solid window must not be left covering the desktop.
            case 0x0005 when wParam == 1:
            case 0x0018 when wParam == 0:
                _backing.Hide();
                break;
            // A monitor plugged in or out, or a resolution or scaling change.
            case 0x007E or 0x02E0:
                _backing.Hide();
                DispatcherQueue.Post(() => After(500, DisplaysChanged));
                break;
            // WM_ENDSESSION: Windows is ending, and Launchpad with it.
            case 0x0016 when wParam != 0:
                Steps.Done();
                break;
            // WM_POWERBROADCAST: resumed, automatically or by the user.
            case 0x0218 when wParam is 0x12 or 0x07:
                DispatcherQueue.Post(() => Resumed?.Invoke());
                break;
            // WM_POWERBROADCAST, a power setting: the screen's state, 0 off, 1 on, 2 dimmed.
            case 0x0218 when wParam == 0x8013 && lParam != 0:
                int state = System.Runtime.InteropServices.Marshal.ReadInt32(lParam, 20);
                if (state == 1 && _screenWasOff) DispatcherQueue.Post(() => After(1500, Rewarm));
                if (state != 2) _screenWasOff = state == 0;
                break;
            // WM_WTSSESSION_CHANGE: signed in again at the lock screen.
            case 0x02B1 when wParam == 0x8:
                DispatcherQueue.Post(() => After(1000, Rewarm));
                break;
        }
        return null;
    }

    private bool _screenWasOff;
    private long _rewarmedAt = long.MinValue / 2;
    /// <summary>The screen came on while the Launchpad was open: <see cref="Rewarm"/> runs once it has closed.</summary>
    private bool _rewarmLater;

    /// <summary>
    /// After the screen was off, or the PC was locked, the closed Launchpad brings its memory back
    /// into RAM (see <see cref="Resident"/>), so the next open doesn't have to while fading in: a test
    /// copy whose memory was taken out of RAM held still for 43 ms as its fade began. It also puts each
    /// page in view again for a few frames while cloaked, as when it starts: after a night of standby
    /// (22 Nov 2026) the first open still dropped frames and the next one didn't, which reading the
    /// memory back alone doesn't explain; what the graphics card held for the pages is the other part.
    /// A wallpaper changed meanwhile is blurred now too, rather than on the open. At most once in 5 s.
    /// If it is open just then, this waits until it has closed (it used to be skipped, and the next
    /// open went without; a review's finding, 26 Nov 2026).
    /// </summary>
    private void Rewarm()
    {
        long now = Environment.TickCount64;
        if (Soaking || now - _rewarmedAt < 5000) return;
        _rewarmLater = IsOpen || _closing;
        if (_rewarmLater) return;
        _rewarmedAt = now;
        Steps.Note("awake again");
        Resident.Bring();
        CheckWallpaper();
        VisitPages(LastPage);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint RegisterPowerSettingNotification(nint recipient, ref Guid setting, int flags);

    [System.Runtime.InteropServices.DllImport("wtsapi32.dll")]
    private static extern bool WTSRegisterSessionNotification(nint window, int flags);

    /// <summary>Re-fits the window to its monitor and blurs that monitor's wallpaper at its new size, without waiting for the next open.</summary>
    private void DisplaysChanged()
    {
        Steps.Note("displays changed");
        // An open Launchpad is fitted again on its next open.
        if (IsOpen) return;
        ApplyPresenter(force: false);
        CheckWallpaper();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint RegisterSuspendResumeNotification(nint recipient, int flags);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left, Right, Top, Bottom;
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(nint window, ref Margins margins);

    /// <summary>
    /// Works out what to cover: the whole monitor under the pointer, or the part above the taskbar
    /// when Cover taskbar is off. A borderless window that is always on top and exactly covers the
    /// monitor goes over the taskbar too. (Windows' full-screen presenter isn't used: it took the
    /// keyboard when shown at start.)
    /// </summary>
    public void ApplyPresenter(bool force)
    {
        if (force || AppWindow.Presenter is not OverlappedPresenter { IsAlwaysOnTop: true })
        {
            OverlappedPresenter overlapped = OverlappedPresenter.Create();
            overlapped.SetBorderAndTitleBar(false, false);
            overlapped.IsResizable = false;
            overlapped.IsMaximizable = false;
            overlapped.IsMinimizable = false;
            overlapped.IsAlwaysOnTop = true;
            AppWindow.SetPresenter(overlapped);
            AppWindow.IsShownInSwitchers = false;
            NoFrame();
        }
        // The window itself, not WinUI's idea of it: Windows took Gu's Launchpad off the always-on-top layer
        // while WinUI's presenter still said it was on it, and the taskbar showed over the Launchpad (4 Dec 2026).
        if ((GetWindowLongPtr(Handle, -20) & 0x8) == 0)
        {
            // HWND_TOPMOST, without moving, sizing or activating.
            SetWindowPos(Handle, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            // Noted only once it was settled there (see _topSettled): before the window was first shown, it never was.
            if (_topSettled)
            {
                Steps.Note("always on top again");
                FrameLog.Event("the window had lost always-on-top: put back");
            }
        }
        GetCursorPos(out PointInt32 pointer);
        DisplayArea area = DisplayArea.GetFromPoint(pointer, DisplayAreaFallback.Nearest);
        RectInt32 bounds = _board.Settings.CoverTaskbar ? area.OuterBounds : area.WorkArea;
        if (!force && bounds.Equals(_bounds)) return;
        _bounds = bounds;
        // A window that covers the whole monitor counts as a full-screen app, and Windows turns on
        // Do not disturb while it is in front. Windows' own "not full-screen" mark (NonRudeHWND),
        // a window larger than the monitor, a tool window and a shorter drawn area inside a
        // full-size window all still counted; one pixel short of the monitor doesn't. The edge strip
        // covers that last row.
        _coversMonitor = bounds.Equals(area.OuterBounds);
        if (_coversMonitor) bounds.Height -= 1;
        _stripRow = new RectInt32(bounds.X, bounds.Y + bounds.Height, bounds.Width, 1);
        AppWindow.MoveAndResize(bounds);
    }

    /// <summary>
    /// Wallpaper, over a see-through window so it can fade in; or Glass: Windows' live Acrylic, which
    /// shows open windows blurred and costs more while open. Acrylic belongs to the window itself,
    /// so with Glass only the dark layer and the icons fade.
    /// </summary>
    /// <summary>
    /// The Glass background while it is chosen. Kept here rather than read back from the window: reading
    /// the window's SystemBackdrop while WinUI destroyed it on Quit crashed .NET (5 Dec 2026).
    /// </summary>
    private GlassBackdrop? _glass;

    public void ApplyBackground()
    {
        // High contrast: the window's own color, no wallpaper and no glass (see PadColors).
        if (PadColors.High)
        {
            if (SystemBackdrop is not ClearBackdrop) SystemBackdrop = new ClearBackdrop();
            _glass = null;
            _root.Background = new SolidColorBrush(PadColors.Back);
            _wall.Visibility = Visibility.Collapsed;
            _wallNext.Visibility = Visibility.Collapsed;
            _tint.Visibility = Visibility.Collapsed;
            AfterFrames(3, RecopyStrip);
            return;
        }
        bool glass = _board.Settings.Background == "glass";
        if (glass)
        {
            if (_glass == null) SystemBackdrop = _glass = new GlassBackdrop();
            _glass.Show(IsOpen && !_closing);
            // Glass shows the windows behind: nothing solid may stand between.
            _backing.Hide();
            _root.Background = new SolidColorBrush(Colors.Transparent);
            _wall.Visibility = Visibility.Collapsed;
            _tint.Visibility = Visibility.Visible;
            // Black, as strong as white names need over what is behind: measured at each open (see DimGlass).
            _tint.Fill = new SolidColorBrush(Colors.Black);
            Motion2.Fade(_tint, (float)_glassDim, 0);
        }
        else
        {
            if (SystemBackdrop is not ClearBackdrop) SystemBackdrop = new ClearBackdrop();
            _glass = null;
            FillUnderWallpaper();
            _wall.Visibility = Visibility.Visible;
            _tint.Visibility = Visibility.Collapsed;
            _wallSignature = "";
            CheckWallpaper();
        }
        AfterFrames(3, RecopyStrip);
    }

    /// <summary>
    /// Black under the wallpaper only until its picture is there to cover it (the picture is opaque):
    /// under it, the black was a full-window layer drawn for nothing on every frame.
    /// </summary>
    private void FillUnderWallpaper()
    {
        if (_board.Settings.Background == "glass" || PadColors.High) return;
        _root.Background = new SolidColorBrush(_wall.Source == null ? Colors.Black : Colors.Transparent);
    }

    /// <summary>One cheap comparison on each open catches a wallpaper that changed; the new blur shows as soon as it is ready.</summary>
    private void CheckWallpaper()
    {
        if (_board.Settings.Background == "glass" || PadColors.High || _wallChecking) return;
        RectInt32 monitor = DisplayArea.GetFromPoint(new PointInt32(_bounds.X + 1, _bounds.Y + 1), DisplayAreaFallback.Nearest).OuterBounds;
        string known = _wallSignature;
        _wallChecking = true;
        // Asking Windows for the wallpaper takes 5 to 20 ms, and it is asked as the Launchpad opens:
        // off the window thread (it works from any thread; the picture was always built there).
        Task.Run(async () =>
        {
            // Null: Windows couldn't say this time, so the picture shown stays and the next check tries again.
            string? signature;
            try
            {
                signature = Wallpaper.Signature(monitor);
            }
            catch (Exception e)
            {
                PersonalApps.ThisApp.Log($"wallpaper check: {e.Message}");
                signature = null;
            }
            if (signature == null || signature == known)
            {
                DispatcherQueue.Post(() => _wallChecking = false);
                return;
            }
            DispatcherQueue.Post(() =>
            {
                _wallSignature = signature;
                _wallChecking = false;
            });
            if (await Wallpaper.BuildAsync(monitor) is not { } picture)
            {
                DispatcherQueue.Post(() => { if (_wallSignature == signature) _wallSignature = ""; });
                return;
            }
            DispatcherQueue.Post(() =>
            {
                Steps.Note("new wallpaper");
                WriteableBitmap bitmap = new(picture.Width, picture.Height);
                using (Stream stream = bitmap.PixelBuffer.AsStream()) stream.Write(picture.Pixels);
                bitmap.Invalidate();
                ShowWallpaper(bitmap, picture.Pixels[((picture.Height - 1) * picture.Width * 4)..], picture.Width);
            });
        });
    }

    /// <summary>
    /// A new blurred wallpaper. While the Launchpad is open it fades in over the old one in 300 ms
    /// instead of appearing at once; closed, it just takes its place.
    /// </summary>
    private void ShowWallpaper(ImageSource picture, byte[] bottomRow, int width)
    {
        if (!IsOpen || _closing || _wall.Source == null || !Motion2.Enabled)
        {
            _wall.Source = picture;
            (_wallRow, _wallRowWidth) = (bottomRow, width);
            FillUnderWallpaper();
            AfterFrames(3, RecopyStrip);
            return;
        }
        _wallNext.Source = picture;
        _wallNext.Visibility = Visibility.Visible;
        Motion2.Fade(_wallNext, 0, 0);
        Motion2.Fade(_wallNext, 1, 300, even: true, done: () =>
        {
            if (_wallNext.Source != picture) return;
            _wall.Source = picture;
            (_wallRow, _wallRowWidth) = (bottomRow, width);
            FillUnderWallpaper();
            // A couple of frames for the picture underneath to be drawn before the one on top goes.
            AfterFrames(2, () =>
            {
                if (_wallNext.Source != picture) return;
                _wallNext.Visibility = Visibility.Collapsed;
                _wallNext.Source = null;
                // The bottom row is copied again.
                RecopyStrip();
            });
        });
    }

    /// <summary>Windows' text size as WinUI applies it to a 14-point name (1 at 100%), measured once and again when it changes; null until then.</summary>
    private double? _textScale;

    /// <summary>Kept so its change event keeps coming.</summary>
    private Windows.UI.ViewManagement.UISettings? _uiSettings;

    /// <summary>
    /// How much taller WinUI draws a 14-point line than it would at Windows' usual text size: WinUI makes
    /// small text grow more than large text, so the setting itself (1 to 2.25) isn't the answer. Falls back
    /// to the setting if a line can't be measured.
    /// </summary>
    private double MeasureTextScale()
    {
        if (_uiSettings == null)
        {
            _uiSettings = new Windows.UI.ViewManagement.UISettings();
            _uiSettings.TextScaleFactorChanged += (_, _) => DispatcherQueue.Post(() =>
            {
                _textScale = null;
                RefreshTiles();
            });
        }
        TextBlock scaled = new() { Text = "Ag", FontSize = Tile.LabelSize }, usual = new() { Text = "Ag", FontSize = Tile.LabelSize, IsTextScaleFactorEnabled = false };
        Size room = new(double.PositiveInfinity, double.PositiveInfinity);
        scaled.Measure(room);
        usual.Measure(room);
        return scaled.DesiredSize.Height > 0 && usual.DesiredSize.Height > 0 ? Math.Max(1, scaled.DesiredSize.Height / usual.DesiredSize.Height) : Math.Max(1, _uiSettings.TextScaleFactor);
    }

    /// <summary>Works out every size again from the window's size, and puts every tile in its place.</summary>
    private void Relayout(bool animate = false)
    {
        double w = _root.ActualWidth, h = _root.ActualHeight;
        if (w <= 0 || h <= 0) return;
        (int cols, int rows) = _board.Grid;
        // A screen taller than wide turns the grid too, 7 × 5 becoming 5 × 7, so its rows aren't tall and empty
        // (2 Dec 2026, Gu). A page holds as many either way.
        if (h > w) (cols, rows) = (rows, cols);
        double scale = _root.XamlRoot?.RasterizationScale ?? 1;
        Metrics m = Metrics.For(w, h, scale, cols, rows, _textScale ??= MeasureTextScale());
        bool resized = m != _m;
        // Pictures decoded at the old size are let go (the tiles drawn again below decode them anew): they
        // were kept until Rebuild icons, a second set of every icon after a move to a screen of another size or scale.
        if (_m.W > 0 && (m.Icon != _m.Icon || m.Scale != _m.Scale)) Plates.Forget();
        _m = m;
        SizeSearchBox();
        // In the middle of its row.
        _searchBox.Margin = new Thickness(0, m.SearchTop + (m.SearchRow - SearchHeight) / 2, 0, 0);
        _dots.Margin = new Thickness(0, m.DotsTop - 4, 0, 0);
        LayoutResults();
        if (resized) foreach (Tile tile in _tiles.Values) tile.Tag = null;
        PlaceTiles(animate && !resized);
        if (_openFolder != null) LayoutFolder();
    }

    /// <summary>Every item on the pages gets a tile in its cell; tiles that moved slide there when <paramref name="animate"/>.</summary>
    private void PlaceTiles(bool animate)
    {
        List<List<string>> pages = _board.Layout.Pages;
        int count = pages.Count + (_drag?.ExtraPage == true ? 1 : 0);
        // The page each tile is on, so one that moves to another page slides over from there (9 Dec 2026).
        Dictionary<Tile, int> pageOf = new();
        if (animate)
            for (int q = 0; q < _pages.Count; q++)
                foreach (UIElement child in _pages[q].Children)
                    if (child is Tile t) pageOf[t] = q;
        while (_pages.Count < count)
        {
            Canvas canvas = new() { Background = new SolidColorBrush(Colors.Transparent) };
            _pages.Add(canvas);
            _pagesHost.Children.Add(canvas);
            FollowTracker(canvas, _pages.Count - 1);
        }
        while (_pages.Count > count)
        {
            Canvas last = _pages[^1];
            last.Children.Clear();
            _pages.RemoveAt(_pages.Count - 1);
            _pagesHost.Children.Remove(last);
        }
        foreach (Canvas canvas in _pages)
        {
            canvas.Width = _m.W;
            canvas.Height = _m.H;
        }
        HashSet<string> shown = new(StringComparer.OrdinalIgnoreCase);
        for (int p = 0; p < count; p++)
        {
            List<string> ids = p < pages.Count ? pages[p] : new List<string>();
            List<string?> slots = SlotsFor(p, ids);
            for (int s = 0; s < slots.Count; s++)
            {
                if (slots[s] is not { } id || _board.Get(id) is not { } item) continue;
                shown.Add(id);
                Tile tile = TileFor(item);
                Point at = _m.Cell(s);
                bool visible = s < _m.Capacity;
                double oldX = Canvas.GetLeft(tile), oldY = Canvas.GetTop(tile);
                if (tile.Parent != _pages[p])
                {
                    (tile.Parent as Panel)?.Children.Remove(tile);
                    _pages[p].Children.Add(tile);
                    // Moved forward (or pushed on) across pages: from where it was on its old page.
                    if (visible && pageOf.TryGetValue(tile, out int q))
                        Motion2.SlideFrom(tile, new Vector2((float)((q - p) * _m.W + oldX - at.X), (float)(oldY - at.Y)), further: true);
                }
                else if (animate)
                {
                    // Past a full page, kept out of sight while a dragged icon's gap is on the page: it comes back
                    // from the next page's first place, where it belongs, not from under the grid.
                    if (visible && tile.Opacity == 0)
                    {
                        Point next = _m.Cell(0);
                        Motion2.SlideFrom(tile, new Vector2((float)(_m.W + next.X - at.X), (float)(next.Y - at.Y)));
                    }
                    else if (oldX != at.X || oldY != at.Y) Motion2.SlideFrom(tile, new Vector2((float)(oldX - at.X), (float)(oldY - at.Y)), further: true);
                }
                Canvas.SetLeft(tile, at.X);
                Canvas.SetTop(tile, at.Y);
                tile.Opacity = visible ? (item.Missing ? 0.4 : 1) : 0;
            }
        }
        foreach (string id in _tiles.Keys.Where(id => !shown.Contains(id)).ToList())
        {
            Tile gone = _tiles[id];
            (gone.Parent as Panel)?.Children.Remove(gone);
            _tiles.Remove(id);
        }
        if (_page > LastPage) _page = LastPage;
        UpdateDots();
        // A slide or a swipe in progress keeps going; otherwise the strip sits on the current page (the window's width may have changed).
        if (_slidingTo < 0 && !_viewMoving && _swipe == null && !_held && _glide == null && Math.Abs(_trackerX - _page * _m.W) > 0.5) SetPos(_page);
    }

    private Tile TileFor(Item item)
    {
        if (!_tiles.TryGetValue(item.Id, out Tile? tile))
        {
            tile = new Tile(item.Id);
            tile.Block.Tag = "solid";
            tile.Block.PointerPressed += (_, e) => OnTilePressed(tile, e);
            tile.Block.RightTapped += (_, e) =>
            {
                e.Handled = true;
                ShowItemMenu(tile, e.GetPosition(tile.Block));
            };
            _tiles[item.Id] = tile;
        }
        // Built again only when its size or look changed.
        string look = $"{_m.Icon}|{_m.CellW}|{_m.CellH}|{_board.Settings.Icons}|{AppIcons.Key}|{item.Name}|{item.Icon?.File}|{_board.LookKey(item.Id)}|{item.Missing}|{_board.IsNew(item.Id)}|{FolderLook(item)}";
        if (tile.Tag as string != look)
        {
            tile.Build(_board, item, _m.CellW, _m.CellH, _m.Icon, _m.LabelW, Plain, _m.Scale, text: _m.Text);
            tile.Tag = look;
        }
        return tile;
    }

    private string FolderLook(Item item) =>
        item.Kind == ItemKind.Folder ? string.Join(",", (_board.Folder(item.Id)?.Items ?? new()).Take(Plates.InFolderIcon).Select(id => id + _board.Get(id)?.Icon?.File + _board.LookKey(id))) : "";

    private bool Plain => _board.Settings.Icons == "plain";

    /// <summary>The grid's icon size: the search bar decodes its small icons as this, so they share the grid's pictures.</summary>
    internal double GridIcon => _m.Icon;

    /// <summary>Redraws every tile, after the icon style or the grid changed.</summary>
    public void RefreshTiles()
    {
        foreach (Tile tile in _tiles.Values) tile.Tag = null;
        foreach (Tile tile in _folderTiles.Values) tile.Tag = null;
        _m = default;
        Relayout();
    }

    /// <summary>Some icons were built: only the tiles whose look changed are drawn again.</summary>
    public void IconsChanged()
    {
        if (_m.W <= 0) return;
        Steps.Note("icons");
        PlaceTiles(animate: false);
        if (_openFolder != null) LayoutFolder();
        // A new picture chosen in the icon editor has been built.
        if (Editing)
        {
            FillEditor();
            RefreshEditPreview();
        }
        // Only on a first run can results show before their icons exist.
        if (_resultsShown && _localCount > 0) ShowLocal(_search.Text);
    }

    /// <summary>Runs something once after a wait. The timer exists only for that wait.</summary>
    private Microsoft.UI.Dispatching.DispatcherQueueTimer After(int ms, Action run)
    {
        Microsoft.UI.Dispatching.DispatcherQueueTimer timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(ms);
        timer.IsRepeating = false;
        timer.OnTick(t =>
        {
            t.Stop();
            run();
        });
        timer.Start();
        return timer;
    }

    /// <summary>True when the press landed on nothing: not a tile, the search field, a result, a folder or a dot.</summary>
    private bool IsEmptySpace(object source)
    {
        DependencyObject? node = source as DependencyObject;
        while (node != null && node != _root)
        {
            if (node is FrameworkElement { Tag: "solid" }) return false;
            node = VisualTreeHelper.GetParent(node);
        }
        return true;
    }

    /// <summary>
    /// A press on empty space ends a rename, closes an open folder, or closes the search results.
    /// On the grid itself it is held: let go without moving and the Launchpad closes, drag sideways
    /// and the page follows.
    /// </summary>
    private void OnRootPressed(object sender, PointerRoutedEventArgs e)
    {
        InputSeen();
        if (!IsOpen || _closing || _drag != null || _swipe != null || !IsEmptySpace(e.OriginalSource)) return;
        if (!e.GetCurrentPoint(_root).Properties.IsLeftButtonPressed) return;
        if (SecondOfDoubleClick(e)) return;
        if (_renameBox != null)
        {
            EndRename(save: true);
            return;
        }
        if (Editing) CloseEditor();
        else if (_openFolder != null) CloseFolder();
        else if (_resultsShown) Close();
        else BeginSwipe(e, caught: PagesMoving);
    }

    private void OnRootRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (e.Handled || !IsEmptySpace(e.OriginalSource)) return;
        e.Handled = true;
        if (Editing) CloseEditor();
        else if (_openFolder != null) CloseFolder();
        else ShowSpaceMenu(e.GetPosition(_root));
    }

    /// <summary>Gives the keyboard back to the search field.</summary>
    private void FocusSearch() => _search.Focus(FocusState.Programmatic);

    /// <summary>
    /// A click on a button (Undo, Start, the icon editor's) takes the keyboard from the search field;
    /// it comes back as soon as the mouse button is let go, so typing and Backspace keep working. Not
    /// sooner: a WinUI Button that loses the keyboard while pressed drops the press and never clicks,
    /// which left every button in the icon editor dead. Menus and the rename box keep it while open.
    /// </summary>
    private void OnSearchLostFocus(object sender, RoutedEventArgs e)
    {
        // Pressed: the release, below, brings the keyboard back once the click is done.
        if ((GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0) return;
        DispatcherQueue.Post(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, GiveSearchKeyboard);
    }

    /// <summary>Any press let go, handled or not: the search field takes the keyboard back if a button had it.</summary>
    private void OnRootReleasedAny(object sender, PointerRoutedEventArgs e) =>
        DispatcherQueue.Post(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, GiveSearchKeyboard);

    private void GiveSearchKeyboard()
    {
        if (!IsOpen || _closing || _renameBox != null || PcTypingBox || EditNameFocused || _search.FocusState != FocusState.Unfocused) return;
        if (VisualTreeHelper.GetOpenPopupsForXamlRoot(_root.XamlRoot).Count > 0) return;
        FocusSearch();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        InputSeen();
        // Keys can still arrive while closed, until the keyboard has gone back to another window.
        if (!IsOpen || _closing)
        {
            e.Handled = true;
            return;
        }
        MatchModifiers();
        if (_renameBox != null || PcTypingBox) return;
        if (EditNameFocused)
        {
            EditNameKey(e);
            return;
        }
        bool ctrl = CtrlDown();
        // A folder from the PC: its own arrows, Enter and Backspace (Esc below clears, then closes, as for any folder).
        if (_pc != null && !Editing && _drag == null && _openMenu == null && PcKey(e))
        {
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case VirtualKey.Escape:
                e.Handled = true;
                if (_openMenu != null) _openMenu.Hide();
                else if (_drag != null) CancelDrag();
                else if (Editing && CloseEditorSpectrum()) { }
                else if (Editing) CloseEditor();
                else if (_search.Text.Length > 0)
                {
                    _search.Text = "";
                    FocusSearch();
                }
                // In a PC folder, what is picked is let go first.
                else if (_pc != null && _pc.Tab.Picked.Count > 0) PcPickNone();
                else if (_openFolder != null) CloseFolder();
                else Close();
                break;
            case VirtualKey.Enter:
                e.Handled = true;
                if (Editing) CloseEditor();
                else if (_resultsShown) ActivateResult(ctrl);
                else if (_selected != null && _board.Get(_selected) is { } item)
                {
                    // Only what can be seen: a choice left on another page is let go instead.
                    if (!InView(item.Id)) SelectTile(null);
                    else if (ctrl) OpenLocation(item);
                    else if (HiddenOpen && _folderTiles.ContainsKey(item.Id)) ShowHidden(item.Id);
                    else Launch(item, "");
                }
                break;
            case VirtualKey.Up:
            case VirtualKey.Down:
            case VirtualKey.Left:
            case VirtualKey.Right:
                e.Handled = true;
                if (Editing) NudgeEdit(e.Key);
                else if (_resultsShown) MoveResult(e.Key);
                else MoveTileSelection(e.Key);
                break;
            case VirtualKey.PageUp:
            case VirtualKey.PageDown:
                if (_resultsShown || _openFolder != null || Editing) break;
                e.Handled = true;
                WheelNotch(e.Key == VirtualKey.PageDown ? 1 : -1);
                break;
            case VirtualKey.Menu:
                if (_resultsShown) ShowBreakdown(true);
                break;
        }
    }

    private static bool CtrlDown() =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void OnKeyUp(object sender, KeyRoutedEventArgs e)
    {
        // A Shift, Ctrl or Alt let go: Launchpad's view of it follows the keyboard (see MatchModifiers).
        if (IsOpen) MatchModifiers();
        if (e.Key == VirtualKey.Menu) ShowBreakdown(false);
    }

    /// <summary>With the search box empty, arrow keys move a selection through the page, and on to the next page at its end.</summary>
    private void MoveTileSelection(VirtualKey key)
    {
        List<string> ids = _openFolder != null
            ? FolderSlots().OfType<string>().ToList()
            : _page < _board.Layout.Pages.Count ? _board.Layout.Pages[_page] : new();
        if (ids.Count == 0) return;
        int cols = _openFolder != null ? FolderColumns : _m.Cols;
        int at = _selected == null ? -1 : ids.FindIndex(x => string.Equals(x, _selected, StringComparison.OrdinalIgnoreCase));
        // A folder's items are all in the list, its pages one after another: the first key picks the
        // first item on the page shown (it picked the folder's first item even on its second page,
        // where it couldn't be seen; a review's finding, 26 Nov 2026).
        int perPage = FolderPerPage;
        if (at < 0)
        {
            SelectTile(ids[_openFolder != null ? Math.Clamp(_folderPage * perPage, 0, ids.Count - 1) : 0]);
            return;
        }
        int next = key switch
        {
            VirtualKey.Left => at - 1,
            VirtualKey.Right => at + 1,
            VirtualKey.Up => at - cols,
            _ => at + cols,
        };
        if (_openFolder == null && (next >= ids.Count || next < 0) && key is VirtualKey.Left or VirtualKey.Right)
        {
            int page = _page + (next < 0 ? -1 : 1);
            if (page >= 0 && page < _board.Layout.Pages.Count && _board.Layout.Pages[page] is { Count: > 0 } other)
            {
                GoToPage(page);
                SelectTile(next < 0 ? other[^1] : other[0]);
            }
            return;
        }
        next = Math.Clamp(next, 0, ids.Count - 1);
        // Into another of the folder's pages: that page shows first, so the tile exists to be highlighted.
        if (_openFolder != null && next / perPage != _folderPage)
        {
            _folderPage = next / perPage;
            LayoutFolder();
        }
        SelectTile(ids[next]);
    }

    private void SelectTile(string? id)
    {
        if (_selected != null && FindTile(_selected) is { } old) old.Selected = false;
        _selected = id;
        if (id != null && FindTile(id) is { } tile) tile.Selected = true;
    }

    private Tile? FindTile(string id) => _tiles.GetValueOrDefault(id) ?? _folderTiles.GetValueOrDefault(id);

    /// <summary>The item's tile is showing: on the open panel's page, or on the page in view.</summary>
    private bool InView(string id) => _openFolder != null ? _folderTiles.ContainsKey(id) : _board.Find(id).Page == _page;

    /// <summary>The tile that dipped as its item opened: back to full size once the Launchpad has closed.</summary>
    private Tile? _pressed;

    /// <summary>Darkens the icon being pressed or opened, as macOS does, and lets the one before go.</summary>
    private void Press(Tile? tile)
    {
        if (_pressed == tile) return;
        if (_pressed != null) _pressed.Pressed = false;
        _pressed = tile;
        if (tile != null) tile.Pressed = true;
    }

    /// <summary>The tile an item is shown as right now: among the search results, in the open folder or on the page.</summary>
    private Tile? ShownTile(string id) =>
        _resultsShown ? _resultTiles.GetValueOrDefault(id) : _openFolder != null ? _folderTiles.GetValueOrDefault(id) : _tiles.GetValueOrDefault(id);

    /// <summary>Opens an item: the tile dips, the app starts at once, then the Launchpad closes. Not while it already closes: one open is enough.</summary>
    public void Launch(Item item, string typed)
    {
        if (!IsOpen || _closing) return;
        Steps.Note("open an item");
        if (item.Kind == ItemKind.Folder)
        {
            OpenFolder(item.Id);
            return;
        }
        // A faded item: the Launchpad stays open and says so, with Remove (2 Dec 2026, Gu). Before, it closed
        // and nothing started. A file or folder is looked for first: its drive may be back.
        if (item.Missing && item.Kind == ItemKind.App)
        {
            NotThere(item);
            return;
        }
        if (item.Missing && item.Kind is ItemKind.File or ItemKind.Dir && item.Path != null)
        {
            _ = OpenIfBackAsync(item, typed);
            return;
        }
        // A folder from the PC opens in the panel, as Explorer's Details list (Gu, 10 Dec 2026); with Ctrl, in Explorer.
        if (item.Kind == ItemKind.Dir && item.Path != null && !CtrlDown())
        {
            OpenPcFolder(item);
            return;
        }
        // Dark until the Launchpad has closed.
        Press(ShownTile(item.Id));
        Apps.Launch(item.Id, item.Path, admin: false);
        Usage.Opened(item.Id, typed);
        Seen(item);
        if (item.Path != null && item.Kind != ItemKind.App) Everything.CountRun(item.Path);
        Close(returnFocus: false);
    }

    /// <summary>"Not installed" or "Not found" at the bottom, with Remove (which has Undo, as from the menu).</summary>
    private void NotThere(Item item)
    {
        Steps.Note("open a faded item");
        ShowToast(Strings.Get(item.Kind == ItemKind.App ? "NotInstalled" : "NotFound"), Strings.Get("Remove"),
            () => WithUndo("Removed", () => _board.Remove(item.Id)));
    }

    /// <summary>A faded file or folder, looked for off the window thread (a missing drive can take seconds, so at most 1.5 s): opened if it is back.</summary>
    private async Task OpenIfBackAsync(Item item, string typed)
    {
        string path = item.Path!;
        Task<Dictionary<string, bool?>> look = Task.Run(() => Board.PathFacts(new[] { path }));
        if (await Task.WhenAny(look, Task.Delay(1500)) == look && look.Result.GetValueOrDefault(path) != null)
        {
            _board.RefreshPaths(look.Result);
            if (_board.Get(item.Id) is { Missing: false } back && IsOpen && !_closing) Launch(back, typed);
            return;
        }
        if (IsOpen && !_closing) NotThere(item);
    }

    /// <summary>An app opened for the first time since it was installed loses its dot.</summary>
    private void Seen(Item item)
    {
        if (!_board.Opened(item.Id)) return;
        _board.Save();
        _board.RaiseChanged();
    }

    private void OpenLocation(Item item)
    {
        string? path = item.Path;
        if (path == null) return;
        Apps.ShowInFolder(path);
        Close(returnFocus: false);
    }

    public void ShowToast(string message, string? action = null, Action? run = null) => _toast.Show(message, action, run);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointInt32 point);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    private delegate nint SubclassProc(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data);

    /// <summary>Kept in a field so it isn't collected while Windows holds it.</summary>
    private SubclassProc? _noFrameProc;

    [System.Runtime.InteropServices.DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint window, SubclassProc proc, nuint id, nuint data);

    [System.Runtime.InteropServices.DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint window, uint message, nint wParam, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int cx, int cy, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
