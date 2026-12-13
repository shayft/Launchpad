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

    /// <summary>An entry of Windows' menu, as the helper read it: its id there, how deep, its kind ("on", "off", "line", "sub", "sub-sendto"), verb and text.</summary>
    internal sealed record MenuEntry(uint Id, int Depth, string Kind, string Verb, string Text);

    /// <summary>
    /// Windows' menu for items, read in the helper while Launchpad's own menu is open, so the entries Gu chose from it
    /// (Send to, Cast to Device, WinRAR) can fill Launchpad's own (12 Dec 2026). Reading takes about a second; an
    /// entry picked runs in the helper, in the menu as read. Disposed when Launchpad's menu closes: unpicked, it ends.
    /// </summary>
    internal sealed class MenuSession : IDisposable
    {
        private readonly Process _process;
        private bool _ended;

        /// <summary>The entries, in order, a submenu's after it one level deeper; empty when they couldn't be read.</summary>
        public Task<List<MenuEntry>> Entries { get; }

        private MenuSession(Process process)
        {
            _process = process;
            Entries = Task.Run(async () =>
            {
                List<MenuEntry> list = new();
                try
                {
                    while (await _process.StandardOutput.ReadLineAsync() is { } line && line != "ready")
                    {
                        string[] f = line.Split('\t');
                        if (f.Length >= 6 && f[0] == "item" && uint.TryParse(f[1], out uint id) && int.TryParse(f[2], out int depth))
                            list.Add(new MenuEntry(id, depth, f[3], f[4], f[5]));
                    }
                }
                catch (Exception e)
                {
                    PersonalApps.ThisApp.Log($"shell menu: {e.Message}");
                }
                return list;
            });
        }

        /// <summary>Starts reading the menu of the items (all in <paramref name="folder"/>), or of its empty space; null when the helper didn't start.</summary>
        public static MenuSession? Start(string folder, IReadOnlyList<string> items)
        {
            try
            {
                ProcessStartInfo start = new(Helper)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardInput = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8,
                    CreateNoWindow = true,
                };
                foreach (string a in new[] { "--shell-session", Environment.ProcessId.ToString(), folder }.Concat(items)) start.ArgumentList.Add(a);
                return Process.Start(start) is { } p ? new MenuSession(p) : null;
            }
            catch (Exception e)
            {
                PersonalApps.ThisApp.Log($"shell menu: {e.Message}");
                return null;
            }
        }

        /// <summary>Runs an entry in the helper; what it was ("chose …"), or null. Written at once, before the menu's closing ends the helper.</summary>
        public async Task<string?> Pick(uint id)
        {
            if (_ended) return null;
            _ended = true;
            try
            {
                // A window the command opens comes in front of the Launchpad.
                AllowSetForegroundWindow(_process.Id);
                _process.StandardInput.WriteLine("pick " + id);
                _process.StandardInput.Flush();
                return await _process.StandardOutput.ReadLineAsync();
            }
            catch (Exception e)
            {
                PersonalApps.ThisApp.Log($"shell menu: {e.Message}");
                return null;
            }
            finally
            {
                // Picked, the session is done with the helper, which goes on by itself while its window is open; Dispose,
                // which comes as the menu closes, then does nothing, so the handle was kept until .NET collected it.
                _process.Dispose();
            }
        }

        public void Dispose()
        {
            if (_ended) return;
            _ended = true;
            try
            {
                _process.StandardInput.WriteLine("end");
                _process.StandardInput.Close();
            }
            catch (Exception) { }
            _process.Dispose();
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

    private static bool _ole;

    /// <summary>
    /// Windows' own drag of the items, from the pointer with its button held: the shell's data object, as Explorer drags
    /// them, which any program takes. WinRT's StorageFile, used before, refused a shortcut outside the user's folders
    /// (D:\…\run.lnk: "Access is denied") and every hidden file, so they weren't dragged at all (13 Dec 2026). Holds the
    /// window's thread until the items are dropped or the drag is given up. False when Windows made nothing to drag.
    /// </summary>
    public static bool DragOut(nint window, IReadOnlyList<string> paths)
    {
        // Let go already: nothing is dropped.
        if (!ButtonHeld()) return true;
        nint data = DataObject(paths);
        if (data == 0) return false;
        Feeder feeder = new(GetCurrentThreadId(), window);
        try
        {
            // Windows' drag needs OLE on the thread (S_FALSE when it is there already).
            if (!_ole) _ole = OleInitialize(0) >= 0;
            new Thread(feeder.Run) { IsBackground = true, Name = "drag out" }.Start();
            int hr = SHDoDragDrop(window, data, 0, DropCopy | DropMove | DropLink, out _);
            if (hr < 0) PersonalApps.ThisApp.Log($"drag out: 0x{hr:X8}");
            return true;
        }
        finally
        {
            feeder.Done = true;
            Marshal.Release(data);
        }
    }

    /// <summary>
    /// Windows' drag follows the mouse messages of its thread, and WinUI has Windows send the mouse to the whole process as
    /// pointer messages instead (EnableMouseInPointer), which the drag never hears: it stood still, and letting go dropped
    /// nothing (13 Dec 2026). While it lasts, the pointer and the button are read every 15 ms and posted to the thread as
    /// the mouse messages the drag waits for.
    /// </summary>
    private sealed class Feeder(uint thread, nint window)
    {
        public volatile bool Done;

        public void Run()
        {
            (int X, int Y) last = (int.MinValue, 0);
            while (!Done)
            {
                Thread.Sleep(15);
                if (Done || !GetCursorPos(out Point p)) continue;
                // To the drag's own window, which has the mouse; the drag takes them from any of the thread's windows.
                GuiThreadInfo info = new() { Size = Marshal.SizeOf<GuiThreadInfo>() };
                nint to = GetGUIThreadInfo(thread, ref info) && info.Capture != 0 ? info.Capture : window;
                Point client = p;
                ScreenToClient(to, ref client);
                nint at = unchecked((int)((((uint)client.Y & 0xFFFF) << 16) | ((uint)client.X & 0xFFFF)));
                if (!ButtonHeld())
                {
                    PostMessageW(to, MouseUp, 0, at);
                    // Once is enough; again later only if the drag is still going.
                    Thread.Sleep(200);
                }
                else if ((p.X, p.Y) != last)
                {
                    PostMessageW(to, MouseMove, LeftHeld, at);
                    last = (p.X, p.Y);
                }
            }
        }
    }

    /// <summary>The mouse's main button is down now (the right one, physically, when Windows swaps them).</summary>
    private static bool ButtonHeld() => (GetAsyncKeyState(GetSystemMetrics(SwapButtons) != 0 ? 0x02 : 0x01) & 0x8000) != 0;

    private const uint DropCopy = 1, DropMove = 2, DropLink = 4, MouseMove = 0x0200, MouseUp = 0x0202;
    private const nint LeftHeld = 1;
    private const int SwapButtons = 23;

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int CaretLeft, CaretTop, CaretRight, CaretBottom;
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

    [LibraryImport("ole32.dll")]
    private static partial int OleInitialize(nint reserved);

    /// <summary>Windows' drag of a data object; with no drop source of the caller's, Windows' own is used.</summary>
    [LibraryImport("shell32.dll")]
    private static partial int SHDoDragDrop(nint window, nint data, nint source, uint allowed, out uint effect);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out Point p);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ScreenToClient(nint window, ref Point p);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int pid);
}
