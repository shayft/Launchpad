using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using static Launchpad.Model.Native;

namespace Launchpad.Model;

/// <summary>How an icon sits on its plate.</summary>
public enum IconKind
{
    /// <summary>Opaque over most of its square box: it fills the plate and takes the plate's corners.</summary>
    Square,
    /// <summary>Any other shape: centred at 70% on a plate tinted with its own colour.</summary>
    Shaped,
    /// <summary>Mostly white, made for a coloured tile: a deep plate so it stays visible.</summary>
    Light,
    /// <summary>Almost no colour: a light grey plate.</summary>
    Grey,
}

/// <summary>What was learned about one icon, kept beside its trimmed PNG.</summary>
public sealed class IconInfo
{
    public string File { get; set; } = "";
    public IconKind Kind { get; set; }
    /// <summary>The plate's colour as 0xRRGGBB.</summary>
    public uint Plate { get; set; }
    /// <summary>The trimmed picture's size in pixels; it is never shown more than twice as big.</summary>
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>2 once light Store logos sit on their app's own tile colour; older ones are rebuilt.</summary>
    public int Format { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(Dictionary<string, IconInfo>))]
internal partial class IconJson : JsonSerializerContext
{
}

/// <summary>
/// Rebuilds every icon onto one plate. Each is read once from Windows at 256 px, its empty margins
/// trimmed and its shape and main colour worked out, then saved as a PNG. The grid only ever shows
/// those files, so the shell is asked again only for something new.
/// </summary>
internal static class Icons
{
    public const uint Graphite = 0x5F5E5A;
    public const uint LightGrey = 0xE9E8E4;

    private static readonly object Gate = new();
    private static Dictionary<string, IconInfo> _index = new();
    private static string _folder = "";
    private static bool _dirty;

    public static void Init(string dataDir)
    {
        _folder = Path.Combine(dataDir, "icons");
        Directory.CreateDirectory(_folder);
        try
        {
            string file = Path.Combine(_folder, "index.json");
            if (System.IO.File.Exists(file))
                _index = JsonSerializer.Deserialize(System.IO.File.ReadAllText(file), IconJson.Default.DictionaryStringIconInfo) ?? new();
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"icon index: {e.Message}");
        }
        // Light Store logos from before their tile colour was read are made again, and so is a picture left
        // empty (written as the power went, before saves were flushed to the disk). The pictures' sizes come from
        // one listing of the folder, not a look at the disk for each of them (10 ms on the window thread at every
        // start); one elsewhere, from a data folder that was moved, is looked at itself.
        Dictionary<string, long> sizes = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (FileInfo file in new DirectoryInfo(_folder).EnumerateFiles()) sizes[Path.Combine(_folder, file.Name)] = file.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        long SizeOf(string file) => sizes.TryGetValue(file, out long size) ? size
            : !string.Equals(Path.GetDirectoryName(file), _folder, StringComparison.OrdinalIgnoreCase) && new FileInfo(file) is { Exists: true } other ? other.Length : 0;
        _index = _index.Where(pair => SizeOf(pair.Value.File) > 0 && (pair.Value.Kind != IconKind.Light || pair.Value.Format >= 2))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        Directory.CreateDirectory(OwnFolder);
    }

    /// <summary>Pictures chosen in the icon editor, kept here so they don't depend on the files they came from.</summary>
    private static string OwnFolder => Path.Combine(_folder, "own");

    private const string OwnPrefix = "own:";

    /// <summary>
    /// Where the icon editor's picture for an item is: "own:NAME.png" is one of Launchpad's own copies;
    /// any other text is a path, as layouts from before 2 Dec 2026 have it.
    /// </summary>
    public static string Resolve(string icon) => icon.StartsWith(OwnPrefix, StringComparison.Ordinal) ? Path.Combine(OwnFolder, icon[OwnPrefix.Length..]) : icon;

    /// <summary>
    /// A copy of a chosen picture (PNG, JPG, ICO, or a program's or shortcut's own icon), as Windows draws
    /// it at 256 px, named by its content. Returns what the layout keeps ("own:NAME.png"), or null when
    /// Windows couldn't draw it. Used from where it lay, a picture that was moved or deleted came back
    /// blank after Rebuild icons. Runs on the shell thread.
    /// </summary>
    public static string? KeepOwn(string file)
    {
        if (FromShell(file, 256, thumbnail: true) is not { } picture) return null;
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(BitConverter.GetBytes(picture.Width));
        hash.AppendData(BitConverter.GetBytes(picture.Height));
        hash.AppendData(picture.Pixels);
        string name = Convert.ToHexString(hash.GetHashAndReset())[..20] + ".png";
        string copy = Path.Combine(OwnFolder, name);
        if (!System.IO.File.Exists(copy)) Png.Write(copy, picture);
        return OwnPrefix + name;
    }

    /// <summary>What an export carries of the icon editor's own pictures: each as text (Base64), by name.</summary>
    public static Dictionary<string, string> OwnPictures(IEnumerable<string> icons)
    {
        Dictionary<string, string> pictures = new();
        foreach (string icon in icons)
        {
            if (!icon.StartsWith(OwnPrefix, StringComparison.Ordinal) || pictures.ContainsKey(icon)) continue;
            try
            {
                pictures[icon] = Convert.ToBase64String(System.IO.File.ReadAllBytes(Resolve(icon)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                PersonalApps.ThisApp.Log($"export picture {icon}: {e.Message}");
            }
        }
        return pictures;
    }

    /// <summary>An import's own pictures, put in place. Only names Launchpad gives them are taken, and only PNG files.</summary>
    public static void TakeOwnPictures(Dictionary<string, string> pictures)
    {
        foreach ((string icon, string text) in pictures)
        {
            string name = icon.StartsWith(OwnPrefix, StringComparison.Ordinal) ? icon[OwnPrefix.Length..] : "";
            if (name.Length != 24 || !name.EndsWith(".png", StringComparison.Ordinal) || !name[..20].All(Uri.IsHexDigit)) continue;
            try
            {
                byte[] bytes = Convert.FromBase64String(text);
                if (bytes.Length is < 8 or > 4_000_000 || bytes[0] != 137 || bytes[1] != (byte)'P') continue;
                string copy = Path.Combine(OwnFolder, name);
                if (!System.IO.File.Exists(copy)) PersonalApps.SafeFile.Write(copy, bytes);
            }
            catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
            {
                PersonalApps.ThisApp.Log($"import picture {icon}: {e.Message}");
            }
        }
    }

    public static IconInfo? Cached(string key)
    {
        lock (Gate) return _index.GetValueOrDefault(key);
    }

    /// <summary>Forgets every rebuilt icon, for Settings → Advanced → Rebuild icons.</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            _index.Clear();
            _dirty = true;
        }
        Save();
    }

    public static void Save()
    {
        Dictionary<string, IconInfo> copy;
        lock (Gate)
        {
            if (!_dirty) return;
            copy = new(_index);
            _dirty = false;
        }
        try
        {
            PersonalApps.SafeFile.Write(Path.Combine(_folder, "index.json"), JsonSerializer.Serialize(copy, IconJson.Default.DictionaryStringIconInfo));
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"icon index not saved: {e.Message}");
        }
    }

    /// <summary>The icon of a shell item ("shell:AppsFolder\…" or a path), rebuilt and cached. Runs on the shell thread.</summary>
    public static IconInfo? Build(string key, string parsingName)
    {
        if (Cached(key) is { } done) return done;
        Bgra? picture = FromShell(parsingName, 256);
        // Store apps are named PackageFamily!App; only their white logos were made for a coloured tile.
        bool store = parsingName.StartsWith("shell:AppsFolder\\") && parsingName.Contains('!');
        return picture == null ? null : Store(key, picture, store, store ? () => TileColor(parsingName["shell:AppsFolder\\".Length..]) : null);
    }

    /// <summary>
    /// A Store app's own tile colour, from its package's manifest (VisualElements BackgroundColor),
    /// or null when it has none ("transparent"). Only asked for a light logo that needs a plate.
    /// </summary>
    private static uint? TileColor(string appId)
    {
        int bang = appId.IndexOf('!');
        if (bang <= 0) return null;
        string family = appId[..bang], app = appId[(bang + 1)..];
        try
        {
            Windows.Management.Deployment.PackageManager packages = new();
            foreach (Windows.ApplicationModel.Package package in packages.FindPackagesForUser("", family))
            {
                string manifest = Path.Combine(package.InstalledPath, "AppxManifest.xml");
                if (!System.IO.File.Exists(manifest)) continue;
                // Read as text, not with .NET's XML reader, which brought about 3 MB of networking code into the app.
                string text = System.IO.File.ReadAllText(manifest);
                int at = text.IndexOf($"Id=\"{app}\"", StringComparison.Ordinal);
                int end = at < 0 ? -1 : text.IndexOf("</Application>", at, StringComparison.Ordinal);
                int color = at < 0 ? -1 : text.IndexOf("BackgroundColor=\"", at, StringComparison.Ordinal);
                if (color < 0 || (end >= 0 && color > end)) return null;
                string value = text.Substring(color + 17, Math.Min(7, text.Length - color - 17));
                if (value[0] == '#' && uint.TryParse(value[1..], System.Globalization.NumberStyles.HexNumber, null, out uint rgb)) return rgb;
                return null;
            }
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"tile colour {appId}: {e.Message}");
        }
        return null;
    }

    /// <summary>A picture the user chose for an item, through the same steps.</summary>
    public static IconInfo? BuildFromFile(string key, string file)
    {
        Bgra? picture = FromShell(file, 256, thumbnail: true);
        return picture == null ? null : Store(key, picture, false, null);
    }

    private static IconInfo? Store(string key, Bgra picture, bool store, Func<uint?>? tileColor)
    {
        IconInfo? info = Analyse(picture, store, out Bgra trimmed);
        if (info == null) return null;
        info.Format = 2;
        // A light logo was made for its app's coloured tile: that colour, or graphite when it has none.
        // A tile colour too pale to show a white logo is passed over.
        if (info.Kind == IconKind.Light && tileColor?.Invoke() is { } tile
            && 0.2126 * (tile >> 16 & 0xFF) + 0.7152 * (tile >> 8 & 0xFF) + 0.0722 * (tile & 0xFF) < 0.75 * 255) info.Plate = tile;
        string name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..20] + ".png";
        info.File = Path.Combine(_folder, name);
        try
        {
            Png.Write(info.File, trimmed);
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"icon not saved: {e.Message}");
            return null;
        }
        lock (Gate)
        {
            _index[key] = info;
            _dirty = true;
        }
        return info;
    }

    /// <summary>A small picture for a This PC row, straight from the shell: for programs, shortcuts and icons, which each have their own. Runs on the shell thread.</summary>
    public static Bgra? Small(string path, int size) => FromShell(path, size);

    /// <summary>
    /// The picture for a kind of file (".pdf") or for folders, from Windows' list of icons by type.
    /// The file itself is never opened, so the shell doesn't load that type's own add-ins into
    /// Launchpad: asking the shell for each file's icon loaded them, which held about 100 MB more
    /// after a few hundred searches.
    /// </summary>
    public static Bgra? ForType(string extension, bool folder)
    {
        ShFileInfo info = new();
        // SHGFI_ICON | SHGFI_LARGEICON | SHGFI_USEFILEATTRIBUTES
        if (SHGetFileInfo(folder ? "folder" : "file" + extension, folder ? 0x10u : 0x80u, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), 0x100 | 0x0 | 0x10) == 0 || info.Icon == 0) return null;
        try
        {
            if (!GetIconInfo(info.Icon, out IconParts parts)) return null;
            try
            {
                return parts.Color == 0 ? null : FromIconBitmaps(parts.Color, parts.Mask);
            }
            finally
            {
                if (parts.Color != 0) DeleteObject(parts.Color);
                if (parts.Mask != 0) DeleteObject(parts.Mask);
            }
        }
        finally
        {
            DestroyIcon(info.Icon);
        }
    }

    /// <summary>Explorer's word for a drive's kind ("Local Disk", "USB Drive"), from the drive itself. Runs on the shell thread.</summary>
    public static string DriveKind(string root)
    {
        ShFileInfo info = new();
        // SHGFI_TYPENAME, for the drive as it is.
        return SHGetFileInfo(root, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), 0x400) != 0 && !string.IsNullOrEmpty(info.TypeName) ? info.TypeName : root;
    }

    /// <summary>The name Explorer shows for a file or folder ("Desktop (create shortcut)" for what is in SendTo). Runs on the shell thread.</summary>
    public static string? DisplayName(string path)
    {
        ShFileInfo info = new();
        // SHGFI_DISPLAYNAME
        return SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), 0x200) != 0 && !string.IsNullOrEmpty(info.DisplayName) ? info.DisplayName : null;
    }

    /// <summary>A picture's or video's size as Explorer's Dimensions column writes it ("1920 x 1080"), or null. Runs on a shell thread.</summary>
    public static string? Dimensions(string path) => ReadString(path, new Guid("6444048F-4C8B-11D1-8B70-080036B11A03"), 13);

    /// <summary>A song's or video's length as Explorer's Length column writes it ("00:03:25"), or null. Runs on a shell thread.</summary>
    public static string? Length(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".mp3" or ".m4a" or ".wav" or ".flac" or ".wma" or ".aac" or ".ogg" or ".mp4" or ".mkv" or ".mov" or ".avi" or ".wmv" or ".webm" or ".m4v")) return null;
        Guid iid = IidShellItem2;
        if (SHCreateItemFromParsingName(path, 0, ref iid, out nint pointer) != 0) return null;
        Native.IShellItem2 item = (Native.IShellItem2)Com.Wrap(pointer);
        try
        {
            Native.PropertyKey key = new() { Fmtid = new Guid("64440490-4C8B-11D1-8B70-080036B11A03"), Pid = 3 };
            if (item.GetUInt64(ref key, out ulong ticks) != 0 || ticks == 0) return null;
            TimeSpan t = TimeSpan.FromTicks((long)ticks);
            return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
        }
        finally
        {
            Com.Release(item);
        }
    }

    private static string? ReadString(string path, Guid fmtid, uint pid)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".tif" or ".tiff" or ".heic" or ".webp" or ".ico" or ".mp4" or ".mkv" or ".mov" or ".avi" or ".wmv" or ".webm" or ".m4v")) return null;
        Guid iid = IidShellItem2;
        if (SHCreateItemFromParsingName(path, 0, ref iid, out nint pointer) != 0) return null;
        Native.IShellItem2 item = (Native.IShellItem2)Com.Wrap(pointer);
        try
        {
            Native.PropertyKey key = new() { Fmtid = fmtid, Pid = pid };
            if (item.GetString(ref key, out nint p) != 0 || p == 0) return null;
            string s = Marshal.PtrToStringUni(p) ?? "";
            Marshal.FreeCoTaskMem(p);
            // Explorer's own text has invisible direction marks around the numbers.
            return new string(s.Where(c => c is not ('‎' or '‏' or '‪' or '‬')).ToArray());
        }
        finally
        {
            Com.Release(item);
        }
    }

    private static readonly Dictionary<string, string> TypeNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Explorer's name for a kind of file ("Text Document", "Application") or for folders ("File folder"),
    /// in Windows' words, by type only: the file isn't opened. Kept per kind.
    /// </summary>
    public static string TypeName(string extension, bool folder)
    {
        string key = folder ? "<folder>" : extension;
        lock (TypeNames)
            if (TypeNames.TryGetValue(key, out string? known)) return known;
        ShFileInfo info = new();
        // SHGFI_TYPENAME | SHGFI_USEFILEATTRIBUTES
        string name = SHGetFileInfo(folder ? "folder" : "file" + extension, folder ? 0x10u : 0x80u, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), 0x400 | 0x10) != 0 && !string.IsNullOrEmpty(info.TypeName)
            ? info.TypeName
            : extension.Length > 1 ? extension[1..].ToUpperInvariant() : "";
        lock (TypeNames) TypeNames[key] = name;
        return name;
    }

    /// <summary>An icon's colour bitmap (straight alpha, or none and a mask for old icons) as premultiplied BGRA.</summary>
    private static Bgra? FromIconBitmaps(nint color, nint mask)
    {
        if (ReadRaw(color) is not { } c) return null;
        byte[] px = c.Pixels;
        bool anyAlpha = false;
        for (int i = 3; i < px.Length; i += 4) if (px[i] != 0) { anyAlpha = true; break; }
        if (!anyAlpha)
        {
            // An old icon: its mask says what is see-through (white) and what is drawn (black).
            byte[]? m = mask != 0 ? ReadRaw(mask)?.Pixels : null;
            for (int i = 0; i < px.Length; i += 4) px[i + 3] = m != null && m.Length == px.Length && m[i] != 0 ? (byte)0 : (byte)255;
        }
        for (int i = 0; i < px.Length; i += 4)
        {
            int a = px[i + 3];
            px[i] = (byte)(px[i] * a / 255);
            px[i + 1] = (byte)(px[i + 1] * a / 255);
            px[i + 2] = (byte)(px[i + 2] * a / 255);
        }
        return c;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconParts
    {
        public int IsIcon, HotspotX, HotspotY;
        public nint Mask, Color;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(nint icon, out IconParts parts);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    /// <summary>Premultiplied BGRA pixels, top row first.</summary>
    public sealed record Bgra(int Width, int Height, byte[] Pixels);

    private static Bgra? FromShell(string parsingName, int size, bool thumbnail = false)
    {
        Guid iid = IidShellItem;
        if (SHCreateItemFromParsingName(parsingName, 0, ref iid, out nint pointer) != 0) return null;
        object o = Com.Wrap(pointer);
        try
        {
            if (o is not IShellItemImageFactory factory) return null;
            // 4 = the icon only, never a thumbnail of the file's content.
            int flags = thumbnail ? 0 : 4;
            if (factory.GetImage(new Size { Cx = size, Cy = size }, flags, out nint bitmap) != 0 || bitmap == 0) return null;
            try
            {
                return Read(bitmap);
            }
            finally
            {
                DeleteObject(bitmap);
            }
        }
        finally
        {
            Com.Release(o);
        }
    }

    private static Bgra? Read(nint bitmap)
    {
        if (ReadRaw(bitmap) is not { } picture) return null;
        byte[] pixels = picture.Pixels;
        // An icon with no transparency at all comes back with every alpha at zero.
        bool anyAlpha = false;
        for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] != 0) { anyAlpha = true; break; }
        if (!anyAlpha) for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return picture;
    }

    /// <summary>A bitmap's pixels as 32-bit BGRA, top row first, exactly as stored.</summary>
    private static Bgra? ReadRaw(nint bitmap)
    {
        if (GetObject(bitmap, Marshal.SizeOf<BitmapObject>(), out BitmapObject info) == 0) return null;
        int w = info.bmWidth, h = Math.Abs(info.bmHeight);
        if (w <= 0 || h <= 0) return null;
        BitmapInfoHeader header = new() { biSize = Marshal.SizeOf<BitmapInfoHeader>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        byte[] pixels = new byte[w * h * 4];
        nint dc = GetDC(0);
        try
        {
            if (GetDIBits(dc, bitmap, 0, (uint)h, pixels, ref header, 0) == 0) return null;
        }
        finally
        {
            ReleaseDC(0, dc);
        }
        return new Bgra(w, h, pixels);
    }

    /// <summary>Trims the empty margins and decides the plate. Null for a picture with nothing in it.</summary>
    private static IconInfo? Analyse(Bgra p, bool store, out Bgra trimmed)
    {
        int w = p.Width, h = p.Height;
        byte[] px = p.Pixels;
        int left = w, top = h, right = -1, bottom = -1;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            if (px[(y * w + x) * 4 + 3] <= 10) continue;
            if (x < left) left = x;
            if (x > right) right = x;
            if (y < top) top = y;
            if (y > bottom) bottom = y;
        }
        trimmed = p;
        if (right < 0) return null;
        int tw = right - left + 1, th = bottom - top + 1;
        byte[] cut = new byte[tw * th * 4];
        for (int y = 0; y < th; y++) Buffer.BlockCopy(px, ((top + y) * w + left) * 4, cut, y * tw * 4, tw * 4);
        trimmed = new Bgra(tw, th, cut);

        int opaque = 0, counted = 0, light = 0;
        double satSum = 0, alphaSum = 0, r = 0, g = 0, b = 0, weight = 0;
        for (int i = 0; i < cut.Length; i += 4)
        {
            int a = cut[i + 3];
            if (a > 200) opaque++;
            if (a < 128) continue;
            double bb = cut[i] * 255.0 / a / 255, gg = cut[i + 1] * 255.0 / a / 255, rr = cut[i + 2] * 255.0 / a / 255;
            double max = Math.Max(rr, Math.Max(gg, bb)), min = Math.Min(rr, Math.Min(gg, bb));
            double sat = max <= 0 ? 0 : (max - min) / max;
            double lum = 0.2126 * rr + 0.7152 * gg + 0.0722 * bb;
            counted++;
            if (lum > 0.86 && sat < 0.14) light++;
            satSum += sat * a;
            alphaSum += a;
            double wgt = sat * sat * a;
            r += rr * wgt;
            g += gg * wgt;
            b += bb * wgt;
            weight += wgt;
        }
        double coverage = opaque / (double)(tw * th);
        double aspect = tw / (double)th;
        double meanSat = alphaSum > 0 ? satSum / alphaSum : 0;
        IconInfo info = new() { Width = tw, Height = th };
        // 14% of the icon's main colour mixed into white.
        uint tint = weight > 0 ? Rgb(1 - 0.14 * (1 - r / weight), 1 - 0.14 * (1 - g / weight), 1 - 0.14 * (1 - b / weight)) : LightGrey;
        if (coverage >= 0.85 && aspect is > 0.85 and < 1.18)
        {
            // The tint is only seen when the picture is too small to fill the plate.
            info.Kind = IconKind.Square;
            info.Plate = tint;
        }
        else if (store && counted > 0 && light / (double)counted > 0.55)
        {
            info.Kind = IconKind.Light;
            info.Plate = Graphite;
        }
        else if (meanSat < 0.10 || weight <= 0)
        {
            info.Kind = IconKind.Grey;
            info.Plate = LightGrey;
        }
        else
        {
            info.Kind = IconKind.Shaped;
            info.Plate = tint;
        }
        return info;
    }

    private static uint Rgb(double r, double g, double b) =>
        ((uint)Math.Clamp(r * 255, 0, 255) << 16) | ((uint)Math.Clamp(g * 255, 0, 255) << 8) | (uint)Math.Clamp(b * 255, 0, 255);
}

/// <summary>Writes a PNG with nothing but .NET, from premultiplied BGRA.</summary>
internal static class Png
{
    private static readonly uint[] Crc = MakeCrc();

    public static void Write(string file, Icons.Bgra picture)
    {
        int w = picture.Width, h = picture.Height;
        byte[] src = picture.Pixels;
        byte[] raw = new byte[(w * 4 + 1) * h];
        int o = 0;
        for (int y = 0; y < h; y++)
        {
            raw[o++] = 0;
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                int a = src[i + 3];
                // Straight alpha, as PNG wants.
                raw[o++] = a == 0 ? (byte)0 : (byte)Math.Min(255, src[i + 2] * 255 / a);
                raw[o++] = a == 0 ? (byte)0 : (byte)Math.Min(255, src[i + 1] * 255 / a);
                raw[o++] = a == 0 ? (byte)0 : (byte)Math.Min(255, src[i] * 255 / a);
                raw[o++] = (byte)a;
            }
        }
        using MemoryStream packed = new();
        using (ZLibStream z = new(packed, CompressionLevel.Fastest, true)) z.Write(raw);
        using FileStream f = new(file + ".tmp", FileMode.Create);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        byte[] header = new byte[13];
        BigEndian(header, 0, (uint)w);
        BigEndian(header, 4, (uint)h);
        header[8] = 8;
        header[9] = 6;
        Chunk(f, "IHDR", header);
        Chunk(f, "IDAT", packed.ToArray());
        Chunk(f, "IEND", Array.Empty<byte>());
        // On the disk before it takes the old file's place (see SafeFile).
        f.Flush(flushToDisk: true);
        f.Close();
        File.Move(file + ".tmp", file, true);
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        byte[] len = new byte[4];
        BigEndian(len, 0, (uint)data.Length);
        s.Write(len);
        byte[] t = Encoding.ASCII.GetBytes(type);
        s.Write(t);
        s.Write(data);
        uint c = 0xFFFFFFFF;
        foreach (byte x in t) c = Crc[(c ^ x) & 0xFF] ^ (c >> 8);
        foreach (byte x in data) c = Crc[(c ^ x) & 0xFF] ^ (c >> 8);
        BigEndian(len, 0, c ^ 0xFFFFFFFF);
        s.Write(len);
    }

    private static void BigEndian(byte[] b, int at, uint v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    private static uint[] MakeCrc()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
