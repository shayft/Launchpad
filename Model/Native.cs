using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Launchpad.Model;

/// <summary>The parts of Windows' shell Launchpad talks to directly: shell items, their icons, launching and window messages.</summary>
internal static partial class Native
{
    public static readonly Guid BhidEnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
    public static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    public static readonly Guid IidShellItem2 = new("7e9fb0d3-919f-4307-ab2e-9b1860310c93");
    public static readonly Guid IidEnumShellItems = new("70629033-e363-4a28-a567-0db78006e6d7");
    /// <summary>BHID_SFUIObject: what an item's own menu (IContextMenu) is asked for with.</summary>
    public static readonly Guid BhidSFUIObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5");
    public static readonly Guid IidContextMenu = new("000214e4-0000-0000-c000-000000000046");

    public const uint SigdnNormalDisplay = 0;
    public const uint SigdnParentRelativeParsing = 0x80018001;
    public const uint SigdnFileSysPath = 0x80058000;

    // Generated COM (see Com): methods are listed in their order in Windows' own headers, up to the last one used.
    // Interface pointers handed back come as nint and are wrapped with Com.Wrap, each its own wrapper, so one let go
    // is never handed out again for another object at the same address.

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    public partial interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint pbc, ref Guid bhid, ref Guid riid, out nint ppv);
        [PreserveSig] int GetParent(out nint ppsi);
        [PreserveSig] int GetDisplayName(uint sigdnName, out nint ppszName);
        [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        [PreserveSig] int Compare(nint psi, uint hint, out int piOrder);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93")]
    public partial interface IShellItem2 : IShellItem
    {
        [PreserveSig] int GetPropertyStore(int flags, ref Guid riid, out nint ppv);
        [PreserveSig] int GetPropertyStoreWithCreateObject(int flags, nint punkCreateObject, ref Guid riid, out nint ppv);
        [PreserveSig] int GetPropertyStoreForKeys(nint rgKeys, uint cKeys, int flags, ref Guid riid, out nint ppv);
        [PreserveSig] int GetPropertyDescriptionList(ref PropertyKey keyType, ref Guid riid, out nint ppv);
        [PreserveSig] int Update(nint pbc);
        [PreserveSig] int GetProperty(ref PropertyKey key, nint ppropvar);
        [PreserveSig] int GetCLSID(ref PropertyKey key, out Guid pclsid);
        [PreserveSig] int GetFileTime(ref PropertyKey key, out long pft);
        [PreserveSig] int GetInt32(ref PropertyKey key, out int pi);
        [PreserveSig] int GetString(ref PropertyKey key, out nint ppsz);
        [PreserveSig] int GetUInt32(ref PropertyKey key, out uint pui);
        [PreserveSig] int GetUInt64(ref PropertyKey key, out ulong pull);
        [PreserveSig] int GetBool(ref PropertyKey key, out int pf);
    }

    /// <summary>An item's menu, as Explorer shows it on a right-click: read for the commands it offers (see Apps.Verbs).</summary>
    [GeneratedComInterface, Guid("000214e4-0000-0000-c000-000000000046")]
    public partial interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(nint hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(nint pici);
        [PreserveSig] int GetCommandString(nuint idCmd, uint uType, nint pReserved, nint pszName, uint cchMax);
    }

    [DllImport("user32.dll")]
    public static extern nint CreatePopupMenu();

    [DllImport("user32.dll")]
    public static extern bool DestroyMenu(nint menu);

    [DllImport("user32.dll")]
    public static extern int GetMenuItemCount(nint menu);

    [DllImport("user32.dll")]
    public static extern uint GetMenuItemID(nint menu, int position);

    [GeneratedComInterface, Guid("70629033-e363-4a28-a567-0db78006e6d7")]
    public partial interface IEnumShellItems
    {
        /// <summary>One item at a time: <paramref name="rgelt"/> is where the one item's pointer goes.</summary>
        [PreserveSig] int Next(uint celt, out nint rgelt, out uint pceltFetched);
        [PreserveSig] int Skip(uint celt);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone(out nint ppenum);
    }

    [GeneratedComInterface, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    public partial interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size size, int flags, out nint phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Size
    {
        public int Cx, Cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropertyKey
    {
        public Guid Fmtid;
        public uint Pid;
    }

    /// <summary>Where a shortcut in the Apps folder points.</summary>
    public static PropertyKey LinkTargetParsingPath = new() { Fmtid = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), Pid = 2 };
    /// <summary>PKEY_Link_Arguments: what a shortcut passes its program.</summary>
    public static PropertyKey LinkArguments = new() { Fmtid = new Guid("436F2667-14E2-4FEB-B30A-146C53B5B674"), Pid = 100 };

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    public static extern int SHCreateItemFromParsingName(string path, nint pbc, [In] ref Guid riid, out nint ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int SHParseDisplayName(string name, nint pbc, out nint pidl, uint sfgaoIn, out uint psfgaoOut);

    [DllImport("ole32.dll")]
    public static extern void CoTaskMemFree(nint pv);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct ShellExecuteInfo
    {
        public int cbSize;
        public uint fMask;
        public nint hwnd;
        public string? lpVerb;
        public string? lpFile;
        public string? lpParameters;
        public string? lpDirectory;
        public int nShow;
        public nint hInstApp;
        public nint lpIDList;
        public string? lpClass;
        public nint hkeyClass;
        public uint dwHotKey;
        public nint hIcon;
        public nint hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool ShellExecuteEx(ref ShellExecuteInfo info);

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapInfoHeader
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapObject
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public short bmPlanes, bmBitsPixel;
        public nint bmBits;
    }

    [DllImport("gdi32.dll")]
    public static extern int GetObject(nint h, int size, out BitmapObject obj);

    [DllImport("gdi32.dll")]
    public static extern int GetDIBits(nint hdc, nint hbm, uint start, uint lines, [Out] byte[] bits, ref BitmapInfoHeader bmi, uint usage);

    [DllImport("gdi32.dll")]
    public static extern bool DeleteObject(nint h);

    [DllImport("user32.dll")]
    public static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll")]
    public static extern int ReleaseDC(nint hwnd, nint hdc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern nint FindWindow(string? className, string? windowName);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern nint FindWindowEx(nint parent, nint after, string? className, string? windowName);

    [DllImport("user32.dll")]
    public static extern nint GetFocus();

    [DllImport("user32.dll")]
    public static extern nint SetFocus(nint hwnd);

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll")]
    public static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll")]
    public static extern bool TerminateProcess(nint process, uint code);

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);

    [StructLayout(LayoutKind.Sequential)]
    public struct Margins
    {
        public int Left, Right, Top, Bottom;
    }

    [DllImport("dwmapi.dll")]
    public static extern int DwmExtendFrameIntoClientArea(nint hwnd, ref Margins margins);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(nint hwnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    public static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    public static extern void keybd_event(byte key, byte scan, uint flags, nint extra);

    /// <summary>A window class, for the plain windows of Launchpad's own: the solid backing, the bottom strip, the heartbeat.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WindowClass
    {
        public int Size;
        public uint Style;
        public nint Proc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string ClassName;
        public nint SmallIcon;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern ushort RegisterClassEx(ref WindowClass cls);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern nint CreateWindowEx(int exStyle, string className, string name, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern nint DefWindowProc(nint hwnd, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    public static extern bool DestroyWindow(nint hwnd);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    public static extern nint GetModuleHandle(string? name);

    [DllImport("user32.dll")]
    public static extern nint LoadCursor(nint instance, nint name);

    [DllImport("gdi32.dll")]
    public static extern nint GetStockObject(int kind);

    [DllImport("gdi32.dll")]
    public static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    public static extern nint CreateCompatibleBitmap(nint hdc, int width, int height);

    [DllImport("gdi32.dll")]
    public static extern nint SelectObject(nint hdc, nint thing);

    /// <summary>For a Windows.System dispatcher queue on a thread that has none, which Windows' own compositor needs.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DispatcherQueueOptions
    {
        public int Size, ThreadType, ApartmentType;
    }

    [DllImport("CoreMessaging.dll")]
    public static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(nint hwnd);

    public static string? TakeString(nint p)
    {
        if (p == 0) return null;
        string? s = Marshal.PtrToStringUni(p);
        CoTaskMemFree(p);
        return s;
    }

    /// <summary>Where a known folder is (Downloads, or one an app's id starts with), wherever it was moved to; null when Windows can't say.</summary>
    public static string? KnownFolder(Guid id)
    {
        int result = SHGetKnownFolderPath(id, 0, 0, out nint path);
        // Freed whether it worked or not, as Windows asks.
        string? found = TakeString(path);
        return result == 0 ? found : null;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([In, MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, nint token, out nint path);
}
