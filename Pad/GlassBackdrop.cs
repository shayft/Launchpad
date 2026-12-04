using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Launchpad.Pad;

/// <summary>
/// The Glass background: Windows' Acrylic, mixed so the blurred windows behind show through as they
/// are. WinUI's own DesktopAcrylicBackdrop lays an almost opaque dark layer over the blur in the dark
/// theme (its luminosity layer), and even half of it, with a tint, took a white window down to 56%
/// (measured 4 Dec 2026). This one keeps a trace of it; the Launchpad's own dark layer on top is only
/// as strong as white names need over what is behind (see GlassDim).
/// </summary>
internal sealed partial class GlassBackdrop : SystemBackdrop
{
    private DesktopAcrylicController? _controller;
    private SystemBackdropConfiguration? _configuration;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        _controller = new DesktopAcrylicController
        {
            Kind = DesktopAcrylicKind.Thin,
            TintColor = Color.FromArgb(255, 30, 30, 34),
            TintOpacity = 0f,
            LuminosityOpacity = 0.15f,
            // See-through: Windows cross-fades between the Acrylic and this colour when a window becomes
            // active or not, which is how the blur fades in and out with the Launchpad (see Show).
            FallbackColor = Color.FromArgb(0, 0, 0, 0),
        };
        // Counted as in front only while the Launchpad is open, whatever Windows says about the window
        // (one that Windows didn't let come forward would otherwise show no blur).
        _configuration = new SystemBackdropConfiguration { IsInputActive = _shown, Theme = SystemBackdropTheme.Dark };
        _controller.SetSystemBackdropConfiguration(_configuration);
        _controller.AddSystemBackdropTarget(target);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        _controller?.RemoveSystemBackdropTarget(target);
        _controller?.Dispose();
        _controller = null;
        base.OnTargetDisconnected(target);
    }

    private bool _shown;

    /// <summary>
    /// The blur fades in as the Launchpad opens, and out as it closes, with Windows' own cross-fade
    /// between the Acrylic and its see-through fallback (Gu, 4 Dec 2026: the blur appeared and went at
    /// once while everything else faded).
    /// </summary>
    public void Show(bool on)
    {
        _shown = on;
        if (_configuration != null && _configuration.IsInputActive != on) _configuration.IsInputActive = on;
    }

    /// <summary>The theme stays dark and the window counts as active only while open, whatever WinUI says, so there is nothing to follow here.</summary>
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
    }
}
