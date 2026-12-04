using System.Runtime.InteropServices;

namespace Launchpad.Pad;

/// <summary>
/// How many fingers touch a precision touchpad, and the middle of them sideways, read from its raw
/// reports: each finger's tip switch and X, and the touchpad's own clock. Launchpad hears the fingers lift this way a median
/// 13 ms before Windows' swipe engine switches from following them to coasting, and that switch
/// holds the pages still for one frame (Codex's plain-strip recordings, 18 Nov 2026); starting the
/// settle first keeps the hold out of sight (see <c>PadWindow.Pages.cs</c>).
///
/// Works with touchpads that report every finger in each report, as Windows' precision touchpads
/// usually do; a touchpad that spreads one moment over several reports gives no answer (-1), and the
/// pages then settle when Windows' engine lets go, as before.
/// </summary>
internal sealed class TouchpadContacts
{
    private const ushort Digitizer = 0x0D, Finger = 0x22, TipSwitch = 0x42, ContactCount = 0x54, GenericDesktop = 0x01, X = 0x30, ScanTime = 0x56;
    private const uint RidInput = 0x10000003, RidiPreparsedData = 0x20000005, RimTypeHid = 2;
    private const int HidpInput = 0;

    private sealed class Device
    {
        public nint Preparsed;
        /// <summary>For each report ID, the link collections of its fingers.</summary>
        public readonly Dictionary<byte, ushort[]> Fingers = new();
        /// <summary>The pad's width in its own units (the range of a finger's X).</summary>
        public double Width = 1;
    }

    /// <summary>
    /// From the last report read: the middle of the touching fingers, sideways, as a share of the pad's
    /// width (NaN when none touch or it can't be read), and the touchpad's own clock for that report in
    /// units of 0.1 ms, wrapping at 65536 (-1 when it has none). The fingers' speed as they lift is
    /// worked out from these (see <c>PadWindow.Pages.cs</c>); nothing is kept.
    /// </summary>
    public double MiddleX { get; private set; } = double.NaN;
    public int Scan { get; private set; } = -1;

    /// <summary>Touchpads seen so far; null for a device that can't be read.</summary>
    private readonly Dictionary<nint, Device?> _devices = new();
    private nint _buffer;
    private uint _capacity;
    private readonly ushort[] _usages = new ushort[32];

    /// <summary>The number of fingers touching in this report, or -1 when it can't tell.</summary>
    public int Read(nint rawInput)
    {
        uint header = (uint)(8 + 2 * IntPtr.Size), size = 0;
        if (GetRawInputData(rawInput, RidInput, 0, ref size, header) != 0 || size == 0) return -1;
        if (size > _capacity)
        {
            if (_buffer != 0) Marshal.FreeHGlobal(_buffer);
            _capacity = Math.Max(size, 512);
            _buffer = Marshal.AllocHGlobal((int)_capacity);
        }
        size = _capacity;
        uint read = GetRawInputData(rawInput, RidInput, _buffer, ref size, header);
        if (read == uint.MaxValue || read < header + 8) return -1;
        if ((uint)Marshal.ReadInt32(_buffer, 0) != RimTypeHid) return -1;
        nint handle = Marshal.ReadIntPtr(_buffer, 8);
        if (DeviceFor(handle) is not { } device) return -1;
        int length = Marshal.ReadInt32(_buffer, (int)header), count = Marshal.ReadInt32(_buffer, (int)header + 4);
        if (length < 1 || count < 1 || header + 8 + (long)count * length > read) return -1;
        // Several reports in one message: the last one is the latest moment.
        nint report = _buffer + (int)header + 8 + (count - 1) * length;
        return Touching(device, report, (uint)length);
    }

    private int Touching(Device device, nint report, uint length)
    {
        byte id = Marshal.ReadByte(report);
        if (!device.Fingers.TryGetValue(id, out ushort[]? links)) return -1;
        // The report says how many of its finger slots are in use. More contacts than it has room for:
        // the rest come in other reports, so it can't tell.
        int used = links.Length;
        if (HidP_GetUsageValue(HidpInput, Digitizer, 0, ContactCount, out uint contacts, device.Preparsed, report, length) >= 0)
        {
            if (contacts > links.Length) return -1;
            used = (int)contacts;
        }
        int touching = 0, placed = 0;
        double sum = 0;
        for (int f = 0; f < used; f++)
        {
            uint n = (uint)_usages.Length;
            if (HidP_GetUsages(HidpInput, Digitizer, links[f], _usages, ref n, device.Preparsed, report, length) < 0) continue;
            for (int i = 0; i < n; i++)
            {
                if (_usages[i] != TipSwitch) continue;
                touching++;
                if (HidP_GetUsageValue(HidpInput, GenericDesktop, links[f], X, out uint x, device.Preparsed, report, length) >= 0)
                {
                    sum += x;
                    placed++;
                }
                break;
            }
        }
        MiddleX = placed > 0 && placed == touching ? sum / placed / device.Width : double.NaN;
        Scan = HidP_GetUsageValue(HidpInput, Digitizer, 0, ScanTime, out uint scan, device.Preparsed, report, length) >= 0 ? (int)(scan & 0xFFFF) : -1;
        return touching;
    }

    private Device? DeviceFor(nint handle)
    {
        if (_devices.TryGetValue(handle, out Device? known)) return known;
        Device? device = null;
        try { device = Describe(handle); }
        catch (Exception e) { PersonalApps.ThisApp.Log($"touchpad: {e.Message}"); }
        _devices[handle] = device;
        return device;
    }

    /// <summary>Finds the finger collections in the touchpad's description of its reports.</summary>
    private static Device? Describe(nint handle)
    {
        uint size = 0;
        GetRawInputDeviceInfo(handle, RidiPreparsedData, 0, ref size);
        if (size == 0) return null;
        nint preparsed = Marshal.AllocHGlobal((int)size);
        if (GetRawInputDeviceInfo(handle, RidiPreparsedData, preparsed, ref size) == uint.MaxValue)
        {
            Marshal.FreeHGlobal(preparsed);
            return null;
        }
        ushort[] caps = new ushort[32];
        if (HidP_GetCaps(preparsed, caps) < 0 || caps[1] != Digitizer || caps[24] == 0)
        {
            Marshal.FreeHGlobal(preparsed);
            return null;
        }
        // HIDP_VALUE_CAPS, 72 bytes each: usage page at 0, report ID at 2, link collection at 6, its usage
        // and usage page at 8 and 10, a range flag at 12, the usage (or the first and last) from 56.
        ushort number = caps[24];
        byte[] values = new byte[number * 72];
        if (HidP_GetValueCaps(HidpInput, values, ref number, preparsed) < 0)
        {
            Marshal.FreeHGlobal(preparsed);
            return null;
        }
        Dictionary<byte, SortedSet<ushort>> fingers = new();
        double width = 1;
        for (int i = 0; i < number; i++)
        {
            int at = i * 72;
            ushort page = BitConverter.ToUInt16(values, at), link = BitConverter.ToUInt16(values, at + 6);
            ushort linkUsage = BitConverter.ToUInt16(values, at + 8), linkPage = BitConverter.ToUInt16(values, at + 10);
            ushort first = BitConverter.ToUInt16(values, at + 56), last = values[at + 12] != 0 ? BitConverter.ToUInt16(values, at + 58) : first;
            if (page != GenericDesktop || first > X || last < X || linkUsage != Finger || linkPage != Digitizer) continue;
            byte id = values[at + 2];
            (fingers.TryGetValue(id, out SortedSet<ushort>? set) ? set : fingers[id] = new()).Add(link);
            // The smallest and largest X, at 40 and 44.
            width = Math.Max(1, BitConverter.ToInt32(values, at + 44) - BitConverter.ToInt32(values, at + 40));
        }
        if (!fingers.Values.Any(f => f.Count >= 2))
        {
            Marshal.FreeHGlobal(preparsed);
            return null;
        }
        Device device = new() { Preparsed = preparsed, Width = width };
        foreach ((byte id, SortedSet<ushort> links) in fingers) device.Fingers[id] = links.ToArray();
        return device;
    }

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(nint rawInput, uint command, nint data, ref uint size, uint headerSize);

    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
    private static extern uint GetRawInputDeviceInfo(nint device, uint command, nint data, ref uint size);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(nint preparsed, [Out] ushort[] caps);

    [DllImport("hid.dll")]
    private static extern int HidP_GetValueCaps(int reportType, [Out] byte[] caps, ref ushort length, nint preparsed);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort link, [Out] ushort[] usages, ref uint length, nint preparsed, nint report, uint reportLength);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort link, ushort usage, out uint value, nint preparsed, nint report, uint reportLength);
}
