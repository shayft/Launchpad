using Microsoft.UI.Dispatching;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace PersonalApps;

/// <summary>What this app is called and where it keeps its files. Call Init once, first thing at startup.</summary>
public static class ThisApp
{
    private static Mutex? _single;

    public static string Name { get; private set; } = "App";

    /// <summary>The folder for this app's own files: %AppData%\Name, or a test folder during a test run.</summary>
    public static string DataDir { get; private set; } = "";

    public static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    /// <summary>What Start with Windows puts after the app's path, so the app can tell that start from one by hand.</summary>
    public const string StartupOption = "--startup";

    /// <summary>
    /// True when Windows started the app at sign-in. A tool with a tray icon then starts in the
    /// tray, with no window.
    /// </summary>
    public static bool StartedByWindows { get; private set; }

    /// <summary>
    /// Starting the app with this makes the copy that is already running quit, and does nothing else.
    /// It is how a build script or a test closes a tool whose window only hides when closed.
    /// </summary>
    public const string QuitOption = "--quit";

    private static bool _askedToQuit;

    // Options for a test run, from the command line. They last for that run and never reach the real settings:
    //   --page Name   --theme system|light|dark   --lang en|zh   --color Blue|Purple|...
    //   --size 1040x1500 (the window's size; taller than the screen is fine for a picture)
    // One more option is not a test run by itself:
    //   --data folder   keeps this run's files in that folder and counts as a different app. Alone, the app
    //                   behaves as usual, which is how to try the tray icon, the shortcuts and the window's
    //                   memory without touching the real settings.
    /// <summary>
    /// True when a test option was given. A test run adds no tray icon, takes no shortcuts, and opens
    /// its window at a set size instead of where it was last.
    /// </summary>
    public static bool IsTestRun { get; private set; }
    public static string? TestPage { get; private set; }
    public static (int Width, int Height)? TestSize { get; private set; }
    public static string? TestTheme { get; private set; }
    public static string? TestLanguage { get; private set; }
    public static string? TestColor { get; private set; }

    public static void Init(string name, string[] args)
    {
        Name = name;
        // The first one is the app's own path.
        List<string> options = args.Skip(1).ToList();
        StartedByWindows = options.Remove(StartupOption);
        _askedToQuit = options.Remove(QuitOption);
        string? data = null;
        for (int i = 0; i + 1 < options.Count; i += 2)
        {
            string value = options[i + 1];
            switch (options[i])
            {
                case "--page": TestPage = value; break;
                case "--theme": TestTheme = value; break;
                case "--lang": TestLanguage = value; break;
                case "--color": TestColor = value; break;
                case "--data": data = value; break;
                case "--size":
                    string[] size = value.Split('x');
                    if (size.Length == 2 && int.TryParse(size[0], out int w) && int.TryParse(size[1], out int h)) TestSize = (w, h);
                    break;
            }
        }
        IsTestRun = TestPage != null || TestTheme != null || TestLanguage != null || TestColor != null || TestSize != null;
        string usual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), name);
        DataDir = data ?? (IsTestRun ? Path.Combine(Path.GetTempPath(), name + "-test") : usual);
        HasOwnDataFolder = !DataDir.Equals(usual, StringComparison.OrdinalIgnoreCase);
        Directory.CreateDirectory(DataDir);
    }

    /// <summary>A test run, or a run with --data: its files are elsewhere, and it leaves Windows' own lists (startup, Start menu) alone.</summary>
    public static bool HasOwnDataFolder { get; private set; }

    /// <summary>
    /// False when this copy should exit at once: the app is already running, and that copy was told
    /// to come to the front, or to quit if this one was started with QuitOption.
    /// A run with its own data folder counts as a different app.
    /// </summary>
    public static bool TakeSingleInstance(Action onSecondStart, Action onQuit)
    {
        string id = Name + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(DataDir.ToLowerInvariant())))[..16];
        _single = new Mutex(true, $"Local\\{id}", out bool first);
        EventWaitHandle wake = new(false, EventResetMode.AutoReset, $"Local\\{id}-open");
        EventWaitHandle quit = new(false, EventResetMode.AutoReset, $"Local\\{id}-quit");
        if (!first)
        {
            (_askedToQuit ? quit : wake).Set();
            return false;
        }
        // Asked to quit a copy that isn't running: there is nothing to do.
        if (_askedToQuit) return false;
        DispatcherQueue queue = DispatcherQueue.GetForCurrentThread();
        // Sleeps until another copy starts, so it costs nothing while idle.
        Thread waiter = new(() =>
        {
            while (true)
            {
                bool wantsQuit = WaitHandle.WaitAny(new WaitHandle[] { wake, quit }) == 1;
                queue.Post(wantsQuit ? onQuit : onSecondStart);
            }
        }) { IsBackground = true, Name = "second start" };
        waiter.Start();
        return true;
    }
    private static readonly object LogGate = new();

    /// <summary>
    /// Errors go to error.log in the data folder. Past 1 MB it becomes error.1.log (and that error.2.log), so at
    /// most 3 MB are kept. One line at a time: threads writing at once found the file in use, and a line was lost.
    /// </summary>
    public static void Log(string message)
    {
        // Before Init there is no data folder yet, and the file would land wherever the app was started from.
        if (DataDir.Length == 0) return;
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}";
        lock (LogGate)
        {
            try
            {
                string file = Path.Combine(DataDir, "error.log");
                if (File.Exists(file) && new FileInfo(file).Length > 1_000_000)
                {
                    string older = Path.Combine(DataDir, "error.1.log");
                    if (File.Exists(older)) File.Move(older, Path.Combine(DataDir, "error.2.log"), true);
                    File.Move(file, Path.Combine(DataDir, "error.1.log"), true);
                }
                File.AppendAllText(file, line);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
