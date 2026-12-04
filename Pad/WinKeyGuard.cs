using System.Runtime.InteropServices;

namespace Launchpad.Pad;

/// <summary>
/// While the Launchpad is open, the Windows key pressed on its own closes it instead of opening Start
/// (Gu's choice, 24 Nov 2026: Start belongs to a layer Windows keeps above every app, so it would cover
/// the Launchpad). A low-level keyboard hook, on a thread of its own so a busy window thread never
/// delays the keyboard, sees the Windows key go up with no other key since it went down; just before
/// that key-up it sends an unassigned key (0xE8), so Windows takes it for a shortcut and doesn't open
/// Start, and then asks the window to close. Windows-key shortcuts (Win+D, Win+Shift+S) are let
/// through as they are. The hook exists only while the Launchpad is open.
/// </summary>
internal sealed class WinKeyGuard
{
    private const int WhKeyboardLl = 13, WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmSysKeyDown = 0x0104, WmSysKeyUp = 0x0105;
    private const int WmApp = 0x8000, WmInstall = WmApp + 1, WmRemove = WmApp + 2;
    private const ushort Masked = 0xE8;

    private readonly Action _alone;
    private readonly HookProc _proc;
    private uint _threadId;
    private nint _hook;
    private bool _winDown, _other;

    /// <param name="alone">Called on the hook's thread when the Windows key was pressed on its own.</param>
    public WinKeyGuard(Action alone)
    {
        _alone = alone;
        _proc = OnKey;
        ManualResetEventSlim ready = new();
        Thread thread = new(() =>
        {
            _threadId = GetCurrentThreadId();
            // Makes this thread's message queue before anyone posts to it.
            PeekMessage(out _, 0, 0, 0, 0);
            ready.Set();
            while (GetMessage(out Msg msg, 0, 0, 0) > 0)
            {
                if (msg.Message == WmInstall && _hook == 0)
                {
                    _winDown = false;
                    _hook = SetWindowsHookEx(WhKeyboardLl, _proc, GetModuleHandle(null), 0);
                }
                else if (msg.Message == WmRemove && _hook != 0)
                {
                    UnhookWindowsHookEx(_hook);
                    _hook = 0;
                }
            }
        }) { IsBackground = true, Name = "Windows key", Priority = ThreadPriority.AboveNormal };
        thread.Start();
        ready.Wait(1000);
    }

    /// <summary>The Launchpad opened: watch the Windows key.</summary>
    public void Start() => PostThreadMessage(_threadId, WmInstall, 0, 0);

    /// <summary>The Launchpad closed: let the keyboard be.</summary>
    public void Stop() => PostThreadMessage(_threadId, WmRemove, 0, 0);

    private nint OnKey(int code, nint message, nint data)
    {
        try
        {
            if (code >= 0) See(message, data);
        }
        catch (Exception e)
        {
            // Out of a hook it would end the app (see Safe).
            PersonalApps.Safe.Report(e, "Windows key");
        }
        return CallNextHookEx(_hook, code, message, data);
    }

    private void See(nint message, nint data)
    {
        KeyInfo key = Marshal.PtrToStructure<KeyInfo>(data);
        // Its own key aside; keys sent by other programs (a remapping tool, say) count as pressed.
        if (key.Vk != Masked)
        {
            bool win = key.Vk is 0x5B or 0x5C;
            int m = (int)message;
            if (m is WmKeyDown or WmSysKeyDown)
            {
                if (win)
                {
                    if (!_winDown) _other = false;
                    _winDown = true;
                }
                else if (_winDown) _other = true;
            }
            else if (win && m is WmKeyUp or WmSysKeyUp)
            {
                bool alone = _winDown && !_other;
                _winDown = false;
                if (alone)
                {
                    // Before the key-up goes on: Windows now sees Windows+0xE8, a shortcut, not a lone press.
                    Input[] masked =
                    {
                        new() { Type = 1, Key = new KeyInput { Vk = Masked } },
                        new() { Type = 1, Key = new KeyInput { Vk = Masked, Flags = 2 } },
                    };
                    SendInput(2, masked, Marshal.SizeOf<Input>());
                    _alone();
                }
            }
        }
    }

    private delegate nint HookProc(int code, nint message, nint data);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInfo
    {
        public uint Vk, Scan, Flags, Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInput
    {
        public ushort Vk, Scan;
        public uint Flags, Time;
        public nint Extra;
    }

    /// <summary>INPUT with the keyboard member; sized as the union's largest member (the mouse one).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public KeyInput Key;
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

    [DllImport("user32.dll")]
    private static extern nint SetWindowsHookEx(int id, HookProc proc, nint module, uint thread);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg msg, nint window, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out Msg msg, nint window, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint thread, int message, nint wParam, nint lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);
}
