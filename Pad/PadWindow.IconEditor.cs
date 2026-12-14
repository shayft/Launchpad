using Launchpad.Model;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PersonalApps;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI;

namespace Launchpad.Pad;

/// <summary>
/// The icon editor, after MyDockFinder's: a frosted panel beside one item's icon for adjusting it.
/// The picture can be made a little bigger or smaller and moved on its plate, the plate can take
/// another colour or a two-colour gradient, and the picture itself can be changed or put back.
/// Every change shows at once on the tile and in the panel's large preview; it is saved when the
/// panel closes (Done, Esc, Enter, or a click outside). Everything is per icon.
/// </summary>
internal sealed partial class PadWindow
{
    private const double EditPreviewSize = 128, EditRowHeight = 40, EditLabelWidth = 88, EditPanelPadding = 20;

    private readonly Grid _editLayer = new() { Visibility = Visibility.Collapsed };
    private Border? _editPanel;
    private Border _editPreview = null!;
    private Slider _editSize = null!, _editX = null!, _editY = null!, _editAngle = null!;
    private ToggleSwitch _editGradient = null!;
    private SwatchRow _editPlate = null!, _editEnd = null!;
    private Button _editOriginal = null!;
    /// <summary>The item's name; empty brings back the one from Windows, shown greyed in it.</summary>
    private TextBox? _editName;
    /// <summary>The name as it was when the box took the keyboard, for Esc.</summary>
    private string _editNameBefore = "";
    private readonly List<FrameworkElement> _editPlateRows = new();
    private FrameworkElement _editEndRow = null!, _editAngleRow = null!;
    private readonly List<(TextBlock Text, string Word)> _editWords = new();
    /// <summary>Each row's control carries its row's word for screen readers.</summary>
    private readonly List<(FrameworkElement Control, string Word)> _editNamed = new();
    /// <summary>The language the panel's words are in, once put there.</summary>
    private bool? _editWordsChinese;
    private string? _editId;
    private IconLook _edit = new();
    private Rect _editPanelRect;
    private bool _editFilling;
    private Point? _editDragFrom;
    private (double X, double Y) _editDragStart;

    private bool Editing => _editId != null;

    /// <summary>
    /// The layer the editor lives in: a see-through sheet over the whole Launchpad, so a click
    /// anywhere outside the panel only closes the editor, and the panel on top.
    /// </summary>
    private Grid BuildEditLayer()
    {
        // Transparent but there, so it takes the clicks, the wheel and touchpad swipes meant for what's behind.
        _editLayer.Children.Add(new Grid { Background = PadBrushes.Clear });
        return _editLayer;
    }

    private void EnsureEditor()
    {
        if (_editPanel != null) return;
        Border panel = new()
        {
            CornerRadius = new CornerRadius(12),
            Tag = "solid",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Padding = new Thickness(EditPanelPadding, 12, EditPanelPadding, 16),
            BorderBrush = new SolidColorBrush(Plates.White(0.12)),
            BorderThickness = new Thickness(1),
            // Dark like an open folder, whatever the theme, but solid, not frosted: the first frosted panel
            // in the process costs about 48 MB, kept until quitting (an open folder costs the same); this
            // adds 6 MB. Fully opaque: at 95% the icons and names behind showed through the controls.
            Background = new SolidColorBrush(Color.FromArgb(255, 46, 46, 50)),
            RequestedTheme = ElementTheme.Dark,
            AllowDrop = true,
        };
        WhiteControls(panel.Resources);

        StackPanel stack = new();
        // The large preview: drag the picture to move it, the wheel to resize it.
        _editPreview = new Border { Width = EditPreviewSize, Height = EditPreviewSize, Background = PadBrushes.Clear };
        Grid previewArea = new() { Height = EditPreviewSize + 24 };
        previewArea.Children.Add(_editPreview);
        _editPreview.PointerPressed += OnEditPreviewPressed;
        _editPreview.PointerMoved += OnEditPreviewMoved;
        _editPreview.PointerReleased += (_, e) => EndEditPreviewDrag(e);
        _editPreview.PointerCaptureLost += (_, e) => EndEditPreviewDrag(e);
        _editPreview.PointerWheelChanged += (_, e) =>
        {
            e.Handled = true;
            int delta = e.GetCurrentPoint(_editPreview).Properties.MouseWheelDelta;
            _edit.Scale = Math.Clamp(Math.Round(_edit.Scale * 100 + delta / 120.0 * 5) / 100, IconLook.MinScale, IconLook.MaxScale);
            FillEditor();
            ApplyEdit();
        };
        stack.Children.Add(previewArea);

        // The picture: another one, or Windows' own back.
        StackPanel picture = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
        picture.Children.Add(EditButton("Change", subtle: true, (_, _) => PickEditPicture()));
        _editOriginal = EditButton("Original", subtle: true, (_, _) => SetEditPicture(null));
        picture.Children.Add(_editOriginal);
        stack.Children.Add(picture);

        // The name, as Rename in the menu changes it (Gu's request, 23 Nov 2026).
        // The text in the middle of its 32, at the same place focused or not, with no clear button (which moved
        // it while typing) and the selected letters shown (8 Dec 2026, as for Rename).
        TextBox name = new() { FontSize = 14, Height = 32, MinHeight = 0, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Top, IsSpellCheckEnabled = false };
        StyleText(name, Plates.White(0.10));
        name.Padding = new Thickness(10, 6, 10, 0);
        name.SelectionHighlightColor = new SolidColorBrush(PadColors.TextSelection);
        HideClearButton(name);
        name.GotFocus += (_, _) => _editNameBefore = name.Text;
        name.LostFocus += (_, _) => CommitEditName();
        _editName = name;
        stack.Children.Add(EditRow("Name", name));

        _editSize = EditSlider(IconLook.MinScale * 100, IconLook.MaxScale * 100, 1, v => _edit.Scale = v / 100);
        _editX = EditSlider(-IconLook.MaxShift * 100, IconLook.MaxShift * 100, 1, v => _edit.X = v / 100);
        _editY = EditSlider(-IconLook.MaxShift * 100, IconLook.MaxShift * 100, 1, v => _edit.Y = v / 100);
        stack.Children.Add(EditRow("Size", _editSize));
        stack.Children.Add(EditRow("Horizontal", _editX));
        stack.Children.Add(EditRow("Vertical", _editY));

        List<(string Word, uint Color)> colours = new() { ("White", 0xFFFFFF) };
        foreach (string hue in Look.Hues)
        {
            Color c = Look.Value("Pa" + hue, dark: false);
            colours.Add((hue, (uint)(c.R << 16 | c.G << 8 | c.B)));
        }
        _editPlate = new SwatchRow(colours, withAuto: true, picked =>
        {
            _edit.Plate = picked;
            ApplyEdit();
        });
        _editEnd = new SwatchRow(colours, withAuto: false, picked =>
        {
            _edit.Plate2 = picked;
            ApplyEdit();
        });
        _editGradient = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
        _editGradient.Toggled += (_, _) =>
        {
            if (_editFilling) return;
            // A gradient starts gently: from the plate's colour to a slightly deeper shade of it.
            _edit.Plate2 = _editGradient.IsOn ? Deeper(_edit.Plate ?? AutoPlate(), 0.18) : null;
            FillEditor();
            ApplyEdit();
            PlaceEditor(keepTop: true);
        };
        _editAngle = EditSlider(0, 360, 15, v => _edit.Angle = v);
        FrameworkElement plateRow = EditRow("Plate", _editPlate);
        FrameworkElement gradientRow = EditRow("Gradient", _editGradient);
        _editEndRow = EditRow("End", _editEnd);
        _editAngleRow = EditRow("Angle", _editAngle);
        _editPlateRows.AddRange(new[] { plateRow, gradientRow });
        stack.Children.Add(plateRow);
        stack.Children.Add(gradientRow);
        stack.Children.Add(_editEndRow);
        stack.Children.Add(_editAngleRow);

        Grid footer = new() { Margin = new Thickness(0, 12, 0, 0) };
        Button reset = EditButton("Reset", subtle: true, (_, _) =>
        {
            _edit = new IconLook();
            FillEditor();
            ApplyEdit();
            PlaceEditor(keepTop: true);
        });
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        Button done = EditButton("Done", subtle: false, (_, _) => CloseEditor());
        done.HorizontalAlignment = HorizontalAlignment.Right;
        done.MinWidth = 96;
        footer.Children.Add(reset);
        footer.Children.Add(done);
        stack.Children.Add(footer);
        panel.Child = stack;

        // The wheel stays in the panel: it doesn't turn the pages behind.
        panel.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, e) => e.Handled = true), true);
        // A picture dropped on the panel becomes the icon's picture.
        panel.DragOver += (_, e) =>
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            e.Handled = true;
            e.AcceptedOperation = DataPackageOperation.Link;
            e.DragUIOverride.Caption = Strings.Get("Change");
            e.DragUIOverride.IsGlyphVisible = false;
        };
        panel.Drop += async (_, e) =>
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            e.Handled = true;
            DragOperationDeferral deferral = e.GetDeferral();
            try
            {
                IReadOnlyList<IStorageItem> items = await e.DataView.GetStorageItemsAsync();
                if (items.FirstOrDefault() is { } first && Editing) SetEditPicture(first.Path);
            }
            catch (Exception ex)
            {
                ThisApp.Log($"icon editor drop: {ex.Message}");
            }
            finally
            {
                deferral.Complete();
            }
        };
        _editPanel = panel;
        _editLayer.Children.Add(panel);
    }

    /// <summary>White sliders and switch on the dark glass, as the grid has no accent colour.</summary>
    private static void WhiteControls(ResourceDictionary r)
    {
        SolidColorBrush white = new(Colors.White), soft = new(Plates.White(0.85)), rail = new(Plates.White(0.28)), knob = new(Color.FromArgb(255, 40, 40, 44));
        foreach (string key in new[] { "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed", "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed", "ToggleSwitchFillOn", "ToggleSwitchFillOnPointerOver", "ToggleSwitchStrokeOn", "ToggleSwitchStrokeOnPointerOver" })
            r[key] = white;
        r["ToggleSwitchFillOnPressed"] = soft;
        r["ToggleSwitchStrokeOnPressed"] = soft;
        foreach (string key in new[] { "SliderTrackFill", "SliderTrackFillPointerOver", "SliderTrackFillPressed" }) r[key] = rail;
        foreach (string key in new[] { "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed" }) r[key] = knob;
    }

    private Slider EditSlider(double min, double max, double step, Action<double> set)
    {
        Slider slider = new() { Minimum = min, Maximum = max, StepFrequency = step, SmallChange = step, LargeChange = step * 5, VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, e) =>
        {
            if (_editFilling) return;
            set(e.NewValue);
            ApplyEdit();
        };
        return slider;
    }

    /// <summary>One row: a word at the left and its control filling the rest; every row the same height.</summary>
    private FrameworkElement EditRow(string word, FrameworkElement control)
    {
        Grid row = new() { Height = EditRowHeight, ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(EditLabelWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        TextBlock text = new() { FontSize = 14, Foreground = new SolidColorBrush(Plates.White(0.9)), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        _editWords.Add((text, word));
        _editNamed.Add((control, word));
        row.Children.Add(text);
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        return row;
    }

    private Button EditButton(string word, bool subtle, RoutedEventHandler click)
    {
        Button button = new() { MinHeight = 32 };
        if (subtle) button.Style = (Style)Application.Current.Resources["PaSubtleButton"];
        TextBlock text = new() { FontSize = 14 };
        _editWords.Add((text, word));
        button.Content = text;
        button.Click += click;
        return button;
    }

    /// <summary>Opens the editor beside an item's icon, growing out of it.</summary>
    private void EditIcon(Tile tile, Item item)
    {
        if (item.Kind == ItemKind.Folder) return;
        Steps.Note("icon editor");
        CloseEditor(animate: false);
        EnsureEditor();
        ApplyLook();
        _editId = item.Id;
        _edit = _board.Look(item.Id)?.Copy() ?? new IconLook();
        if (_editName != null)
        {
            _editName.Text = item.Name;
            _editName.PlaceholderText = item.BaseName;
        }
        // Its words, names and tooltips, when the language is another than they are in: each opening put every one again.
        if (_editWordsChinese != Strings.Chinese)
        {
            _editWordsChinese = Strings.Chinese;
            foreach ((TextBlock text, string word) in _editWords) text.Text = Strings.Get(word);
            foreach ((FrameworkElement control, string word) in _editNamed) AutomationProperties.SetName(control, Strings.Get(word));
            _editPlate.SetWords();
            _editEnd.SetWords();
        }
        tile.Selected = true;
        FillEditor();
        RefreshEditPreview();
        _editLayer.Visibility = Visibility.Visible;
        _editPanel!.IsHitTestVisible = true;
        PlaceEditor(keepTop: false);
        if (EditTileRect() is { } plate) Motion2.GrowFrom(_editPanel, plate, _editPanelRect);
        else Motion2.Rise(_editPanel, _editPanelRect);
    }

    /// <summary>Where the edited item's icon is on screen, or null when it isn't showing.</summary>
    private Rect? EditTileRect()
    {
        if (_editId == null || EditTile() is not { } tile) return null;
        FrameworkElement plate = tile.PlateHost;
        if (plate.ActualWidth <= 0 || !tile.IsLoaded) return null;
        Rect r = plate.TransformToVisual(_root).TransformBounds(new Rect(0, 0, plate.ActualWidth, plate.ActualHeight));
        return r.Right > 0 && r.Left < _m.W && r.Width > 0 ? r : null;
    }

    /// <summary>The tile being edited: in an open folder, in the search results, or on the page in view.</summary>
    private Tile? EditTile()
    {
        if (_editId == null) return null;
        if (_openFolder != null && _folderTiles.TryGetValue(_editId, out Tile? inFolder)) return inFolder;
        if (_resultsShown && _resultTiles.TryGetValue(_editId, out Tile? result) && result.Parent != null) return result;
        return _tiles.TryGetValue(_editId, out Tile? onGrid) ? onGrid : null;
    }

    /// <summary>
    /// Beside the icon, on whichever side has room, level with it; kept on screen. With
    /// <paramref name="keepTop"/> a panel that grew or shrank keeps its top where it was.
    /// </summary>
    private void PlaceEditor(bool keepTop)
    {
        if (_editPanel == null) return;
        double width = EditLabelWidth + 8 + SwatchRow.WidthFor(Look.Hues.Length + 3) + 2 * EditPanelPadding + 2;
        _editPanel.Width = width;
        _editPanel.Measure(new Size(width, double.PositiveInfinity));
        double height = _editPanel.DesiredSize.Height;
        double top, left;
        double topLimit = _m.SearchTop, bottomLimit = _m.H - 16;
        if (keepTop && _editPanelRect.Width > 0)
        {
            left = _editPanelRect.X;
            top = _editPanelRect.Y;
        }
        else if (EditTileRect() is { } icon)
        {
            left = icon.Right + 24 + width <= _m.W - 16 ? icon.Right + 24
                : icon.Left - 24 - width >= 16 ? icon.Left - 24 - width
                : (_m.W - width) / 2;
            top = icon.Y + icon.Height / 2 - height / 2;
        }
        else
        {
            left = (_m.W - width) / 2;
            top = (_m.H - height) / 2;
        }
        top = Math.Max(topLimit, Math.Min(top, bottomLimit - height));
        _editPanel.Margin = new Thickness(left, top, 0, 0);
        _editPanelRect = new Rect(left, top, width, height);
    }

    /// <summary>Puts the look being edited into the controls, without counting that as a change.</summary>
    private void FillEditor()
    {
        if (_editPanel == null) return;
        _editFilling = true;
        _editSize.Value = Math.Round(_edit.Scale * 100);
        _editX.Value = Math.Round(_edit.X * 100);
        _editY.Value = Math.Round(_edit.Y * 100);
        _editAngle.Value = _edit.Angle;
        _editGradient.IsOn = _edit.Plate2 != null;
        _editPlate.Show(_edit.Plate, AutoPlate());
        _editEnd.Show(_edit.Plate2, null);
        // No plate in the plain style: only the picture's size and place apply.
        foreach (FrameworkElement row in _editPlateRows) row.Visibility = Plain ? Visibility.Collapsed : Visibility.Visible;
        Visibility gradient = !Plain && _edit.Plate2 != null ? Visibility.Visible : Visibility.Collapsed;
        _editEndRow.Visibility = gradient;
        _editAngleRow.Visibility = gradient;
        _editOriginal.Visibility = _editId != null && _board.Layout.Custom.GetValueOrDefault(_editId)?.Icon != null ? Visibility.Visible : Visibility.Collapsed;
        _editFilling = false;
    }

    /// <summary>The plate colour Launchpad chose for the icon, as "Auto" shows it.</summary>
    private uint AutoPlate() => _editId != null && _board.Get(_editId)?.Icon is { } icon ? icon.Plate : Icons.LightGrey;

    private static uint Deeper(uint rgb, double amount)
    {
        uint Channel(int shift) => (uint)Math.Round((rgb >> shift & 0xFF) * (1 - amount));
        return Channel(16) << 16 | Channel(8) << 8 | Channel(0);
    }

    /// <summary>A change in the panel: kept in the layout (saved when the panel closes) and shown at once.</summary>
    private void ApplyEdit()
    {
        if (_editId == null || _board.Get(_editId) is not { } item) return;
        _board.SetLook(_editId, _edit.Copy());
        RefreshEditPreview();
        foreach (Tile? tile in new[] { _tiles.GetValueOrDefault(_editId), _folderTiles.GetValueOrDefault(_editId), _resultTiles.GetValueOrDefault(_editId) })
            tile?.RefreshIcon(_board, item, Plain, _m.Scale);
    }

    private void RefreshEditPreview()
    {
        if (_editId == null || _board.Get(_editId) is not { } item) return;
        _editPreview.Child = Plates.Make(_board, item, EditPreviewSize, Plain, _m.Scale);
        _editPreviewKeys = Plates.LastKeys;
    }

    /// <summary>The decoded pictures the editor's preview shows (see Plates.Keep).</summary>
    private string[] _editPreviewKeys = Array.Empty<string>();

    /// <summary>The name box's text becomes the item's name, if it changed; empty brings back Windows' own.</summary>
    private void CommitEditName()
    {
        if (_editId == null || _editName == null || _board.Get(_editId) is not { } item) return;
        string wanted = _editName.Text.Trim();
        if (wanted == item.Name || (wanted.Length == 0 && item.Name == item.BaseName)) return;
        _board.SetName(_editId, wanted);
        _board.Save();
        _editName.Text = item.Name;
        PlaceTiles(animate: false);
        if (_openFolder != null) LayoutFolder();
    }

    /// <summary>The name box has the keyboard: arrow keys move its text cursor, not the picture.</summary>
    private bool EditNameFocused => Editing && _editName is { } box && box.FocusState != FocusState.Unfocused;

    /// <summary>Enter keeps the name and closes the editor, as Done; Esc puts the name back first.</summary>
    private void EditNameKey(KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && _editName != null)
        {
            e.Handled = true;
            _editName.Text = _editNameBefore;
            CloseEditor();
        }
        else if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            CloseEditor();
        }
    }

    /// <summary>Closes the editor and saves; the panel shrinks back into the icon when it is still in view.</summary>
    private void CloseEditor(bool animate = true)
    {
        if (_editId == null || _editPanel == null) return;
        Steps.Note(animate ? "icon editor closes" : "icon editor closes at once");
        CommitEditName();
        Rect? icon = animate ? EditTileRect() : null;
        if (EditTile() is { } tile) tile.Selected = tile.Id == _selected;
        _editId = null;
        _editDragFrom = null;
        _board.Save();
        // Everywhere else the icon shows (a folder's icon, a search result) draws it again.
        PlaceTiles(animate: false);
        if (_openFolder != null) LayoutFolder();
        if (IsOpen && !_closing) FocusSearch();
        void Gone()
        {
            if (_editId == null) _editLayer.Visibility = Visibility.Collapsed;
        }
        // What is under it can be clicked while it goes.
        _editPanel.IsHitTestVisible = false;
        if (!animate) Gone();
        else if (icon is { } into) Motion2.ShrinkInto(_editPanel, _editPanelRect, into, Gone);
        else Motion2.Sink(_editPanel, _editPanelRect, Gone);
    }

    private void OnEditPreviewPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(_editPreview).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        _editDragFrom = e.GetCurrentPoint(_editPreview).Position;
        _editDragStart = (_edit.X, _edit.Y);
        _editPreview.CapturePointer(e.Pointer);
    }

    private void OnEditPreviewMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_editDragFrom is not { } from) return;
        Point p = e.GetCurrentPoint(_editPreview).Position;
        _edit.X = Math.Clamp(Math.Round((_editDragStart.X + (p.X - from.X) / EditPreviewSize) * 100) / 100, -IconLook.MaxShift, IconLook.MaxShift);
        _edit.Y = Math.Clamp(Math.Round((_editDragStart.Y + (p.Y - from.Y) / EditPreviewSize) * 100) / 100, -IconLook.MaxShift, IconLook.MaxShift);
        FillEditor();
        ApplyEdit();
    }

    private void EndEditPreviewDrag(PointerRoutedEventArgs e)
    {
        if (_editDragFrom == null) return;
        _editDragFrom = null;
        _editPreview.ReleasePointerCaptures();
    }

    /// <summary>Esc with the custom colour's spectrum open closes only the spectrum.</summary>
    private bool CloseEditorSpectrum() => _editPlate.CloseSpectrum() || _editEnd.CloseSpectrum();

    /// <summary>Arrow keys nudge the picture by 1% of the plate while the editor is open.</summary>
    private void NudgeEdit(VirtualKey key)
    {
        double dx = key == VirtualKey.Left ? -0.01 : key == VirtualKey.Right ? 0.01 : 0;
        double dy = key == VirtualKey.Up ? -0.01 : key == VirtualKey.Down ? 0.01 : 0;
        _edit.X = Math.Clamp(Math.Round((_edit.X + dx) * 100) / 100, -IconLook.MaxShift, IconLook.MaxShift);
        _edit.Y = Math.Clamp(Math.Round((_edit.Y + dy) * 100) / 100, -IconLook.MaxShift, IconLook.MaxShift);
        FillEditor();
        ApplyEdit();
    }

    private static readonly string[] EditPictureKinds = { ".png", ".jpg", ".jpeg", ".ico", ".exe", ".lnk" };

    /// <summary>Change picture takes any PNG, JPG or ICO, or a program or shortcut's own icon, through the same steps as Windows' own icons.</summary>
    private async void PickEditPicture()
    {
        using IDisposable keep = KeepOpen();
        Steps.Note("picture dialog");
        try
        {
            FileOpenPicker picker = new();
            foreach (string type in EditPictureKinds) picker.FileTypeFilter.Add(type);
            StorageFile? chosen;
            // In the middle of the screen, not its corner (see FilePicker.Centred).
            using (FilePicker.Centred place = new(Handle))
            {
                WinRT.Interop.InitializeWithWindow.Initialize(picker, place.Handle);
                chosen = await picker.PickSingleFileAsync();
            }
            if (chosen != null && Editing) SetEditPicture(chosen.Path);
        }
        catch (Exception e)
        {
            ThisApp.Log($"change icon: {e}");
        }
    }

    /// <summary>
    /// A new picture for the icon, or null for Windows' own again. A copy of the picture is kept in
    /// Launchpad's data folder (see <see cref="Icons.KeepOwn"/>), and the icon is built from it in the
    /// background; the tile and preview follow.
    /// </summary>
    private async void SetEditPicture(string? file)
    {
        if (_editId == null || _board.Get(_editId) is not { } item) return;
        string? kept = null;
        if (file != null)
        {
            if (!EditPictureKinds.Contains(System.IO.Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) return;
            kept = await ShellThread.Run(() => Icons.KeepOwn(file));
            if (kept == null)
            {
                ThisApp.Log($"change icon: Windows couldn't draw {System.IO.Path.GetExtension(file)} file");
                return;
            }
        }
        _board.SetIcon(item.Id, kept);
        _board.Save();
        item.Icon = null;
        IconWanted?.Invoke(item);
        // The panel may have closed, or moved to another icon, while the picture was copied.
        if (_editId != item.Id) return;
        FillEditor();
        RefreshEditPreview();
    }

    /// <summary>
    /// A row of round swatches like the design's ColorPicker: optionally "Auto" (the colour
    /// Launchpad chose from the icon), white and the seven hues, then a custom colour from the full
    /// spectrum. A choice applies right away.
    /// </summary>
    private sealed partial class SwatchRow : Grid
    {
        private const double Box = 32, Gap = 4;
        private readonly List<(Border Ring, Button Swatch, uint? Color, string Word)> _swatches = new();
        private readonly Border _customRing;
        private readonly Button _custom;
        private readonly FontIcon _plus = new() { Glyph = Glyphs.Add, FontSize = 12, Foreground = new SolidColorBrush(Colors.White), IsHitTestVisible = false };
        private readonly TextBlock _autoMark = new() { Text = "A", FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        private readonly bool _withAuto;
        private Flyout? _spectrum;
        private readonly Action<uint?> _picked;
        private uint? _selected;
        private uint _customColor = 0xFFFFFF;
        /// <summary>The ring round the chosen swatch.</summary>
        private readonly SolidColorBrush _ring = new(Colors.White);
        /// <summary>What the swatches show: marked once, which one, and the colour Auto stands for.</summary>
        private bool _marked;
        private uint? _shown, _auto;

        public static double WidthFor(int swatches) => swatches * Box + (swatches - 1) * Gap;

        public SwatchRow(List<(string Word, uint Color)> colours, bool withAuto, Action<uint?> picked)
        {
            _withAuto = withAuto;
            _picked = picked;
            VerticalAlignment = VerticalAlignment.Center;
            StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = Gap };
            if (withAuto) Add(row, null, "Auto");
            foreach ((string word, uint colour) in colours) Add(row, colour, word);
            _custom = NewSwatch();
            _customRing = Ring(_custom, _plus);
            _custom.Click += (_, _) => ShowSpectrum();
            row.Children.Add(_customRing);
            Children.Add(row);
        }

        private static Button NewSwatch() => new() { Style = (Style)Application.Current.Resources["PaSwatch"] };

        // The selected swatch has a gap, then a 2px white ring. A mark (Auto's A, Custom's plus) sits on top and lets clicks through.
        private static Border Ring(Button swatch, FrameworkElement? mark = null)
        {
            Grid face = new();
            face.Children.Add(swatch);
            if (mark != null) face.Children.Add(mark);
            return new Border { Width = Box, Height = Box, Padding = new Thickness(2), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(Box / 2), Child = face };
        }

        private void Add(StackPanel row, uint? colour, string word)
        {
            Button swatch = NewSwatch();
            // Auto shows the icon's own plate colour, marked with an A.
            if (colour != null) swatch.Background = new SolidColorBrush(Plates.Rgb(colour.Value));
            swatch.Click += (_, _) =>
            {
                _selected = colour;
                Mark();
                _picked(colour);
            };
            Border ring = Ring(swatch, colour == null ? _autoMark : null);
            _swatches.Add((ring, swatch, colour, word));
            row.Children.Add(ring);
        }

        public void SetWords()
        {
            foreach ((_, Button swatch, _, string word) in _swatches) Describe(swatch, Strings.Get(word));
            Describe(_custom, Strings.Get("Custom"));
        }

        private static void Describe(Button swatch, string name)
        {
            AutomationProperties.SetName(swatch, name);
            ToolTipService.SetToolTip(swatch, name);
        }

        /// <summary>Shows the chosen colour; <paramref name="auto"/> is what Auto stands for on this icon.</summary>
        public void Show(uint? selected, uint? auto)
        {
            _selected = selected;
            if (_withAuto && auto is { } a && a != _auto)
            {
                _auto = a;
                _swatches[0].Swatch.Background = new SolidColorBrush(Plates.Rgb(a));
                double light = 0.2126 * (a >> 16 & 0xFF) + 0.7152 * (a >> 8 & 0xFF) + 0.0722 * (a & 0xFF);
                _autoMark.Foreground = new SolidColorBrush(light > 150 ? Color.FromArgb(255, 30, 30, 30) : Colors.White);
            }
            Mark();
        }

        private bool IsListed(uint? colour) => _swatches.Any(s => s.Color == colour);

        private void Mark()
        {
            // Only when the choice changed: each step of a drag or a nudge in the panel set every ring, with new brushes.
            if (_marked && _shown == _selected) return;
            (_marked, _shown) = (true, _selected);
            foreach ((Border ring, _, uint? colour, _) in _swatches) ring.BorderBrush = colour == _selected ? _ring : PadBrushes.Clear;
            bool custom = _selected != null && !IsListed(_selected);
            if (custom) _customColor = _selected!.Value;
            _customRing.BorderBrush = custom ? _ring : PadBrushes.Clear;
            // The custom swatch shows its colour once there is one; until then a plus on faint glass.
            _custom.Background = custom ? new SolidColorBrush(Plates.Rgb(_customColor)) : PadBrushes.Empty;
            _plus.Visibility = custom ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>Closes the spectrum if it is open; true when it was.</summary>
        public bool CloseSpectrum()
        {
            if (_spectrum is not { } open) return false;
            open.Hide();
            return true;
        }

        /// <summary>The full spectrum in a small flyout; the colour applies as it is moved.</summary>
        private void ShowSpectrum()
        {
            Steps.Note("spectrum");
            ColorPicker picker = new()
            {
                Color = Plates.Rgb(_selected ?? _customColor),
                IsAlphaEnabled = false,
                IsMoreButtonVisible = false,
                IsColorChannelTextInputVisible = false,
                IsHexInputVisible = true,
                IsColorPreviewVisible = false,
                RequestedTheme = ElementTheme.Dark,
            };
            picker.ColorChanged += (_, e) =>
            {
                uint value = (uint)(e.NewColor.R << 16 | e.NewColor.G << 8 | e.NewColor.B);
                _selected = value;
                Mark();
                _picked(value);
            };
            Style dark = new(typeof(FlyoutPresenter));
            dark.Setters.Add(new Setter(FrameworkElement.RequestedThemeProperty, ElementTheme.Dark));
            Flyout flyout = new() { Content = picker, Placement = FlyoutPlacementMode.Bottom, ShouldConstrainToRootBounds = true, FlyoutPresenterStyle = dark };
            flyout.Closed += (_, _) => _spectrum = null;
            _spectrum = flyout;
            flyout.ShowAt(_custom);
        }
    }
}
