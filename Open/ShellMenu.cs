using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;

namespace Launchpad;

/// <summary>
/// Windows' own right-click menu for files and folders (Show more options), and its single commands (Properties, Pin
/// to Start…), shown and run here, in LaunchpadOpen.exe, not in Launchpad: the code other programs add to that menu
/// (an archiver's, a cloud drive's, a virus scanner's…) loads into whichever process shows it, so it can neither crash Launchpad nor stay
/// in its memory. Launchpad starts this with the items and where the pointer is, and reads one line back when the
/// menu closes: "cancelled", "rename" (Launchpad renames in place, as a view must), or "chose" and the command's
/// name. A command that opens a window (Properties) runs in this process, which stays until its windows have closed.
///
///   LaunchpadOpen.exe --shell-menu x y launchpad-pid shift folder [items…]   (no items: the folder's empty space)
///   LaunchpadOpen.exe --shell-verb verb launchpad-pid folder items…
///   LaunchpadOpen.exe --shell-verbs out-file folder [items…]                  (the menu's entries, for checks)
///   LaunchpadOpen.exe --shell-session launchpad-pid folder [items…]           (the entries for Launchpad's own menu, then one run)
/// </summary>
internal static unsafe partial class ShellMenu
{
    private static readonly Guid IidContextMenu = new("000214e4-0000-0000-c000-000000000046");
    private static readonly Guid IidShellFolder = new("000214E6-0000-0000-C000-000000000046");
    private static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    private static readonly Guid IidShellItemArray = new("b63ea76d-1f85-456f-a19c-48159efa858b");
    private static readonly Guid BhidSFUIObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5");
    private static readonly Guid BhidSFObject = new("3981e224-f559-11d3-8e3a-00c04f6837d5");
    private static readonly StrategyBasedComWrappers Wrappers = new();

    private static IContextMenu? _menu;

    public static int Run(string[] args)
    {
        // Per monitor, as Launchpad is: its pointer position is in the screen's own pixels. Unaware, this process read
        // it as scaled, and at 175% the menu opened 1.75 times as far from the screen's corner as the pointer (10 Dec 2026).
        SetProcessDpiAwarenessContext(-4);
        if (OleInitialize(0) < 0) return 1;
        try
        {
            switch (args[0])
            {
                case "--shell-menu" when args.Length >= 6:
                    return ShowMenu(int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), args[4] == "1", args[5], args[6..]);
                case "--shell-session" when args.Length >= 3:
                    return Session(int.Parse(args[1]), args[2], args[3..]);
                // No items: a command of the folder's empty space (Open with Visual Studio).
                case "--shell-verb" when args.Length >= 4:
                    return RunVerb(args[1], int.Parse(args[2]), args[3], args[4..]);
                case "--shell-verbs" when args.Length >= 3:
                    return ListVerbs(args[1], args[2], args[3..]);
            }
            return 1;
        }
        catch (Exception e)
        {
            Say("error " + e.Message);
            return 1;
        }
    }

    private static void Say(string line)
    {
        try
        {
            Console.Out.WriteLine(line);
            Console.Out.Flush();
        }
        catch (Exception) { }
    }

    /// <summary>The menu for the items (all in <paramref name="folder"/>), or for the folder's empty space when there are none.</summary>
    private static IContextMenu MenuFor(nint window, string folder, string[] items)
    {
        Guid iid = IidContextMenu;
        if (items.Length == 0)
        {
            Guid si = IidShellItem, bhid = BhidSFObject, sf = IidShellFolder;
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(folder, 0, ref si, out nint itemPtr));
            IShellItem item = (IShellItem)Wrap(itemPtr);
            Marshal.ThrowExceptionForHR(item.BindToHandler(0, ref bhid, ref sf, out nint folderPtr));
            IShellFolder shellFolder = (IShellFolder)Wrap(folderPtr);
            Marshal.ThrowExceptionForHR(shellFolder.CreateViewObject(window, ref iid, out nint menuPtr));
            return (IContextMenu)Wrap(menuPtr);
        }
        nint[] lists = new nint[items.Length];
        try
        {
            for (int i = 0; i < items.Length; i++) Marshal.ThrowExceptionForHR(SHParseDisplayName(items[i], 0, out lists[i], 0, out _));
            Guid ia = IidShellItemArray, bhid = BhidSFUIObject;
            nint arrayPtr;
            fixed (nint* p = lists) Marshal.ThrowExceptionForHR(SHCreateShellItemArrayFromIDLists((uint)lists.Length, p, out arrayPtr));
            IShellItemArray array = (IShellItemArray)Wrap(arrayPtr);
            Marshal.ThrowExceptionForHR(array.BindToHandler(0, ref bhid, ref iid, out nint menuPtr));
            return (IContextMenu)Wrap(menuPtr);
        }
        finally
        {
            foreach (nint l in lists) if (l != 0) Marshal.FreeCoTaskMem(l);
        }
    }

    private static object Wrap(nint pointer)
    {
        try
        {
            return Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    private const uint First = 1, Last = 0x7FFF;
    // CMF_EXPLORE | CMF_CANRENAME, and CMF_ITEMMENU for items; CMF_EXTENDEDVERBS with Shift, as Explorer adds them.
    private static uint Flags(bool items, bool shift) => 0x4 | (items ? 0x10u | 0x80u : 0) | (shift ? 0x100u : 0);

    private static int ShowMenu(int x, int y, int launchpad, bool shift, string folder, string[] items)
    {
        nint window = MakeWindow(x, y);
        _menu = MenuFor(window, folder, items);
        nint popup = CreatePopupMenu();
        Marshal.ThrowExceptionForHR(_menu.QueryContextMenu(popup, 0, First, Last, Flags(items.Length > 0, shift)));
        // Launchpad let this process come forward before starting it; a menu needs its owner in front.
        SetForegroundWindow(window);
        uint chosen = TrackPopupMenuEx(popup, 0x0100 /* TPM_RETURNCMD */ | 0x0002 /* TPM_RIGHTBUTTON */, x, y, window, 0);
        PostMessageW(window, 0, 0, 0);
        AllowSetForegroundWindow(launchpad);
        if (chosen == 0)
        {
            Say("cancelled");
            return 0;
        }
        string verb = Verb(_menu, chosen - First) ?? "#" + MenuText(popup, chosen);
        if (verb.Equals("rename", StringComparison.OrdinalIgnoreCase))
        {
            Say("rename");
            return 0;
        }
        // Cut and Copy are left to Launchpad, which puts the files on the clipboard as plain data. Windows' own is
        // served by this process and is cut down to the bare file list when it ends a second later, losing the "cut"
        // mark, so a Cut pasted as a copy (10 Dec 2026).
        if (items.Length > 0 && (verb.Equals("cut", StringComparison.OrdinalIgnoreCase) || verb.Equals("copy", StringComparison.OrdinalIgnoreCase)))
        {
            Say("chose " + verb.ToLowerInvariant());
            return 0;
        }
        Say("chose " + verb);
        Invoke(_menu, window, (nint)(chosen - First), null, folder, x, y, shift);
        DestroyMenu(popup);
        WaitForWindows(window);
        return 0;
    }

    private static int RunVerb(string verb, int launchpad, string folder, string[] items)
    {
        nint window = MakeWindow(-32000, -32000);
        _menu = MenuFor(window, folder, items);
        nint popup = CreatePopupMenu();
        _menu.QueryContextMenu(popup, 0, First, Last, Flags(items.Length > 0, false) | 0x100);
        // By its id when the menu lists it under that name (some take only that), else by the name itself.
        uint id = FindVerb(popup, verb);
        AllowSetForegroundWindow(launchpad);
        Say("chose " + verb);
        Invoke(_menu, window, id != 0 ? (nint)(id - First) : 0, id != 0 ? null : verb, folder, 0, 0, false);
        DestroyMenu(popup);
        WaitForWindows(window);
        return 0;
    }

    private static uint FindVerb(nint menu, string verb)
    {
        int count = GetMenuItemCount(menu);
        for (int i = 0; i < count; i++)
        {
            uint id = GetMenuItemID(menu, i);
            if (id == 0xFFFFFFFF)
            {
                nint sub = GetSubMenu(menu, i);
                if (sub != 0 && FindVerb(sub, verb) is var found && found != 0) return found;
                continue;
            }
            if (id >= First && id <= Last && string.Equals(Verb(_menu!, id - First), verb, StringComparison.OrdinalIgnoreCase)) return id;
        }
        return 0;
    }

    /// <summary>
    /// Windows' menu for the items (or the folder's empty space), for Launchpad to show what Gu chose of it in its own
    /// menu (Gu, 12 Dec 2026: Send to, Cast to Device, WinRAR): one line per entry, "item", its id, how deep, its kind
    /// ("on", "off" dimmed, "line", "sub", "sub-sendto" for Send to, known by its entries being the SendTo folder's),
    /// its verb and its text, tab between; then "ready". Then one line from Launchpad: "pick id" runs that entry, in
    /// this menu as it was read, and this process stays while a window it opened is shown; anything else ends it.
    /// Reading it takes about a second (the code of every program that adds to it loads), so it is read while
    /// Launchpad's menu is already open.
    /// </summary>
    private static int Session(int launchpad, string folder, string[] items)
    {
        Console.OutputEncoding = Encoding.UTF8;
        nint window = MakeWindow(-32000, -32000);
        _menu = MenuFor(window, folder, items);
        nint popup = CreatePopupMenu();
        Marshal.ThrowExceptionForHR(_menu.QueryContextMenu(popup, 0, First, Last, Flags(items.Length > 0, false)));
        HashSet<string> sendTo = SendToNames();
        void Walk(nint menu, int depth)
        {
            int count = GetMenuItemCount(menu);
            for (int i = 0; i < count; i++)
            {
                uint id = GetMenuItemID(menu, i);
                string name = MenuTextAt(menu, i).Split('\t')[0].Trim();
                if (id == 0xFFFFFFFF)
                {
                    nint sub = GetSubMenu(menu, i);
                    if (sub != 0) Fill(sub, i);
                    int found = 0;
                    if (sub != 0) for (int k = 0; k < GetMenuItemCount(sub); k++) if (sendTo.Contains(MenuTextAt(sub, k))) found++;
                    Say($"item\t0\t{depth}\t{(found >= 2 ? "sub-sendto" : "sub")}\t\t{name}");
                    if (sub != 0) Walk(sub, depth + 1);
                }
                else if (id == 0) Say($"item\t0\t{depth}\tline\t\t");
                else
                {
                    bool dimmed = (GetMenuState(menu, (uint)i, 0x400 /* MF_BYPOSITION */) & 0x3 /* MF_GRAYED | MF_DISABLED */) != 0;
                    string verb = id >= First && id <= Last ? Verb(_menu!, id - First) ?? "" : "";
                    Say($"item\t{id}\t{depth}\t{(dimmed ? "off" : "on")}\t{verb}\t{name}");
                }
            }
        }
        Walk(popup, 0);
        Say("ready");
        string? line = Console.In.ReadLine();
        if (line == null || !line.StartsWith("pick ") || !uint.TryParse(line[5..], out uint chosen) || chosen < First || chosen > Last)
        {
            DestroyMenu(popup);
            return 0;
        }
        Say("chose " + (Verb(_menu, chosen - First) ?? "#" + MenuText(popup, chosen)));
        Invoke(_menu, window, (nint)(chosen - First), null, folder, 0, 0, false);
        DestroyMenu(popup);
        WaitForWindows(window);
        AllowSetForegroundWindow(launchpad);
        return 0;
    }

    /// <summary>A submenu told it is opening, as Windows does: some fill it only then (an archiver's, Send to, Open with).</summary>
    private static void Fill(nint sub, int position)
    {
        const uint InitMenuPopup = 0x0117;
        if (_menu is IContextMenu3 three) three.HandleMenuMsg2(InitMenuPopup, sub, position, out _);
        else if (_menu is IContextMenu2 two) two.HandleMenuMsg(InitMenuPopup, sub, position);
    }

    /// <summary>The names Windows shows for what is in the SendTo folder ("Documents", "Desktop (create shortcut)").</summary>
    private static HashSet<string> SendToNames()
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string file in Directory.EnumerateFiles(Environment.GetFolderPath(Environment.SpecialFolder.SendTo)))
            {
                if (Path.GetFileName(file).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                Guid si = IidShellItem;
                if (SHCreateItemFromParsingName(file, 0, ref si, out nint itemPtr) < 0) continue;
                IShellItem item = (IShellItem)Wrap(itemPtr);
                if (item.GetDisplayName(0 /* SIGDN_NORMALDISPLAY */, out nint text) < 0) continue;
                names.Add(Marshal.PtrToStringUni(text) ?? "");
                Marshal.FreeCoTaskMem(text);
            }
        }
        catch (Exception) { }
        return names;
    }

    private static int ListVerbs(string output, string folder, string[] items)
    {
        nint window = MakeWindow(-32000, -32000);
        _menu = MenuFor(window, folder, items);
        nint popup = CreatePopupMenu();
        Marshal.ThrowExceptionForHR(_menu.QueryContextMenu(popup, 0, First, Last, Flags(items.Length > 0, false)));
        StringBuilder text = new();
        void Walk(nint menu, string indent)
        {
            int count = GetMenuItemCount(menu);
            for (int i = 0; i < count; i++)
            {
                uint id = GetMenuItemID(menu, i);
                string name = MenuTextAt(menu, i);
                if (id == 0xFFFFFFFF)
                {
                    text.AppendLine($"{indent}{name} >");
                    if (GetSubMenu(menu, i) is var sub && sub != 0)
                    {
                        Fill(sub, i);
                        Walk(sub, indent + "  ");
                    }
                }
                else if (id != 0) text.AppendLine($"{indent}{name}\t{(id >= First && id <= Last ? Verb(_menu!, id - First) : "")}");
            }
        }
        Walk(popup, "");
        File.WriteAllText(output, text.ToString(), Encoding.UTF8);
        DestroyMenu(popup);
        return 0;
    }

    /// <summary>The command's own name ("properties", "pintohome"), when its handler gives one.</summary>
    private static string? Verb(IContextMenu menu, uint offset)
    {
        char* buffer = stackalloc char[260];
        buffer[0] = '\0';
        // GCS_VERBW
        if (menu.GetCommandString(offset, 4, 0, (nint)buffer, 260) < 0) return null;
        string verb = new(buffer);
        return verb.Length > 0 ? verb : null;
    }

    private static string MenuText(nint menu, uint id)
    {
        char* buffer = stackalloc char[260];
        int n = GetMenuStringW(menu, id, buffer, 260, 0 /* MF_BYCOMMAND */);
        return new string(buffer, 0, Math.Max(0, n)).Replace("&", "");
    }

    private static string MenuTextAt(nint menu, int position)
    {
        char* buffer = stackalloc char[260];
        int n = GetMenuStringW(menu, (uint)position, buffer, 260, 0x400 /* MF_BYPOSITION */);
        return new string(buffer, 0, Math.Max(0, n)).Replace("&", "");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InvokeInfo
    {
        public int Size;
        public uint Mask;
        public nint Window;
        public nint Verb;
        public nint Parameters;
        public nint Directory;
        public int Show;
        public uint HotKey;
        public nint Icon;
        public nint Title;
        public nint VerbW;
        public nint ParametersW;
        public nint DirectoryW;
        public nint TitleW;
        public int X, Y;
    }

    private static void Invoke(IContextMenu menu, nint window, nint offset, string? verb, string folder, int x, int y, bool shift)
    {
        nint verbA = verb != null ? Marshal.StringToHGlobalAnsi(verb) : offset;
        nint verbW = verb != null ? Marshal.StringToHGlobalUni(verb) : offset;
        nint dirA = Marshal.StringToHGlobalAnsi(folder), dirW = Marshal.StringToHGlobalUni(folder);
        try
        {
            InvokeInfo info = new()
            {
                Size = sizeof(InvokeInfo),
                // CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE | CMIC_MASK_ASYNCOK, and CMIC_MASK_SHIFT_DOWN with Shift.
                Mask = 0x4000 | 0x20000000 | 0x00100000 | (shift ? 0x10000000u : 0),
                Window = window,
                Verb = verbA,
                VerbW = verbW,
                Directory = dirA,
                DirectoryW = dirW,
                Show = 1,
                X = x,
                Y = y,
            };
            menu.InvokeCommand((nint)(&info));
        }
        finally
        {
            if (verb != null)
            {
                Marshal.FreeHGlobal(verbA);
                Marshal.FreeHGlobal(verbW);
            }
            Marshal.FreeHGlobal(dirA);
            Marshal.FreeHGlobal(dirW);
        }
    }

    /// <summary>
    /// Stays while a window the command opened is shown (Properties, a question, a progress window), handing on
    /// messages, and ends a second and a half after the last one closed; an hour at most.
    /// </summary>
    private static void WaitForWindows(nint own)
    {
        ShowWindow(own, 0);
        long quietSince = Environment.TickCount64, started = quietSince;
        while (Environment.TickCount64 - started < 3_600_000)
        {
            while (PeekMessageW(out Msg msg, 0, 0, 0, 1))
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
            if (HasWindows(own)) quietSince = Environment.TickCount64;
            else if (Environment.TickCount64 - quietSince > 1500) break;
            MsgWaitForMultipleObjects(0, 0, false, 100, 0x04FF);
        }
    }

    private static nint _own;
    private static bool _found;

    private static bool HasWindows(nint own)
    {
        _own = own;
        _found = false;
        EnumWindows(&FindOurs, 0);
        return _found;
    }

    [UnmanagedCallersOnly]
    private static int FindOurs(nint window, nint _)
    {
        GetWindowThreadProcessId(window, out uint pid);
        if (pid == (uint)Environment.ProcessId && window != _own && IsWindowVisible(window))
        {
            _found = true;
            return 0;
        }
        return 1;
    }

    // The menu's owner: a tool window of one pixel at the pointer, which hands the submenus' drawing messages to the
    // menu (Open with and Send to are drawn by their handlers).

    private static nint MakeWindow(int x, int y)
    {
        fixed (char* name = "LaunchpadShellMenu")
        {
            WindowClass wc = new() { Size = sizeof(WindowClass), Proc = &WindowProc, Instance = GetModuleHandleW(null), ClassName = name };
            RegisterClassExW(ref wc);
            // WS_EX_TOOLWINDOW, WS_POPUP: no taskbar button.
            nint window = CreateWindowExW(0x80, name, name, unchecked((int)0x80000000), x, y, 1, 1, 0, 0, wc.Instance, 0);
            ShowWindow(window, 4 /* SW_SHOWNOACTIVATE */);
            return window;
        }
    }

    [UnmanagedCallersOnly]
    private static nint WindowProc(nint window, uint message, nint w, nint l)
    {
        // WM_INITMENUPOPUP, WM_DRAWITEM, WM_MEASUREITEM, WM_MENUCHAR
        if (_menu != null && message is 0x117 or 0x2B or 0x2C or 0x120)
        {
            try
            {
                if (_menu is IContextMenu3 three && three.HandleMenuMsg2(message, w, l, out nint result) >= 0) return result;
                if (_menu is IContextMenu2 two && two.HandleMenuMsg(message, w, l) >= 0) return 0;
            }
            catch (Exception) { }
        }
        return DefWindowProcW(window, message, w, l);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClass
    {
        public int Size;
        public uint Style;
        public delegate* unmanaged<nint, uint, nint, nint, nint> Proc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public char* MenuName;
        public char* ClassName;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Window;
        public uint Message;
        public nint W, L;
        public uint Time;
        public int X, Y;
    }

    [GeneratedComInterface, Guid("000214e4-0000-0000-c000-000000000046")]
    internal partial interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(nint hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(nint pici);
        [PreserveSig] int GetCommandString(nuint idCmd, uint uType, nint pReserved, nint pszName, uint cchMax);
    }

    [GeneratedComInterface, Guid("000214f4-0000-0000-c000-000000000046")]
    internal partial interface IContextMenu2 : IContextMenu
    {
        [PreserveSig] int HandleMenuMsg(uint msg, nint wParam, nint lParam);
    }

    [GeneratedComInterface, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719")]
    internal partial interface IContextMenu3 : IContextMenu2
    {
        [PreserveSig] int HandleMenuMsg2(uint msg, nint wParam, nint lParam, out nint result);
    }

    [GeneratedComInterface, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    internal partial interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint pbc, ref Guid bhid, ref Guid riid, out nint ppv);
        [PreserveSig] int GetParent(out nint parent);
        [PreserveSig] int GetDisplayName(uint sigdn, out nint name);
    }

    [GeneratedComInterface, Guid("b63ea76d-1f85-456f-a19c-48159efa858b")]
    internal partial interface IShellItemArray
    {
        [PreserveSig] int BindToHandler(nint pbc, ref Guid bhid, ref Guid riid, out nint ppv);
    }

    [GeneratedComInterface, Guid("000214E6-0000-0000-C000-000000000046")]
    internal partial interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(nint hwnd, nint pbc, nint name, nint eaten, nint pidl, nint attributes);
        [PreserveSig] int EnumObjects(nint hwnd, uint flags, nint enumList);
        [PreserveSig] int BindToObject(nint pidl, nint pbc, ref Guid riid, out nint ppv);
        [PreserveSig] int BindToStorage(nint pidl, nint pbc, ref Guid riid, out nint ppv);
        [PreserveSig] int CompareIDs(nint lParam, nint pidl1, nint pidl2);
        [PreserveSig] int CreateViewObject(nint hwnd, ref Guid riid, out nint ppv);
    }

    [LibraryImport("ole32.dll")] private static partial int OleInitialize(nint reserved);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetProcessDpiAwarenessContext(nint context);
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int SHCreateItemFromParsingName(string path, nint pbc, ref Guid riid, out nint ppv);
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int SHParseDisplayName(string name, nint pbc, out nint pidl, uint sfgaoIn, out uint sfgaoOut);
    [LibraryImport("shell32.dll")] private static partial int SHCreateShellItemArrayFromIDLists(uint count, nint* lists, out nint array);
    [LibraryImport("user32.dll")] private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyMenu(nint menu);
    [LibraryImport("user32.dll")] private static partial int GetMenuItemCount(nint menu);
    [LibraryImport("user32.dll")] private static partial uint GetMenuState(nint menu, uint item, uint flags);
    [LibraryImport("user32.dll")] private static partial uint GetMenuItemID(nint menu, int position);
    [LibraryImport("user32.dll")] private static partial nint GetSubMenu(nint menu, int position);
    [LibraryImport("user32.dll")] private static partial int GetMenuStringW(nint menu, uint item, char* text, int max, uint flags);
    [LibraryImport("user32.dll")] private static partial uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AllowSetForegroundWindow(int pid);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessageW(nint window, uint message, nint w, nint l);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint window, int show);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(nint window);
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint window, out uint pid);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint l);
    [LibraryImport("user32.dll")] private static partial nint DefWindowProcW(nint window, uint message, nint w, nint l);
    [LibraryImport("user32.dll")] private static partial ushort RegisterClassExW(ref WindowClass wc);
    [LibraryImport("user32.dll")] private static partial nint CreateWindowExW(int exStyle, char* className, char* title, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PeekMessageW(out Msg msg, nint window, uint min, uint max, uint remove);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool TranslateMessage(ref Msg msg);
    [LibraryImport("user32.dll")] private static partial nint DispatchMessageW(ref Msg msg);
    [LibraryImport("user32.dll")] private static partial uint MsgWaitForMultipleObjects(uint count, nint handles, [MarshalAs(UnmanagedType.Bool)] bool all, uint ms, uint wake);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandleW(string? name);
}
