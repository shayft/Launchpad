namespace Launchpad.Pad;

/// <summary>
/// The decision alone, so it can be tested: fed every key going down or up, it says when a key has just
/// been tapped twice. Left Alt was Gu's choice for the search bar (4 Dec 2026), Ctrl the other one, as
/// Listary has it (5 Dec 2026); either Ctrl counts as Ctrl. A tap is the key down and up within 0.4 s
/// with no other key between; the second must go down within 0.4 s of the first going up. Any other
/// key, down or up in between, and it starts over: Alt+Tab, Ctrl+C, Alt+Shift (Windows' keyboard
/// switch), Right Alt for Left Alt, and a key held for a menu never count; nor does a click or the
/// wheel in between (Other).
/// </summary>
internal sealed class DoubleTap
{
    public const int LeftAlt = 0xA4, LeftCtrl = 0xA2, RightCtrl = 0xA3;
    /// <summary>Milliseconds: longest a tap may be held, and longest between the first going up and the second going down.</summary>
    public const uint MaxHold = 400, MaxGap = 400;

    private readonly int _key, _also;
    private bool _down, _clean, _first;
    private uint _downAt, _firstUpAt;

    private DoubleTap(int key, int also)
    {
        _key = key;
        _also = also;
    }

    public static DoubleTap ForLeftAlt() => new(LeftAlt, LeftAlt);

    public static DoubleTap ForCtrl() => new(LeftCtrl, RightCtrl);

    /// <param name="vk">The key, with left and right told apart (raw input names Alt and Ctrl alone: see its readers).</param>
    /// <param name="time">Milliseconds, as Windows stamps keys (it wraps around after 49 days; differences still work).</param>
    /// <returns>True on the second tap's key-up.</returns>
    public bool Key(int vk, bool down, uint time)
    {
        if (vk != _key && vk != _also)
        {
            _clean = false;
            _first = false;
            return false;
        }
        if (down)
        {
            // Held, Windows repeats the key-down: only the first counts.
            if (_down) return false;
            _down = true;
            _downAt = time;
            _clean = true;
            if (_first && time - _firstUpAt > MaxGap) _first = false;
            return false;
        }
        // Up without a down seen: pressed before the watch began.
        if (!_down) return false;
        _down = false;
        if (!_clean || time - _downAt > MaxHold)
        {
            _first = false;
            return false;
        }
        if (_first)
        {
            _first = false;
            return true;
        }
        _first = true;
        _firstUpAt = time;
        return false;
    }

    /// <summary>
    /// Not a key: a mouse button going down, or the wheel turned. Alt or Ctrl held for it is no tap: Ctrl+click
    /// twice picks two files, Alt+click twice puts two cursors in an editor (found 5 Dec 2026).
    /// </summary>
    public void Other()
    {
        _clean = false;
        _first = false;
    }

    /// <summary>
    /// A double tap may be on its way at this time: the key is down with nothing else, or one tap is done and the
    /// second may still come. The mouse is only watched then (see RawTaps).
    /// </summary>
    public bool Waiting(uint now) => (_down && _clean && now - _downAt <= MaxHold) || (_first && now - _firstUpAt <= MaxGap);

    /// <summary>Raw input's key as these decisions want it: Alt and Ctrl come as themselves, the right one with an E0 prefix.</summary>
    public static int FromRaw(int vk, bool e0) => vk switch
    {
        0x12 => e0 ? 0xA5 : LeftAlt,
        0x11 => e0 ? RightCtrl : LeftCtrl,
        _ => vk,
    };
}
