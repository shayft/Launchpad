using System.Runtime.InteropServices;

namespace Launchpad.Model;

/// <summary>
/// Windows' own Open dialog, for Add file. WinUI's file picker turns a chosen shortcut into the file
/// it points to, which loses what the shortcut adds (a shortcut that runs a script points to
/// wscript.exe and passes the script); this dialog is told to hand back the shortcut itself.
/// </summary>
internal static class FilePicker
{
    private const uint NoDereferenceLinks = 0x00100000, ForceFileSystem = 0x40, FileMustExist = 0x1000;
    private const uint FileSystemPath = 0x80058000;

    /// <summary>The chosen file's path, or null when cancelled. Modal over <paramref name="owner"/>.</summary>
    public static string? PickFile(nint owner)
    {
        IFileOpenDialog dialog = (IFileOpenDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7"))!)!;
        try
        {
            dialog.GetOptions(out uint options);
            dialog.SetOptions(options | NoDereferenceLinks | ForceFileSystem | FileMustExist);
            if (dialog.Show(owner) != 0) return null;
            dialog.GetResult(out Native.IShellItem item);
            try
            {
                return item.GetDisplayName(FileSystemPath, out nint p) == 0 ? TakeString(p) : null;
            }
            finally
            {
                Marshal.ReleaseComObject(item);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(dialog);
        }
    }

    private static string? TakeString(nint p)
    {
        string? s = Marshal.PtrToStringUni(p);
        Marshal.FreeCoTaskMem(p);
        return s;
    }

    /// <summary>IFileOpenDialog, as far as GetResult; the methods after it aren't called, so aren't listed.</summary>
    [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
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
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName(out nint name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out Native.IShellItem item);
    }
}
