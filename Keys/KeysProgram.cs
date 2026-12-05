using System.Runtime.InteropServices;
using Launchpad.Pad;

namespace Launchpad;

/// <summary>
/// LaunchpadKeys.exe: hears Left Alt or Ctrl tapped twice even while a program running as administrator
/// is in front, which Windows keeps from Launchpad itself (Gu, 5 Dec 2026, after seeing Listary do it with
/// helpers of its own). It runs with administrator rights, from C:\Program Files\Launchpad where only
/// an administrator can change it, started at sign-in and by Launchpad through the scheduled task
/// "Launchpad keys" that Settings → General → Over admin windows makes (with Windows' admin prompt).
///
/// It does one thing: it watches the keyboard through raw input and decides with Launchpad's own
/// RawTaps and DoubleTap, for both keys, so choosing the other one in Settings needs no new helper; Alt or
/// Ctrl held for a click doesn't count (since 1.1.0). On a double tap it lets Launchpad come to the front
/// (Windows allows that right after this program's own input, so a mouse move of nothing goes first) and
/// sets that key's event; Launchpad acts on the one chosen.
/// No key is kept, logged or passed on. It ends when Launchpad sets its stop event: on Quit, or when the
/// switch is turned off. <c>--data folder</c> pairs it with a trial copy, as LaunchpadOpen.exe does.
/// </summary>
internal static unsafe class KeysProgram
{
    private const uint WmInput = 0x00FF;

    private static EventWaitHandle? _tapped, _ctrlTapped;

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
        // Ctrl's event, made by Launchpad since 5 Dec 2026.
        EventWaitHandle.TryOpenExisting($"Local\\{id}-ctrltwice", out _ctrlTapped);
        Thread watch = new(Watch) { IsBackground = true, Name = "Left Alt or Ctrl twice" };
        watch.Start();
        // Held open here, the two events last while Launchpad restarts, so a new Launchpad finds them as they were.
        stop.WaitOne();
        return 0;
    }

    /// <summary>Raw input to a window that only gets messages: Windows tells this thread of each key, after the fact (RawTaps, as Launchpad reads it).</summary>
    private static void Watch()
    {
        nint window = CreateWindowEx(0, "Message", null, 0, 0, 0, 0, 0, -3, 0, 0, 0);
        if (window == 0) return;
        RawTaps taps = new(window);
        if (!taps.Listen(true)) return;
        while (GetMessage(out Msg msg, 0, 0, 0) > 0)
        {
            if (msg.Message == WmInput)
            {
                string? key = taps.Read(msg.LParam, msg.Time);
                if (key == "alt") Tapped(_tapped);
                else if (key == "ctrl") Tapped(_ctrlTapped);
            }
            DispatchMessage(ref msg);
        }
    }

    private static void Tapped(EventWaitHandle? signal)
    {
        if (signal == null) return;
        // The front may be a program running as administrator, over which Launchpad can't come forward by itself.
        Input[] move = { new() { Type = 0, Mouse = new MouseInput { Flags = 0x0001 } } };
        SendInput(1, move, sizeof(Input));
        AllowSetForegroundWindow(-1);
        signal.Set();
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
    private static extern int GetMessage(out Msg msg, nint window, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessage(ref Msg msg);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
