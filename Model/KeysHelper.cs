using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Launchpad.Model;

/// <summary>
/// Sets up and takes away LaunchpadKeys.exe, the helper that hears Left Alt twice over programs running
/// as administrator (Settings → General → Over admin windows; see Keys/KeysProgram.cs). One admin
/// prompt each way: on, it copies the helper into C:\Program Files\Launchpad (only an administrator can
/// change it there; run from Launchpad's own folder, anything running as the user could swap it and be
/// run with admin rights) and makes the scheduled task "Launchpad keys", which starts it at sign-in
/// with the user's highest rights; off, it deletes both. Launchpad starts the task itself at each start
/// (no prompt is needed for that), and stops the helper through its stop event.
/// </summary>
internal static class KeysHelper
{
    public const string TaskName = "Launchpad keys";

    public static string InstalledFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Launchpad");

    /// <summary>
    /// The copy in Program Files is an older helper than the one beside Launchpad, or is missing: Settings offers
    /// Update. Their file versions are compared (LaunchpadKeys.csproj's Version, raised whenever the helper changes),
    /// not their bytes: every build is stamped with its commit, so the bytes differed after each update of Launchpad
    /// even with the same helper (found releasing 0.2.0), and each would have asked for admin rights.
    /// </summary>
    public static bool NeedsUpdate()
    {
        try
        {
            string mine = Path.Combine(AppContext.BaseDirectory, "LaunchpadKeys.exe"), installed = Path.Combine(InstalledFolder, "LaunchpadKeys.exe");
            if (!File.Exists(mine)) return false;
            if (!File.Exists(installed)) return true;
            static Version Of(string file) => Version.TryParse(System.Diagnostics.FileVersionInfo.GetVersionInfo(file).FileVersion, out Version? v) ? v : new Version(0, 0);
            return Of(mine) > Of(installed);
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"keys helper: couldn't compare: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Copies the helper and makes the task, after Windows' admin prompt. False when the prompt was refused or a step failed.
    /// <paramref name="replacing"/>: the helper was just told to stop, so a second is left for it to end before its file is replaced.
    /// <para>
    /// The helper and the task's description come from folders anything running as the user can write to, so the admin
    /// step first copies both into Program Files, where only an administrator can change them, and checks there that
    /// they are byte for byte what Launchpad wrote and read before the prompt (SHA-256, with Windows' certutil). Only then
    /// is the task made, from that copy. A swapped file stops it, and a swapped helper is deleted again (7 Dec 2026:
    /// before, the task was made straight from the description in %TEMP%).
    /// </para>
    /// </summary>
    public static async Task<bool> InstallAsync(bool replacing = false)
    {
        string source = Path.Combine(AppContext.BaseDirectory, "LaunchpadKeys.exe");
        if (!File.Exists(source))
        {
            PersonalApps.ThisApp.Log("keys helper: LaunchpadKeys.exe isn't beside Launchpad.exe");
            return false;
        }
        string target = Path.Combine(InstalledFolder, "LaunchpadKeys.exe");
        string staged = Path.Combine(InstalledFolder, "task.xml");
        string xml = Path.Combine(Path.GetTempPath(), $"launchpad-keys-task-{Guid.NewGuid():N}.xml");
        byte[] description = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(TaskXml(target))).ToArray();
        File.WriteAllBytes(xml, description);
        try
        {
            string helperHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source)));
            string taskHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(description));
            string wait = replacing ? "ping -n 2 127.0.0.1 >nul & " : "";
            string Same(string file, string hash) => $"certutil -hashfile \"{file}\" SHA256 | findstr /i /x \"{hash}\" >nul";
            int code = await RunElevatedAsync(
                $"{wait}mkdir \"{InstalledFolder}\" 2>nul & copy /y \"{source}\" \"{target}\" >nul && copy /y \"{xml}\" \"{staged}\" >nul"
                + $" && {Same(target, helperHash)} && {Same(staged, taskHash)}"
                + $" && schtasks /create /tn \"{TaskName}\" /xml \"{staged}\" /f >nul && del /f /q \"{staged}\""
                + $" || (del /f /q \"{staged}\" 2>nul & {Same(target, helperHash)} || del /f /q \"{target}\" 2>nul & exit 1)");
            if (code != 0) PersonalApps.ThisApp.Log($"keys helper: setting up ended with {code}");
            return code == 0;
        }
        finally
        {
            File.Delete(xml);
        }
    }

    /// <summary>
    /// Deletes the task and the helper, then its folder if nothing else is in it, after Windows' admin prompt (the
    /// helper was told to stop just before). Done when neither the task nor the helper is left, also when they were
    /// already gone (deleted by hand, as the README's undo says): the whole folder was once deleted unseen, and its
    /// absence read as a failure, so the switch couldn't be turned off (found 5 Dec 2026).
    /// </summary>
    public static async Task<bool> RemoveAsync()
    {
        string helper = Path.Combine(InstalledFolder, "LaunchpadKeys.exe"), staged = Path.Combine(InstalledFolder, "task.xml");
        // A second for the stopped helper to end, so its file can go. 2: the task is still there; 3: the helper is.
        // (task.xml is there only if setting up stopped half way.)
        int code = await RunElevatedAsync(
            $"schtasks /delete /tn \"{TaskName}\" /f >nul 2>nul & ping -n 2 127.0.0.1 >nul & del /f /q \"{helper}\" >nul 2>nul & del /f /q \"{staged}\" >nul 2>nul & "
            + $"rmdir \"{InstalledFolder}\" >nul 2>nul & schtasks /query /tn \"{TaskName}\" >nul 2>nul && exit 2 & if exist \"{helper}\" exit 3");
        if (code != 0) PersonalApps.ThisApp.Log($"keys helper: taking away ended with {code}");
        return code == 0;
    }

    /// <summary>Starts the helper through its task: no prompt, as the task already has the rights. Nothing happens if it is running.</summary>
    public static void Start()
    {
        try
        {
            System.Diagnostics.ProcessStartInfo run = new("schtasks.exe") { UseShellExecute = false, CreateNoWindow = true };
            foreach (string arg in new[] { "/run", "/tn", TaskName }) run.ArgumentList.Add(arg);
            System.Diagnostics.Process.Start(run)?.Dispose();
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"keys helper: couldn't start it: {e.Message}");
        }
    }

    /// <summary>
    /// The task: at this user's sign-in, with their highest rights, only while they are signed in, never
    /// stopped for battery or after three days (both are what a task made from the command line does).
    /// </summary>
    private static string TaskXml(string exe)
    {
        string user = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Lets Launchpad's search bar open with Left Alt twice over programs running as administrator.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{user}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{System.Security.SecurityElement.Escape(exe)}</Command>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    /// <summary>A command line run by cmd.exe with administrator rights, after Windows' prompt: its exit code, or -1 when the prompt was refused.</summary>
    private static Task<int> RunElevatedAsync(string command)
    {
        TaskCompletionSource<int> done = new();
        // On a thread of its own in a single-threaded apartment, as Windows' shell wants for the prompt.
        Thread thread = new(() =>
        {
            try
            {
                ShellExecuteInfo info = new()
                {
                    cbSize = Marshal.SizeOf<ShellExecuteInfo>(),
                    fMask = 0x00000040, // SEE_MASK_NOCLOSEPROCESS
                    lpVerb = "runas",
                    lpFile = "cmd.exe",
                    lpParameters = $"/s /c \"{command}\"",
                    nShow = 0,
                };
                if (!ShellExecuteEx(ref info) || info.hProcess == 0)
                {
                    done.SetResult(-1);
                    return;
                }
                WaitForSingleObject(info.hProcess, 60_000);
                GetExitCodeProcess(info.hProcess, out uint code);
                CloseHandle(info.hProcess);
                done.SetResult((int)code);
            }
            catch (Exception e)
            {
                PersonalApps.ThisApp.Log($"keys helper: {e.Message}");
                done.SetResult(-1);
            }
        }) { IsBackground = true, Name = "admin prompt" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        public int cbSize;
        public uint fMask;
        public nint hwnd;
        public string? lpVerb, lpFile, lpParameters, lpDirectory;
        public int nShow;
        public nint hInstApp, lpIDList;
        public string? lpClass;
        public nint hkeyClass;
        public uint dwHotKey;
        public nint hIcon, hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ShellExecuteEx(ref ShellExecuteInfo info);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(nint handle, uint ms);

    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(nint process, out uint code);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
