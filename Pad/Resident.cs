using System.Runtime.InteropServices;

namespace Launchpad.Pad;

/// <summary>
/// Brings Launchpad's own memory back into RAM, on a background thread at low priority. In standby
/// Windows takes a sleeping app's memory out of RAM, and the first open afterwards then brought it
/// back itself, page by page, while fading in: Gu saw an obvious stutter on the first open of the day
/// and none a few seconds later (20 Nov 2026). Drawing the closed Launchpad's pages again brought
/// nothing back (it was all drawn already). Reading every page once does.
///
/// Reads through ReadProcessMemory on its own process rather than directly, so memory that is freed
/// meanwhile makes a read fail instead of the app crash. Only the app's own memory (private pages),
/// only pages that can be read, and never guard pages (a thread's stack growing) or memory shared with
/// the graphics card. Not the program files it has loaded: reading all of them took the app from
/// 200 MB in RAM to 417 MB and 672 ms of CPU, most of it parts it never uses, and Windows keeps
/// recently used program files in its cache anyway.
/// </summary>
internal static class Resident
{
    private const uint MemCommit = 0x1000, MemPrivate = 0x20000, MemImage = 0x1000000;
    /// <summary>Read-only, read-write, write-copy, and the same with execute.</summary>
    private const uint Readable = 0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80;
    private const uint Guard = 0x100, NoCache = 0x200, WriteCombine = 0x400;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo
    {
        public nint BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nuint RegionSize;
        public uint State, Protect, Type;
    }

    private static int _running;

    /// <summary>Starts reading, unless a read is still going.</summary>
    public static void Bring()
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return;
        Thread reader = new(() =>
        {
            try { ReadAll(); }
            catch (Exception e) { PersonalApps.ThisApp.Log($"resident: {e.Message}"); }
            finally { Interlocked.Exchange(ref _running, 0); }
        })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Launchpad memory back" };
        reader.Start();
    }

    private static void ReadAll()
    {
        nint process = GetCurrentProcess();
        byte[] buffer = new byte[64 * 1024];
        nuint size = (nuint)Marshal.SizeOf<MemoryInfo>();
        nint address = 0;
        while (VirtualQuery(address, out MemoryInfo info, size) != 0)
        {
            nint end = info.BaseAddress + (nint)info.RegionSize;
            if (info.State == MemCommit && info.Type == MemPrivate
                && (info.Protect & Readable) != 0 && (info.Protect & (Guard | NoCache | WriteCombine)) == 0)
            {
                for (nint at = info.BaseAddress; at < end; at += buffer.Length)
                    ReadProcessMemory(process, at, buffer, (nuint)Math.Min(buffer.Length, (long)(end - at)), out _);
            }
            if (end <= address) break;
            address = end;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern nuint VirtualQuery(nint address, out MemoryInfo info, nuint length);

    [DllImport("kernel32.dll")]
    private static extern bool ReadProcessMemory(nint process, nint address, [Out] byte[] buffer, nuint size, out nuint read);
}
