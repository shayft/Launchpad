namespace PersonalApps;

/// <summary>Writes a whole file so that a crash or a power cut leaves the old one or the new one, never half of one.</summary>
public static class SafeFile
{
    /// <summary>
    /// To a temporary file first, flushed to the disk, then swapped in. Without the flush, Windows could
    /// swap in a file whose contents hadn't reached the disk yet, and a power cut left it empty.
    /// </summary>
    public static void Write(string file, string text) => Write(file, System.Text.Encoding.UTF8.GetBytes(text));

    public static void Write(string file, ReadOnlySpan<byte> bytes)
    {
        string temporary = file + ".tmp";
        using (FileStream stream = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, file, true);
    }
}
