using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Launchpad.Pad;

/// <summary>
/// Launchpad.exe --data folder --soak 5000: opens and closes the Launchpad that many times, then
/// runs a fifth as many searches (--soak 0x300: no opens, 300 searches), writing memory after a
/// forced garbage collection (all of it, .NET's live objects, and what .NET holds), GDI and USER
/// handle counts to soak.csv in the data folder every 100 rounds. At the end it samples again with
/// everything .NET holds given back, and after 30 s closed, then quits. The window stays cloaked
/// and never takes the keyboard, so the PC can be used meanwhile.
/// </summary>
internal sealed partial class PadWindow
{
    /// <summary>True while the soak test runs.</summary>
    public bool Soaking { get; private set; }

    /// <summary>How long the last keystroke took the Launchpad section to update, in milliseconds.</summary>
    private double _lastLocalMs;

    public async Task SoakAsync(int opens, int searches, string csv)
    {
        Soaking = true;
        // Every 100 rounds, or every tenth of a shorter run.
        int openStep = Math.Clamp(opens / 10, 1, 100), searchStep = Math.Clamp(searches / 10, 1, 100);
        List<string> lines = new() { "round,phase,private_mb,managed_mb,gc_committed_mb,gdi,user,handles,modules,local_ms_avg,local_ms_max" };
        List<double> local = new();
        void Sample(int round, string phase, bool aggressive = false)
        {
            if (aggressive) GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            else
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
            using Process me = Process.GetCurrentProcess();
            double avg = local.Count > 0 ? local.Average() : 0, max = local.Count > 0 ? local.Max() : 0;
            local.Clear();
            lines.Add($"{round},{phase},{me.PrivateMemorySize64 / 1048576.0:F1},{GC.GetTotalMemory(false) / 1048576.0:F1},{GC.GetGCMemoryInfo().TotalCommittedBytes / 1048576.0:F1},{GetGuiResources(me.Handle, 0)},{GetGuiResources(me.Handle, 1)},{me.HandleCount},{me.Modules.Count},{avg:F2},{max:F2}");
            File.WriteAllLines(csv, lines);
        }
        // Let start-up work (icons, the warm-up of every page) finish first.
        await Task.Delay(5000);
        Sample(0, "start");
        for (int i = 1; i <= opens; i++)
        {
            Open();
            await FramesAsync(3);
            Close(animate: false);
            await FramesAsync(3);
            if (i % openStep == 0) Sample(i, "open");
        }
        string[] words = { "rep", "set", "note", "wx", "chr", "微", "doc", "pic", "cp", "lau" };
        for (int i = 1; i <= searches; i++)
        {
            Open();
            await FramesAsync(2);
            string word = words[i % words.Length];
            // Typed a letter at a time, as a person would.
            for (int n = 1; n <= word.Length; n++)
            {
                _search.Text = word[..n];
                local.Add(_lastLocalMs);
                await FramesAsync(1);
            }
            long until = Environment.TickCount64 + 1500;
            while (Pc.Running && Environment.TickCount64 < until) await Task.Delay(10);
            Close(animate: false);
            await FramesAsync(3);
            if (i % searchStep == 0) Sample(i, "search");
        }
        Sample(searches, "end");
        // Everything .NET holds but doesn't use, handed back to Windows: what is left is held elsewhere.
        await Task.Delay(2000);
        Sample(searches, "trimmed", aggressive: true);
        // Closed and left alone, as after a real search: does WinUI give anything back?
        await Task.Delay(30000);
        Sample(searches, "idle 30 s");
        Soaking = false;
    }

    private static Task FramesAsync(int frames)
    {
        TaskCompletionSource done = new();
        AfterFrames(frames, () => done.TrySetResult());
        return done.Task;
    }

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(nint process, uint kind);
}
