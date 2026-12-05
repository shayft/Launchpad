using System.Runtime.InteropServices;
using Launchpad.Pad;

namespace Launchpad;

/// <summary>
/// LaunchpadKeys.exe: hears Left Alt tapped twice even while a program running as administrator is in
/// front, which Windows keeps from Launchpad itself (Gu, 5 Dec 2026, after seeing Listary do it with
/// helpers of its own). It runs with administrator rights, from C:\Program Files\Launchpad where only
/// an administrator can change it, started at sign-in and by Launchpad through the scheduled task
/// "Launchpad keys" that Settings → General → Over admin windows makes (with Windows' admin prompt).
///
/// It does one thing: it watches the keyboard through raw input and decides with Launchpad's own
/// AltTaps. On a double tap it lets Launchpad come to the front (Windows allows that right after this
/// program's own input, so a mouse move of nothing goes first) and sets the event Launchpad waits on.
/// No key is kept, logged or passed on. It ends when Launchpad sets its stop event: on Quit, or when the
/// switch is turned off. <c>--data folder</c> pairs it with a trial copy, as LaunchpadOpen.exe does.
/// </summary>
internal static unsafe class KeysProgram
{
    private const uint WmInput = 0x00FF, RidevInputSink = 0x100, RidInput = 0x10000003;
    private const ushort RiKeyBreak = 0x1, RiKeyE0 = 0x2;

    private static readonly AltTaps Taps = new();
    private static EventWaitHandle? _tapped;

    [STAThread]
    public static int Main(string[] args)
    {
        string dataDir = args is ["--data", string folder, ..] ? folder : Forwarding.DefaultDataDir;
        string id = Forwarding.Id(dataDir);
        using Mutex only = new(true, $"Local\\{id}-keys", out bool first);
        if (!first) return 0;
        // Made by Launchpad when it starts: at sign-in this may come first, so it waits up to two minutes.
        EventWaitHandle? stop = null;
        for (int i = 0; i < 120 && (_tapped == null || stop == null); i++)
        {
            if (_tapped == null) EventWaitHandle.TryOpenExisting($"Local\\{id}-alttwice", out _tapped);
            if (stop == null) EventWaitHandle.TryOpenExisting($"Local\\{id}-keys-stop", out stop);
            if (_tapped == null || stop == null) Thread.Sleep(1000);
        }
        if (_tapped == null || stop == null) return 1;
        Thread watch = new(Watch) { IsBackground = true, Name = "Left Alt twice" };
        watch.Start();
        // Held open here, the two events last while Launchpad restarts, so a new Launchpad finds them as they were.
        stop.WaitOne();
        return 0;
    }

    /// <summary>Raw input to a window that only gets messages: Windows tells this thread of each key, after the fact.</summary>
    private static void Watch()
    {
        nint window = CreateWindowEx(0, "Message", null, 0, 0, 0, 0, 0, -3, 0, 0, 0);
        RawInputDevice[] device = [new() { UsagePage = 0x01, Usage = 0x06, Flags = RidevInputSink, Target = window }];
        if (window == 0 || !RegisterRawInputDevices(device, 1, (uint)sizeof(RawInputDevice))) return;
        byte* buffer = stackalloc byte[64];
        while (GetMessage(out Msg msg, 0, 0, 0) > 0)
        {
            if (msg.Message == WmInput)
            {
                uint size = 64;
                if (GetRawInputData(msg.LParam, RidInput, buffer, ref size, (uint)sizeof(RawInputHeader)) != unchecked((uint)-1)
                    && ((RawInputHeader*)buffer)->Type == 1)
                {
                    RawKeyboard* key = (RawKeyboard*)(buffer + sizeof(RawInputHeader));
                    if (key->VKey != 0xFF)
                    {
                        int vk = key->VKey == 0x12 ? ((key->Flags & RiKeyE0) != 0 ? 0xA5 : 0xA4) : key->VKey;
                        if (Taps.Key(vk, (key->Flags & RiKeyBreak) == 0, msg.Time)) Tapped();
                    }
                }
            }
            DispatchMessage(ref msg);
        }
    }

    private static void Tapped()
    {
        // The front may be a program running as administrator, over which Launchpad can't come forward by itself.
        Input[] move = { new() { Type = 0, Mouse = new MouseInput { Flags = 0x0001 } } };
        SendInput(1, move, sizeof(Input));
        AllowSetForegroundWindow(-1);
        _tapped?.Set();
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

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx, Dy;
        public uint Data, Flags, Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public MouseInput Mouse;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(uint exStyle, string className, string? name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(nint input, uint command, byte* data, ref uint size, uint headerSize);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg msg, nint window, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessage(ref Msg msg);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
