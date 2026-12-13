using System.Runtime.InteropServices;
using Launchpad.Model;

namespace Launchpad.Pad;

/// <summary>
/// Launchpad's own view of Shift, Ctrl and Alt kept in step with the keyboard.
///
/// Opened by a touchpad gesture that Windows turns into Ctrl+Shift+L and typed into at once, every
/// letter came out a capital in an English composition ("NIHAODDD"), Backspace did nothing and Shift
/// didn't switch to English, until the field was clicked (Gu, 21 Nov 2026; the keys pressed by hand
/// were fine). The gesture's keys carry no scan code. Its Shift went down as the right Shift, but
/// when Launchpad read its key-up Windows took it for the left Shift going up, so Launchpad's thread
/// went on counting the right Shift as held, while the keyboard itself had it up (a log of Gu's
/// opens: "thread Shift down, keyboard Shift up" at every letter). Windows makes capitals from the
/// thread's view, and the input method reads it too. It happened when Launchpad came forward before
/// the gesture let go of the keys (about 60 ms after the shortcut), not when it came forward after.
///
/// So whenever Launchpad handles a key, and when the search field gets the keyboard, any modifier
/// key its thread counts as held while the keyboard has it up is let go in the thread's view. Only
/// that way round: a key the keyboard has down is left alone, so a capital typed with Shift is never
/// lost. Nothing is sent to Windows or to any other app; it changes only what Launchpad's own thread
/// believes.
/// </summary>
internal sealed partial class PadWindow
{
    /// <summary>Shift, Ctrl and Alt, each as either key and as the left and right one.</summary>
    private static readonly int[] ModifierKeys = { 0x10, 0xA0, 0xA1, 0x11, 0xA2, 0xA3, 0x12, 0xA4, 0xA5 };

    /// <summary>The keyboard's state as the window thread sees it, read into the same buffer at every key.</summary>
    private static readonly byte[] KeyState = new byte[256];

    private static void MatchModifiers()
    {
        byte[] state = KeyState;
        if (!GetKeyboardState(state)) return;
        bool changed = false;
        foreach (int key in ModifierKeys)
        {
            if ((state[key] & 0x80) == 0 || (Native.GetAsyncKeyState(key) & 0x8000) != 0) continue;
            state[key] &= 0x7F;
            changed = true;
        }
        if (!changed) return;
        SetKeyboardState(state);
    }

    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState(byte[] state);

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);
}
