using PersonalApps;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Launchpad.Pad;

/// <summary>
/// TEMPORARY (29 Nov 2026; to be read and removed around 13 Dec): notes each open, page turn and folder in
/// <c>frames.log</c> beside <c>error.log</c>: how many refreshes showed no new frame, or "clean" (counted
/// since 2 Dec, so the log tells how often frames are lost, on battery and plugged in); and the searches
/// that kept Gu waiting. The eight minutes
/// of lost frames Gu saw on 27 Nov couldn't be brought back; this says whether they come again, when,
/// and with which program behind.
///
/// The frames are read from Windows' compositor's own record (the compositor clock's statistics,
/// Windows 11), on a background thread, once the motion is over: about a hundred small calls per
/// motion, no timer, nothing while the Launchpad rests, and it doesn't read the screen (27 Nov 2026).
/// It counts from the motion's first run of frames, so a rough start is under-counted.
/// </summary>
internal static class FrameLog
{
    private const int Completed = 2, MostFrames = 290;
    private const long MostBytes = 200_000;
    /// <summary>
    /// Only where frames.log already is, as on Gu's PC: a public copy (2 Dec 2026) starts none and does none
    /// of this work. Asked once.
    /// </summary>
    private static bool _unavailable = !File.Exists(Path.Combine(ThisApp.DataDir, "frames.log"));
    /// <summary>When the last few motions, presses and swipes began: a motion cut short by the next one isn't judged.</summary>
    private static readonly long[] Events = new long[16];
    private static int _next;

    /// <summary>A motion of <paramref name="ms"/> starts now on the window <paramref name="pad"/>.</summary>
    public static void Watch(string what, int ms, nint pad)
    {
        if (_unavailable) return;
        long start = Stopwatch.GetTimestamp();
        Note(start);
        _ = Task.Run(async () =>
        {
            await Task.Delay(ms + 300).ConfigureAwait(false);
            try
            {
                Check(what, start, start + ms * Stopwatch.Frequency / 1000, pad);
            }
            catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)
            {
                // Not Windows 11: there is no such record.
                _unavailable = true;
            }
            catch (Exception e)
            {
                ThisApp.Log($"frame log: {e.Message}");
            }
        });
    }

    /// <summary>Fingers or a press took the pages over, or the Launchpad closed: the motion playing ends here.</summary>
    public static void Interrupt() => Note(Stopwatch.GetTimestamp());

    private static void Note(long at)
    {
        lock (Events) Events[_next++ % Events.Length] = at;
    }

    private static void Check(string what, long start, long end, nint pad)
    {
        lock (Events)
            foreach (long at in Events)
                if (at > start && at < end) return;
        if (DCompositionGetFrameId(Completed, out ulong newest) != 0) return;
        TargetId[] targets = new TargetId[4];
        // Shown at, the refresh's number, late, the compositor's own work (ms); newest first.
        List<(long Shown, uint Refresh, bool Late, double Work)> frames = new();
        long from = start + 15 * Stopwatch.Frequency / 1000;
        for (ulong id = newest - 1; id > 0 && frames.Count < MostFrames && newest - id < MostFrames; id--)
        {
            if (DCompositionGetStatistics(id, out FrameStats frame, (uint)targets.Length, targets, out uint count) != 0) break;
            if ((long)frame.Target < from) break;
            if (count == 0 || DCompositionGetTargetStatistics(id, in targets[0], out TargetStats target) != 0 || target.Completed.Time == 0) continue;
            long shown = (long)target.Completed.Time;
            if (shown > end) continue;
            frames.Add((shown, target.Completed.Refreshes, shown - (long)frame.Target > (long)frame.Period / 2,
                ((long)target.PresentTime - (long)frame.Start) * 1000.0 / Stopwatch.Frequency));
        }
        frames.Reverse();
        // The motion: from the first frame followed by two more, a refresh apart each.
        int first = -1;
        for (int i = 0; i + 2 < frames.Count; i++)
            if (frames[i + 1].Refresh - frames[i].Refresh == 1 && frames[i + 2].Refresh - frames[i + 1].Refresh == 1)
            {
                first = i;
                break;
            }
        if (first < 0 || frames.Count - first < 8)
        {
            Add($"{what}: not judged, too few frames", 0);
            return;
        }
        int lost = 0, late = 0;
        double work = 0;
        for (int i = first; i < frames.Count; i++)
        {
            if (i > first && frames[i].Refresh - frames[i - 1].Refresh is > 1 and < 6) lost += (int)(frames[i].Refresh - frames[i - 1].Refresh) - 1;
            if (frames[i].Late) late++;
            work = Math.Max(work, frames[i].Work);
        }
        // Short, and without looking for the window behind: most motions run clean.
        if (lost == 0)
        {
            Add($"{what}: clean", 0);
            return;
        }
        Add(string.Create(CultureInfo.InvariantCulture,
            $"{what}: {lost} of {frames[^1].Refresh - frames[first].Refresh} refreshes without a new frame, Windows' compositor late {late} times, its longest work on a frame {work:0.0} ms"), pad);
    }

    /// <summary>A search that kept Gu waiting (1 Dec 2026): what was slow, never what was typed.</summary>
    public static void Search(string what) => Task.Run(() => Add("search: " + what, 0));

    /// <summary>Something else worth a line.</summary>
    public static void Event(string what) => Add(what, 0);

    private static void Add(string what, nint pad)
    {
        if (_unavailable) return;
        string file = Path.Combine(ThisApp.DataDir, "frames.log");
        try
        {
            if (File.Exists(file) && new FileInfo(file).Length > MostBytes) return;
            using Process me = Process.GetCurrentProcess();
            string line = string.Create(CultureInfo.InvariantCulture,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {what}; {(OnBattery() ? "on battery" : "plugged in")}; running {(DateTime.Now - me.StartTime).TotalHours:0.0} h{(pad == 0 ? "" : "; behind: " + Behind(pad, (uint)me.Id))}");
            lock (Events) File.AppendAllText(file, line + Environment.NewLine);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The program whose window is the first one behind the Launchpad that isn't Launchpad's own.</summary>
    private static string Behind(nint pad, uint own)
    {
        nint window = pad;
        for (int i = 0; i < 200 && (window = GetWindow(window, 2)) != 0; i++)
        {
            if (!IsWindowVisible(window) || IsIconic(window)) continue;
            if (DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            if (!GetWindowRect(window, out Rect r) || r.Right - r.Left < 200 || r.Bottom - r.Top < 150) continue;
            GetWindowThreadProcessId(window, out uint pid);
            if (pid == own) continue;
            nint process = OpenProcess(0x1000, false, pid);
            if (process == 0) return "?";
            try
            {
                System.Text.StringBuilder path = new(520);
                int size = path.Capacity;
                return QueryFullProcessImageName(process, 0, path, ref size) ? Path.GetFileNameWithoutExtension(path.ToString()) : "?";
            }
            finally
            {
                CloseHandle(process);
            }
        }
        return "nothing";
    }

    private static bool OnBattery() => GetSystemPowerStatus(out PowerStatus status) && status.AcLine == 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameStats
    {
        public ulong Start, Target, Period;
    }

    /// <summary>COMPOSITION_TARGET_ID: two LUIDs and three numbers, 28 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct TargetId
    {
        public uint DisplayLow;
        public int DisplayHigh;
        public uint RenderLow;
        public int RenderHigh;
        public uint Source, Target, Unique;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Stats
    {
        public uint Presents, Refreshes, VirtualRefreshes;
        public ulong Time;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TargetStats
    {
        public uint Outstanding;
        public ulong PresentTime, VblankDuration;
        public Stats Presented, Completed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLine, BatteryFlag, BatteryPercent, SystemStatus;
        public int Seconds, FullSeconds;
    }

    [DllImport("dcomp.dll")]
    private static extern int DCompositionGetFrameId(int kind, out ulong id);

    [DllImport("dcomp.dll")]
    private static extern int DCompositionGetStatistics(ulong id, out FrameStats stats, uint count, [Out] TargetId[] targets, out uint actual);

    [DllImport("dcomp.dll")]
    private static extern int DCompositionGetTargetStatistics(ulong id, in TargetId target, out TargetStats stats);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint which);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Rect rect);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, uint id);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(nint process, int flags, System.Text.StringBuilder path, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
