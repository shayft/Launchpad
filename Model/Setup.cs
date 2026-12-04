using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Launchpad.Model;

/// <summary>
/// What an installer would set up, done by Launchpad itself, so the app can stay in its own folder:
/// a Start menu entry carrying Launchpad's own ID (the pinned icon, its jump list and the running app
/// are then one thing), the jump list (Settings, Quit), and Add to Launchpad in Explorer's right-click
/// menu. The Start menu entry is made on the first start only, and from then on just kept pointing here:
/// one the user deleted stays deleted. Explorer's entry follows its switch in Settings. Settings →
/// Remove from this PC, and Launchpad.exe --unregister, take all of it away again.
/// </summary>
internal static class Setup
{
    /// <summary>Launchpad's ID in the taskbar and Start. The Settings window has one of its own, so a click on the pinned icon never switches to Settings instead.</summary>
    public const string AppId = "PersonalApps.Launchpad";
    public const string SettingsId = "PersonalApps.Launchpad.Settings";
    private const string Verb = "Launchpad.Add";

    private static string Exe => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Launchpad.exe");

    /// <summary>What shortcuts, the jump list and Explorer's menu start: LaunchpadOpen.exe, ready in a few milliseconds, or Launchpad.exe when it is missing.</summary>
    private static string Target => File.Exists(Path.Combine(AppContext.BaseDirectory, "LaunchpadOpen.exe")) ? Path.Combine(AppContext.BaseDirectory, "LaunchpadOpen.exe") : Exe;
    private static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Launchpad.lnk");
    private static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Launchpad.lnk");

    private static PropertyKey KeyAppId = new() { Fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Pid = 5 };
    private static PropertyKey KeyPreventPinning = new() { Fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Pid = 9 };
    private static PropertyKey KeyTitle = new() { Fmtid = new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), Pid = 2 };

    /// <summary>First thing at start, before any window: everything this process shows belongs to Launchpad's ID.</summary>
    public static void TakeId() => SetCurrentProcessExplicitAppUserModelID(AppId);

    /// <summary>
    /// Brings the Start menu entry, the jump list and the Explorer menu up to date with where the app
    /// is now and the language chosen. Nothing is rewritten that is already right. A missing Start menu
    /// entry is made only when <paramref name="makeStartMenu"/>; Explorer's entry is made, or taken away,
    /// as <paramref name="explorerMenu"/> says. Runs on the shell thread.
    /// </summary>
    public static void Register(Func<string, string> word, bool makeStartMenu, bool explorerMenu, Action<string>? report = null)
    {
        _report = report;
        Try("start menu", () => WriteLink(StartMenuLink, createIfMissing: makeStartMenu));
        // The Desktop shortcut, if there is one, gets the same ID so an icon pinned from it works the same.
        Try("desktop", () => WriteLink(DesktopLink, createIfMissing: false));
        Try("explorer menu", () =>
        {
            if (explorerMenu) WriteVerbs(word("AddToLaunchpad"));
            else RemoveVerbs();
        });
        Try("jump list", () => WriteJumpList(word("Settings"), word("Quit")));
        _report = null;
    }

    /// <summary>Settings → General → Explorer menu. Runs on the shell thread.</summary>
    public static void SetExplorerMenu(bool on, string text) => Try("explorer menu", () =>
    {
        if (on) WriteVerbs(text);
        else RemoveVerbs();
    });

    private static void RemoveVerbs()
    {
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\*\shell\{Verb}", false);
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\Directory\shell\{Verb}", false);
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\lnkfile\shell\{Verb}", false);
    }

    /// <summary>Launchpad.exe --register: what each step did, for checking by hand.</summary>
    private static Action<string>? _report;

    /// <summary>Takes away everything Register made, and Start with Windows. For Remove from this PC and Launchpad.exe --unregister.</summary>
    public static void Unregister()
    {
        Try("start menu", () => { if (File.Exists(StartMenuLink)) File.Delete(StartMenuLink); });
        // A Desktop shortcut to Launchpad here, to the Recycle Bin: left, it pointed at a folder about to go (4 Dec 2026).
        Try("desktop", () => { if (PointsHere(DesktopLink)) Store.Recycle(DesktopLink); });
        Try("explorer menu", RemoveVerbs);
        Try("jump list", () =>
        {
            ICustomDestinationList list = (ICustomDestinationList)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("77f10cf0-3db5-4966-b520-b7c54fd35ed6"))!)!;
            list.DeleteList(AppId);
        });
        Try("startup", () =>
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            run?.DeleteValue("Launchpad", false);
        });
    }

    /// <summary>The Settings window's own taskbar button: its own ID, and nothing to pin.</summary>
    public static void SetWindowId(nint window, string id)
    {
        Guid iid = IidPropertyStore;
        if (SHGetPropertyStoreForWindow(window, ref iid, out IPropertyStore store) != 0) return;
        try
        {
            SetString(store, KeyAppId, id);
            PropVariant no = new() { Type = 11, Value = 0 };
            store.SetValue(ref KeyPreventPinning, ref no);
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static void Try(string what, Action job)
    {
        try
        {
            job();
            _report?.Invoke($"{what}: done");
        }
        catch (Exception e)
        {
            _report?.Invoke($"{what}: {e}");
            PersonalApps.ThisApp.Log($"setup {what}: {e.Message}");
        }
    }

    /// <summary>Whether a shortcut starts Launchpad from this folder (LaunchpadOpen.exe or Launchpad.exe). Runs on the shell thread.</summary>
    internal static bool PointsHere(string file)
    {
        if (!File.Exists(file)) return false;
        IShellLinkW link = NewLink();
        try
        {
            ((IPersistFile)link).Load(file, 0);
            StringBuilder found = new(1024);
            link.GetPath(found, found.Capacity, 0, 0);
            string target = found.ToString();
            return target.Equals(Exe, StringComparison.OrdinalIgnoreCase) || target.Equals(Target, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    private static void WriteLink(string file, bool createIfMissing)
    {
        bool exists = File.Exists(file);
        if (!exists && !createIfMissing) return;
        IShellLinkW link = NewLink();
        try
        {
            _report?.Invoke($"  {file}: {(exists ? "exists" : "missing")}");
            if (exists)
            {
                // Opened for writing (STGM_READWRITE): opened read-only, its properties can't take the ID.
                ((IPersistFile)link).Load(file, 2);
                StringBuilder found = new(1024);
                link.GetPath(found, found.Capacity, 0, 0);
                string target = found.ToString();
                bool ours = target.Equals(Exe, StringComparison.OrdinalIgnoreCase) || target.Equals(Target, StringComparison.OrdinalIgnoreCase);
                // A Desktop shortcut to something else that happens to be called Launchpad is left alone.
                if (!createIfMissing && !ours) return;
                if (target.Equals(Target, StringComparison.OrdinalIgnoreCase) && GetString((IPropertyStore)link, KeyAppId) == AppId) return;
            }
            link.SetPath(Target);
            link.SetWorkingDirectory(Path.GetDirectoryName(Exe)!);
            link.SetIconLocation(Exe, 0);
            link.SetDescription("Launchpad");
            IPropertyStore store = (IPropertyStore)link;
            SetString(store, KeyAppId, AppId);
            if (store.Commit() is int failed and not 0) _report?.Invoke($"  properties not saved: 0x{failed:X8}");
            ((IPersistFile)link).Save(file, true);
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    /// <summary>
    /// Add to Launchpad for files, folders and shortcuts. On Windows 11 it is under Show more options.
    /// A shortcut's menu is mostly the menu of what it points to, so the files' entry hands over that
    /// file (wscript.exe, for a shortcut that runs a script); the same entry registered for shortcuts
    /// themselves takes its place in their menu, as one entry, and hands over the shortcut.
    /// </summary>
    private static void WriteVerbs(string text)
    {
        string command = $"\"{Target}\" --add \"%1\"";
        foreach (string kind in new[] { "*", "Directory", "lnkfile" })
        {
            string path = $@"Software\Classes\{kind}\shell\{Verb}";
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(path);
            if (key.GetValue("MUIVerb") as string != text) key.SetValue("MUIVerb", text);
            if (key.GetValue("Icon") as string != $"\"{Exe}\",0") key.SetValue("Icon", $"\"{Exe}\",0");
            using RegistryKey run = key.CreateSubKey("command");
            if (run.GetValue("") as string != command) run.SetValue("", command);
        }
    }

    private static void WriteJumpList(string settings, string quit)
    {
        ICustomDestinationList list = (ICustomDestinationList)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("77f10cf0-3db5-4966-b520-b7c54fd35ed6"))!)!;
        try
        {
            list.SetAppID(AppId);
            Guid arrayId = IidObjectArray;
            if (list.BeginList(out _, ref arrayId, out object removed) != 0) return;
            Marshal.ReleaseComObject(removed);
            IObjectCollection tasks = (IObjectCollection)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("2d3468c1-36a7-43b6-ac24-d3f02fd9607a"))!)!;
            tasks.AddObject(JumpTask(settings, "--settings General"));
            tasks.AddObject(JumpTask(quit, "--quit"));
            list.AddUserTasks((IObjectArray)tasks);
            list.CommitList();
            Marshal.ReleaseComObject(tasks);
        }
        finally
        {
            Marshal.ReleaseComObject(list);
        }
    }

    private static IShellLinkW JumpTask(string title, string arguments)
    {
        IShellLinkW link = NewLink();
        link.SetPath(Target);
        link.SetArguments(arguments);
        link.SetIconLocation(Exe, 0);
        IPropertyStore store = (IPropertyStore)link;
        SetString(store, KeyTitle, title);
        store.Commit();
        return link;
    }

    private static IShellLinkW NewLink() => (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"))!)!;

    private static void SetString(IPropertyStore store, PropertyKey key, string value)
    {
        PropVariant v = new() { Type = 31, Value = Marshal.StringToCoTaskMemUni(value) };
        try
        {
            store.SetValue(ref key, ref v);
        }
        finally
        {
            Marshal.FreeCoTaskMem(v.Value);
        }
    }

    private static string? GetString(IPropertyStore store, PropertyKey key)
    {
        if (store.GetValue(ref key, out PropVariant v) != 0) return null;
        try
        {
            return v.Type == 31 ? Marshal.PtrToStringUni(v.Value) : null;
        }
        finally
        {
            PropVariantClear(ref v);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Fmtid;
        public uint Pid;
    }

    /// <summary>A PROPVARIANT holding a string or a bool: the type, then the value 8 bytes in. 24 bytes on 64-bit Windows.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Value;
    }

    private static readonly Guid IidPropertyStore = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static readonly Guid IidObjectArray = new("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9");

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, nint data, uint flags);
        void GetIDList(out nint pidl);
        void SetIDList(nint pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(nint window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    /// <summary>
    /// Declared here rather than taken from .NET (System.Runtime.InteropServices.ComTypes): trimming
    /// the app removed the methods it doesn't call from .NET's copy, so Save landed on another of
    /// the shortcut's methods, reported success and wrote nothing.
    /// </summary>
    [ComImport, Guid("0000010B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string file, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string file);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string file);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectArray
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object value);
    }

    [ComImport, Guid("5632B1A4-E38A-400A-928A-D4CD63230295"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object value);
        [PreserveSig] int AddObject([MarshalAs(UnmanagedType.Interface)] object item);
        [PreserveSig] int AddFromArray(IObjectArray source);
        [PreserveSig] int RemoveObjectAt(uint index);
        [PreserveSig] int Clear();
    }

    [ComImport, Guid("6332DEBF-87B5-4670-90C0-5E57B408A49E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICustomDestinationList
    {
        void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int BeginList(out uint minSlots, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object removed);
        [PreserveSig] int AppendCategory([MarshalAs(UnmanagedType.LPWStr)] string category, IObjectArray items);
        [PreserveSig] int AppendKnownCategory(int category);
        [PreserveSig] int AddUserTasks(IObjectArray tasks);
        [PreserveSig] int CommitList();
        [PreserveSig] int GetRemovedDestinations(ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object removed);
        [PreserveSig] int DeleteList([MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int AbortList();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(nint window, ref Guid iid, out IPropertyStore store);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);
}
