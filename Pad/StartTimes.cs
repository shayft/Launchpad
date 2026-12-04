using System.Diagnostics;

namespace Launchpad.Pad;

/// <summary>
/// For measuring only: with the environment variable LAUNCHPAD_TIMES=1, how long each part of starting
/// took, counted from the moment Windows started the process, goes to times.log in the data folder.
/// Without it nothing is counted or written.
/// </summary>
internal static class StartTimes
{
    private static readonly bool On = Environment.GetEnvironmentVariable("LAUNCHPAD_TIMES") == "1";
    private static readonly DateTime Began = On ? Process.GetCurrentProcess().StartTime : default;
    private static readonly List<string> Lines = new();
    private static string? _file;

    public static void Mark(string what)
    {
        if (!On) return;
        lock (Lines)
        {
            Lines.Add($"{(DateTime.Now - Began).TotalMilliseconds,7:0} ms  {what}");
            if (_file != null) Flush();
        }
    }

    /// <summary>Marks the next frame WinUI draws on this thread.</summary>
    public static void MarkNextFrame(string what)
    {
        if (!On) return;
        EventHandler<object>? once = null;
        once = (_, _) =>
        {
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= once;
            Mark(what);
        };
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += once;
    }

    /// <summary>Once the data folder is known: what was counted so far is written, and each later mark as it comes.</summary>
    public static void WriteTo(string folder)
    {
        if (!On) return;
        lock (Lines)
        {
            _file = Path.Combine(folder, "times.log");
            Lines.Insert(0, $"-- {DateTime.Now:yyyy-MM-dd HH:mm:ss}  {string.Join(' ', Environment.GetCommandLineArgs().Skip(1))}");
            Flush();
        }
    }

    private static void Flush()
    {
        File.AppendAllLines(_file!, Lines);
        Lines.Clear();
    }
}
