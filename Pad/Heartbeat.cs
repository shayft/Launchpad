using System.Numerics;
using System.Runtime.InteropServices;
using Windows.Graphics;
using WinRT;

namespace Launchpad.Pad;

/// <summary>
/// Keeps the display at its full refresh rate while the Launchpad is open. When nothing on screen
/// changes, this laptop's display slows right down, and the first two frames after that took about
/// 90 ms each: every slide or swipe that began after a still moment showed nothing for about 180 ms
/// and then jumped (measured 19 Nov 2026, 8 slides out of 8). A one-pixel window, almost fully
/// transparent, changes its transparency a little on a timer, so Windows always has something to
/// show and the display never slows down. It is a plain window outside WinUI: an animation inside
/// the Launchpad did the same job but made WinUI draw the whole window on every frame (2.7 s of
/// CPU in 10 s). It never takes clicks or the keyboard.
///
/// Every 30 ms the first frame came within 6–15 ms; every 50, 70 or 100 ms let it wait up to 35, 51
/// or 73 ms. The change is an animation run by Windows' own compositor (the system one, not WinUI's)
/// on a pixel of the window, stepping every 30 ms, so the Launchpad itself does no work while it beats:
/// 6–8 ms of CPU a second against 23–39 ms for a timer here changing the window's transparency, with
/// Windows' compositor no busier (19 Nov 2026). An animation changing on every frame kept Windows'
/// compositor about 11% of a core busier, so it steps. If the compositor can't be reached, the timer
/// does it. After 15 s without input it pauses, so a Launchpad left open costs nothing; the next
/// input starts it again.
///
/// A touchpad swipe goes straight to the compositor, so Launchpad would hear of it only once the
/// pages had moved, too late to wake the display. So while open it also listens to the touchpad
/// itself (raw input): fingers landing start the beat, typically about 80 ms before a swipe moves
/// anything (Gu's flicks, 19 Nov 2026). Each report also says how many fingers touch and the middle
/// of them sideways (<see cref="TouchpadContacts"/>), so the pages hear the fingers lift before
/// Windows' swipe engine does, and at what speed.
/// </summary>
internal sealed class Heartbeat
{
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExTopmost = 0x8, WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExLayered = 0x80000, WsExNoActivate = 0x08000000;
    private const uint WmTimer = 0x0113, WmInput = 0x00FF;
    private const long RestAfterMs = 15000;
    /// <summary>A precision touchpad: HID usage page Digitizer (0x0D), usage Touch Pad (0x05).</summary>
    private const ushort Digitizer = 0x0D, TouchPad = 0x05;
    private const uint RidevRemove = 0x1, RidevInputSink = 0x100;
    private bool _listening;
    private readonly TouchpadContacts _contacts = new();

    /// <summary>Each touchpad report while open: how many fingers touch, the middle of them sideways and the touchpad's clock (see <see cref="TouchpadContacts"/>).</summary>
    public Action<int, double, int>? Fingers;

    private readonly WndProc _proc;
    private nint _window;
    /// <summary>Open: beating, or resting until the next input.</summary>
    private bool _on, _beating, _odd;
    private long _lastInput;
    private RectInt32 _area;
    private readonly uint _interval;
    private Windows.UI.Composition.Compositor? _system;
    private Windows.System.DispatcherQueueController? _systemQueue;
    private Windows.UI.Composition.Desktop.DesktopWindowTarget? _systemTarget;
    private Windows.UI.Composition.SpriteVisual? _dot;
    private Windows.UI.Composition.ScalarKeyFrameAnimation? _pulse;

    public Heartbeat(nint owner, uint intervalMs)
    {
        _interval = intervalMs;
        _proc = OnMessage;
        nint instance = GetModuleHandle(null);
        WindowClass cls = new()
        {
            Size = Marshal.SizeOf<WindowClass>(),
            Proc = Marshal.GetFunctionPointerForDelegate(_proc),
            Instance = instance,
            Background = GetStockObject(4), // black
            ClassName = "Launchpad.Heartbeat",
        };
        RegisterClassEx(ref cls);
        _window = CreateWindowEx(WsExTopmost | WsExTransparent | WsExToolWindow | WsExNoActivate | WsExNoRedirectionBitmap,
            "Launchpad.Heartbeat", "", WsPopup, 0, 0, 1, 1, owner, 0, instance, 0);
        if (_window == 0 || SetUpCompositorPulse()) return;
        // Windows' compositor can't be reached from here: the timer instead, on a layered window of its own.
        PersonalApps.ThisApp.Log("heartbeat: the timer instead of the compositor");
        DestroyWindow(_window);
        _window = CreateWindowEx(WsExTopmost | WsExTransparent | WsExToolWindow | WsExLayered | WsExNoActivate,
            "Launchpad.Heartbeat", "", WsPopup, 0, 0, 1, 1, owner, 0, instance, 0);
        if (_window != 0) SetLayeredWindowAttributes(_window, 0, 1, 2);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);

    private const int WsExNoRedirectionBitmap = 0x00200000;

    /// <summary>
    /// One black pixel drawn by Windows' own compositor (the system one, not WinUI's), whose
    /// transparency steps between 1/255 and 2/255 every 30 ms, over and over: Windows runs the
    /// animation itself, so the Launchpad does no work while it beats.
    /// </summary>
    private bool SetUpCompositorPulse()
    {
        try
        {
            if (Windows.System.DispatcherQueue.GetForCurrentThread() == null)
            {
                DispatcherQueueOptions options = new() { Size = Marshal.SizeOf<DispatcherQueueOptions>(), ThreadType = 2, ApartmentType = 0 };
                if (CreateDispatcherQueueController(options, out nint controller) < 0) return false;
                _systemQueue = Windows.System.DispatcherQueueController.FromAbi(controller);
                Marshal.Release(controller);
            }
            _system = new Windows.UI.Composition.Compositor();
            nint target = DesktopTarget(_system, _window);
            if (target == 0) throw new InvalidOperationException("no desktop window target");
            _systemTarget = Windows.UI.Composition.Desktop.DesktopWindowTarget.FromAbi(target);
            Marshal.Release(target);
            _dot = _system.CreateSpriteVisual();
            _dot.Size = new Vector2(1, 1);
            _dot.Brush = _system.CreateColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0));
            _dot.Opacity = 1 / 255f;
            _systemTarget.Root = _dot;
            _pulse = _system.CreateScalarKeyFrameAnimation();
            // Steps: the value changes only every 30 ms, as the timer did, not on every frame.
            Windows.UI.Composition.CompositionEasingFunction step = _system.CreateStepEasingFunction(1);
            _pulse.InsertKeyFrame(0f, 1 / 255f);
            _pulse.InsertKeyFrame(0.5f, 2 / 255f, step);
            _pulse.InsertKeyFrame(1f, 1 / 255f, step);
            _pulse.Duration = TimeSpan.FromMilliseconds(60);
            _pulse.IterationBehavior = Windows.UI.Composition.AnimationIterationBehavior.Forever;
            return true;
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"heartbeat: {e.Message}");
            _system = null;
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions
    {
        public int Size;
        public int ThreadType;
        public int ApartmentType;
    }

    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);

    /// <summary>
    /// ICompositorDesktopInterop::CreateDesktopWindowTarget (its first method after IUnknown's three), called through the
    /// compositor's own pointer: a precompiled program can't ask for a hand-declared COM interface (7 Dec 2026).
    /// A desktop window target for <paramref name="window"/>, kept on top, or 0.
    /// </summary>
    private static unsafe nint DesktopTarget(Windows.UI.Composition.Compositor compositor, nint window)
    {
        Guid iid = new("29E691FA-4567-4DCA-B319-D0F207EB6807");
        if (Marshal.QueryInterface(((IWinRTObject)compositor).NativeObject.ThisPtr, in iid, out nint interop) < 0) return 0;
        try
        {
            nint target = 0;
            var create = (delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)(*(nint**)interop)[3];
            return create(interop, window, 1, &target) < 0 ? 0 : target;
        }
        finally
        {
            Marshal.Release(interop);
        }
    }

    /// <summary>The Launchpad opened: beat at the top-left pixel of <paramref name="area"/>.</summary>
    public void Start(RectInt32 area)
    {
        _on = true;
        _area = area;
        Listen(true);
        Input();
    }

    /// <summary>Any input while open: keep beating, or start again after a rest.</summary>
    public void Input()
    {
        _lastInput = Environment.TickCount64;
        if (_window == 0 || !_on || _beating) return;
        _beating = true;
        // HWND_TOPMOST, shown, without activating.
        SetWindowPos(_window, -1, _area.X, _area.Y, 1, 1, 0x0010 | 0x0040);
        if (_dot != null && _pulse != null)
        {
            _dot.StartAnimation("Opacity", _pulse);
            // Only to notice 15 s without input.
            SetTimer(_window, 1, 1000, 0);
            return;
        }
        SetTimer(_window, 1, _interval, 0);
    }

    /// <summary>The Launchpad closed.</summary>
    public void Stop()
    {
        _on = false;
        Listen(false);
        Rest();
    }

    /// <summary>Starts or stops hearing the touchpad, unless something else in Launchpad already listens to it.</summary>
    private void Listen(bool on)
    {
        if (_window == 0 || on == _listening) return;
        uint size = (uint)Marshal.SizeOf<RawInputDevice>();
        if (on)
        {
            uint count = 0;
            GetRegisteredRawInputDevices(null, ref count, size);
            RawInputDevice[] taken = new RawInputDevice[count];
            if (count > 0 && GetRegisteredRawInputDevices(taken, ref count, size) == uint.MaxValue) return;
            if (taken.Any(d => d.UsagePage == Digitizer && d.Usage == TouchPad && d.Target != _window))
            {
                PersonalApps.ThisApp.Log("heartbeat: the touchpad is already heard elsewhere in Launchpad");
                return;
            }
        }
        RawInputDevice[] device = [new() { UsagePage = Digitizer, Usage = TouchPad, Flags = on ? RidevInputSink : RidevRemove, Target = on ? _window : 0 }];
        if (RegisterRawInputDevices(device, 1, size)) _listening = on;
        else if (on) PersonalApps.ThisApp.Log($"heartbeat: touchpad not heard ({Marshal.GetLastWin32Error()})");
    }

    private void Rest()
    {
        if (_window == 0 || !_beating) return;
        _beating = false;
        KillTimer(_window, 1);
        _dot?.StopAnimation("Opacity");
        ShowWindow(_window, 0);
    }

    private nint OnMessage(nint window, uint message, nint wParam, nint lParam)
    {
        if (message == WmInput)
        {
            // Fingers on the touchpad. Windows cleans up the report itself.
            try
            {
                Input();
                if (Fingers != null && _contacts.Read(lParam) is int touching and >= 0) Fingers(touching, _contacts.MiddleX, _contacts.Scan);
            }
            catch (Exception e)
            {
                // Out of a window procedure it would end the app (see Safe).
                PersonalApps.Safe.Report(e, "touchpad");
            }
            return DefWindowProc(window, message, wParam, lParam);
        }
        if (message == WmTimer)
        {
            if (Environment.TickCount64 - _lastInput > RestAfterMs)
            {
                Rest();
                return 0;
            }
            if (_dot != null) return 0;
            // Black at 1/255 or 2/255: nothing anyone can see, but a change Windows has to show.
            _odd = !_odd;
            SetLayeredWindowAttributes(window, 0, _odd ? (byte)2 : (byte)1, 2);
            return 0;
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    private delegate nint WndProc(nint window, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public nint Target;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRegisteredRawInputDevices(RawInputDevice[]? devices, ref uint count, uint size);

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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);

    [DllImport("gdi32.dll")]
    private static extern nint GetStockObject(int kind);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    private static extern nuint SetTimer(nint window, nuint id, uint ms, nint proc);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(nint window, nuint id);
}
