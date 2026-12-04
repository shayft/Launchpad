using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Launchpad;

/// <summary>
/// Handing a start over to the Launchpad that is already running, before anything else loads. Used
/// by Launchpad.exe itself and by LaunchpadOpen.exe, the small program the pinned icon, the Start
/// menu entry, the jump list and Explorer's menu start, which is ready in a few milliseconds.
/// Nothing (the pinned icon) toggles the Launchpad, --quit ends it, --settings Page and --add path
/// go over a pipe only this user can open. A trial copy is reached with --data folder first.
/// </summary>
internal static class Forwarding
{
    public static string DefaultDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Launchpad");

    /// <summary>The same lock and wake-up names PersonalApps.ThisApp uses for a data folder.</summary>
    public static string Id(string dataDir) => "Launchpad-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataDir.ToLowerInvariant())))[..16];

    public static string PipeName(string id) => id + "-commands";

    /// <summary>True when a running copy took this start, so this one ends. <paramref name="quit"/> asks it to quit whatever the options.</summary>
    public static bool TryForward(string[] args, bool quit = false)
    {
        string dataDir = DefaultDataDir;
        if (args is ["--data", string folder, ..])
        {
            dataDir = folder;
            args = args[2..];
        }
        string? message = quit ? "" : args switch
        {
            [] => "",
            ["--quit"] => "",
            ["--settings", string page] => "settings\n" + page,
            ["--add", string path] => "add\n" + path,
            _ => null,
        };
        if (message == null) return false;
        string id = Id(dataDir);
        try
        {
            if (message.Length == 0)
            {
                // Windows only lets the app that got the click bring a window forward, so it hands that right on first.
                AllowSetForegroundWindow(-1);
                bool ending = quit || args is ["--quit"];
                using EventWaitHandle signal = EventWaitHandle.OpenExisting($"Local\\{id}-{(ending ? "quit" : "open")}");
                signal.Set();
                return true;
            }
            if (!Mutex.TryOpenExisting($"Local\\{id}", out Mutex? running)) return false;
            running.Dispose();
            AllowSetForegroundWindow(-1);
            using NamedPipeClientStream pipe = new(".", PipeName(id), PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(3000);
            byte[] bytes = Encoding.UTF8.GetBytes(message);
            pipe.Write(bytes, 0, bytes.Length);
            return true;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // Not running.
            return false;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            // The running copy didn't take the message. A full start now would only toggle it, so this one just ends.
            return true;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
