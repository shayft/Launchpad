using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace PersonalApps;

/// <summary>
/// The main window's memory: it reopens where it was and as big as it was. If that place is no
/// longer on a connected screen, it opens in the middle of the main screen. A window that was
/// maximized reopens maximized.
///
/// Call Restore once in the window's constructor, before the window is shown, and Shown each
/// time it is shown. The place is kept in the preferences, which the window saves when it hides
/// or closes.
/// </summary>
public sealed class WindowPlace
{
    private readonly Window _window;
    private readonly Preferences _preferences;
    private bool _maximizeWhenShown;

    private WindowPlace(Window window, Preferences preferences)
    {
        _window = window;
        _preferences = preferences;
    }

    /// <param name="width">The size for the first time the app opens, in the design's units.</param>
    public static WindowPlace Restore(Window window, Preferences preferences, double width, double height)
    {
        WindowPlace place = new(window, preferences);
        AppWindow app = window.AppWindow;
        double w = preferences.WindowWidth ?? width, h = preferences.WindowHeight ?? height;

        DisplayArea? screen = null;
        PointInt32 was = default;
        if (preferences.WindowX is int x && preferences.WindowY is int y)
        {
            was = new PointInt32(x, y);
            // Onto its old screen first, so the size below uses that screen's scale.
            app.Move(was);
            double there = Floating.Scale(window);
            screen = DisplayArea.GetFromRect(new RectInt32(x, y, (int)(w * there), (int)(h * there)), DisplayAreaFallback.None);
        }
        bool middle = screen == null;
        screen ??= DisplayArea.Primary;
        RectInt32 area = screen.WorkArea;
        if (middle) app.Move(new PointInt32(area.X, area.Y));

        double scale = Floating.Scale(window);
        int pw = Math.Min((int)Math.Round(w * scale), area.Width), ph = Math.Min((int)Math.Round(h * scale), area.Height);
        // A window pushed against a screen edge sits a few pixels past it, because its resize border is invisible.
        int slack = (int)Math.Round(8 * scale);
        int px = middle ? area.X + (area.Width - pw) / 2 : Math.Clamp(was.X, area.X - slack, Math.Max(area.X - slack, area.X + area.Width - pw + slack));
        int py = middle ? area.Y + (area.Height - ph) / 2 : Math.Clamp(was.Y, area.Y, Math.Max(area.Y, area.Y + area.Height - ph + slack));
        app.MoveAndResize(new RectInt32(px, py, pw, ph));

        place._maximizeWhenShown = preferences.WindowMaximized;
        app.Changed += place.Changed;
        return place;
    }

    /// <summary>Call after the window is shown. Maximizing a window shows it, so that waits until now.</summary>
    public void Shown()
    {
        if (!_maximizeWhenShown) return;
        _maximizeWhenShown = false;
        if (_window.AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();
    }

    private void Changed(AppWindow app, AppWindowChangedEventArgs args)
    {
        if (!args.DidPositionChange && !args.DidSizeChange) return;
        if (!app.IsVisible || app.Presenter is not OverlappedPresenter presenter) return;
        if (presenter.State == OverlappedPresenterState.Maximized)
        {
            // The size and place from before it was maximized are kept, for when it is restored.
            _preferences.WindowMaximized = true;
            return;
        }
        // A minimized window reports a place far off the screen.
        if (presenter.State != OverlappedPresenterState.Restored) return;
        double scale = Floating.Scale(_window);
        _preferences.WindowMaximized = false;
        _preferences.WindowX = app.Position.X;
        _preferences.WindowY = app.Position.Y;
        _preferences.WindowWidth = app.Size.Width / scale;
        _preferences.WindowHeight = app.Size.Height / scale;
    }
}
