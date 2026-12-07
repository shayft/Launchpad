using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace PersonalApps;

/// <summary>
/// The parts of Windows that work while the app has no window showing: its tray icon and its
/// shortcuts. Both report to a small invisible window, so nothing runs until Windows has
/// something to say.
///
/// The icon is one plain symbol with no background: Assets\TrayDark.ico on a light taskbar and
/// Assets\TrayLight.ico on a dark one, switching when Windows does.
/// </summary>
public sealed class Tray
{
    private const int WmHotkey = 0x0312, WmApp = 0x8000, WmSettingChange = 0x001A, WmLButtonUp = 0x0202, WmRButtonUp = 0x0205;
    private const uint ModAlt = 1, ModControl = 2, ModShift = 4, ModWin = 8, ModNoRepeat = 0x4000;
    private const int TrayMessage = WmApp + 1;
    private const uint NimAdd = 0, NimModify = 1, NimDelete = 2, NifMessage = 1, NifIcon = 2, NifTip = 4;

    private static readonly Dictionary<string, uint> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = 0x20, ["Enter"] = 0x0D, ["Tab"] = 0x09, ["Backspace"] = 0x08, ["Delete"] = 0x2E, ["Insert"] = 0x2D,
        ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["Up"] = 0x26, ["Down"] = 0x28, ["Left"] = 0x25, ["Right"] = 0x27,
    };

    private readonly WndProc _proc; // kept alive: Windows holds on to it
    private readonly nint _window;
    private readonly uint _taskbarCreated;
    private readonly Dictionary<int, Action> _hotkeys = new();
    private readonly Dictionary<string, (int Id, uint Mods, uint Key, Action Run)> _shortcuts = new();
    private int _lastId;
    private bool _paused;
    private nint _icon;
    private bool _shown;
    /// <summary>Show was called and Remove wasn't since: Explorer starting again brings the icon back even if adding it failed.</summary>
    private bool _wanted;

    /// <summary>A left click on the tray icon: open the tray panel if the tool has quick switches, else its window.</summary>
    public event Action? Clicked;

    /// <summary>A right click on the tray icon: show the tray menu.</summary>
    public event Action? MenuRequested;

    public Tray()
    {
        _proc = OnMessage;
        nint module = GetModuleHandle(null);
        string className = ThisApp.Name + "Host";
        WindowClass wc = new() { Size = Marshal.SizeOf<WindowClass>(), Proc = _proc, Instance = module, ClassName = className };
        RegisterClassEx(ref wc);
        _window = CreateWindowEx(0, className, ThisApp.Name, 0, 0, 0, 0, 0, 0, 0, module, 0);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    }

    public void Show()
    {
        _wanted = true;
        LoadIcon();
        NotifyData data = Data(NifMessage | NifIcon | NifTip);
        _shown = Shell_NotifyIcon(NimAdd, ref data);
    }

    /// <summary>Call when the app quits, or the icon lingers until the pointer passes over it.</summary>
    public void Remove()
    {
        _wanted = false;
        if (!_shown) return;
        NotifyData data = Data(0);
        Shell_NotifyIcon(NimDelete, ref data);
        _shown = false;
    }

    /// <summary>
    /// A shortcut that works from anywhere, such as "Ctrl+Alt+Space". False when the keys are
    /// already taken by another program, or can't be read.
    /// </summary>
    public bool AddShortcut(string keys, Action run) => SetShortcut(keys, keys, run);

    /// <summary>
    /// Gives the shortcut called <paramref name="name"/> these keys, in place of any it had. False when
    /// the keys are already taken by another program, or can't be read; it then keeps its old keys.
    /// </summary>
    public bool SetShortcut(string name, string keys, Action run)
    {
        if (Parse(keys) is not { } parsed) return false;
        // Another of this app's own shortcuts has these keys. Windows wouldn't say so while they are paused.
        if (_shortcuts.Any(other => other.Key != name && other.Value.Mods == parsed.Mods && other.Value.Key == parsed.Key)) return false;
        bool had = _shortcuts.TryGetValue(name, out (int Id, uint Mods, uint Key, Action Run) old);
        if (had && !_paused) UnregisterHotKey(_window, old.Id);
        int id = ++_lastId;
        if (!RegisterHotKey(_window, id, parsed.Mods | ModNoRepeat, parsed.Key))
        {
            if (had && !_paused) RegisterHotKey(_window, old.Id, old.Mods | ModNoRepeat, old.Key);
            return false;
        }
        // While paused it was only taken to see that it is free. Unpausing takes it for good.
        if (_paused) UnregisterHotKey(_window, id);
        if (had) _hotkeys.Remove(old.Id);
        _hotkeys[id] = run;
        _shortcuts[name] = (id, parsed.Mods, parsed.Key, run);
        return true;
    }

    public void RemoveShortcut(string name)
    {
        if (!_shortcuts.Remove(name, out (int Id, uint Mods, uint Key, Action Run) old)) return;
        if (!_paused) UnregisterHotKey(_window, old.Id);
        _hotkeys.Remove(old.Id);
    }

    /// <summary>
    /// Lets go of every shortcut for a while, then takes them back. For while a new shortcut is
    /// being recorded: otherwise pressing the current one would run it instead.
    /// </summary>
    public void PauseShortcuts(bool pause)
    {
        if (pause == _paused) return;
        _paused = pause;
        foreach ((int id, uint mods, uint key, _) in _shortcuts.Values)
        {
            if (pause) UnregisterHotKey(_window, id);
            else RegisterHotKey(_window, id, mods | ModNoRepeat, key);
        }
    }

    private static (uint Mods, uint Key)? Parse(string keys)
    {
        uint mods = 0, key = 0;
        foreach (string part in keys.Split('+'))
        {
            string p = part.Trim();
            if (p.Equals("Control", StringComparison.OrdinalIgnoreCase) || p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) mods |= ModControl;
            else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase)) mods |= ModAlt;
            else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase)) mods |= ModShift;
            else if (p.Equals("Win", StringComparison.OrdinalIgnoreCase)) mods |= ModWin;
            else if (p.Length == 1 && char.IsAsciiLetterOrDigit(p[0])) key = char.ToUpperInvariant(p[0]);
            else if (p.Length is 2 or 3 && p[0] is 'F' or 'f' && int.TryParse(p[1..], out int f) && f is >= 1 and <= 24) key = (uint)(0x6F + f);
            else if (Named.TryGetValue(p, out uint named)) key = named;
            else return null;
        }
        // A function key may stand alone (ShortcutField allows it); any other key needs Ctrl, Alt, Shift or Win.
        bool functionKey = key is >= 0x70 and <= 0x87;
        return key == 0 || (mods == 0 && !functionKey) ? null : (mods, key);
    }

    private static bool TaskbarIsLight()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
    }

    private void LoadIcon()
    {
        string file = Path.Combine(AppContext.BaseDirectory, "Assets", TaskbarIsLight() ? "TrayDark.ico" : "TrayLight.ico");
        nint icon = LoadImage(0, file, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0x10);
        if (icon == 0) return;
        if (_icon != 0) DestroyIcon(_icon);
        _icon = icon;
    }

    private NotifyData Data(uint flags) =>
        new() { Size = Marshal.SizeOf<NotifyData>(), Window = _window, Id = 1, Flags = flags, CallbackMessage = TrayMessage, Icon = _icon, Tip = ThisApp.Name };

    private nint OnMessage(nint window, uint message, nint wParam, nint lParam)
    {
        try
        {
            Answer(message, wParam, lParam);
        }
        catch (Exception e)
        {
            // Out of a window procedure it would end the app (see Safe).
            Safe.Report(e, "tray");
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    private void Answer(uint message, nint wParam, nint lParam)
    {
        if (message == WmHotkey)
        {
            if (_hotkeys.TryGetValue((int)wParam, out Action? run)) run();
        }
        else if (message == TrayMessage)
        {
            if ((int)lParam == WmLButtonUp) Clicked?.Invoke();
            else if ((int)lParam == WmRButtonUp) MenuRequested?.Invoke();
        }
        // Explorer restarted: the icon has to be added again, also when adding it failed because Explorer was gone just then.
        else if (message == _taskbarCreated && _wanted) Show();
        // Windows switched between light and dark: swap the icon.
        else if (message == WmSettingChange && lParam != 0 && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet" && _shown)
        {
            LoadIcon();
            NotifyData data = Data(NifIcon);
            Shell_NotifyIcon(NimModify, ref data);
        }
    }

    private delegate nint WndProc(nint window, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public int Size, Style;
        public WndProc Proc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? MenuName, ClassName;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData
    {
        public int Size;
        public nint Window;
        public int Id;
        public uint Flags;
        public int CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public int InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WindowClass wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(int exStyle, string className, string name, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint window, int id, uint mods, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadImage(nint instance, string name, uint type, int w, int h, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
