using Launchpad.Model;
using Launchpad.Pad;
using Launchpad.Search;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PersonalApps;
using System.Runtime;

namespace Launchpad;

/// <summary>
/// One process that starts at sign-in and waits. It holds the tray icon and the shortcut, the
/// Launchpad window (made once and only shown and hidden after that) and, when asked for, the
/// Settings window.
/// </summary>
public partial class App : Application
{
    private const string OpenShortcut = "Open";
    private const string BarShortcut = "SearchBar";
    /// <summary>Held by a trial copy with its own data folder: the installed copy leaves Left Alt twice to it meanwhile (a test of it).</summary>
    private const string TrialAltName = @"Local\Launchpad-AltTwice-Trial";

    private static Tray? _tray;
    private static MainWindow? _settingsWindow;
    private static List<AppEntry> _apps = new();
    private static Microsoft.UI.Dispatching.DispatcherQueueTimer? _rescan;
    private static long _rescanDue;
    private static readonly List<FileSystemWatcher> Watchers = new();

    internal static Preferences Preferences { get; private set; } = new();
    internal static Model.Settings Settings { get; private set; } = new();
    internal static Board Board { get; private set; } = new(new Model.Settings());
    internal static PadWindow? Pad { get; private set; }
    /// <summary>The search bar (Left Alt twice, or its own shortcut); made with the tray and the shortcut.</summary>
    internal static SearchBar? Bar { get; private set; }
    private static AltTwice? _altTwice;
    /// <summary>Set by LaunchpadKeys.exe on Left Alt twice over programs running as administrator; and set by Launchpad to stop it (see KeysHelper).</summary>
    private static EventWaitHandle? _keysTapped, _keysCtrl, _keysStop;
    /// <summary>When Left Alt twice was last acted on: Launchpad's own watch and the helper both hear the same taps.</summary>
    private static long _altTappedAt;
    private static Mutex? _trialAlt;
    private static bool _ownFolder;
    /// <summary>A shortcut is being recorded in Settings: taps heard by the helper are let go too.</summary>
    private static bool _shortcutsPaused;

    /// <summary>Tried in turn on the first start when Ctrl+Alt+Space is taken: ones other programs rarely use (Gu, 2 Dec 2026).</summary>
    private static readonly string[] OtherOpenKeys = { "Ctrl+Shift+Alt+Space", "Ctrl+Alt+L" };

    /// <summary>The day this copy was built (Settings → About), written in by Launchpad.csproj; null if it can't be read.</summary>
    internal static DateTime? BuildDate =>
        typeof(App).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false).OfType<System.Reflection.AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "BuildDate")?.Value is { } text && DateTime.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime day)
            ? day : null;

    /// <summary>Launchpad sets up its Start menu entry, Explorer menu and jump list: not a trial run with its own data folder, nor a run for pictures.</summary>
    internal static bool SetsUpWindows { get; private set; }

    /// <summary>False when another program already holds the shortcut.</summary>
    public static bool OpenShortcutWorks { get; private set; }

    /// <summary>The shortcut chosen in Settings, or Ctrl+Alt+Space. "" when it was cleared.</summary>
    public static string OpenKeys => Preferences.Shortcuts.GetValueOrDefault(OpenShortcut, "Ctrl+Alt+Space");

    /// <summary>False when another program already holds the search bar's keys.</summary>
    public static bool BarShortcutWorks { get; private set; }

    /// <summary>The search bar's own keys, none ("") unless set in Settings: Left Alt twice opens it.</summary>
    public static string BarKeys => Preferences.Shortcuts.GetValueOrDefault(BarShortcut, "");

    public App()
    {
        InitializeComponent();
        Safe.TakeOver();
        UnhandledException += (_, e) =>
        {
            // Errors are logged and never close the app.
            Safe.Report(e.Exception, $"unhandled: {e.Message}");
            e.Handled = true;
        };
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Launchpad's own options come in pairs, like the starter's: --open grid, --search rep, --settings Appearance.
        List<string> all = Environment.GetCommandLineArgs().ToList();
        Dictionary<string, string> own = new();
        foreach (string name in new[] { "--open", "--search", "--settings", "--add", "--soak", "--after" })
        {
            int at = all.IndexOf(name);
            if (at > 0 && at + 1 < all.Count)
            {
                own[name] = all[at + 1];
                all.RemoveRange(at, 2);
            }
        }
        StartTimes.Mark("launched");
        bool crashed = all.Remove(Steps.Option);
        ThisApp.Init("Launchpad", all.ToArray());
        if (FreshStart.OldWasStuck) ThisApp.Log("fresh start: the copy before this one didn't end in 30 s and was ended");
        // When another copy is already running, it may bring its window forward: Windows only allows that if this copy hands the right on.
        Native.AllowSetForegroundWindow(-1);
        if (!ThisApp.TakeSingleInstance(() => Pad?.Toggle(fromSecondCopy: true), Quit))
        {
            Exit();
            return;
        }
        Steps.Start(ThisApp.DataDir, crashed);
        StartTimes.Mark("the only copy");

        Strings.Add(AppStrings.Words);
        Preferences = Preferences.Load();
        Preferences.Theme = ThisApp.TestTheme ?? Preferences.Theme;
        Preferences.Language = ThisApp.TestLanguage ?? Preferences.Language;
        Strings.SetLanguage(Preferences.Language == "zh");
        // Purple, the colour of its icon: the selection bar and switches in Settings. The full-screen grid itself has no accent.
        Look.SetColor("Purple");
        Look.SetTheme(Preferences.Theme);

        // Everything else lives in %LocalAppData%\Launchpad, or in the folder a --data run names.
        bool ownFolder = !ThisApp.DataDir.Equals(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Launchpad"), StringComparison.OrdinalIgnoreCase);
        _ownFolder = ownFolder;
        string data = ownFolder ? ThisApp.DataDir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Launchpad");
        // A trial copy that crashes stays ended.
        if (!ownFolder && !ThisApp.IsTestRun) Steps.StartAgain();
        try
        {
            StartTimes.WriteTo(data);
            Store.Init(data);
            Icons.Init(data);
            Usage.Load();
            Settings = Store.LoadSettings(out bool settingsRead);
            Board = new Board(Settings);
            LayoutData? saved = Store.LoadLayout();
            // Settings missing or damaged beside a layout: the usual ones, but not a first start, which would
            // turn Start with Windows on again, make the Start menu entry again and open Settings (4 Dec 2026).
            if (!settingsRead && saved != null && !ThisApp.IsTestRun)
            {
                ThisApp.Log("settings.json missing or unreadable: the usual settings, kept as they are");
                Settings.FirstRunDone = true;
                Settings.StartMenuMade = true;
                Store.SaveSettings(Settings);
            }
            bool soak = own.TryGetValue("--soak", out string? soakRounds) && ownFolder;
            bool firstRun = !Settings.FirstRunDone && !ThisApp.IsTestRun && !soak;
            // This PC needs Everything: on a new PC it is on only where Everything is installed, so nobody
            // without it is told under every search that it isn't (2 Dec 2026, Gu). Settings → Search turns it on.
            if (firstRun) Settings.ThisPc = Everything.ExePath() != null;
            // The window is made from the apps as last read, and Windows' Apps folder is read again once it
            // is (below): reading it first took about a second of each start (2 Dec 2026). The first start,
            // and a run for pictures or the soak test, read it first, so that they show what Windows has.
            AppsData? known = saved != null && !ThisApp.IsTestRun && !soak ? Store.LoadApps() : null;
            if (known != null) NameKey.Remember(known.Pinyin);
            StartTimes.Mark(known != null ? $"files read, {known.Apps.Count} apps as last read" : "files read");
            _apps = known?.Apps ?? await ShellThread.Run(() => Apps.Scan());
            if (known == null) StartTimes.Mark($"Apps folder read ({_apps.Count})");
            Board.Load(saved, _apps);
            Board.Save();
            if (known == null) KeepApps(0);
            StartTimes.Mark("layout loaded");

            AppIcons.Follow(Settings.Theme);
            Pad = new PadWindow(Board);
            StartTimes.Mark("window made");
            Pad.SettingsWanted += page => OpenSettings(page);
            Pad.IconWanted += item => BuildIcons(new[] { item });
            Pad.ThemeChanged += FollowTheme;
            BuildIcons(Board.Items.Values.ToList());
            StartTimes.Mark("icons asked for");
            // A test run is for pictures: the warm-up show would make the hidden Launchpad the window a picture tool finds.
            if (!ThisApp.IsTestRun) Pad.Prepare();
            StartTimes.Mark("window shown cloaked");

            // The jump list's Settings and Explorer's Add to Launchpad, from a second start.
            Commands.Listen(Forwarding.PipeName(Forwarding.Id(ThisApp.DataDir)), Pad.DispatcherQueue, RunCommand);
            // What an installer would do: the Start menu entry, the jump list and the Explorer menu. A trial run leaves Windows alone.
            SetsUpWindows = !ThisApp.IsTestRun && !ownFolder;
            if (SetsUpWindows)
            {
                // The Start menu entry is made once (2 Dec 2026): made at every start, it came back after the user deleted it.
                bool makeStartMenu = !Settings.StartMenuMade;
                if (makeStartMenu)
                {
                    Settings.StartMenuMade = true;
                    Store.SaveSettings(Settings);
                }
                string[] off = Settings.JumpListRemoved.ToArray();
                ShellThread.Post(() =>
                {
                    Setup.Register(Strings.Get, makeStartMenu, Settings.ExplorerMenu, off, KeepOffJumpList);
                    StartTimes.Mark("Start menu entry, jump list, Explorer menu");
                });
                Strings.Changed += () =>
                {
                    string[] stillOff = Settings.JumpListRemoved.ToArray();
                    ShellThread.Post(() => Setup.Register(Strings.Get, false, Settings.ExplorerMenu, stillOff, KeepOffJumpList));
                };
            }

            // The soak test runs alone: no tray icon, no shortcut, no first-run Settings.
            if (!ThisApp.IsTestRun && !soak)
            {
                _tray = new Tray();
                _tray.Clicked += () => Pad?.Toggle(fromSecondCopy: false);
                _tray.MenuRequested += TrayMenu;
                if (Settings.TrayIcon) _tray.Show();
                string keys = OpenKeys;
                OpenShortcutWorks = keys.Length > 0 && _tray.SetShortcut(OpenShortcut, keys, () => Pad?.Toggle(fromSecondCopy: false));
                // The first time, another program may already hold Ctrl+Alt+Space (one does on Gu's PC):
                // the next free one of a short list is taken and kept, rather than Settings saying "Already in use".
                if (!OpenShortcutWorks && firstRun && !Preferences.Shortcuts.ContainsKey(OpenShortcut))
                {
                    foreach (string other in OtherOpenKeys)
                    {
                        if (!_tray.SetShortcut(OpenShortcut, other, () => Pad?.Toggle(fromSecondCopy: false))) continue;
                        Preferences.Shortcuts[OpenShortcut] = other;
                        Preferences.Save();
                        OpenShortcutWorks = true;
                        break;
                    }
                }
                // The search bar (Gu, 4 Dec 2026): Left Alt twice, and keys of its own if some were set.
                string barKeys = BarKeys;
                BarShortcutWorks = barKeys.Length > 0 && _tray.SetShortcut(BarShortcut, barKeys, ToggleBar);
                if (ownFolder) _trialAlt = new Mutex(false, TrialAltName);
                _altTwice = new AltTwice(key => Pad?.DispatcherQueue.TryEnqueue(() => Tapped(key)));
                _altTwice.On = Settings.AltTwice;
                // The helper for programs running as administrator (Settings → General → Over admin windows).
                string id = Forwarding.Id(ThisApp.DataDir);
                _keysTapped = new EventWaitHandle(false, EventResetMode.AutoReset, $"Local\\{id}-alttwice");
                _keysCtrl = new EventWaitHandle(false, EventResetMode.AutoReset, $"Local\\{id}-ctrltwice");
                _keysStop = new EventWaitHandle(false, EventResetMode.ManualReset, $"Local\\{id}-keys-stop");
                WaitHandle[] heard = { _keysTapped, _keysCtrl };
                new Thread(() =>
                {
                    for (;;)
                    {
                        string key = WaitHandle.WaitAny(heard) == 0 ? "alt" : "ctrl";
                        Pad?.DispatcherQueue.TryEnqueue(() => Tapped(key));
                    }
                }) { IsBackground = true, Name = "keys helper" }.Start();
                if (Settings.AdminWindows && !ownFolder && KeysHelper.NeedsUpdate()) ThisApp.Log("keys helper: the one in Program Files is older; Settings → General offers Update");
                // A trial copy leaves the task alone; a helper started by hand with its --data can pair with it.
                if (ownFolder || (Settings.AdminWindows && Settings.AltTwice)) _keysStop.Reset();
                else _keysStop.Set();
                if (!ownFolder && Settings.AdminWindows && Settings.AltTwice) KeysHelper.Start();
                // Made, and shown once while cloaked, so the first open is as quick as the rest; not
                // while nothing can open it, as a window costs memory even unseen.
                if (Settings.AltTwice || barKeys.Length > 0)
                    Pad.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => EnsureBar().Prepare());
                WatchApps();
                WatchPackages();
                // The apps the window was made from are as last read: Windows is asked again now, or after
                // 10 s at sign-in, while much else is starting. New apps join then; gone ones fade.
                if (known != null)
                {
                    _trimAfterRead = true;
                    QueueRescan(TimeSpan.FromSeconds(ThisApp.StartedByWindows ? 10 : 1));
                }
                // Files and folders on a network share or a USB drive were placed without looking at them (see Board.Make):
                // the read looks, off the window thread.
                else if (Board.Guessed) QueueRescan(TimeSpan.FromSeconds(1));
                // Apps the layout has that Windows no longer does: read again once they have been gone a minute.
                if (Board.GonePending) QueueRescan(Board.GoneFor + TimeSpan.FromSeconds(1));
                // A first read that listed too few apps to go by (see Board.ShortRead).
                if (Board.ShortRead) QueueRescan(TimeSpan.FromSeconds(10));
                // Everything is started with Launchpad rather than by the first search: after a restart it
                // may read both drives again, and the search waited for that (9.4 s, measured 1 Dec 2026).
                // A trial run leaves it to the first search.
                if (Settings.ThisPc && !ownFolder) _ = Task.Delay(3000).ContinueWith(_ => Everything.EnsureRunning());
                // Back from sleep: take the shortcut again, and look for apps installed or removed meanwhile.
                Pad.Resumed += () =>
                {
                    _tray?.PauseShortcuts(true);
                    _tray?.PauseShortcuts(false);
                    QueueRescan();
                };
            }
            if (soak)
            {
                // --soak 5000: that many opens, then a fifth as many searches. --soak 0x300: no opens, 300 searches.
                string[] parts = (soakRounds ?? "").Split('x');
                int opens = int.TryParse(parts[0], out int o) ? o : 5000;
                int searches = parts.Length > 1 && int.TryParse(parts[1], out int s) ? s : Math.Max(1, opens / 5);
                await Pad.SoakAsync(opens, searches, Path.Combine(Store.Dir, "soak.csv"));
                Quit();
                return;
            }
            if (firstRun)
            {
                // The first time: start with Windows, and show the shortcut once (Gu kept this, 2 Dec 2026).
                Settings.FirstRunDone = true;
                Store.SaveSettings(Settings);
                // A run with its own data folder is a trial; it leaves Windows' startup list alone.
                if (!ownFolder) Startup.Set(true);
                OpenSettings("General");
            }
            else if (!ThisApp.IsTestRun) Startup.Refresh();

            StartTimes.Mark("tray, shortcut, watchers");
            if (own.TryGetValue("--settings", out string? page)) OpenSettings(page);
            StartTimes.Mark("start done");
            StartTimes.MarkNextFrame("first frame after start");
            if (own.TryGetValue("--add", out string? added)) RunCommand("add", added);
            // Started by hand (the pinned icon or the shortcut while it wasn't running), it opens once ready; at sign-in it waits.
            bool byHand = Environment.GetCommandLineArgs().Length == 1 && !ownFolder && !ThisApp.StartedByWindows && !ThisApp.IsTestRun && !firstRun;
            if (own.ContainsKey("--open") || own.ContainsKey("--search") || byHand)
                Pad.DispatcherQueue.Post(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Pad.Open(own.GetValueOrDefault("--search")));
        }
        catch (Exception e)
        {
            // Not left running without a window or a shortcut, holding the place of a copy that works.
            ThisApp.Log($"startup: {e}");
            Steps.Done();
            Environment.Exit(1);
        }
    }

    /// <summary>
    /// Each icon is looked up in the cache, and the missing ones are rebuilt on the shell thread, a
    /// batch at a time, so the grid fills in without waiting for all of them.
    /// </summary>
    internal static void BuildIcons(IEnumerable<Item> items)
    {
        List<(Item Item, string Key, string Source, bool Custom)> work = new();
        bool given = false;
        foreach (Item item in items)
        {
            string? custom = Board.Layout.Custom.GetValueOrDefault(item.Id)?.Icon;
            string key = custom != null ? item.Id + "|custom|" + custom : item.Id;
            if (Icons.Cached(key) is { } info)
            {
                item.Icon = info;
                given = true;
                continue;
            }
            string? source = custom != null ? Icons.Resolve(custom) : item.ShellName;
            if (source == null || (item.Missing && item.Kind == ItemKind.App)) continue;
            work.Add((item, key, source, custom != null));
        }
        if (given) Pad?.IconsChanged();
        if (work.Count == 0)
        {
            // A read of the Apps folder that found nothing new needs no full collection (a blocking
            // one, 70 ms or more on the window thread): only one that loaded the pinyin dictionary.
            if (NameKey.TakeLoadedSinceTrim()) TrimMemory();
            return;
        }
        Microsoft.UI.Dispatching.DispatcherQueue ui = Pad!.DispatcherQueue;
        _building++;
        ShellThread.Post(() =>
        {
            List<(Item, IconInfo)> batch = new();
            void Flush()
            {
                List<(Item, IconInfo)> done = new(batch);
                batch.Clear();
                ui.Post(() =>
                {
                    foreach ((Item item, IconInfo info) in done) item.Icon = info;
                    Pad?.IconsChanged();
                });
            }
            foreach ((Item item, string key, string source, bool custom) in work)
            {
                IconInfo? info = null;
                try
                {
                    info = custom ? Icons.BuildFromFile(key, source) : Icons.Build(key, source);
                }
                catch (Exception e)
                {
                    ThisApp.Log($"icon {item.Id}: {e.Message}");
                }
                if (info != null) batch.Add((item, info));
                if (batch.Count >= 24) Flush();
            }
            Flush();
            Icons.Save();
            StartTimes.Mark($"{work.Count} icons built");
            ui.Post(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                _building--;
                TrimMemory();
            });
        });
    }

    private static int _building;

    /// <summary>Icons are being built, or Settings is in use: no moment for a fresh start.</summary>
    internal static bool Busy => _building > 0 || _settingsWindow is { AppWindow.IsVisible: true };

    /// <summary>
    /// Reading the Apps folder and rebuilding icons leaves short-lived buffers behind, and the pinyin
    /// dictionary (about 40 MB) is only needed while names are read. Both are let go once that work is
    /// done, so a Launchpad waiting in the background holds as little as it can.
    /// </summary>
    internal static void TrimMemory()
    {
        NameKey.TakeLoadedSinceTrim();
        NameKey.ReleaseDictionary();
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
    }

    /// <summary>
    /// Windows switched between light and dark, or Settings → Appearance → Launchpad theme changed: the new
    /// icons follow the Launchpad's own theme, and the tiles are drawn again if they switched. Its menus take
    /// the theme the next time they open.
    /// </summary>
    internal static void FollowTheme()
    {
        Steps.Note("theme");
        if (AppIcons.Follow(Settings.Theme)) Pad?.RefreshTiles();
    }

    /// <summary>Settings → Advanced → Rebuild icons.</summary>
    internal static void RebuildIcons()
    {
        Icons.Clear();
        Plates.Forget();
        foreach (Item item in Board.Items.Values) item.Icon = null;
        Pad?.RefreshTiles();
        BuildIcons(Board.Items.Values.ToList());
    }

    /// <summary>
    /// Import or a restored backup: the current layout is backed up, the new one put in place, and
    /// installed apps it doesn't mention join the end. Returns the layout it replaced (for Undo), or
    /// null when the text isn't a layout.
    /// </summary>
    internal static string? ReplaceLayout(string json)
    {
        try
        {
            LayoutData? parsed = System.Text.Json.JsonSerializer.Deserialize(json, StoreJson.Default.LayoutData);
            if (parsed?.Pages == null) return null;
            // An export's own pictures go into the data folder, not into the layout.
            if (parsed.Pictures != null)
            {
                Icons.TakeOwnPictures(parsed.Pictures);
                parsed.Pictures = null;
                json = System.Text.Json.JsonSerializer.Serialize(parsed, StoreJson.Default.LayoutData);
            }
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
        string before = Board.Snapshot();
        Store.SaveLayout(Board.Layout, forceBackup: true);
        Board.Restore(json);
        // Installed apps the file doesn't name join the end, without the dot of a newly installed app: an
        // Import from another PC put one on nearly every app (4 Dec 2026).
        Board.Merge(_apps, markNew: false);
        Board.Save();
        BuildIcons(Board.Items.Values.Where(i => i.Icon == null).ToList());
        Pad?.RefreshTiles();
        return before;
    }

    /// <summary>Settings → Storage → Export: the layout, with the icon editor's own pictures in it, so they come along to another PC.</summary>
    internal static string ExportLayout()
    {
        LayoutData copy = System.Text.Json.JsonSerializer.Deserialize(Board.Snapshot(), StoreJson.Default.LayoutData)!;
        IEnumerable<string> icons = copy.Custom.Values.Select(c => c.Icon).Concat(copy.Gone.Values.Select(g => g.Custom?.Icon)).OfType<string>();
        Dictionary<string, string> pictures = Icons.OwnPictures(icons);
        if (pictures.Count > 0) copy.Pictures = pictures;
        return System.Text.Json.JsonSerializer.Serialize(copy, StoreJson.Default.LayoutData);
    }

    internal static void ResetLayout()
    {
        Board.Reset(_apps);
        Board.Save();
        BuildIcons(Board.Items.Values.ToList());
        Pad?.RefreshTiles();
    }

    /// <summary>
    /// Shell change notifications on both Start Menu Programs folders, debounced 2 s, then the Apps
    /// folder is read again and compared by id. Nothing is checked when the Launchpad opens.
    /// </summary>
    private static void WatchApps()
    {
        foreach (string folder in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                     Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                 })
        {
            if (!Directory.Exists(folder)) continue;
            try
            {
                FileSystemWatcher watcher = new(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
                FileSystemEventHandler changed = (_, _) => Pad?.DispatcherQueue.Post(AppsChanged);
                watcher.Created += changed;
                watcher.Deleted += changed;
                watcher.Renamed += (_, _) => Pad?.DispatcherQueue.Post(AppsChanged);
                watcher.EnableRaisingEvents = true;
                Watchers.Add(watcher);
            }
            catch (Exception e)
            {
                ThisApp.Log($"watch {folder}: {e.Message}");
            }
        }
    }

    private static Windows.ApplicationModel.PackageCatalog? _packages;

    /// <summary>
    /// Store apps installed, updated or removed while Launchpad runs, from Windows' package
    /// catalogue. If an app without a package can't open it, a rescan after waking from sleep
    /// still catches them.
    /// </summary>
    private static void WatchPackages()
    {
        try
        {
            _packages = Windows.ApplicationModel.PackageCatalog.OpenForCurrentUser();
            _packages.PackageInstalling += (_, e) => { if (e.IsComplete) Pad?.DispatcherQueue.Post(AppsChanged); };
            _packages.PackageUninstalling += (_, e) => { if (e.IsComplete) Pad?.DispatcherQueue.Post(AppsChanged); };
            _packages.PackageUpdating += (_, e) => { if (e.IsComplete) Pad?.DispatcherQueue.Post(AppsChanged); };
        }
        catch (Exception e)
        {
            ThisApp.Log($"package catalogue: {e.Message}");
        }
    }

    private static Microsoft.UI.Dispatching.DispatcherQueueTimer? _lookAgain;
    private static int _looks;

    /// <summary>
    /// Something was installed, updated or removed: the Apps folder is read in 2 s, and again 20 s and
    /// 2 min after the last change. Windows can list a new app later than its shortcut appears: PowerToys'
    /// shortcut was there at 16:57:37 on 1 Dec 2026, the read at 16:57:40 didn't find it, and nothing
    /// changed after that, so it was missing until Launchpad started again.
    /// </summary>
    private static void AppsChanged()
    {
        QueueRescan();
        if (Pad == null) return;
        if (_lookAgain == null)
        {
            _lookAgain = Pad.DispatcherQueue.CreateTimer();
            _lookAgain.IsRepeating = false;
            _lookAgain.OnTick(timer =>
            {
                QueueRescan();
                if (++_looks > 1) return;
                timer.Interval = TimeSpan.FromSeconds(100);
                timer.Start();
            });
        }
        _looks = 0;
        _lookAgain.Stop();
        _lookAgain.Interval = TimeSpan.FromSeconds(18);
        _lookAgain.Start();
    }

    private static void QueueRescan() => QueueRescan(TimeSpan.FromSeconds(2));

    /// <summary>Reads the Apps folder again after <paramref name="wait"/>; a sooner request replaces a later one.</summary>
    private static void QueueRescan(TimeSpan wait)
    {
        if (Pad == null) return;
        _rescan ??= Pad.DispatcherQueue.CreateTimer();
        // A longer wait never puts off a read already due sooner; the usual 2 s one restarts on each change.
        if (_rescan.IsRunning && wait.TotalSeconds > 2 && _rescanDue - Environment.TickCount64 < wait.TotalMilliseconds) return;
        _rescanDue = Environment.TickCount64 + (long)wait.TotalMilliseconds;
        _rescan.Interval = wait;
        _rescan.IsRepeating = false;
        _rescan.Tick -= Rescan;
        _rescan.Tick += Rescan;
        _rescan.Stop();
        _rescan.Start();
    }

    /// <summary>The first read of the Apps folder after a start from the saved apps is still to come.</summary>
    private static bool _trimAfterRead;

    private static async void Rescan(Microsoft.UI.Dispatching.DispatcherQueueTimer timer, object e)
    {
        timer.Stop();
        Steps.Note("reading the apps");
        List<string> added = Board.AddedPaths();
        int before = _apps.Count;
        List<AppEntry> previous = _apps;
        _apps = await ShellThread.Run(() => Apps.Scan(previous));
        StartTimes.Mark($"Apps folder read ({_apps.Count})");
        Dictionary<string, bool?> facts = added.Count == 0 ? new() : await Task.Run(() => Board.PathFacts(added));
        // Not while something is being dragged: the dragged app is out of the layout until it is dropped,
        // so the read took it for a new app, and the drop then put it in a second time.
        if (Pad?.Dragging == true)
        {
            QueueRescan(TimeSpan.FromSeconds(1));
            return;
        }
        Board.Merge(_apps);
        Board.RefreshPaths(facts);
        Board.Save();
        KeepApps(before);
        BuildIcons(Board.Items.Values.Where(i => i.Icon == null).ToList());
        // The first read after a start from the saved apps comes after the memory left from starting was
        // given back: what the read used is given back too, once the Launchpad is at rest.
        if (_trimAfterRead)
        {
            _trimAfterRead = false;
            Pad?.GiveBackLater();
        }
        // Apps found gone: read again once they have been gone long enough to be taken off.
        if (Board.GonePending) QueueRescan(Board.GoneFor + TimeSpan.FromSeconds(1));
        // A read that listed too few apps to go by (see Board.ShortRead): again in 10 s, then less and less
        // often, at most every 5 minutes, until one lists them.
        if (Board.ShortRead)
        {
            ThisApp.Log($"apps read: {_apps.Count} listed, too few to go by; reading again");
            QueueRescan(TimeSpan.FromSeconds(Math.Min(300, 10 << Math.Min(5, _shortReads++))));
        }
        else _shortReads = 0;
    }

    /// <summary>Reads of the Apps folder in a row that listed too few apps.</summary>
    private static int _shortReads;

    /// <summary>
    /// Keeps the apps just read for the next start (see AppsData), unless Windows listed fewer than half as
    /// many as before: just after signing in, the Apps folder can be half read.
    /// </summary>
    private static void KeepApps(int before)
    {
        if (_apps.Count == 0 || _apps.Count * 2 < before) return;
        Store.SaveApps(_apps, NameKey.Remembered());
    }

    /// <summary>One of This PC's commands taken off the taskbar icon's menu by the user: kept off from then on. From the shell thread.</summary>
    private static void KeepOffJumpList(string key) => Pad?.DispatcherQueue.TryEnqueue(() =>
    {
        if (Settings.JumpListRemoved.Contains(key)) return;
        Settings.JumpListRemoved.Add(key);
        Store.SaveSettings(Settings);
    });

    /// <summary>The tray menu: Open, Settings, then Quit below a divider.</summary>
    private static void TrayMenu()
    {
        MenuFlyout menu = new();
        MenuFlyoutItem open = new() { Text = Strings.Get("Open"), Icon = new FontIcon { Glyph = Glyphs.Open } };
        open.Click += (_, _) => Pad?.Open();
        MenuFlyoutItem settings = new() { Text = Strings.Get("Settings"), Icon = new FontIcon { Glyph = Glyphs.Settings } };
        settings.Click += (_, _) => OpenSettings(null);
        MenuFlyoutItem quit = new() { Text = Strings.Get("Quit"), Icon = new FontIcon { Glyph = Glyphs.Quit } };
        quit.Click += (_, _) => Quit();
        menu.Items.Add(open);
        menu.Items.Add(settings);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(quit);
        Floating.ShowMenuAtPointer(menu);
    }

    /// <summary>A message from a second start: "settings" with a page, or "add" with a file or folder from Explorer.</summary>
    private static void RunCommand(string kind, string value)
    {
        if (kind == "settings")
        {
            Pad?.Close(animate: false, returnFocus: false);
            OpenSettings(value);
        }
        else if (kind == "add" && (File.Exists(value) || Directory.Exists(value))) Pad?.AddFromOutside(value);
    }

    internal static void OpenSettings(string? page)
    {
        Steps.Note("settings");
        if (_settingsWindow == null)
        {
            StartTimes.Mark("settings wanted");
            StartTimes.MarkNextFrame("settings first frame");
            _settingsWindow = new MainWindow(Preferences);
        }
        _settingsWindow.OpenPage(page);
    }

    internal static void SetTrayIcon(bool on)
    {
        Settings.TrayIcon = on;
        Store.SaveSettings(Settings);
        if (on) _tray?.Show();
        else _tray?.Remove();
    }

    /// <summary>Settings → General → Explorer menu: Add to Launchpad in a file's or folder's right-click menu.</summary>
    internal static void SetExplorerMenu(bool on)
    {
        Settings.ExplorerMenu = on;
        Store.SaveSettings(Settings);
        if (!SetsUpWindows) return;
        string text = Strings.Get("AddToLaunchpad");
        ShellThread.Post(() => Setup.SetExplorerMenu(on, text));
    }

    /// <summary>
    /// Settings → General → Remove from this PC (2 Dec 2026, Gu): the Start menu entry, Explorer's menu, the
    /// jump list and Start with Windows go, Explorer opens Launchpad's own folder for the user to delete
    /// (a running program can't delete itself), and it quits. With <paramref name="deleteData"/>, the data
    /// folders go to the Recycle Bin once it has ended (Program's --forget), so nothing Quit saves is left.
    /// A trial run with its own data folder leaves Windows alone, as it always does.
    /// </summary>
    internal static async void RemoveFromThisPc(bool deleteData)
    {
        Steps.Note("remove from this PC");
        try
        {
            if (SetsUpWindows) await ShellThread.Run(() =>
            {
                Setup.Unregister();
                return true;
            });
            // The helper for admin windows, with its own admin prompt.
            if (SetsUpWindows && Settings.AdminWindows)
            {
                _keysStop?.Set();
                if (await KeysHelper.RemoveAsync())
                {
                    Settings.AdminWindows = false;
                    Store.SaveSettings(Settings);
                }
            }
            if (deleteData)
            {
                System.Diagnostics.ProcessStartInfo forget = new(Environment.ProcessPath!) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
                forget.ArgumentList.Add("--forget");
                forget.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                forget.ArgumentList.Add(Store.Dir);
                forget.ArgumentList.Add(ThisApp.DataDir);
                System.Diagnostics.Process.Start(forget)?.Dispose();
            }
            if (SetsUpWindows)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{AppContext.BaseDirectory.TrimEnd('\\')}\"") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            ThisApp.Log($"remove from this PC: {e.Message}");
        }
        // Kept, the layout is there if Launchpad is started again, and that start is a first one: Start with
        // Windows, the Start menu entry and the shortcut are set up again.
        Settings.FirstRunDone = false;
        Settings.StartMenuMade = false;
        Store.SaveSettings(Settings);
        Quit();
    }

    /// <summary>Gives the Launchpad new keys, or none for "". False when another program already holds them.</summary>
    public static bool ChangeOpenKeys(string keys)
    {
        if (_tray != null)
        {
            if (keys.Length == 0) _tray.RemoveShortcut(OpenShortcut);
            else if (!_tray.SetShortcut(OpenShortcut, keys, () => Pad?.Toggle(fromSecondCopy: false))) return false;
            OpenShortcutWorks = keys.Length > 0;
        }
        Preferences.Shortcuts[OpenShortcut] = keys;
        Preferences.Save();
        return true;
    }

    /// <summary>While a shortcut is being recorded in Settings: no shortcut, nor Left Alt twice, acts.</summary>
    public static void PauseShortcuts(bool pause)
    {
        _tray?.PauseShortcuts(pause);
        _shortcutsPaused = pause;
        if (_altTwice != null) _altTwice.On = !pause && Settings.AltTwice;
    }

    /// <summary>Gives the search bar new keys, or none for "". False when another program already holds them.</summary>
    public static bool ChangeBarKeys(string keys)
    {
        if (_tray != null)
        {
            if (keys.Length == 0) _tray.RemoveShortcut(BarShortcut);
            else if (!_tray.SetShortcut(BarShortcut, keys, ToggleBar)) return false;
            BarShortcutWorks = keys.Length > 0;
        }
        Preferences.Shortcuts[BarShortcut] = keys;
        Preferences.Save();
        return true;
    }

    /// <summary>Tapping a key twice opens the search bar: 0 off, 1 Left Alt, 2 Ctrl (Settings → General).</summary>
    public static void SetTapTwice(int choice)
    {
        bool on = choice != 0;
        Settings.AltTwice = on;
        if (on) Settings.TapKey = choice == 2 ? "ctrl" : "alt";
        Store.SaveSettings(Settings);
        if (_altTwice != null) _altTwice.On = on;
        // The helper too, if it is set up; turned off, it simply isn't started.
        if (Settings.AdminWindows && !_ownFolder)
        {
            if (on)
            {
                _keysStop?.Reset();
                KeysHelper.Start();
            }
            else _keysStop?.Set();
        }
    }

    /// <summary>
    /// Left Alt twice over programs running as administrator, through LaunchpadKeys.exe (Gu, 5 Dec 2026):
    /// set up or taken away with Windows' admin prompt. False when the prompt was refused or it failed,
    /// and the switch goes back.
    /// </summary>
    public static async Task<bool> SetAdminWindowsAsync(bool on)
    {
        if (on)
        {
            if (!await KeysHelper.InstallAsync()) return false;
            Settings.AdminWindows = true;
            Store.SaveSettings(Settings);
            if (Settings.AltTwice && !_ownFolder)
            {
                _keysStop?.Reset();
                KeysHelper.Start();
            }
            return true;
        }
        _keysStop?.Set();
        if (!await KeysHelper.RemoveAsync())
        {
            // Still set up: started again, as it was.
            if (Settings.AltTwice && !_ownFolder)
            {
                _keysStop?.Reset();
                KeysHelper.Start();
            }
            return false;
        }
        Settings.AdminWindows = false;
        Store.SaveSettings(Settings);
        return true;
    }

    /// <summary>The helper's copy in Program Files made the same as the one beside Launchpad, with Windows' admin prompt (Settings → General → Update).</summary>
    public static async Task<bool> UpdateAdminHelperAsync()
    {
        _keysStop?.Set();
        bool done = await KeysHelper.InstallAsync(replacing: true);
        if (Settings.AdminWindows && Settings.AltTwice && !_ownFolder)
        {
            _keysStop?.Reset();
            KeysHelper.Start();
        }
        return done;
    }

    /// <summary>A key tapped twice, heard by Launchpad or the helper: acted on if it is the one chosen, and not while a shortcut is being recorded.</summary>
    private static void Tapped(string key)
    {
        if (key == Settings.TapKey && !_shortcutsPaused) AltTapped();
    }

    /// <summary>The search bar, made the first time it is needed.</summary>
    private static SearchBar EnsureBar() => Bar ??= new SearchBar(Board, () => Pad?.GridIcon ?? 0);

    /// <summary>The search bar's keys: it opens over the Launchpad too, which closes first.</summary>
    private static void ToggleBar()
    {
        if (Pad == null) return;
        SearchBar bar = EnsureBar();
        nint previous = 0;
        if (!bar.IsOpen && Pad.IsOpen)
        {
            previous = Pad.Previous;
            Pad.Close(animate: false, returnFocus: false);
        }
        bar.Toggle(previous);
    }

    /// <summary>The chosen key tapped twice: as the bar's keys, but not over a full-screen game or video.</summary>
    private static void AltTapped()
    {
        if (Pad == null) return;
        // Heard twice, by Launchpad and by the helper: once is enough.
        long now = Environment.TickCount64;
        if (now - _altTappedAt < 400) return;
        _altTappedAt = now;
        // The installed copy leaves it to a trial copy while one runs.
        if (!_ownFolder && Mutex.TryOpenExisting(TrialAltName, out Mutex? trial))
        {
            trial.Dispose();
            return;
        }
        Steps.Note("Left Alt twice");
        if (Bar?.IsOpen != true && !Pad.IsOpen && SearchBar.FullScreenInFront()) return;
        ToggleBar();
    }

    /// <summary>Quits once whatever asked has finished: a menu still closing when its app goes away stops the app from ending.</summary>
    public static void Quit()
    {
        Pad?.DispatcherQueue.Post(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            Steps.Note("quit");
            // A name being changed is kept (saved below). Left to the window's own closing, it came after
            // the save, and WinUI answered with an error. (Closing the Launchpad here crashes in Exit.)
            Pad?.FinishRename();
            _tray?.Remove();
            // A shortcut pressed while the windows close would open a window that's gone.
            _tray?.PauseShortcuts(true);
            if (_altTwice != null) _altTwice.On = false;
            // The helper ends with Launchpad.
            _keysStop?.Set();
            Icons.Save();
            Preferences.Save();
            Store.FlushLayout();
            // A name changed to a Chinese one since the last read keeps its pinyin for the next start.
            Store.FlushApps(NameKey.Remembered());
            Store.FlushHistory();
            _settingsWindow?.Quit();
            if (Pad != null) Pad.AllowQuit = true;
            if (Bar != null) Bar.Quitting = true;
            // All is saved: an error while the windows close is no crash to start again from.
            Steps.Done();
            // Should anything still hold the app 3 s from now, it ends anyway: everything is saved. WinUI's Exit once
            // closed the Launchpad and left the search bar's cloaked window, and the app ran on with no window at all
            // (Gu's copy, 5 Dec 2026, after Settings had been open).
            new Thread(() =>
            {
                Thread.Sleep(3000);
                ThisApp.Log("quit: still running 3 s after Exit, ended");
                TerminateProcess(GetCurrentProcess(), 0);
            }) { IsBackground = true, Name = "quit" }.Start();
            try
            {
                // The search bar's window first, as Exit left it.
                Bar?.Close();
            }
            catch (Exception e)
            {
                ThisApp.Log($"quit: the search bar: {e.Message}");
            }
            try
            {
                Current.Exit();
            }
            catch (Exception e)
            {
                // Everything is saved: it ends all the same.
                ThisApp.Log($"quit: {e}");
                Environment.Exit(0);
            }
        });
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(nint process, uint code);
}
