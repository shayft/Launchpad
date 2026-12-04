using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PersonalApps.Controls;

/// <summary>
/// Toast: a small message near the bottom of the window saying something just happened, usually
/// with Undo. Put one ToastHost over the window's content and call Show.
/// One at a time: a new message replaces the old one. It stays about six seconds, longer while hovered.
/// Use it instead of a dialog when the action can be undone. Don't use it for errors.
/// </summary>
public sealed partial class ToastHost : UserControl
{
    // Runs only while a message is showing.
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(6) };
    private Action? _action;
    private int _turn;

    public ToastHost()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Hide();
        ActionButton.Click += (_, _) =>
        {
            Action? action = _action;
            Hide();
            action?.Invoke();
        };
        Card.PointerEntered += (_, _) => _timer.Stop();
        Card.PointerExited += (_, _) =>
        {
            if (Visibility == Visibility.Visible) _timer.Start();
        };
        Motion.AddPressScale(ActionButton);
    }

    /// <summary>One or two words saying what happened ("Deleted"), and an action word when it can be undone.</summary>
    public void Show(string message, string? actionLabel = null, Action? action = null)
    {
        _turn++;
        _action = action;
        Message.Text = message;
        ActionButton.Content = actionLabel;
        ActionButton.Visibility = actionLabel == null ? Visibility.Collapsed : Visibility.Visible;
        Card.Padding = actionLabel == null ? new Thickness(16, 4, 16, 4) : new Thickness(16, 4, 4, 4);
        Visibility = Visibility.Visible;
        Motion.Arrive(new UIElement[] { Mover });
        _timer.Stop();
        _timer.Start();
    }

    public void Hide()
    {
        _timer.Stop();
        int turn = _turn;
        Motion.Leave(Mover, () =>
        {
            // A newer message may have arrived while this one was fading.
            if (turn == _turn) Visibility = Visibility.Collapsed;
        });
    }
}
