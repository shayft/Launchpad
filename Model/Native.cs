using System.Runtime.InteropServices;

namespace Launchpad.Model;

/// <summary>The parts of Windows' shell Launchpad talks to directly: shell items, their icons, launching and window messages.</summary>
internal static class Native
{
    public static readonly Guid BhidEnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
    public static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    public static readonly Guid IidShellItem2 = new("7e9fb0d3-919f-4307-ab2e-9b1860310c93");
    public static readonly Guid IidEnumShellItems = new("70629033-e363-4a28-a567-0db78006e6d7");

    public const uint SigdnNormalDisplay = 0;
    public const uint SigdnParentRelativeParsing = 0x80018001;
    public const uint SigdnFileSysPath = 0x80058000;

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint pbc, [In] ref Guid bhid, [In] ref Guid riid, out nint ppv);
        [PreserveSig] int GetParent(out IShellItem ppsi);
        [PreserveSig] int GetDisplayName(uint sigdnName, out nint ppszName);
        [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem2
    {
        [PreserveSig] int BindToHandler(nint pbc, [In] ref Guid bhid, [In] ref Guid riid, out nint ppv);
        [PreserveSig] int GetParent(out IShellItem ppsi);
        [PreserveSig] int GetDisplayName(uint sigdnName, out nint ppszName);
        [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
        [PreserveSig] int GetPropertyStore(int flags, [In] ref Guid riid, out nint ppv);
        [PreserveSig] int GetPropertyStoreWithCreateObject(int flags, nint punkCreateObject, [In] ref Guid riid, out nint ppv);
        [PreserveSig] int GetPropertyStoreForKeys(nint rgKeys, uint cKeys, int flags, [In] ref Guid riid, out nint ppv);
        [PreserveSig] int GetPropertyDescriptionList([In] ref PropertyKey keyType, [In] ref Guid riid, out nint ppv);
        [PreserveSig] int Update(nint pbc);
        [PreserveSig] int GetProperty([In] ref PropertyKey key, nint ppropvar);
        [PreserveSig] int GetCLSID([In] ref PropertyKey key, out Guid pclsid);
        [PreserveSig] int GetFileTime([In] ref PropertyKey key, out long pft);
        [PreserveSig] int GetInt32([In] ref PropertyKey key, out int pi);
        [PreserveSig] int GetString([In] ref PropertyKey key, out nint ppsz);
        [PreserveSig] int GetUInt32([In] ref PropertyKey key, out uint pui);
        [PreserveSig] int GetUInt64([In] ref PropertyKey key, out ulong pull);
        [PreserveSig] int GetBool([In] ref PropertyKey key, out int pf);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IEnumShellItems
    {
        [PreserveSig] int Next(uint celt, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IShellItem[] rgelt, out uint pceltFetched);
        [PreserveSig] int Skip(uint celt);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone(out IEnumShellItems ppenum);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory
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
    public static extern int SHCreateItemFromParsingName(string path, nint pbc, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);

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

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(nint hwnd);

    public static string? TakeString(nint p)
    {
        if (p == 0) return null;
        string? s = Marshal.PtrToStringUni(p);
        CoTaskMemFree(p);
        return s;
    }
}
