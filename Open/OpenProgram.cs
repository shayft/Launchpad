using System.Diagnostics;

namespace Launchpad;

/// <summary>
/// The pinned icon's click: handed to the running Launchpad, or Launchpad.exe started with the same
/// options when it isn't running.
/// </summary>
public static class OpenProgram
{
    // A single-threaded apartment, which Windows' right-click menus want (see ShellMenu).
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].StartsWith("--shell-", StringComparison.Ordinal)) return ShellMenu.Run(args);
        if (Forwarding.TryForward(args)) return 0;
        ProcessStartInfo start = new(Path.Combine(AppContext.BaseDirectory, "Launchpad.exe")) { UseShellExecute = false };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        try
        {
            Process.Start(start)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return 1;
        }
        return 0;
    }
}
