namespace Launchpad;

/// <summary>
/// Launchpad's own start. If Launchpad is already running, this copy hands the start over and quits
/// before any of WinUI loads (see Forwarding). The pinned icon starts LaunchpadOpen.exe instead,
/// which does the same in a few milliseconds.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--unregister"])
        {
            Forwarding.TryForward(args, quit: true);
            Model.Setup.Unregister();
            return 0;
        }
        if (args is ["--register", string reportFile])
        {
            // Sets up the Start menu entry, jump list and Explorer menu now, writing what each step did.
            List<string> report = new();
            // English words here; the running Launchpad puts them in the chosen language when it next starts.
            PersonalApps.Strings.Add(AppStrings.Words);
            Model.Setup.Register(PersonalApps.Strings.Get, makeStartMenu: true, explorerMenu: true, report: report.Add);
            File.WriteAllLines(reportFile, report);
            return 0;
        }
        // Settings → Remove from this PC, with Delete layout and settings: started by the copy that is
        // quitting, it waits for that copy to end, then sends the folders named to the Recycle Bin.
        if (args.Length >= 2 && args[0] == "--forget")
        {
            Pad.FreshStart.WaitForOld(new[] { "--after", args[1] });
            foreach (string folder in args.Skip(2).Distinct(StringComparer.OrdinalIgnoreCase))
                if (IsLaunchpadFolder(folder)) Model.Store.Recycle(folder);
            return 0;
        }
        // Started by Windows after a crash (see Steps).
        if (!Pad.Steps.MayStart(args)) return 0;
        // Started by the copy before it, which is ending (see FreshStart).
        if (!Pad.FreshStart.WaitForOld(args)) return 0;
        Pad.StartTimes.Mark("main");
        if (Forwarding.TryForward(args)) return 0;
        Model.Setup.TakeId();
        Pad.StartTimes.Mark("not running yet");
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.UI.Xaml.Application.Start(p =>
        {
            Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext context = new(Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            Pad.StartTimes.Mark("WinUI started");
            new App();
        });
        return 0;
    }

    /// <summary>
    /// Only a folder Launchpad keeps its own files in is deleted, never a drive or a folder of the user's
    /// that a --data run was pointed at by mistake: it has Launchpad's layout, settings or preferences,
    /// and nothing but Launchpad's two folders and files of the kinds it writes.
    /// </summary>
    private static bool IsLaunchpadFolder(string folder)
    {
        try
        {
            DirectoryInfo dir = new(folder);
            if (!dir.Exists || dir.Parent == null) return false;
            string[] main = { "layout.json", "settings.json", "preferences.json" };
            string[] folders = { "icons", "backups" };
            string[] kinds = { ".json", ".log", ".bin", ".csv", ".tmp" };
            FileSystemInfo[] inside = dir.GetFileSystemInfos();
            return inside.Any(f => main.Contains(f.Name, StringComparer.OrdinalIgnoreCase))
                && inside.All(f => f is DirectoryInfo
                    ? folders.Contains(f.Name, StringComparer.OrdinalIgnoreCase)
                    : kinds.Contains(f.Extension, StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }
}
