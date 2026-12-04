using PersonalApps;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace Launchpad.Pad;

/// <summary>
/// What Launchpad did last, for the next copy to read if this one ends without quitting, and being
/// started again when it crashes.
///
/// A failure inside WinUI ends the app before any of its own code runs: the installed Launchpad ended
/// so on 28 Nov 2026 at 13:02, error.log had nothing about it, and nobody noticed. So each step ("open",
/// "menu", never what was typed or opened) and each error, caught or not, is noted in <c>steps.bin</c>
/// beside error.log, a file Windows keeps in memory: noting one takes 0.1 microseconds and writes nothing
/// to the disk itself, and what is in it stays when the app ends. The next copy puts them in error.log.
///
/// Windows starts a program again after a crash or a hang when the program asked for it and had run for
/// a minute (9 to 16 s after the crash, which Windows takes to write its report; measured 1 Dec 2026). Not
/// more than three times an hour, and never when it was quit or ended from Task Manager.
/// </summary>
internal static unsafe class Steps
{
    /// <summary>How Windows starts Launchpad again after a crash.</summary>
    public const string Option = "--crashed";

    private const int Magic = 0x3153504C, Slots = 96, Width = 64, Header = 96, TextAt = 9, MostAgain = 3;

    /// <summary>At the start of the file, as it is in memory.</summary>
    private struct Top
    {
        public int Magic, Running, Process, Next;
        /// <summary>When Windows started, so a copy that ended with Windows isn't taken for a crash.</summary>
        public long Boot;
        public fixed long Again[MostAgain];
    }

    private static MemoryMappedFile? _file;
    private static MemoryMappedViewAccessor? _view;
    private static byte* _at;

    /// <summary>Windows says this number since its start, minus now: the moment it started.</summary>
    private static long Boot => DateTime.UtcNow.Ticks - Environment.TickCount64 * TimeSpan.TicksPerMillisecond;

    /// <summary>
    /// In the copy Windows starts after a crash, before anything else: false when a Launchpad is running
    /// already (started by hand meanwhile, or Windows starting it twice), which this one would only toggle.
    /// Windows starts it while the one that crashed is still going, so that one is waited for.
    /// </summary>
    public static bool MayStart(string[] args)
    {
        if (!args.Contains(Option)) return true;
        int at = Array.IndexOf(args, "--data");
        string data = at >= 0 && at + 1 < args.Length ? args[at + 1] : Forwarding.DefaultDataDir;
        long until = Environment.TickCount64 + 10_000;
        while (Mutex.TryOpenExisting($"Local\\{Forwarding.Id(data)}", out Mutex? running))
        {
            running.Dispose();
            if (Environment.TickCount64 > until) return false;
            Thread.Sleep(50);
        }
        return true;
    }

    /// <summary>Opens the file, and tells error.log how the copy before this one ended if it didn't quit.</summary>
    public static void Start(string folder, bool crashed)
    {
        try
        {
            // Shared, as the copy that crashed may still hold it.
            FileStream open = new(Path.Combine(folder, "steps.bin"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            _file = MemoryMappedFile.CreateFromFile(open, null, Header + Slots * Width, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
            _view = _file.CreateViewAccessor();
            byte* at = null;
            _view.SafeMemoryMappedViewHandle.AcquirePointer(ref at);
            Top* top = (Top*)at;
            if (top->Magic != Magic)
            {
                new Span<byte>(at, Header + Slots * Width).Clear();
                top->Magic = Magic;
            }
            else if (top->Running != 0 && Math.Abs(top->Boot - Boot) < TimeSpan.TicksPerMinute) ThisApp.Log(Told(at, crashed));
            if (crashed)
            {
                // The oldest goes.
                for (int i = 1; i < MostAgain; i++) top->Again[i - 1] = top->Again[i];
                top->Again[MostAgain - 1] = DateTime.UtcNow.Ticks;
            }
            new Span<byte>(at + Header, Slots * Width).Clear();
            top->Next = 0;
            top->Process = Environment.ProcessId;
            top->Boot = Boot;
            top->Running = 1;
            _at = at;
        }
        catch (Exception e)
        {
            // Two copies at once, or a folder that can't be written: without the record.
            ThisApp.Log($"steps: {e.Message}");
        }
        Note(crashed ? "started after a crash" : "started");
        AppDomain.CurrentDomain.FirstChanceException += (_, e) => Note($"! {e.Exception.GetType().Name} {e.Exception.HResult:X8}");
    }

    /// <summary>Asks Windows to start Launchpad again if it crashes: not when that has just happened three times, and not when Windows itself restarts (it starts with Windows anyway).</summary>
    public static void StartAgain()
    {
        if (_at != null && ((Top*)_at)->Again[0] > DateTime.UtcNow.AddHours(-1).Ticks)
        {
            ThisApp.Log($"crashed {MostAgain} times within an hour: not started again after the next one");
            return;
        }
        string arguments = $"{ThisApp.StartupOption} {Option}";
        string[] args = Environment.GetCommandLineArgs();
        int data = Array.IndexOf(args, "--data");
        if (data > 0 && data + 1 < args.Length) arguments = $"--data \"{args[data + 1]}\" {arguments}";
        int result = RegisterApplicationRestart(arguments, NoPatch | NoReboot);
        if (result != 0) ThisApp.Log($"start again after a crash: 0x{result:X8}");
    }

    /// <summary>One step, in a few words.</summary>
    public static void Note(string step)
    {
        if (_at == null) return;
        int n = Interlocked.Increment(ref ((Top*)_at)->Next) - 1;
        byte* slot = _at + Header + (n & 0x7FFFFFFF) % Slots * Width;
        *(long*)slot = DateTime.UtcNow.Ticks;
        ReadOnlySpan<char> text = step.AsSpan(0, Math.Min(step.Length, Width - TextAt));
        slot[TextAt - 1] = (byte)Encoding.ASCII.GetBytes(text, new Span<byte>(slot + TextAt, Width - TextAt));
    }

    /// <summary>Launchpad quits, or Windows is ending: nothing went wrong.</summary>
    public static void Done()
    {
        if (_at != null) ((Top*)_at)->Running = 0;
        UnregisterApplicationRestart();
    }

    private static string Told(byte* at, bool crashed)
    {
        Top* top = (Top*)at;
        List<(long When, string What)> steps = new();
        for (int i = 0; i < Slots; i++)
        {
            byte* slot = at + Header + i * Width;
            if (*(long*)slot is > 0 and var when) steps.Add((when, Encoding.ASCII.GetString(slot + TextAt, Math.Min((int)slot[TextAt - 1], Width - TextAt))));
        }
        steps.Sort((a, b) => a.When.CompareTo(b.When));
        StringBuilder text = new($"the copy before this one (process {top->Process}) ended without quitting{(crashed ? ", and Windows started this one" : "")}; its last steps:");
        foreach ((long when, string what) in steps.TakeLast(40)) text.Append($"{Environment.NewLine}    {new DateTime(when, DateTimeKind.Utc).ToLocalTime():MM-dd HH:mm:ss.fff} {what}");
        return text.ToString();
    }

    private const int NoPatch = 4, NoReboot = 8;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterApplicationRestart(string arguments, int flags);

    [DllImport("kernel32.dll")]
    private static extern int UnregisterApplicationRestart();
}
