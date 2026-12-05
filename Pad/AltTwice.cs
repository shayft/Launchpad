using System.Runtime.InteropServices;

namespace Launchpad.Pad;

/// <summary>
/// Watches the keyboard for Left Alt or Ctrl tapped twice, all the time it is on, through Windows' raw input
/// to a message-only window on a thread of its own. Raw input only tells Launchpad about each key
/// after the fact: a low-level keyboard hook, tried first, makes every key in Windows wait for
/// Launchpad's answer (a slow one, as after standby, would hold up typing everywhere) and is dropped
/// by Windows without a word after one answer too slow. Nothing runs while no key is pressed (the
/// mouse is heard only for under a second after a lone Alt or Ctrl).
///
/// Keys typed into a program running as administrator are expected not to reach it (Windows keeps
/// them from programs that aren't): there, only the search bar's own shortcut works, or the helper
/// (LaunchpadKeys.exe). The reading itself is RawTaps, shared with that helper.
/// </summary>
internal sealed class AltTwice
{
    private const uint WmInput = 0x00FF, WmApp = 0x8000, WmOn = WmApp + 1, WmOff = WmApp + 2;
    /// <summary>HWND_MESSAGE: a window that only gets messages, never shown.</summary>
    private const nint MessageOnly = -3;

    private readonly Action<string> _tapped;
    private RawTaps? _taps;
    private uint _threadId;
    private bool _on;

    /// <param name="tapped">Called on the watch's thread with "alt" or "ctrl" when that key was tapped twice: post on, don't work there.</param>
    public AltTwice(Action<string> tapped)
    {
        _tapped = tapped;
        ManualResetEventSlim ready = new();
        Thread thread = new(() =>
        {
            _threadId = GetCurrentThreadId();
            // Windows' own class for message-only windows.
            nint window = CreateWindowEx(0, "Message", null, 0, 0, 0, 0, 0, MessageOnly, 0, 0, 0);
            if (window == 0) PersonalApps.ThisApp.Log($"Alt twice: no window for the keyboard watch ({Marshal.GetLastWin32Error()})");
            else _taps = new RawTaps(window) { Log = m => PersonalApps.ThisApp.Log($"Alt twice: {m}") };
            // Makes this thread's message queue before anyone posts to it.
            PeekMessage(out _, 0, 0, 0, 0);
            ready.Set();
            while (GetMessage(out Msg msg, 0, 0, 0) > 0)
            {
                if (msg.Message is WmOn or WmOff)
                {
                    _taps?.Listen(msg.Message == WmOn);
                    continue;
                }
                if (msg.Message == WmInput) See(msg.LParam, msg.Time);
                // Windows' own handling of WM_INPUT frees what it held.
                DispatchMessage(ref msg);
            }
        }) { IsBackground = true, Name = "Alt twice" };
        thread.Start();
        ready.Wait(1000);
    }

    /// <summary>Watching or not (Settings → General).</summary>
    public bool On
    {
        get => _on;
        set
        {
            _on = value;
            PostThreadMessage(_threadId, value ? WmOn : WmOff, 0, 0);
        }
    }

    /// <param name="time">When the key came, in milliseconds since Windows started, as the message has it.</param>
    private void See(nint input, uint time)
    {
        try
        {
            if (_taps?.Read(input, time) is string key) _tapped(key);
        }
        catch (Exception e)
        {
            PersonalApps.Safe.Report(e, "Alt twice");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Window;
        public uint Message;
        public nint WParam, LParam;
        public uint Time;
        public int X, Y;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(uint exStyle, string className, string? name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg msg, nint window, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out Msg msg, nint window, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessage(ref Msg msg);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint thread, uint message, nint wParam, nint lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
