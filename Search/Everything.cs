using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Launchpad.Search;

/// <summary>One file or folder Everything found.</summary>
public sealed record Hit(string Name, string Folder, bool IsFolder, DateTime Modified, int RunCount)
{
    /// <summary>Made once: a search reads it several times for each of hundreds of hits.</summary>
    public string FullPath { get; } = Folder.Length == 0 ? Name : Path.Combine(Folder, Name);
}

/// <summary>
/// Talks to Everything 1.4 through its window messages, the same ones its SDK DLL sends, so no DLL
/// is needed. Its search client has to be running; its service alone doesn't answer. Everything
/// answers one query at a time (sending them side by side from several windows was no faster), so
/// the queries go one after another on a thread of their own, which sleeps until there is
/// something to ask.
/// </summary>
internal static unsafe class Everything
{
    private const int WmCopyData = 0x004A;
    private const uint Query2W = 18, IncRunCountW = 24, WmUser = 0x400, IpcIsDbLoaded = 401;
    private const uint RequestName = 0x1, RequestPath = 0x2, RequestFullPath = 0x4, RequestSize = 0x10, RequestCreated = 0x20,
        RequestModified = 0x40, RequestAccessed = 0x80, RequestAttributes = 0x100, RequestFileList = 0x200, RequestRunCount = 0x400;
    public const int SortName = 1, SortModifiedNewest = 14;

    private static readonly BlockingCollection<Action> Jobs = new();
    private static readonly AutoResetEvent Wake = new(false);
    private static WndProc? _proc;
    private static nint _window;
    private static uint _expected;
    /// <summary>The answer to the query asked, read as it came (see <see cref="OnMessage"/>): null if it couldn't be read.</summary>
    private static List<Hit>? _answer;
    private static bool _answered;
    private static readonly nint[] WakeHandle = { Wake.SafeWaitHandle.DangerousGetHandle() };

    /// <summary>How long queries have waited for Everything's index to load, in milliseconds, since Launchpad started (for the log).</summary>
    public static long LoadingMs { get; private set; }

    public static bool IsRunning => Window() != 0;

    /// <summary>
    /// The window Everything answers on: 1.4's, or 1.5's, whose name carries its instance ("1.5a" unless
    /// set otherwise). Both answer the same messages. Only 1.4's was looked for until 2 Dec 2026, so with
    /// 1.5 This PC said Everything wasn't running.
    /// </summary>
    private static nint Window()
    {
        foreach (string name in WindowNames)
        {
            nint window = FindWindow(name, null);
            if (window != 0) return window;
        }
        return 0;
    }

    private static readonly string[] WindowNames = { "EVERYTHING_TASKBAR_NOTIFICATION", "EVERYTHING_TASKBAR_NOTIFICATION_(1.5a)" };

    /// <summary>When Launchpad last started Everything itself (milliseconds since Windows started).</summary>
    private static long _startedAt = -1_000_000;

    /// <summary>True when Everything's window is there but Windows didn't let a message through: it runs as administrator.</summary>
    public static bool Refused { get; private set; }

    /// <summary>
    /// A search needs Everything: if it isn't running, Launchpad starts it in the background, as a
    /// normal (not administrator) program, so it always answers. True while it runs or is starting;
    /// false when it can't be found, or was started less than a minute ago and didn't come up.
    /// </summary>
    public static bool EnsureRunning()
    {
        if (IsRunning) return true;
        long since = Environment.TickCount64 - _startedAt;
        if (since < 10_000) return true;
        if (since < 60_000) return false;
        return StartNow();
    }

    /// <summary>
    /// Starts Everything now, for the Start button too. False when it can't be found. Off the window
    /// thread: just after signing in, starting a program can hold the caller up.
    /// </summary>
    public static bool StartNow()
    {
        if (ExePath() == null) return false;
        _startedAt = Environment.TickCount64;
        Task.Run(Start);
        return true;
    }

    static Everything()
    {
        Thread thread = new(Loop) { IsBackground = true, Name = "everything" };
        thread.Start();
    }

    /// <summary>
    /// Up to <paramref name="max"/> results, or null when Everything isn't there or didn't answer.
    /// A query whose text was changed isn't sent, or isn't waited for any longer, and gives no results:
    /// Everything drops it when the next one comes (4 ms to the new answer instead of 150, measured).
    /// </summary>
    public static Task<List<Hit>?> QueryAsync(string search, int sort, int max, Func<bool>? stale = null)
    {
        TaskCompletionSource<List<Hit>?> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Jobs.Add(() =>
        {
            List<Hit>? hits = null;
            try
            {
                hits = Query(search, sort, max, stale);
            }
            catch (Exception e)
            {
                PersonalApps.ThisApp.Log($"everything: {e}");
            }
            // Always answered, or the search that asked would wait for ever.
            done.SetResult(hits);
        });
        Wake.Set();
        return done.Task;
    }

    /// <summary>Tells Everything a file was opened, so its own run count learns as well.</summary>
    public static void CountRun(string path)
    {
        Jobs.Add(() =>
        {
            nint everything = Window();
            if (everything != 0) Send(everything, IncRunCountW, [], path);
        });
        Wake.Set();
    }

    /// <summary>
    /// Hands Everything a request as its SDK lays it out: the numbers of its header, then the text with a closing null.
    /// True when Everything took it. Windows copies it across while it is sent, so it can be on the stack.
    /// </summary>
    private static bool Send(nint everything, uint request, ReadOnlySpan<int> header, string text)
    {
        int size = header.Length * 4 + (text.Length + 1) * 2;
        Span<byte> message = size <= 2048 ? stackalloc byte[size] : new byte[size];
        MemoryMarshal.AsBytes(header).CopyTo(message);
        Encoding.Unicode.GetBytes(text, message[(header.Length * 4)..]);
        message[^2..].Clear();
        fixed (byte* p = message)
        {
            CopyData data = new() { Data = (nint)request, Size = size, Pointer = (nint)p };
            return SendMessageTimeout(everything, WmCopyData, _window, ref data, 2, 1000, out nint accepted) != 0 && accepted != 0;
        }
    }

    /// <summary>Everything.exe, from where it was installed.</summary>
    public static string? ExePath()
    {
        if (_exe != null && File.Exists(_exe)) return _exe;
        _exe = FindExe() ?? RunningExe();
        return _exe;
    }

    /// <summary>The program behind Everything's window: a portable copy, found nowhere else, while it runs.</summary>
    private static string? RunningExe()
    {
        nint window = Window();
        if (window == 0 || GetWindowThreadProcessId(window, out uint id) == 0) return null;
        try
        {
            using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById((int)id);
            return process.MainModule?.FileName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    /// <summary>The names Everything's program has: 1.4's, and 1.5's 64-bit one.</summary>
    private static readonly string[] ExeNames = { "Everything.exe", "Everything64.exe" };

    private static string? _exe;

    private static string? FindExe()
    {
        // Everything's service names the exe it runs: "C:\Program Files\Everything\Everything.exe" -svc.
        using (RegistryKey? service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Everything"))
        {
            if (service?.GetValue("ImagePath") is string image && image.Split('"', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() is { } exe
                && ExeNames.Any(n => exe.EndsWith(n, StringComparison.OrdinalIgnoreCase)) && File.Exists(exe)) return exe;
        }
        foreach (RegistryKey root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using RegistryKey? uninstall = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
            if (uninstall == null) continue;
            foreach (string name in uninstall.GetSubKeyNames())
            {
                using RegistryKey? app = uninstall.OpenSubKey(name);
                if (app?.GetValue("DisplayName") is string display && display.StartsWith("Everything", StringComparison.OrdinalIgnoreCase)
                    && app.GetValue("InstallLocation") is string folder)
                {
                    foreach (string exeName in ExeNames)
                        if (Path.Combine(folder, exeName) is { } exe && File.Exists(exe)) return exe;
                }
            }
        }
        foreach (string folder in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            foreach (string sub in new[] { "Everything", "Everything 1.5a" })
                foreach (string name in ExeNames)
                    if (Path.Combine(folder, sub, name) is { } guess && File.Exists(guess)) return guess;
        return null;
    }

    /// <summary>Starts Everything's search client in the background.</summary>
    public static bool Start() => Run("-startup");

    /// <summary>Hands the text to Everything's own window.</summary>
    public static bool OpenWindow(string text) => Run($"-search \"{text.Replace("\"", "")}\"");

    private static bool Run(string arguments)
    {
        string? exe = ExePath();
        if (exe == null) return false;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, arguments) { UseShellExecute = true });
            return true;
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"everything start: {e.Message}");
            return false;
        }
    }

    private static void Loop()
    {
        _proc = OnMessage;
        nint module = GetModuleHandle(null);
        WindowClass wc = new() { Size = Marshal.SizeOf<WindowClass>(), Proc = _proc, Instance = module, ClassName = "LaunchpadEverythingReply" };
        RegisterClassEx(ref wc);
        // A message-only window: it receives Everything's replies and is never shown.
        _window = CreateWindowEx(0, "LaunchpadEverythingReply", "", 0, 0, 0, 0, 0, -3, 0, module, 0);
        // Lets Everything answer even when it runs as administrator.
        ChangeWindowMessageFilterEx(_window, WmCopyData, 1, 0);
        while (true)
        {
            // Sleeps until a job arrives or a message does; messages are always answered, so Everything never waits on us.
            MsgWaitForMultipleObjects(1, WakeHandle, false, 0xFFFFFFFF, 0x04FF);
            Pump();
            while (Jobs.TryTake(out Action? job))
            {
                try
                {
                    job();
                }
                catch (Exception e)
                {
                    PersonalApps.ThisApp.Log($"everything: {e}");
                }
            }
        }
    }

    private static void Pump()
    {
        while (PeekMessage(out Msg msg, 0, 0, 0, 1))
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
    }

    private static List<Hit>? Query(string search, int sort, int max, Func<bool>? stale)
    {
        bool Stale() => stale?.Invoke() == true;
        if (Stale()) return new();
        nint everything = Window();
        if (everything == 0) return null;
        // An Everything that has only just started answers once its index has loaded. Usually that is
        // 0.4 s; when Windows' list of changed files (32 MB a drive) no longer reaches back to when
        // Everything last ran, as after a restart, it reads both drives again: 9.4 s (measured 1 Dec 2026).
        long began = Environment.TickCount64;
        while (true)
        {
            if (SendMessageTimeout(everything, WmUser, (nint)IpcIsDbLoaded, 0, 2, 500, out nint loaded) == 0)
            {
                // Access denied: Everything runs as administrator and Windows keeps a normal program's messages out.
                Refused = Marshal.GetLastWin32Error() == 5;
                if (Refused) return null;
                break;
            }
            Refused = false;
            if (loaded != 0 || Environment.TickCount64 - began > 120_000) break;
            MsgWaitForMultipleObjects(1, WakeHandle, false, 50, 0x04FF);
            Pump();
            if (Stale())
            {
                LoadingMs += Environment.TickCount64 - began;
                return new();
            }
        }
        LoadingMs += Environment.TickCount64 - began;
        // No attributes: Everything doesn't index them unless told to, so it read each result's from the
        // disk, up to 800 per keystroke, about half the time of a new word (measured 24 Nov
        // 2026). Hidden and system files are left out by Launchpad, for the rows it can show
        // (Ranker.SearchAsync). No sizes either: nothing reads them.
        uint flags = RequestName | RequestPath | RequestModified | RequestRunCount;
        uint id = ++_expected;
        _answer = null;
        _answered = false;
        if (!Send(everything, Query2W, [(int)_window, (int)id, 0, 0, max, (int)flags, sort], search)) return null;
        // The wake-up for a newer search ends the wait as well; it is never lost, as the loop takes
        // every job there is before it sleeps.
        long deadline = Environment.TickCount64 + 8000;
        while (!_answered)
        {
            long left = deadline - Environment.TickCount64;
            if (left <= 0 || Stale())
            {
                // An answer that still comes isn't for the next query, and isn't kept.
                _expected++;
                return left <= 0 ? null : new();
            }
            MsgWaitForMultipleObjects(1, WakeHandle, false, (uint)Math.Min(left, 100), 0x04FF);
            Pump();
        }
        List<Hit>? answer = _answer;
        _answer = null;
        _answered = false;
        return answer;
    }

    /// <summary>
    /// Everything's answer, read where Windows put it while Everything waits (a fraction of a millisecond), rather than
    /// copied first: an answer is tens of kilobytes, hundreds for Show more.
    /// </summary>
    private static nint OnMessage(nint window, uint message, nint wParam, nint lParam)
    {
        CopyData* data = (CopyData*)lParam;
        if (message != WmCopyData || data->Data != _expected || data->Size <= 0) return DefWindowProc(window, message, wParam, lParam);
        try
        {
            _answer = Parse(new ReadOnlySpan<byte>((void*)data->Pointer, data->Size));
        }
        catch (Exception e)
        {
            // Out of a window procedure it would end the app; the search gets no answer, as when it isn't read.
            PersonalApps.ThisApp.Log($"everything: {e}");
        }
        _answered = true;
        return 1;
    }

    /// <summary>How many Everything found in all for the last answer, more than it sent when they were over the most asked (for the tests).</summary>
    public static int LastTotal { get; private set; }

    private static readonly long LatestFileTime = DateTime.MaxValue.ToFileTimeUtc();

    private static List<Hit> Parse(ReadOnlySpan<byte> b)
    {
        LastTotal = (int)BitConverter.ToUInt32(b);
        uint count = BitConverter.ToUInt32(b[4..]);
        uint flags = BitConverter.ToUInt32(b[12..]);
        List<Hit> hits = new((int)count);
        for (int i = 0; i < count; i++)
        {
            int at = 20 + i * 8;
            uint itemFlags = BitConverter.ToUInt32(b[at..]);
            int p = (int)BitConverter.ToUInt32(b[(at + 4)..]);
            string name = "", folder = "";
            long modified = 0;
            int runs = 0;
            if ((flags & RequestName) != 0) name = Text(b, ref p);
            if ((flags & RequestPath) != 0) folder = Text(b, ref p);
            if ((flags & RequestFullPath) != 0) Text(b, ref p);
            if ((flags & RequestSize) != 0) p += 8;
            if ((flags & RequestCreated) != 0) p += 8;
            if ((flags & RequestModified) != 0) { modified = BitConverter.ToInt64(b[p..]); p += 8; }
            if ((flags & RequestAccessed) != 0) p += 8;
            if ((flags & RequestAttributes) != 0) p += 4;
            if ((flags & RequestFileList) != 0) Text(b, ref p);
            if ((flags & RequestRunCount) != 0) { runs = (int)BitConverter.ToUInt32(b[p..]); p += 4; }
            DateTime when = modified > 0 && modified < LatestFileTime ? DateTime.FromFileTimeUtc(modified).ToLocalTime() : DateTime.MinValue;
            hits.Add(new Hit(name, folder, (itemFlags & 1) != 0, when, runs));
        }
        return hits;
    }

    private static string Text(ReadOnlySpan<byte> b, ref int p)
    {
        int length = (int)BitConverter.ToUInt32(b[p..]);
        string s = Encoding.Unicode.GetString(b.Slice(p + 4, length * 2));
        p += 4 + (length + 1) * 2;
        return s;
    }

    private delegate nint WndProc(nint window, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct CopyData
    {
        public nint Data;
        public int Size;
        public nint Pointer;
    }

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

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Window;
        public uint Message;
        public nint WParam, LParam;
        public uint Time;
        public int X, Y;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint window, uint message, nint wParam, ref CopyData lParam, uint flags, uint timeout, out nint result);

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    private static extern nint SendMessageTimeout(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WindowClass wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(int exStyle, string className, string name, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilterEx(nint window, uint message, uint action, nint filterStatus);

    [DllImport("user32.dll")]
    private static extern uint MsgWaitForMultipleObjects(uint count, nint[] handles, bool waitAll, uint milliseconds, uint wakeMask);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PeekMessage(out Msg msg, nint window, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg msg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DispatchMessage(ref Msg msg);
}
