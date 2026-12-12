using Launchpad.Model;
using Launchpad.Search;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PersonalApps;
using PersonalApps.Controls;
using Windows.System;
using Windows.UI;

namespace Launchpad.Pad;

/// <summary>
/// A PC folder's Properties inside the Launchpad (Gu, 12 Dec 2026: "can you make it open within launchpad?", then
/// "design a launchpad's panel, make the visual and function close to windows'"): Windows' Properties window redrawn as
/// a panel over the folder, which stays open behind it. General: the name (renamed on Done), the kind, the app it opens
/// with (Change is Windows' own choice), where it is, its size and size on disk, what a folder holds (counted as
/// Windows counts it), its dates, Read-only and Hidden, and Unblock for a downloaded file; a drive's file system, used
/// and free space and capacity. Shortcut: where a shortcut points, its start folder, window and comment. Details: the
/// file's properties as Windows lists them for its kind. Done keeps the changes; Cancel, Esc or a click outside leave
/// them. Windows' own Properties is a button away, for what isn't here (Security, Previous versions).
/// </summary>
internal sealed partial class PadWindow
{
    private readonly Grid _propLayer = new() { Visibility = Visibility.Collapsed };
    private PcProps? _props;

    private bool PropsOpen => _props != null;

    private double PropRowH => Math.Round(30 * TextK);

    /// <summary>One Properties panel: what it shows, and the controls whose values Done keeps.</summary>
    private sealed class PcProps
    {
        public required List<ItemProperties.Facts> Facts;
        public required Border Panel;
        public readonly CancellationTokenSource Stop = new();
        public TextBox? Name;
        public CheckBox? ReadOnly, Hidden, Unblock;
        public TextBox? Target, StartIn, Comment;
        public ComboBox? Run;
        public string TargetShown = "";
        public TextBlock? Size, OnDisk, Contains;
        public StackPanel? Details;
        public bool DetailsRead;
        public Button? Done;
        /// <summary>Done is being carried out: a second Done or Enter meanwhile does nothing.</summary>
        public bool Applying;
    }

    /// <summary>The layer the panel lives in: the Launchpad dimmed behind it, as behind a dialog; a click there closes it.</summary>
    private Grid BuildPropLayer()
    {
        Border smoke = new() { Background = new SolidColorBrush(PadColors.High ? Colors.Transparent : Color.FromArgb(0x4D, 0, 0, 0)), Tag = "solid" };
        smoke.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            ClosePcProperties();
        };
        smoke.RightTapped += (_, e) => e.Handled = true;
        smoke.PointerWheelChanged += (_, e) => e.Handled = true;
        _propLayer.Children.Add(smoke);
        return _propLayer;
    }

    /// <summary>The folder shown's own Properties (the empty space's menu, More, Alt+Enter with nothing picked).</summary>
    private void PcFolderProperties()
    {
        if (_pc is not { } pc || pc.Path.Length == 0) return;
        string path = pc.Path.Length <= 3 ? pc.Path : pc.Path.TrimEnd('\\');
        bool drive = path.Length <= 3;
        PcProperties(new() { new PcEntry(drive ? path : Path.GetFileName(path), path, IsFolder: true, Modified: default, Size: 0, Free: drive ? 0 : -1) });
    }

    /// <summary>Opens Properties for these items, read off the window thread first.</summary>
    private async void PcProperties(List<PcEntry> items)
    {
        if (_pc is not { } pc || items.Count == 0 || PropsOpen) return;
        Steps.Note("pc properties");
        EndPcRename(save: true);
        List<string> paths = items.Select(e => e.FullPath).ToList();
        List<ItemProperties.Facts> facts = (await ShellThread.Run(() => paths.Select(ItemProperties.Read).ToList())).OfType<ItemProperties.Facts>().ToList();
        if (_pc != pc || !IsOpen || _closing || PropsOpen) return;
        if (facts.Count == 0)
        {
            ShowToast(Strings.Get("NotFound"));
            return;
        }
        ItemProperties.Facts f = facts[0];
        bool one = facts.Count == 1;
        Border panel = new()
        {
            Width = Math.Round(470 * TextK),
            CornerRadius = new CornerRadius(12),
            Tag = "solid",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(20, 18, 20, 16),
            BorderBrush = new SolidColorBrush(PadColors.High ? PadColors.Text : Plates.White(0.12)),
            BorderThickness = new Thickness(1),
            // Solid and dark, as the icon editor's panel: a frosted one costs about 48 MB.
            Background = new SolidColorBrush(PadColors.High ? PadColors.Back : Color.FromArgb(255, 46, 46, 50)),
            RequestedTheme = ElementTheme.Dark,
        };
        WhiteControls(panel.Resources);
        panel.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, e) => e.Handled = true), true);
        PcProps props = new() { Facts = facts, Panel = panel };
        StackPanel stack = new();

        // The icon, and the name: changed in place, as in Windows' General tab, unless it is a drive, several items, or
        // the folder shown (or the one the tile opens), which the panel is in.
        Grid head = new() { ColumnSpacing = 14, Margin = new Thickness(0, 0, 0, 14) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        Image icon = PcIcon(f.Path, 32);
        head.Children.Add(icon);
        bool canRename = one && !f.IsDrive && !SamePath(f.Path, pc.Path) && !SamePath(f.Path, pc.Root);
        FrameworkElement title;
        if (canRename)
        {
            TextBox name = new() { Text = f.Name, FontSize = 14, Height = 32, MinHeight = 0, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Top, IsSpellCheckEnabled = false };
            StyleText(name, Plates.White(0.10));
            name.Padding = new Thickness(10, 6, 10, 0);
            name.SelectionHighlightColor = new SolidColorBrush(PadColors.TextSelection);
            HideClearButton(name);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(name, Strings.Get("Name"));
            props.Name = name;
            title = name;
        }
        else
        {
            // Several drives by their letters ("C:, D:"); other things several by how many of each.
            string text = !one ? (facts.All(x => x.IsDrive) ? string.Join(", ", facts.Select(x => x.Path.TrimEnd('\\'))) : PropCounts(facts))
                : f.IsDrive ? (f.Name.Length > 0 ? $"{f.Name} ({f.Path.TrimEnd('\\')})" : f.Path.TrimEnd('\\')) : f.Name;
            title = new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(PadColors.Text), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, IsTextSelectionEnabled = true };
        }
        Grid.SetColumn(title, 1);
        head.Children.Add(title);
        stack.Children.Add(head);

        // The tabs, as Windows' window has them: General; Shortcut for a shortcut (shown first, as Windows does);
        // Details for one file.
        List<(string Word, StackPanel Page)> pages = new() { ("General", PropGeneral(props, pc)) };
        if (one && f.Shortcut is { } link) pages.Add(("ShortcutTab", PropShortcut(props, link)));
        if (one && !f.IsFolder)
        {
            props.Details = new StackPanel();
            pages.Add(("Details", props.Details));
        }
        Grid holder = new();
        foreach ((_, StackPanel page) in pages) holder.Children.Add(page);
        ScrollViewer body = new()
        {
            Content = holder,
            MaxHeight = Math.Max(240, _m.H * 0.62),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 4, 0),
        };
        void Show(int index)
        {
            for (int i = 0; i < pages.Count; i++) pages[i].Page.Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
            body.ChangeView(null, 0, null, true);
            if (pages[index].Page == props.Details && !props.DetailsRead) PropDetails(props, f.Path);
        }
        // A shortcut's own tab first, as Windows shows it; only one item has that tab (several picked, the first being a
        // shortcut, asked for a tab that wasn't there, and the panel failed to open).
        int first = Math.Max(0, pages.FindIndex(p => p.Word == "ShortcutTab"));
        if (pages.Count > 1)
        {
            Segmented tabs = new() { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
            tabs.SetOptions(pages.Select(p => Strings.Get(p.Word)).ToArray());
            tabs.SegmentWidth = Math.Round(96 * TextK);
            tabs.Selected = first;
            tabs.SelectionChanged += Show;
            stack.Children.Add(tabs);
        }
        stack.Children.Add(PropLine());
        stack.Children.Add(body);
        // Every tab as tall as the tallest one known now, so switching tabs doesn't change the panel's size, as
        // Windows' window keeps its own (Details, read later, may make it grow downward).
        double tallest = 0;
        foreach ((_, StackPanel page) in pages)
        {
            page.Measure(new Windows.Foundation.Size(panel.Width - 44, double.PositiveInfinity));
            tallest = Math.Max(tallest, page.DesiredSize.Height);
        }
        holder.MinHeight = Math.Min(tallest, body.MaxHeight);
        Show(first);

        // Windows' own window for the rest at the left; Cancel and Done at the right.
        Grid foot = new() { Margin = new Thickness(0, 16, 0, 0) };
        Button windows = PropButton("WindowsProperties", subtle: true, () =>
        {
            ClosePcProperties();
            PcWindowsProperties(paths);
        });
        windows.HorizontalAlignment = HorizontalAlignment.Left;
        foot.Children.Add(windows);
        StackPanel right = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(PropButton("Cancel", subtle: false, ClosePcProperties));
        // A plain button, as the icon editor's Done: the Launchpad has no accent colour of its own.
        Button done = PropButton("Done", subtle: false, ApplyPcProperties);
        done.MinWidth = 96;
        props.Done = done;
        right.Children.Add(done);
        foot.Children.Add(right);
        stack.Children.Add(PropLine());
        stack.Children.Add(foot);
        panel.Child = stack;

        _props = props;
        _propLayer.Children.Add(panel);
        _propLayer.Visibility = Visibility.Visible;
        Motion2.Fade(panel, 0, 0);
        Motion2.Fade(panel, 1, 150);
        // In the middle when it opens, then its top stays there: a tab that is taller grows it downward instead of
        // moving it, as far as the screen allows.
        double anchored = -1;
        panel.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Height <= 0 || _propLayer.ActualHeight <= 0) return;
            if (anchored < 0) anchored = Math.Max(16, (_propLayer.ActualHeight - e.NewSize.Height) / 2);
            double top = Math.Max(16, Math.Min(anchored, _propLayer.ActualHeight - e.NewSize.Height - 16));
            panel.VerticalAlignment = VerticalAlignment.Top;
            panel.Margin = new Thickness(0, top, 0, 0);
        };
        // The keyboard to the panel: Esc and Enter close it, and the folder behind gets no keys.
        panel.Loaded += (_, _) =>
        {
            if (_props == props) done.Focus(FocusState.Programmatic);
        };
        PropCount(props);
    }

    /// <summary>The General tab: what Windows' shows for a file, a folder, a drive or several items.</summary>
    private StackPanel PropGeneral(PcProps props, PcView pc)
    {
        StackPanel page = new();
        List<ItemProperties.Facts> facts = props.Facts;
        ItemProperties.Facts f = facts[0];
        string bytes = Strings.Get("BytesCount");
        // A drive, or several (This PC's list): their space together, and no attributes (a drive's top isn't hidden or
        // read-only). Several drives used to fall to the folders' branch and say "Calculating" for ever.
        if (facts.All(x => x.IsDrive))
        {
            string Same(Func<ItemProperties.Facts, string> of, string several) => facts.Select(of).Distinct().Count() == 1 ? of(f) : several;
            page.Children.Add(PropRow("TypeColumn", Same(x => x.Type, Strings.Get("MultipleTypes"))));
            page.Children.Add(PropRow("FileSystem", Same(x => x.FileSystem ?? "", "")));
            page.Children.Add(PropLine());
            long capacity = facts.Sum(x => x.Capacity), free = facts.Sum(x => x.Free);
            long used = Math.Max(0, capacity - free);
            page.Children.Add(PropRow("UsedSpace", ItemProperties.LongBytes(used, bytes)));
            page.Children.Add(PropRow("FreeSpace", ItemProperties.LongBytes(free, bytes)));
            page.Children.Add(PropLine());
            page.Children.Add(PropRow("Capacity", ItemProperties.LongBytes(capacity, bytes)));
            // How full it is, as Windows' ring shows it: here a bar, as Explorer's This PC draws a drive.
            Grid bar = new() { Height = 8, Margin = new Thickness(0, 10, 0, 6), CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Plates.White(0.16)) };
            double share = capacity > 0 ? (double)used / capacity : 0;
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, share), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1 - share), GridUnitType.Star) });
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(share > 0.9 ? Color.FromArgb(255, 0xE8, 0x4A, 0x4A) : Color.FromArgb(255, 0x4C, 0xA0, 0xFF)) });
            page.Children.Add(bar);
            return page;
        }
        bool one = facts.Count == 1;
        if (one && !f.IsFolder)
        {
            page.Children.Add(PropRow("TypeOfFile", f.Type));
            if (f.OpensWith is { Length: > 0 } app)
            {
                Grid with = new() { ColumnSpacing = 8 };
                with.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                with.ColumnDefinitions.Add(new ColumnDefinition());
                with.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                if (f.OpensWithExe is { } exe && File.Exists(exe))
                {
                    Image appIcon = PcIcon(exe, 16);
                    with.Children.Add(appIcon);
                }
                TextBlock appName = PropValue(app);
                Grid.SetColumn(appName, 1);
                with.Children.Add(appName);
                // Windows' own choice of app, with Always: the default can only be set there.
                Button change = PropButton("Change", subtle: true, () =>
                {
                    ClosePcProperties();
                    PcWindowsVerb("openas", new() { f.Path });
                });
                change.Padding = new Thickness(10, 2, 10, 2);
                change.MinHeight = 26;
                Grid.SetColumn(change, 2);
                with.Children.Add(change);
                page.Children.Add(PropRow("OpensWith", with));
            }
            page.Children.Add(PropLine());
            page.Children.Add(PropRow("Location", f.Location));
            page.Children.Add(PropRow("Size", ItemProperties.LongBytes(f.Size, bytes)));
            page.Children.Add(PropRow("SizeOnDisk", ItemProperties.LongBytes(f.OnDisk, bytes)));
            page.Children.Add(PropLine());
            page.Children.Add(PropRow("Created", ItemProperties.LongWhen(f.Created)));
            page.Children.Add(PropRow("Modified", ItemProperties.LongWhen(f.Modified)));
            page.Children.Add(PropRow("Accessed", ItemProperties.LongWhen(f.Accessed)));
        }
        else
        {
            // A folder, or several items.
            string type = one ? f.Type : facts.Select(x => x.Type).Distinct().Count() == 1 ? string.Format(Strings.Get("AllOfType"), f.Type) : Strings.Get("MultipleTypes");
            page.Children.Add(PropRow("TypeColumn", type));
            string where = facts.Select(x => x.Location).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1
                ? one ? f.Location : string.Format(Strings.Get("AllIn"), f.Location)
                : Strings.Get("VariousFolders");
            page.Children.Add(PropRow("Location", where));
            page.Children.Add(PropLine());
            bool folders = facts.Any(x => x.IsFolder);
            props.Size = PropValue(folders ? Strings.Get("Calculating") : ItemProperties.LongBytes(facts.Sum(x => x.Size), bytes));
            props.OnDisk = PropValue(folders ? Strings.Get("Calculating") : ItemProperties.LongBytes(facts.Sum(x => x.OnDisk), bytes));
            page.Children.Add(PropRow("Size", props.Size));
            page.Children.Add(PropRow("SizeOnDisk", props.OnDisk));
            if (folders)
            {
                props.Contains = PropValue(Strings.Get("Calculating"));
                page.Children.Add(PropRow("Contains", props.Contains));
            }
            if (one)
            {
                page.Children.Add(PropLine());
                page.Children.Add(PropRow("Created", ItemProperties.LongWhen(f.Created)));
            }
        }

        // Read-only (files: a folder's applies to what it holds, left to Windows' own) and Hidden; mixed among
        // several items, a box shows both and is left alone unless changed.
        page.Children.Add(PropLine());
        StackPanel boxes = new() { Orientation = Orientation.Horizontal, Spacing = 18 };
        List<ItemProperties.Facts> files = facts.Where(x => !x.IsFolder).ToList();
        if (files.Count > 0)
        {
            props.ReadOnly = PropCheck("ReadOnly", files.Select(x => x.Attributes.HasFlag(FileAttributes.ReadOnly)));
            boxes.Children.Add(props.ReadOnly);
        }
        props.Hidden = PropCheck("HiddenAttribute", facts.Select(x => x.Attributes.HasFlag(FileAttributes.Hidden)));
        boxes.Children.Add(props.Hidden);
        page.Children.Add(PropRow("Attributes", boxes));

        // A file from the internet: Windows' note, and Unblock.
        if (one && f.Blocked)
        {
            page.Children.Add(PropLine());
            StackPanel security = new() { Spacing = 4, Margin = new Thickness(0, 6, 0, 6) };
            security.Children.Add(new TextBlock { Text = Strings.Get("BlockedNote"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(PadColors.Text) });
            props.Unblock = PropCheck("Unblock", new[] { false });
            security.Children.Add(props.Unblock);
            page.Children.Add(PropRow("Security", security, tall: true));
        }
        return page;
    }

    /// <summary>The Shortcut tab: where it points and with what, where it starts, its window and its comment.</summary>
    private StackPanel PropShortcut(PcProps props, Setup.ShortcutFacts link)
    {
        StackPanel page = new() { Visibility = Visibility.Collapsed };
        bool folder = link.Target.Length > 0 && Directory.Exists(link.Target);
        string ext = Path.GetExtension(link.Target);
        page.Children.Add(PropRow("TargetType", link.Target.Length == 0 ? "" : Icons.TypeName(ext, folder)));
        page.Children.Add(PropRow("TargetLocation", link.Target.Length == 0 ? "" : Path.GetFileName(Path.GetDirectoryName(link.Target) ?? "")));
        page.Children.Add(PropLine());
        // As Windows writes it: the program in quotes when it has a space, then what it is given.
        props.TargetShown = link.Target.Length == 0 ? "" : (link.Target.Contains(' ') ? $"\"{link.Target}\"" : link.Target) + (link.Arguments.Length > 0 ? " " + link.Arguments : "");
        props.Target = PropBox(props.TargetShown, "Target");
        // One to a shell item (an app from the Store) has no path to change.
        props.Target.IsReadOnly = link.Target.Length == 0;
        props.StartIn = PropBox(link.StartIn, "StartIn");
        props.Run = new ComboBox { MinWidth = 180, Height = 30, MinHeight = 0, VerticalAlignment = VerticalAlignment.Center };
        foreach (string word in new[] { "NormalWindow", "Minimized", "Maximized" }) props.Run.Items.Add(Strings.Get(word));
        props.Run.SelectedIndex = link.Show switch { 7 or 2 or 6 => 1, 3 => 2, _ => 0 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(props.Run, Strings.Get("Run"));
        props.Comment = PropBox(link.Comment, "Comment");
        page.Children.Add(PropRow("Target", props.Target));
        page.Children.Add(PropRow("StartIn", props.StartIn));
        page.Children.Add(PropRow("Run", props.Run));
        page.Children.Add(PropRow("Comment", props.Comment));
        page.Children.Add(PropLine());
        Button location = PropButton("OpenFileLocation", subtle: true, () =>
        {
            ClosePcProperties();
            Apps.ShowInFolder(link.Target);
            Close(returnFocus: false);
        });
        location.HorizontalAlignment = HorizontalAlignment.Left;
        location.Margin = new Thickness(0, 6, 0, 0);
        location.IsEnabled = link.Target.Length > 0;
        page.Children.Add(location);
        return page;
    }

    /// <summary>The Details tab, read when first shown: Windows' properties for the file's kind, under their headings.</summary>
    private async void PropDetails(PcProps props, string path)
    {
        if (props.Details is not { } page) return;
        props.DetailsRead = true;
        page.Children.Add(PropValue(Strings.Get("Loading")));
        List<ItemProperties.Detail> lines = await ShellThread.Run(() => ItemProperties.Details(path));
        if (_props != props) return;
        page.Children.Clear();
        if (lines.Count == 0) page.Children.Add(PropValue(Strings.Get("NoDetails")));
        foreach (ItemProperties.Detail line in lines)
        {
            if (line.Heading)
                page.Children.Add(new TextBlock { Text = line.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(PadColors.Muted), Margin = new Thickness(0, page.Children.Count == 0 ? 2 : 12, 0, 2) });
            else page.Children.Add(PropRow(line.Name, PropValue(line.Value), raw: true));
        }
    }

    /// <summary>A folder's size and what it holds, counted in the background as Windows counts them, shown as they grow.</summary>
    private async void PropCount(PcProps props)
    {
        List<string> folders = props.Facts.Where(x => x.IsFolder && !x.IsDrive).Select(x => x.Path).ToList();
        if (folders.Count == 0 || props.Size == null) return;
        long fileBytes = props.Facts.Where(x => !x.IsFolder).Sum(x => x.Size), fileDisk = props.Facts.Where(x => !x.IsFolder).Sum(x => x.OnDisk);
        int fileCount = props.Facts.Count(x => !x.IsFolder), folderCount = props.Facts.Count == 1 ? 0 : folders.Count;
        CancellationToken stop = props.Stop.Token;
        void Show(long b, long d, int files, int subfolders)
        {
            if (_props != props) return;
            string bytes = Strings.Get("BytesCount");
            props.Size!.Text = ItemProperties.LongBytes(b + fileBytes, bytes);
            props.OnDisk!.Text = ItemProperties.LongBytes(d + fileDisk, bytes);
            if (props.Contains != null) props.Contains.Text = string.Format(Strings.Get("FolderHolds"), (files + fileCount).ToString("N0"), (subfolders + folderCount).ToString("N0"));
        }
        (long all, long disk, int fileTotal, int folderTotal) = await Task.Run(() => ItemProperties.Count(folders, stop, (b, d, fi, fo) => DispatcherQueue.Post(() => Show(b, d, fi, fo))));
        if (!stop.IsCancellationRequested) Show(all, disk, fileTotal, folderTotal);
    }

    /// <summary>Done: the changes made in the panel are kept (attributes, Unblock, the shortcut's settings, then the name), and the panel closes.</summary>
    private async void ApplyPcProperties()
    {
        if (_props is not { } props || _pc is not { } pc || props.Applying) return;
        ItemProperties.Facts f = props.Facts[0];
        string name = props.Name?.Text.Trim() ?? "";
        bool rename = props.Name != null && name.Length > 0 && name != f.Name;
        if (rename && name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            ShowToast(Strings.Get("NameInvalid"));
            props.Name?.Focus(FocusState.Programmatic);
            return;
        }
        // A shortcut's settings are written before the panel closes: Done pressed twice meanwhile renamed twice, and
        // Windows said the file couldn't be found.
        props.Applying = true;
        bool changed = false;
        foreach (ItemProperties.Facts x in props.Facts)
        {
            FileAttributes was = x.Attributes, now = was;
            if (props.ReadOnly?.IsChecked is bool readOnly && !x.IsFolder) now = readOnly ? now | FileAttributes.ReadOnly : now & ~FileAttributes.ReadOnly;
            if (props.Hidden?.IsChecked is bool hidden) now = hidden ? now | FileAttributes.Hidden : now & ~FileAttributes.Hidden;
            if (now == was) continue;
            try
            {
                File.SetAttributes(x.Path, now);
                changed = true;
            }
            catch (Exception e)
            {
                ThisApp.Log($"properties attributes: {e.Message}");
                ShowToast(e.Message);
            }
        }
        if (props.Unblock?.IsChecked == true) changed |= ItemProperties.Unblock(f.Path);
        if (f.Shortcut is { } link && props.Target != null && props.StartIn != null && props.Comment != null && props.Run != null)
        {
            string targetText = props.Target.Text.Trim(), startIn = props.StartIn.Text.Trim(), comment = props.Comment.Text;
            int show = props.Run.SelectedIndex switch { 1 => 7, 2 => 3, _ => 1 };
            int wasShow = link.Show switch { 7 or 2 or 6 => 7, 3 => 3, _ => 1 };
            bool targetChanged = !props.Target.IsReadOnly && targetText != props.TargetShown;
            if (targetChanged || startIn != link.StartIn || comment != link.Comment || show != wasShow)
            {
                (string? target, string arguments) = targetChanged ? SplitTarget(targetText) : (null, link.Arguments);
                string file = f.Path;
                if (await ShellThread.Run(() => Setup.WriteShortcut(file, target, arguments, startIn, comment, show))) changed = true;
                else ShowToast(Strings.Get("CantChange"));
            }
        }
        ClosePcProperties();
        string? renamed = null;
        if (rename)
        {
            string from = f.Path;
            if (await PcRun(() => FileOps.Rename(Handle, from, name))) renamed = Path.Combine(Path.GetDirectoryName(from) ?? "", name);
        }
        if (_pc != pc) return;
        if (renamed != null) await PcRefreshAsync(new[] { renamed });
        else if (changed) await PcRefreshAsync(null);
    }

    /// <summary>A shortcut's Target as typed: the program (in quotes when it has a space) and what follows it.</summary>
    private static (string Path, string Arguments) SplitTarget(string text)
    {
        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            return end > 0 ? (text[1..end], text[(end + 1)..].Trim()) : (text.Trim('"'), "");
        }
        if (File.Exists(text) || Directory.Exists(text)) return (text, "");
        int space = text.IndexOf(' ');
        return space < 0 ? (text, "") : (text[..space], text[(space + 1)..].Trim());
    }

    private void ClosePcProperties()
    {
        if (_props is not { } props) return;
        _props = null;
        props.Stop.Cancel();
        _propLayer.Children.Remove(props.Panel);
        _propLayer.Visibility = Visibility.Collapsed;
        DispatcherQueue.Post(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, GiveSearchKeyboard);
    }

    /// <summary>Keys while Properties is open: Esc leaves it, Enter is Done (a focused button, list or box keeps its own Enter). True when used.</summary>
    private bool PropsKey(KeyRoutedEventArgs e)
    {
        if (_props is not { } props) return false;
        object? focused = FocusManager.GetFocusedElement(_root.XamlRoot);
        if (e.Key == VirtualKey.Escape)
        {
            if (focused is ComboBox { IsDropDownOpen: true }) return false;
            e.Handled = true;
            ClosePcProperties();
            return true;
        }
        if (e.Key == VirtualKey.Enter && focused is not ButtonBase && focused is not ComboBox)
        {
            e.Handled = true;
            ApplyPcProperties();
            return true;
        }
        return false;
    }

    /// <summary>Windows' own Properties window for these items, for what the panel doesn't have; the Launchpad steps aside for it.</summary>
    private void PcWindowsProperties(List<string> paths) => PcWindowsVerb("properties", paths);

    private async void PcWindowsVerb(string verb, List<string> paths)
    {
        if (paths.Count == 0 || _pc is not { } pc) return;
        string folder = Path.GetDirectoryName(paths[0].TrimEnd('\\')) is { Length: > 0 } dir ? dir : pc.Path;
        Steps.Note("pc verb " + verb);
        Close(returnFocus: false);
        await ShellCommands.Verb(verb, folder, paths);
    }

    /// <summary>"3 files, 2 folders": several items picked, as the panel's title.</summary>
    private static string PropCounts(List<ItemProperties.Facts> facts) =>
        string.Format(Strings.Get("FolderHolds"), facts.Count(x => !x.IsFolder), facts.Count(x => x.IsFolder));

    // The panel's parts: rows of one height, a word at the left and its value or control at the right, as Windows' tabs line them up.

    private FrameworkElement PropRow(string word, string value) => PropRow(word, PropValue(value));

    private FrameworkElement PropRow(string word, FrameworkElement value, bool tall = false, bool raw = false)
    {
        Grid row = new() { ColumnSpacing = 12 };
        if (!tall) row.MinHeight = PropRowH;
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Round((raw ? 140 : 116) * TextK)) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        TextBlock label = new()
        {
            Text = raw ? word : Strings.Get(word),
            FontSize = 13.5,
            Foreground = new SolidColorBrush(PadColors.Muted),
            VerticalAlignment = tall ? VerticalAlignment.Top : VerticalAlignment.Center,
            Margin = new Thickness(0, tall ? 8 : 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        row.Children.Add(label);
        Grid.SetColumn(value, 1);
        row.Children.Add(value);
        return row;
    }

    /// <summary>A value: selectable as in Windows' window, its whole text on hovering when it is cut short.</summary>
    private static TextBlock PropValue(string text)
    {
        TextBlock value = new() { Text = text, FontSize = 13.5, Foreground = new SolidColorBrush(PadColors.Text), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, IsTextSelectionEnabled = true, Padding = new Thickness(0, 5, 0, 5) };
        if (text.Length > 40) ToolTipService.SetToolTip(value, text);
        return value;
    }

    private FrameworkElement PropLine() => new Border { Height = 1, Margin = new Thickness(0, 8, 0, 8), Background = new SolidColorBrush(PcLineBrushColor) };

    private static Color PcLineBrushColor => PadColors.High ? PadColors.Text : Plates.White(0.12);

    /// <summary>A check box; with several items that differ, it starts as both and stays so unless clicked.</summary>
    private static CheckBox PropCheck(string word, IEnumerable<bool> states)
    {
        List<bool> all = states.ToList();
        bool mixed = all.Distinct().Count() > 1;
        CheckBox box = new() { Content = Strings.Get(word), MinWidth = 0, MinHeight = 0, Padding = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsThreeState = mixed, IsChecked = mixed ? null : all.FirstOrDefault() };
        return box;
    }

    private TextBox PropBox(string text, string word)
    {
        TextBox box = new() { Text = text, FontSize = 13.5, Height = 30, MinHeight = 0, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Top, IsSpellCheckEnabled = false, Margin = new Thickness(0, 2, 0, 2) };
        StyleText(box, Plates.White(0.08));
        box.Padding = new Thickness(8, 5, 8, 0);
        box.SelectionHighlightColor = new SolidColorBrush(PadColors.TextSelection);
        HideClearButton(box);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, Strings.Get(word));
        return box;
    }

    private static Button PropButton(string word, bool subtle, Action run)
    {
        Button button = new() { Content = Strings.Get(word), MinHeight = 32 };
        if (subtle) button.Style = (Style)Application.Current.Resources["PaSubtleButton"];
        button.Click += (_, _) => run();
        return button;
    }
}
