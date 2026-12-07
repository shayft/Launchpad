using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Launchpad.Model;

/// <summary>
/// Windows' own Open dialog, for Add file. WinUI's file picker turns a chosen shortcut into the file
/// it points to, which loses what the shortcut adds (a shortcut that runs a script points to
/// wscript.exe and passes the script); this dialog is told to hand back the shortcut itself.
/// </summary>
internal static partial class FilePicker
{
    private const uint NoDereferenceLinks = 0x00100000, ForceFileSystem = 0x40, FileMustExist = 0x1000;
    private const uint FileSystemPath = 0x80058000;

    /// <summary>The dialog's usual size on this laptop (1440 x 900 pixels at 175%), in units: where it is centred.</summary>
    private const int UsualWidth = 823, UsualHeight = 514;

    /// <summary>The chosen file's path, or null when cancelled. Modal over <paramref name="owner"/>, in the middle of its monitor.</summary>
    public static string? PickFile(nint owner)
    {
        IFileOpenDialog dialog = (IFileOpenDialog)Com.Create(new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7"), new Guid("d57c7288-d4ad-4768-be02-9d969532d960"));
        Centred place = new(owner);
        try
        {
            dialog.GetOptions(out uint options);
            dialog.SetOptions(options | NoDereferenceLinks | ForceFileSystem | FileMustExist);
            int shown = dialog.Show(place.Handle);
            place.Dispose();
            if (shown != 0) return null;
            dialog.GetResult(out nint pointer);
            Native.IShellItem item = (Native.IShellItem)Com.Wrap(pointer);
            try
            {
                return item.GetDisplayName(FileSystemPath, out nint p) == 0 ? TakeString(p) : null;
            }
            finally
            {
                Com.Release(item);
            }
        }
        finally
        {
            place.Dispose();
            Com.Release(dialog);
        }
    }

    /// <summary>
    /// What a dialog over the full-screen Launchpad belongs to, so it opens in the middle of the screen. Windows puts a
    /// dialog's top-left corner on its owner's: over the Launchpad that was the screen's corner (Add file until 7 Dec 2026,
    /// Add folder and the icon editor's Change until later that day). <see cref="Handle"/> is an invisible window of the
    /// dialog's usual size in the middle of the Launchpad's monitor, owned by the Launchpad, which is kept from taking
    /// clicks meanwhile as a dialog's own owner would be; or the Launchpad itself, should that window not be made.
    /// Disposed once the dialog has closed: the Launchpad takes clicks again, then the window goes.
    /// </summary>
    internal sealed class Centred : IDisposable
    {
        private readonly nint _owner;
        private bool _done;

        public nint Handle { get; }

        public Centred(nint owner)
        {
            _owner = owner;
            nint middle = MiddleOwner(owner);
            Handle = middle != 0 ? middle : owner;
            if (middle != 0) EnableWindow(owner, false);
        }

        public void Dispose()
        {
            if (_done || Handle == _owner) return;
            _done = true;
            EnableWindow(_owner, true);
            DestroyWindow(Handle);
        }
    }

    /// <summary>A hidden window of the dialog's usual size, centred in the work area of <paramref name="owner"/>'s monitor; 0 if it can't be made.</summary>
    private static nint MiddleOwner(nint owner)
    {
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(owner, 2), ref info)) return 0;
        double scale = Math.Max(1, Native.GetDpiForWindow(owner)) / 96.0;
        int width = (int)(UsualWidth * scale), height = (int)(UsualHeight * scale);
        Rect work = info.Work;
        int x = work.Left + Math.Max(0, (work.Right - work.Left - width) / 2), y = work.Top + Math.Max(0, (work.Bottom - work.Top - height) / 2);
        // A tool window (no taskbar button), a pop-up, never shown.
        return CreateWindowEx(0x80, "Static", "", 0x80000000, x, y, width, height, owner, 0, 0, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
    }

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(uint exStyle, string className, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnableWindow(nint window, [MarshalAs(UnmanagedType.Bool)] bool enable);

    private static string? TakeString(nint p)
    {
        string? s = Marshal.PtrToStringUni(p);
        Marshal.FreeCoTaskMem(p);
        return s;
    }

    /// <summary>IFileOpenDialog, as far as GetResult; the methods after it aren't called, so aren't listed.</summary>
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("d57c7288-d4ad-4768-be02-9d969532d960")]
    internal partial interface IFileOpenDialog
    {
        [PreserveSig] int Show(nint parent);
        void SetFileTypes(uint count, nint filters);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(nint events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(nint item);
        void SetFolder(nint item);
        void GetFolder(out nint item);
        void GetCurrentSelection(out nint item);
        void SetFileName(string name);
        void GetFileName(out nint name);
        void SetTitle(string title);
        void SetOkButtonLabel(string text);
        void SetFileNameLabel(string label);
        void GetResult(out nint item);
    }
}
