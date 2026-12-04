using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System.Runtime.InteropServices;

namespace Launchpad.Pad;

/// <summary>
/// A window background that is fully see-through: where the Launchpad draws nothing, the desktop
/// shows. With it the whole Launchpad, blurred wallpaper included, can fade in over the desktop
/// and out again, instead of appearing at once.
/// </summary>
internal sealed partial class ClearBackdrop : SystemBackdrop
{
    private static Windows.UI.Composition.Compositor? _compositor;
    private static nint _queue;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        target.SystemBackdrop = Compositor().CreateColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        target.SystemBackdrop = null;
        base.OnTargetDisconnected(target);
    }

    /// <summary>
    /// WinUI calls this when the window's theme changes (Windows switching light and dark, or the theme
    /// applied from Settings). The base version throws "the parameter is incorrect" for a backdrop that
    /// isn't one of WinUI's own; a clear background has nothing to change, so it does nothing.
    /// </summary>
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
    }

    /// <summary>Windows' own compositor, which needs a Windows.System dispatcher queue on this thread; WinUI doesn't always make one.</summary>
    private static Windows.UI.Composition.Compositor Compositor()
    {
        if (_compositor != null) return _compositor;
        if (Windows.System.DispatcherQueue.GetForCurrentThread() == null && _queue == 0)
        {
            // This thread, single-threaded COM; kept for the life of the app.
            Options options = new() { Size = Marshal.SizeOf<Options>(), ThreadType = 2, ApartmentType = 2 };
            CreateDispatcherQueueController(options, out _queue);
        }
        return _compositor = new Windows.UI.Composition.Compositor();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Options
    {
        public int Size, ThreadType, ApartmentType;
    }

    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(Options options, out nint controller);
}
