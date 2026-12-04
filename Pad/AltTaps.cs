namespace Launchpad.Pad;

/// <summary>
/// The decision alone, so it can be tested: fed every key going down or up, it says when Left Alt has
/// just been tapped twice (Gu's choice for the search bar, 4 Dec 2026). A tap is Left Alt down and up
/// within 0.4 s with no other key between; the second must go down within 0.4 s of the first going up.
/// Any other key, Right Alt included, down or up in between, and it starts over: Alt+Tab, Alt+F4,
/// Alt+Shift (Windows' keyboard switch) and Alt held for a menu never count.
/// </summary>
internal sealed class AltTaps
{
    public const int LeftAlt = 0xA4;
    /// <summary>Milliseconds: longest a tap may be held, and longest between the first going up and the second going down.</summary>
    public const uint MaxHold = 400, MaxGap = 400;

    private bool _down, _clean, _first;
    private uint _downAt, _firstUpAt;

    /// <param name="time">Milliseconds, as Windows stamps keys (it wraps around after 49 days; differences still work).</param>
    /// <returns>True on the second tap's key-up.</returns>
    public bool Key(int vk, bool down, uint time)
    {
        if (vk != LeftAlt)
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
}
