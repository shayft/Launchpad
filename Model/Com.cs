using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Launchpad.Model;

/// <summary>
/// Windows' COM objects (the shell's items and shortcuts, the jump list, the Open dialog, the wallpaper) without .NET's
/// built-in COM, which a precompiled program can't use: the interfaces are declared with [GeneratedComInterface], and
/// objects are made and wrapped here (7 Dec 2026). Each object is let go with <see cref="Release"/> on the thread that
/// used it, as Marshal.ReleaseComObject did, rather than by the garbage collector on a thread of its own.
/// </summary>
internal static partial class Com
{
    private static readonly StrategyBasedComWrappers Wrappers = new();

    /// <summary>A new object of the COM class <paramref name="clsid"/>, asked for as the interface <paramref name="iid"/>.</summary>
    public static object Create(Guid clsid, Guid iid)
    {
        // In this process or another, as .NET's Activator asked: the wallpaper's object lives in Explorer (7 Dec 2026).
        int hr = CoCreateInstance(clsid, 0, 0x15 /* CLSCTX_SERVER */, iid, out nint pointer);
        Marshal.ThrowExceptionForHR(hr);
        return Wrap(pointer);
    }

    /// <summary>The object behind a COM pointer someone handed over; the pointer's own reference is let go.</summary>
    public static object Wrap(nint pointer)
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

    /// <summary>Lets go of an object made or wrapped here, or handed back by one of its methods, now.</summary>
    public static void Release(object? o)
    {
        if (o is ComObject com) com.FinalRelease();
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint pointer);
}
