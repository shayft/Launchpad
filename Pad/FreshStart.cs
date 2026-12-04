using PersonalApps;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Launchpad.Pad;

/// <summary>
/// Starts Launchpad again, quietly, when it has grown and nobody is at the PC. WinUI keeps a store of
/// the text it has drawn, and the graphics driver what it has used: 108 MB after starting becomes 160
/// after 20 searches and 190 with a folder opened as well, and nothing in Launchpad's reach gives it
/// back (hiding the window, emptying the rows, making them again, the garbage collector and Windows'
/// other heap were all tried, 1 Dec 2026). Only ending the program does. After an error that was logged
/// and survived (see Safe) it starts again in the same way, as something may have been left half done.
///
/// It is looked at once a minute, and only while over the limit or after an error. Never while the Launchpad or Settings
/// is open, in the first two hours, within five minutes of any input, with the screen off (a program
/// started as the PC goes to standby would be held half-started until it wakes), or with something full
/// screen: a game played with a controller or a video counts as nobody at the PC, and starting could
/// make it stutter. The new copy waits for this one to end, then starts as at sign-in; nothing answers
/// the shortcut for 0.11 s (measured).
/// </summary>
internal static class FreshStart
{
    private const long MostBytes = 150_000_000;
    private static readonly TimeSpan Untouched = TimeSpan.FromMinutes(5), NotBefore = TimeSpan.FromHours(2), Every = TimeSpan.FromMinutes(1);
    private static Microsoft.UI.Dispatching.DispatcherQueueTimer? _timer;

    /// <summary>Called a few seconds after each closing.</summary>
    public static void Watch(Microsoft.UI.Dispatching.DispatcherQueue queue)
    {
        if (_timer != null || (Safe.Errors == 0 && Held() < MostBytes)) return;
        _timer = queue.CreateTimer();
        _timer.Interval = Every;
        _timer.OnTick(_ => Look());
        _timer.Start();
    }

    private static void Look()
    {
        if (App.Pad is not { AtRest: true } pad || App.Busy) return;
        long held = Held();
        if (held < MostBytes && Safe.Errors == 0)
        {
            _timer?.Stop();
            _timer = null;
            return;
        }
        using Process me = Process.GetCurrentProcess();
        TimeSpan running = DateTime.Now - me.StartTime;
        if (running < NotBefore || pad.ScreenOff || SinceInput() < Untouched || SomethingFullScreen()) return;
        _timer?.Stop();
        Restart($"fresh start at {held / 1_000_000} MB{(Safe.Errors > 0 ? ", after an error" : "")}");
    }

    /// <summary>Starts a new copy that waits for this one to end, then quits. False when the new copy couldn't be started.</summary>
    private static bool Restart(string why)
    {
        try
        {
            ProcessStartInfo start = new(Environment.ProcessPath!) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
            string[] args = Environment.GetCommandLineArgs();
            int data = Array.IndexOf(args, "--data");
            if (data > 0 && data + 1 < args.Length)
            {
                start.ArgumentList.Add("--data");
                start.ArgumentList.Add(args[data + 1]);
            }
            start.ArgumentList.Add(ThisApp.StartupOption);
            start.ArgumentList.Add("--after");
            start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            Process.Start(start)?.Dispose();
        }
        catch (Exception e)
        {
            ThisApp.Log($"fresh start: {e.Message}");
            return false;
        }
        FrameLog.Event(why);
        App.Quit();
        return true;
    }

    private static Microsoft.UI.Dispatching.DispatcherQueueTimer? _soon;

    /// <summary>
    /// Starts again as soon as the Launchpad and Settings are closed, whatever the hour or the memory: for a
    /// change every color depends on, such as Windows' high contrast turned on or off (see PadColors).
    /// </summary>
    public static void WhenAtRest(Microsoft.UI.Dispatching.DispatcherQueue queue, string why)
    {
        if (_soon != null) return;
        _soon = queue.CreateTimer();
        _soon.Interval = TimeSpan.FromSeconds(2);
        _soon.OnTick(timer =>
        {
            if (App.Pad is not { AtRest: true } || App.Busy) return;
            timer.Stop();
            if (!Restart(why)) _soon = null;
        });
        _soon.Start();
    }

    /// <summary>The old copy had to be ended. Logged once the data folder is known.</summary>
    public static bool OldWasStuck { get; private set; }

    /// <summary>
    /// In the new copy, before anything else: waits for the old one to end. It has saved everything before
    /// it ends (<see cref="App.Quit"/>), so one still there after 30 s is stuck and is ended: if this copy
    /// gave up instead, none would be left once the old one ended. False when it can't be ended, and this
    /// copy should end.
    /// </summary>
    public static bool WaitForOld(string[] args)
    {
        int at = Array.IndexOf(args, "--after");
        if (at < 0 || at + 1 >= args.Length || !int.TryParse(args[at + 1], out int id)) return true;
        try
        {
            using Process old = Process.GetProcessById(id), me = Process.GetCurrentProcess();
            // Only Launchpad: by now the number could be another program's.
            if (old.ProcessName != me.ProcessName) return true;
            if (old.WaitForExit(30_000)) return true;
            OldWasStuck = true;
            old.Kill();
            return old.WaitForExit(5_000);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            // Already gone.
            return true;
        }
        catch (Exception)
        {
            // Windows wouldn't have it ended.
            return false;
        }
    }

    /// <summary>Windows says something covers the screen: a game, a video, a presentation.</summary>
    private static bool SomethingFullScreen() => SHQueryUserNotificationState(out int state) == 0 && state is 2 or 3 or 4 or 7;

    private static long Held()
    {
        using Process me = Process.GetCurrentProcess();
        return me.PrivateMemorySize64;
    }

    private static TimeSpan SinceInput()
    {
        LastInput last = new() { Size = (uint)Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref last) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - last.Time)) : TimeSpan.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size, Time;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInput last);

    /// <summary>2 something full screen, 3 a full-screen Direct3D game, 4 a presentation, 7 a full-screen Store app.</summary>
    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);
}
