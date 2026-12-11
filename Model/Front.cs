using System.Runtime.InteropServices;
using System.Text;

namespace Launchpad.Model;

/// <summary>
/// Coming to the front, which Windows allows a program only just after its own input, and what is in front when it
/// won't. The search bar opens on a key it only watched (Ctrl or Left Alt twice), so it has no such input of its
/// own: a mouse move of nothing went first, and once in a while Windows still refused (Gu, 11 Dec 2026: "sometimes
/// double click ctrl may stuck and can't open the search box"; three refusals in a row in the log). Now one way
/// after another is tried, and Windows' own panels (Start, search, notifications), which stay above every app,
/// are recognised so they can be closed first.
/// </summary>
internal static class Front
{
    /// <summary>A key no program uses, as the Launchpad's Windows-key guard sends: input Windows never drops, as it may a move of nothing.</summary>
    private const ushort Unassigned = 0xE8;

    /// <summary>Windows' own panels that stay above every app: Start and search, notifications and the calendar, Quick Settings.</summary>
    private static readonly string[] ShellPanels = { "SearchHost.exe", "StartMenuExperienceHost.exe", "ShellExperienceHost.exe", "ShellHost.exe" };

    /// <summary>Brings the window forward, one way after another; true once it is in front.</summary>
    public static bool Take(nint window)
    {
        if (GetForegroundWindow() == window) return true;
        // Allowed already: the admin-windows helper hands the right on before it signals.
        SetForegroundWindow(window);
        if (GetForegroundWindow() == window) return true;
        // This program's own input just before: a mouse move of nothing, then a key no program uses.
        Send(new Input { Type = 0, Mouse = new MouseInput { Flags = 0x0001 } });
        SetForegroundWindow(window);
        if (GetForegroundWindow() == window) return true;
        Send(new Input { Type = 1, Key = new KeyInput { Vk = Unassigned } }, new Input { Type = 1, Key = new KeyInput { Vk = Unassigned, Flags = 0x0002 } });
        SetForegroundWindow(window);
        if (GetForegroundWindow() == window) return true;
        // Joined for a moment to the input of the window in front, as if its own (not with one that has stopped answering).
        nint front = GetForegroundWindow();
        uint theirs = front != 0 ? GetWindowThreadProcessId(front, out _) : 0, mine = GetCurrentThreadId();
        if (theirs != 0 && theirs != mine && !IsHungAppWindow(front) && AttachThreadInput(mine, theirs, true))
        {
            try
            {
                BringWindowToTop(window);
                SetForegroundWindow(window);
            }
            finally
            {
                AttachThreadInput(mine, theirs, false);
            }
        }
        return GetForegroundWindow() == window;
    }

    /// <summary>One of Windows' own panels is in front.</summary>
    public static bool ShellPanelInFront() => ProgramOf(GetForegroundWindow()) is { } file && ShellPanels.Any(name => name.Equals(file, StringComparison.OrdinalIgnoreCase));

    /// <summary>Ctrl, Shift, Alt or either Windows key down on the keyboard.</summary>
    public static bool ModifierHeld() => new[] { 0x11, 0x10, 0x12, 0x5B, 0x5C }.Any(key => (GetAsyncKeyState(key) & 0x8000) != 0);

    /// <summary>What is in front, for the log: its program and its window's class, never its title.</summary>
    public static string Describe()
    {
        nint front = GetForegroundWindow();
        if (front == 0) return "no window";
        StringBuilder name = new(256);
        GetClassName(front, name, name.Capacity);
        return $"{ProgramOf(front) ?? "a program it may not ask (perhaps running as administrator)"}, {name}";
    }

    /// <summary>The file name of the program the window belongs to, or null when Windows won't say.</summary>
    private static string? ProgramOf(nint window)
    {
        if (window == 0) return null;
        GetWindowThreadProcessId(window, out uint pid);
        nint process = OpenProcess(0x1000, false, pid);
        if (process == 0) return null;
        try
        {
            StringBuilder path = new(512);
            int size = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref size) ? Path.GetFileName(path.ToString()) : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static void Send(params Input[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx, Dy;
        public uint Data, Flags, Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInput
    {
        public ushort Vk, Scan;
        public uint Flags, Time;
        public nint Extra;
    }

    /// <summary>INPUT: a mouse or a key, at the size of its largest member.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public MouseInput Mouse;
        [FieldOffset(8)] public KeyInput Key;
    }

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(nint window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint attach, uint to, bool on);

    [DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(nint window);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder name, int size);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, uint id);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(nint process, int flags, StringBuilder path, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
