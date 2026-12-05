using System.Runtime.InteropServices;

namespace Launchpad.Pad;

/// <summary>
/// Windows' raw input read for Left Alt or Ctrl tapped twice, by Launchpad (AltTwice) and LaunchpadKeys.exe
/// alike, on a thread with a message-only window. The keyboard is heard all the time it is on. The mouse is
/// heard only while a double tap may be on its way, under a second after a lone Alt or Ctrl, so that Ctrl+click
/// twice (picking two files) or Alt+click twice (two cursors in an editor) isn't taken for one (found 5 Dec
/// 2026): heard all the time, every move of the mouse would wake the watch.
/// </summary>
internal sealed unsafe class RawTaps
{
    private const uint RidevInputSink = 0x100, RidevRemove = 0x1, RidInput = 0x10000003;
    private const ushort GenericDesktop = 0x01, Mouse = 0x02, Keyboard = 0x06;
    private const uint TypeMouse = 0, TypeKeyboard = 1;
    private const ushort RiKeyBreak = 0x1, RiKeyE0 = 0x2;
    /// <summary>Any of the five buttons going down, and the wheel either way.</summary>
    private const ushort ButtonsDownAndWheels = 0x0001 | 0x0004 | 0x0010 | 0x0040 | 0x0100 | 0x0400 | 0x0800;

    public readonly DoubleTap Alt = DoubleTap.ForLeftAlt(), Ctrl = DoubleTap.ForCtrl();
    private readonly nint _window;
    private bool _mouse, _mouseTaken;

    /// <summary>Where a problem is written down: Launchpad's log, nowhere in the helper.</summary>
    public Action<string>? Log { get; init; }

    public RawTaps(nint window) => _window = window;

    /// <summary>Hears the keyboard, or stops; stopped, whatever was half done is forgotten. False when Windows refused.</summary>
    public bool Listen(bool on)
    {
        bool done = Register(Keyboard, on);
        if (!done) Log?.Invoke($"the keyboard watch couldn't be {(on ? "set" : "removed")} ({Marshal.GetLastWin32Error()})");
        if (!on)
        {
            Alt.Other();
            Ctrl.Other();
            WatchMouse(false);
        }
        return done;
    }

    /// <summary>A WM_INPUT message: "alt" or "ctrl" when that key was just tapped twice, otherwise null.</summary>
    /// <param name="time">When it came, in milliseconds since Windows started, as the message has it.</param>
    public string? Read(nint input, uint time)
    {
        // A header of 24 bytes (on 64-bit Windows), then the key or the mouse's 24.
        byte* buffer = stackalloc byte[64];
        uint size = 64;
        if (GetRawInputData(input, RidInput, buffer, ref size, (uint)sizeof(RawInputHeader)) == unchecked((uint)-1)) return null;
        RawInputHeader* header = (RawInputHeader*)buffer;
        string? tapped = null;
        if (header->Type == TypeKeyboard)
        {
            RawKeyboard* key = (RawKeyboard*)(buffer + sizeof(RawInputHeader));
            // 0xFF: a part of a longer key sequence Windows reports on its own (Pause), not a key.
            if (key->VKey != 0xFF)
            {
                int vk = DoubleTap.FromRaw(key->VKey, (key->Flags & RiKeyE0) != 0);
                bool down = (key->Flags & RiKeyBreak) == 0;
                if (Alt.Key(vk, down, time)) tapped = "alt";
                if (Ctrl.Key(vk, down, time)) tapped = "ctrl";
            }
        }
        else if (header->Type == TypeMouse && (((RawMouse*)(buffer + sizeof(RawInputHeader)))->ButtonFlags & ButtonsDownAndWheels) != 0)
        {
            Alt.Other();
            Ctrl.Other();
        }
        // A button held through both taps, as when Ctrl is tapped in a drag to copy and back: no tap either.
        if (tapped != null && (Held(0x01) || Held(0x02) || Held(0x04))) tapped = null;
        WatchMouse(Alt.Waiting(time) || Ctrl.Waiting(time));
        return tapped;
    }

    /// <summary>The left, right or middle button is down now.</summary>
    private static bool Held(int button) => (GetAsyncKeyState(button) & 0x8000) != 0;

    /// <summary>Hears the mouse or stops, unless something else in this program already hears it (raw input is one window per kind of device).</summary>
    private void WatchMouse(bool on)
    {
        if (on == _mouse || (on && _mouseTaken)) return;
        nint? holder = Holder(Mouse);
        if (on && holder is { } other && other != _window)
        {
            _mouseTaken = true;
            Log?.Invoke("the mouse is already heard elsewhere in this program: Ctrl or Alt held for a click can't be told apart");
            return;
        }
        // Stopped only if it is still this window's: what something else registered since stays.
        if (on || holder == _window) Register(Mouse, on);
        _mouse = on;
    }

    private bool Register(ushort usage, bool on)
    {
        RawInputDevice device = new() { UsagePage = GenericDesktop, Usage = usage, Flags = on ? RidevInputSink : RidevRemove, Target = on ? _window : 0 };
        return RegisterRawInputDevices(&device, 1, (uint)sizeof(RawInputDevice));
    }

    /// <summary>The window this program's raw input of that kind goes to, or null when none.</summary>
    private static nint? Holder(ushort usage)
    {
        const int Most = 16;
        RawInputDevice* devices = stackalloc RawInputDevice[Most];
        uint count = Most;
        uint found = GetRegisteredRawInputDevices(devices, ref count, (uint)sizeof(RawInputDevice));
        if (found == uint.MaxValue) return null;
        for (int i = 0; i < found; i++)
            if (devices[i].UsagePage == GenericDesktop && devices[i].Usage == usage) return devices[i].Target;
        return null;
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

    /// <summary>RAWMOUSE: the button flags sit after two bytes of padding, where Windows' union of a ULONG puts them.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct RawMouse
    {
        public ushort Flags, Padding, ButtonFlags, ButtonData;
        public uint RawButtons;
        public int LastX, LastY;
        public uint ExtraInformation;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RawInputDevice* devices, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRegisteredRawInputDevices(RawInputDevice* devices, ref uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(nint input, uint command, byte* data, ref uint size, uint headerSize);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
