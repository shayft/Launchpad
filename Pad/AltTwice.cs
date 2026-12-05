using System.Runtime.InteropServices;

namespace Launchpad.Pad;

/// <summary>
/// Watches the keyboard for Left Alt or Ctrl tapped twice, all the time it is on, through Windows' raw input
/// to a message-only window on a thread of its own. Raw input only tells Launchpad about each key
/// after the fact: a low-level keyboard hook, tried first, makes every key in Windows wait for
/// Launchpad's answer (a slow one, as after standby, would hold up typing everywhere) and is dropped
/// by Windows without a word after one answer too slow. Nothing runs while no key is pressed.
///
/// Keys typed into a program running as administrator are expected not to reach it (Windows keeps
/// them from programs that aren't): there, only the search bar's own shortcut works.
/// </summary>
internal sealed unsafe class AltTwice
{
    private const uint WmInput = 0x00FF, WmApp = 0x8000, WmOn = WmApp + 1, WmOff = WmApp + 2;
    private const uint RidevInputSink = 0x100, RidevRemove = 0x1, RidInput = 0x10000003;
    private const ushort GenericDesktop = 0x01, Keyboard = 0x06, RiKeyBreak = 0x1, RiKeyE0 = 0x2;
    /// <summary>HWND_MESSAGE: a window that only gets messages, never shown.</summary>
    private const nint MessageOnly = -3;

    private readonly Action<string> _tapped;
    private readonly DoubleTap _alt = DoubleTap.ForLeftAlt(), _ctrl = DoubleTap.ForCtrl();
    private uint _threadId;
    private nint _window;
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
            _window = CreateWindowEx(0, "Message", null, 0, 0, 0, 0, 0, MessageOnly, 0, 0, 0);
            if (_window == 0) PersonalApps.ThisApp.Log($"Alt twice: no window for the keyboard watch ({Marshal.GetLastWin32Error()})");
            // Makes this thread's message queue before anyone posts to it.
            PeekMessage(out _, 0, 0, 0, 0);
            ready.Set();
            while (GetMessage(out Msg msg, 0, 0, 0) > 0)
            {
                if (msg.Message is WmOn or WmOff)
                {
                    Listen(msg.Message == WmOn);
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

    private void Listen(bool on)
    {
        if (_window == 0) return;
        RawInputDevice[] device = [new() { UsagePage = GenericDesktop, Usage = Keyboard, Flags = on ? RidevInputSink : RidevRemove, Target = on ? _window : 0 }];
        if (!RegisterRawInputDevices(device, 1, (uint)sizeof(RawInputDevice)))
            PersonalApps.ThisApp.Log($"Alt twice: the keyboard watch couldn't be {(on ? "set" : "removed")} ({Marshal.GetLastWin32Error()})");
        // Whatever was half done is forgotten.
        if (!on)
        {
            _alt.Key(0, false, 0);
            _ctrl.Key(0, false, 0);
        }
    }

    /// <param name="time">When the key came, in milliseconds since Windows started, as the message has it.</param>
    private void See(nint input, uint time)
    {
        try
        {
            // A keyboard's raw input: a 24-byte header (on 64-bit Windows), then the key.
            byte* buffer = stackalloc byte[64];
            uint size = 64;
            if (GetRawInputData(input, RidInput, buffer, ref size, (uint)sizeof(RawInputHeader)) == unchecked((uint)-1)) return;
            RawInputHeader* header = (RawInputHeader*)buffer;
            if (header->Type != 1) return;
            RawKeyboard* key = (RawKeyboard*)(buffer + sizeof(RawInputHeader));
            // 0xFF: a part of a longer key sequence Windows reports on its own (Pause), not a key.
            if (key->VKey == 0xFF) return;
            int vk = DoubleTap.FromRaw(key->VKey, (key->Flags & RiKeyE0) != 0);
            bool down = (key->Flags & RiKeyBreak) == 0;
            if (_alt.Key(vk, down, time)) _tapped("alt");
            if (_ctrl.Key(vk, down, time)) _tapped("ctrl");
        }
        catch (Exception e)
        {
            PersonalApps.Safe.Report(e, "Alt twice");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage, Usage;
        public uint Flags;
        public nint Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Type, Size;
        public nint Device, WParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawKeyboard
    {
        public ushort MakeCode, Flags, Reserved, VKey;
        public uint Message, ExtraInformation;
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

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(nint input, uint command, byte* data, ref uint size, uint headerSize);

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
