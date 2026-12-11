using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System.Runtime.InteropServices;
using Windows.System;
using Windows.UI.Core;

namespace PersonalApps.Controls;

/// <summary>Keys drawn as small key caps, as the design's Keys part.</summary>
public static class KeyCaps
{
    /// <summary>Fills a panel with one cap per key of a shortcut such as "Ctrl+Alt+Space".</summary>
    public static void Fill(Panel panel, string keys)
    {
        panel.Children.Clear();
        foreach (string key in keys.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            panel.Children.Add(new Border
            {
                Style = (Style)Application.Current.Resources["PaKey"],
                Child = new TextBlock { Style = (Style)Application.Current.Resources["PaKeyText"], Text = key },
            });
        }
    }
}

/// <summary>
/// ShortcutField: a shortcut the user can change. It shows the keys and a Change button. Pressing
/// Change starts recording: the next keys pressed become the shortcut. Esc cancels, and Backspace
/// or Delete leaves no shortcut.
///
/// Set Keys, and give TryChange something that takes the new shortcut and says whether it could
/// have it; another program may hold it already. Show what Problem reports in one line under the
/// row's label. While RecordingChanged says true, pause the app's own shortcuts, or pressing the
/// current one would run it instead of recording it.
///
/// While it records, it listens to the keyboard ahead of every other program, so that keys another
/// program holds as its shortcut arrive here instead of running that program. It listens only
/// while recording and only while this app's window is in front.
/// </summary>
public sealed partial class ShortcutField : UserControl
{
    private const int KeyboardHook = 13, WmKeyDown = 0x0100, WmAltKeyDown = 0x0104;
    private static readonly string[] Order = { "Win", "Ctrl", "Shift", "Alt" };

    private readonly StackPanel _caps = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _held = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _none = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hint = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _box;
    private readonly Button _button = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly HookProc _onHook; // kept alive: Windows holds on to it
    private readonly HashSet<string> _down = new();
    private nint _hook;
    private string _keys = "";
    private bool _recording;

    /// <summary>Takes the new shortcut, or "" for none, and returns false when it can't be had.</summary>
    public Func<string, bool>? TryChange { get; set; }

    public event Action<string>? Changed;

    /// <summary>A word from Strings to show under the row's label, or null when there is nothing to say.</summary>
    public event Action<string?>? Problem;

    public event Action<bool>? RecordingChanged;

    public ShortcutField()
    {
        _onHook = OnHook;
        IsTabStop = true;
        _none.Style = _hint.Style = (Style)Application.Current.Resources["PaCaption"];
        StackPanel inside = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        inside.Children.Add(_held);
        inside.Children.Add(_hint);
        // The look of a text field with the keyboard in it: a field's fill and a line in the app's color.
        _box = new Border
        {
            Height = 32,
            MinWidth = 128,
            Padding = new Thickness(12, 0, 12, 0),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(0, 0, 0, 2),
            Child = inside,
            Visibility = Visibility.Collapsed,
        };
        _button.Style = (Style)Application.Current.Resources["PaSubtleButton"];
        _button.Click += (_, _) =>
        {
            if (_recording) Stop();
            else Start();
        };
        Motion.AddPressScale(_button);

        StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(_caps);
        row.Children.Add(_none);
        row.Children.Add(_box);
        row.Children.Add(_button);
        Content = row;

        // Only used if the keyboard couldn't be listened to directly.
        PreviewKeyDown += (_, e) =>
        {
            if (!_recording || _hook != 0) return;
            e.Handled = true;
            ShowHeld();
            if (Modifier(e.Key) == null) Pressed(e.Key);
        };
        PreviewKeyUp += (_, e) =>
        {
            if (!_recording || _hook != 0) return;
            e.Handled = true;
            ShowHeld();
        };
        LostFocus += (_, _) =>
        {
            // This also fires when the focus moves between this control and its own button, which is
            // not a reason to stop. Only the focus going somewhere else is.
            if (_recording && !IsInside(FocusManager.GetFocusedElement(XamlRoot) as DependencyObject)) Stop();
        };
        ActualThemeChanged += (_, _) => Show();
        // The language is listened to only while the field is shown: Strings lasts as long as the app, so a field it
        // still told of was never let go, and each settings page made again kept its old fields.
        Loaded += (_, _) =>
        {
            Strings.Changed -= Show;
            Strings.Changed += Show;
            Show();
        };
        Unloaded += (_, _) =>
        {
            // WinUI can say Unloaded after Loaded when a field moves to another parent: it is still shown then.
            if (!IsLoaded) Strings.Changed -= Show;
            if (_recording) Stop();
        };
        Show();
    }

    /// <summary>The shortcut, such as "Ctrl+Alt+Space", or "" for none.</summary>
    public string Keys
    {
        get => _keys;
        set
        {
            _keys = value;
            Show();
        }
    }

    private bool IsInside(DependencyObject? element)
    {
        for (; element != null; element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element))
            if (ReferenceEquals(element, this)) return true;
        return false;
    }

    private void Start()
    {
        _recording = true;
        _down.Clear();
        _hook = SetWindowsHookEx(KeyboardHook, _onHook, GetModuleHandle(null), 0);
        RecordingChanged?.Invoke(true);
        Show();
        Focus(FocusState.Programmatic);
    }

    private void Stop()
    {
        _recording = false;
        if (_hook != 0)
        {
            UnhookWindowsHookEx(_hook);
            _hook = 0;
        }
        Problem?.Invoke(null);
        RecordingChanged?.Invoke(false);
        Show();
    }

    /// <summary>
    /// Every key on the computer comes here first while recording. It is kept from everything else,
    /// this app included, so that no shortcut runs. If another window has come to the front, the
    /// key is let through and recording stops: the keyboard must never stay taken.
    /// </summary>
    private nint OnHook(int code, nint wParam, nint lParam)
    {
        try
        {
            if (code >= 0 && _recording && Take(wParam, lParam)) return 1;
        }
        catch (Exception e)
        {
            // Out of a hook it would end the app (see Safe).
            Safe.Report(e, "shortcut field");
        }
        return CallNextHookEx(0, code, wParam, lParam);
    }

    /// <summary>True when the key is kept.</summary>
    private bool Take(nint wParam, nint lParam)
    {
        if (GetForegroundWindow() != Microsoft.UI.Win32Interop.GetWindowFromWindowId(XamlRoot.ContentIslandEnvironment.AppWindowId))
        {
            DispatcherQueue.Post(() => { if (_recording) Stop(); });
            return false;
        }
        VirtualKey key = (VirtualKey)Marshal.ReadInt32(lParam);
        bool down = (int)wParam is WmKeyDown or WmAltKeyDown;
        if (Modifier(key) is { } modifier)
        {
            if (down) _down.Add(modifier);
            else _down.Remove(modifier);
            DispatcherQueue.Post(() => { if (_recording) ShowHeld(); });
        }
        // Answered after this returns: Windows gives a hook very little time, and taking the keys may end the hook.
        else if (down) DispatcherQueue.Post(() => { if (_recording) Pressed(key); });
        return true;
    }

    private void Show()
    {
        _caps.Visibility = !_recording && _keys.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _none.Visibility = !_recording && _keys.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _box.Visibility = _recording ? Visibility.Visible : Visibility.Collapsed;
        KeyCaps.Fill(_caps, _keys);
        _none.Text = Strings.Get("None");
        _hint.Text = Strings.Get("PressKeys");
        _button.Content = Strings.Get(_recording ? "Cancel" : "Change");
        AutomationProperties.SetName(_button, (string)_button.Content);
        _box.Background = Look.Brush(this, "PaControl");
        _box.BorderBrush = Look.Brush(this, "Pa" + Look.Hue);
        if (_recording) ShowHeld();
    }

    private static string? Modifier(VirtualKey key) => key switch
    {
        VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl => "Ctrl",
        VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift => "Shift",
        VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu => "Alt",
        VirtualKey.LeftWindows or VirtualKey.RightWindows => "Win",
        _ => null,
    };

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    /// <summary>The modifier keys held now, in the order Windows writes them.</summary>
    private List<string> Held()
    {
        if (_hook != 0) return Order.Where(_down.Contains).ToList();
        List<string> held = new();
        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows)) held.Add("Win");
        if (IsDown(VirtualKey.Control)) held.Add("Ctrl");
        if (IsDown(VirtualKey.Shift)) held.Add("Shift");
        if (IsDown(VirtualKey.Menu)) held.Add("Alt");
        return held;
    }

    private void ShowHeld()
    {
        List<string> held = Held();
        KeyCaps.Fill(_held, string.Join('+', held));
        _held.Visibility = held.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _hint.Visibility = held.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>A key that isn't a modifier was pressed while recording.</summary>
    private void Pressed(VirtualKey key)
    {
        List<string> held = Held();
        if (held.Count == 0)
        {
            if (key == VirtualKey.Escape)
            {
                Stop();
                return;
            }
            if (key is VirtualKey.Back or VirtualKey.Delete)
            {
                Take("");
                return;
            }
        }
        if (KeyName(key) is not { } name) return;
        // A plain letter can't be a shortcut that works from anywhere: it would stop that letter being typed.
        bool functionKey = key is >= VirtualKey.F1 and <= VirtualKey.F24;
        if (held.Count == 0 && !functionKey)
        {
            Problem?.Invoke("NeedsModifier");
            return;
        }
        held.Add(name);
        Take(string.Join('+', held));
    }

    private void Take(string keys)
    {
        if (TryChange != null && !TryChange(keys))
        {
            Problem?.Invoke("AlreadyInUse");
            return;
        }
        _keys = keys;
        Stop();
        Changed?.Invoke(keys);
    }

    /// <summary>The key's name as Tray.SetShortcut reads it, or null for a key that can't be part of a shortcut.</summary>
    private static string? KeyName(VirtualKey key) => key switch
    {
        >= VirtualKey.A and <= VirtualKey.Z => ((char)('A' + (key - VirtualKey.A))).ToString(),
        >= VirtualKey.Number0 and <= VirtualKey.Number9 => ((char)('0' + (key - VirtualKey.Number0))).ToString(),
        >= VirtualKey.F1 and <= VirtualKey.F24 => "F" + (key - VirtualKey.F1 + 1),
        VirtualKey.Space => "Space",
        VirtualKey.Enter => "Enter",
        VirtualKey.Tab => "Tab",
        VirtualKey.Back => "Backspace",
        VirtualKey.Delete => "Delete",
        VirtualKey.Insert => "Insert",
        VirtualKey.Home => "Home",
        VirtualKey.End => "End",
        VirtualKey.PageUp => "PageUp",
        VirtualKey.PageDown => "PageDown",
        VirtualKey.Up => "Up",
        VirtualKey.Down => "Down",
        VirtualKey.Left => "Left",
        VirtualKey.Right => "Right",
        _ => null,
    };

    private delegate nint HookProc(int code, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint SetWindowsHookEx(int kind, HookProc proc, nint module, uint thread);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);
}
