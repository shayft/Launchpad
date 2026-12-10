using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Launchpad.Model;

/// <summary>
/// Windows' own commands for files, run for folders from the PC (Gu, 10 Dec 2026). Windows' complete right-click
/// menu and its single commands (Properties, Pin to Start, Share, Rotate…) run in LaunchpadOpen.exe (see Open/ShellMenu.cs),
/// so the code other programs add to that menu never loads into Launchpad. Open with lists the apps Windows recommends
/// for a kind of file and opens with the one chosen, here, on the shell thread: that loads no program's code.
/// </summary>
internal static partial class ShellCommands
{
    private static string Helper => Path.Combine(AppContext.BaseDirectory, "LaunchpadOpen.exe");

    /// <summary>
    /// Windows' complete menu at a point on the screen, for the items (all in <paramref name="folder"/>) or the folder's
    /// empty space. What was done: "cancelled", "rename" (to be done in place), "chose …", or null when it couldn't show.
    /// The helper may stay after answering, while a window the command opened is shown.
    /// </summary>
    public static Task<string?> ShowMenu(int x, int y, bool shift, string folder, IReadOnlyList<string> items) =>
        Start(new[] { "--shell-menu", x.ToString(), y.ToString(), Environment.ProcessId.ToString(), shift ? "1" : "0", folder }.Concat(items));

    /// <summary>One of Windows' commands by its name ("properties", "pintohome", "rotate90"…) for the items.</summary>
    public static Task<string?> Verb(string verb, string folder, IReadOnlyList<string> items) =>
        Start(new[] { "--shell-verb", verb, Environment.ProcessId.ToString(), folder }.Concat(items));

    private static async Task<string?> Start(IEnumerable<string> args)
    {
        try
        {
            ProcessStartInfo start = new(Helper) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            foreach (string a in args) start.ArgumentList.Add(a);
            // The menu needs to come in front of the Launchpad to take the keyboard and the clicks.
            AllowSetForegroundWindow(-1);
            using Process? p = Process.Start(start);
            if (p == null) return null;
            string? line = await p.StandardOutput.ReadLineAsync();
            return line;
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"shell helper: {e.Message}");
            return null;
        }
    }

    /// <summary>Open in Terminal: Windows Terminal in the folder, or PowerShell where it isn't installed.</summary>
    public static void Terminal(string folder)
    {
        try
        {
            Process.Start(new ProcessStartInfo("wt.exe") { ArgumentList = { "-d", folder }, UseShellExecute = true })?.Dispose();
        }
        catch (Exception)
        {
            Process.Start(new ProcessStartInfo("powershell.exe") { WorkingDirectory = folder, UseShellExecute = true })?.Dispose();
        }
    }

    /// <summary>An app Windows offers to open a kind of file with: its own name (to open with it) and the one shown.</summary>
    internal sealed record Handler(string Name, string Shown, string? Icon);

    /// <summary>The apps Windows recommends for a kind of file (".jpg"), as Open with lists them. Runs on the shell thread.</summary>
    public static List<Handler> Handlers(string extension)
    {
        List<Handler> list = new();
        if (SHAssocEnumHandlers(extension, 1 /* ASSOC_FILTER_RECOMMENDED */, out nint enumPtr) < 0 || enumPtr == 0) return list;
        IEnumAssocHandlers all = (IEnumAssocHandlers)Com.Wrap(enumPtr);
        try
        {
            while (list.Count < 12 && all.Next(1, out nint handlerPtr, out uint got) == 0 && got == 1)
            {
                IAssocHandler h = (IAssocHandler)Com.Wrap(handlerPtr);
                try
                {
                    string? name = h.GetName(out nint n) >= 0 ? Take(n) : null;
                    string? shown = h.GetUIName(out nint u) >= 0 ? Take(u) : null;
                    string? icon = h.GetIconLocation(out nint i, out int _) >= 0 ? Take(i) : null;
                    if (name != null && shown != null && !list.Any(x => x.Shown == shown)) list.Add(new Handler(name, shown, icon));
                }
                finally
                {
                    Com.Release(h);
                }
            }
        }
        finally
        {
            Com.Release(all);
        }
        return list;
    }

    /// <summary>Opens the items with an app from <see cref="Handlers"/>. Runs on the shell thread. False when it couldn't.</summary>
    public static bool OpenWith(string handlerName, string extension, IReadOnlyList<string> paths)
    {
        if (SHAssocEnumHandlers(extension, 1, out nint enumPtr) < 0 || enumPtr == 0) return false;
        IEnumAssocHandlers all = (IEnumAssocHandlers)Com.Wrap(enumPtr);
        try
        {
            while (all.Next(1, out nint handlerPtr, out uint got) == 0 && got == 1)
            {
                IAssocHandler h = (IAssocHandler)Com.Wrap(handlerPtr);
                try
                {
                    if (h.GetName(out nint n) < 0 || Take(n) != handlerName) continue;
                    nint data = DataObject(paths);
                    if (data == 0) return false;
                    try
                    {
                        return h.Invoke(data) >= 0;
                    }
                    finally
                    {
                        Marshal.Release(data);
                    }
                }
                finally
                {
                    Com.Release(h);
                }
            }
        }
        finally
        {
            Com.Release(all);
        }
        return false;
    }

    /// <summary>The items as Explorer hands them to an app (an IDataObject of the shell's), or 0.</summary>
    private static unsafe nint DataObject(IReadOnlyList<string> paths)
    {
        nint[] lists = new nint[paths.Count];
        try
        {
            for (int i = 0; i < paths.Count; i++)
                if (Native.SHParseDisplayName(paths[i], 0, out lists[i], 0, out _) < 0) return 0;
            nint arrayPtr;
            fixed (nint* p = lists) if (SHCreateShellItemArrayFromIDLists((uint)lists.Length, p, out arrayPtr) < 0) return 0;
            IShellItemArray array = (IShellItemArray)Com.Wrap(arrayPtr);
            try
            {
                Guid bhid = new("B8C0BD9F-ED24-455c-83E6-D5390C4FE8C4"), iid = new("0000010e-0000-0000-C000-000000000046");
                return array.BindToHandler(0, ref bhid, ref iid, out nint data) >= 0 ? data : 0;
            }
            finally
            {
                Com.Release(array);
            }
        }
        finally
        {
            foreach (nint l in lists) if (l != 0) Marshal.FreeCoTaskMem(l);
        }
    }

    private static string? Take(nint p)
    {
        if (p == 0) return null;
        string s = Marshal.PtrToStringUni(p) ?? "";
        Marshal.FreeCoTaskMem(p);
        return s;
    }

    [GeneratedComInterface, Guid("973810ae-9599-4b88-9e4d-6ee98c9552da")]
    internal partial interface IEnumAssocHandlers
    {
        [PreserveSig] int Next(uint celt, out nint handler, out uint fetched);
    }

    [GeneratedComInterface, Guid("F04061AC-1659-4a3f-A954-775AA57FC083")]
    internal partial interface IAssocHandler
    {
        [PreserveSig] int GetName(out nint name);
        [PreserveSig] int GetUIName(out nint name);
        [PreserveSig] int GetIconLocation(out nint path, out int index);
        [PreserveSig] int IsRecommended();
        [PreserveSig] int MakeDefault(nint description);
        [PreserveSig] int Invoke(nint dataObject);
    }

    [GeneratedComInterface, Guid("b63ea76d-1f85-456f-a19c-48159efa858b")]
    internal partial interface IShellItemArray
    {
        [PreserveSig] int BindToHandler(nint pbc, ref Guid bhid, ref Guid riid, out nint ppv);
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHAssocEnumHandlers(string extension, int filter, out nint handlers);

    [LibraryImport("shell32.dll")]
    private static unsafe partial int SHCreateShellItemArrayFromIDLists(uint count, nint* lists, out nint array);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int pid);
}
