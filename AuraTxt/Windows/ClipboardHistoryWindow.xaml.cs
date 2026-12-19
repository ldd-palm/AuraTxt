using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AuraTxt.Core.Models;
using AuraTxt.Core.Services;
using AuraTxt.Resources;
using AuraTxt.Services;
using Button = System.Windows.Controls.Button;
using ContextMenu = System.Windows.Controls.ContextMenu;
using FontFamily = System.Windows.Media.FontFamily;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MenuItem = System.Windows.Controls.MenuItem;
using MessageBox = System.Windows.MessageBox;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using TextBox = System.Windows.Controls.TextBox;

namespace AuraTxt.Windows;

/// Clipboard-history picker (Settings.ClipboardHistoryHotkey). Keys: 0–9 paste the
/// numbered row immediately; Up/Down + Enter paste the selected one; the configured
/// plain-text key (Settings.ClipboardHistoryPlainTextKey, e.g. Shift+Enter) pastes it as
/// plain text. The search box only takes input once clicked — so digits never type into
/// it by accident — and while it has focus, digits type instead of pasting. Closes on
/// Esc or as soon as it loses focus.
///
/// The right-hand strip holds vertical tabs: History (fixed, first) plus the snippet tabs,
/// one per snippets/&lt;Name&gt;.txt (SPEC.md §5.12). Ctrl+Tab / Ctrl+Shift+Tab / Left /
/// Right switch tabs. A snippet tab numbers and pastes exactly like History (0–9 on the
/// first ten rows); pasting an entry also puts its text at the top of the history. Each
/// entry has a hover/selected-only ⋯ button and a right-click menu (Insert Above / Below,
/// Move Up / Down, Edit, Delete).
public partial class ClipboardHistoryWindow : Window
{
    private const int NumberedRows = 10;
    private const double MaxTabTextLength = 124; // ≈ 10 CJK characters at 12px

    private readonly ClipboardHistory _history;
    private readonly IntPtr _sourceHwnd;
    private readonly ModifierKeys _plainTextModifier;
    private readonly SnippetStore _snippets = new(SnippetStore.DefaultDirectory);
    private bool _closing;
    // > 0 while a dialog / message box we opened is up — they take focus, which must not
    // trigger the close-on-deactivate.
    private int _modalDepth;

    private List<string> _tabs = new();   // snippet tab names, display order
    private string? _currentTab;          // null = History
    private readonly List<(string? Name, Border Root, Border Bar, TextBlock Label)> _tabVisuals = new();
    private TextBox? _editingBox;
    private ObservableCollection<SlotRow> _slotRows = new();   // current snippet tab, as displayed
    private int _entryCount;                                    // entries in its file (unfiltered)
    private List<string> _loadedEntries = new();                // the file's entries as last loaded — row indexes refer to this

    public static ClipboardHistoryWindow? Current { get; private set; }

    private sealed record Row(string Number, string Preview, ClipboardHistoryEntry Entry);

    /// Every property notifies: the row's editor binds EditText once when the row is
    /// created, so a non-notifying EditText left the editor empty (the old content looked
    /// "cleared" on Edit).
    private sealed class SlotRow : INotifyPropertyChanged
    {
        /// Entry number in the file (counting only non-blank, non-comment lines).
        public int Index { get; init; }
        /// Not in the file yet — an "Insert Above / Below" row being typed.
        public bool IsNew { get; init; }

        private string _number = "", _text = "", _preview = "", _editText = "";
        private bool _isEditing;
        /// "0"–"9" on the first ten displayed rows, like History; "" after.
        public string Number    { get => _number;    set => Set(ref _number, value); }
        public string Text      { get => _text;      set => Set(ref _text, value); }
        public string Preview   { get => _preview;   set => Set(ref _preview, value); }
        /// The editor's text — the slot as-is, real line breaks included.
        public string EditText  { get => _editText;  set => Set(ref _editText, value); }
        public bool   IsEditing { get => _isEditing; set => Set(ref _isEditing, value); }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string name = "")
        {
            field = value;
            PropertyChanged?.Invoke(this, new(name));
        }
    }

    public ClipboardHistoryWindow(ClipboardHistory history, AppSettings settings, IntPtr sourceHwnd)
    {
        InitializeComponent();
        _history    = history;
        _sourceHwnd = sourceHwnd;
        _plainTextModifier = settings.ClipboardHistoryPlainTextKey.Split('+')[0].Trim().ToLowerInvariant() switch
        {
            "ctrl" => ModifierKeys.Control,
            "alt"  => ModifierKeys.Alt,
            _      => ModifierKeys.Shift
        };
        HistoryList.FontSize = settings.FontSize;
        SnippetList.FontSize = settings.FontSize;
        Opacity = settings.ResultWindowOpacity;

        // Borderless window (WindowStyle=None + AllowsTransparency) has no native resize
        // border — WindowChrome restores edge-drag resizing, matching ResultWindow.
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            ResizeBorderThickness = new Thickness(6),
            CaptionHeight = 0,
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            UseAeroCaptionButtons = false
        });
        if (AppState.SessionClipboardWindowWidth is { } w)  Width  = w;
        if (AppState.SessionClipboardWindowHeight is { } h) Height = h;
        SizeChanged += (_, _) =>
        {
            AppState.SessionClipboardWindowWidth  = Width;
            AppState.SessionClipboardWindowHeight = Height;
        };

        BuildTabs();
        Refresh();
        Current = this;
        Closed += (_, _) => { if (Current == this) Current = null; };
        Deactivated += (_, _) => { if (_modalDepth == 0) SafeClose(); };
        Loaded += (_, _) =>
        {
            Activate();
            FocusList();
        };
    }

    private System.Windows.Controls.ListBox ActiveList => _currentTab is null ? HistoryList : SnippetList;

    // ── Tabs ────────────────────────────────────────────────────────────────

    private void BuildTabs()
    {
        try { _tabs = _snippets.ListTabs(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Error($"Snippet tabs: {ex.Message}");
            _tabs = new();
        }
        if (_currentTab is not null && SnippetTabOrder.IndexOf(_tabs, _currentTab) < 0) _currentTab = null;

        TabStrip.Children.Clear();
        _tabVisuals.Clear();

        AddTabVisual(null);
        // Group divider: fixed History above, user-made tabs below.
        TabStrip.Children.Add(Line(2, "Accent"));
        foreach (var name in _tabs) AddTabVisual(name);

        var add = new Button
        {
            Style = (Style)FindResource("GlyphButtonStyle"),
            FontFamily = (FontFamily)FindResource("IconFont"),
            Content = "", FontSize = 11, Width = 20, Height = 20,
            Margin = new Thickness(0, 4, 0, 4), HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            ToolTip = Strings.Snippet_AddTab
        };
        add.Click += (_, _) => AddTab(_tabs.Count);
        TabStrip.Children.Add(add);

        UpdateTabVisuals();
    }

    private static Border Line(double thickness, string brushKey)
    {
        var b = new Border { Height = thickness, Margin = new Thickness(3, 2, 3, 2) };
        b.SetResourceReference(Border.BackgroundProperty, brushKey);
        return b;
    }

    private void AddTabVisual(string? name)
    {
        var isHistory = name is null;
        var label = new TextBlock
        {
            Text = name ?? Strings.ClipHistory_HistoryTab,
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontSize = 12,
            FontWeight = isHistory ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
        };
        // [关键] Give the rotated text an explicit width (its length along the tab). Without
        // one, LayoutTransform hands the TextBlock the 26px column width as its pre-rotation
        // width, so even "Personal" was trimmed to "Pe…". Capped at ~10 CJK characters;
        // longer names are trimmed with an ellipsis (full name in the tooltip).
        label.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        label.Width = Math.Min(Math.Ceiling(label.DesiredSize.Width), MaxTabTextLength);
        label.LayoutTransform = new RotateTransform(90);

        var content = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 6, 0, 6) };
        if (isHistory)
        {
            // Upright History glyph — the shape, not a colour, marks the tab as History.
            var icon = new TextBlock
            {
                Text = "", FontSize = 14, Margin = new Thickness(0, 0, 0, 4),
                FontFamily = (FontFamily)FindResource("IconFont"),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            };
            icon.SetBinding(TextBlock.ForegroundProperty,
                new System.Windows.Data.Binding(nameof(TextBlock.Foreground)) { Source = label });
            content.Children.Add(icon);
        }
        content.Children.Add(label);

        var bar = new Border { Width = 3 };
        DockPanel.SetDock(bar, Dock.Left);
        var dock = new DockPanel { LastChildFill = true };
        dock.Children.Add(bar);
        dock.Children.Add(content);

        // Chrome-style: rounded on the outer (right) side, flush with the list on the left
        // so the selected tab reads as attached to it.
        var root = new Border
        {
            Child = dock, Background = System.Windows.Media.Brushes.Transparent,
            CornerRadius = new CornerRadius(0, 7, 7, 0), BorderThickness = new Thickness(0, 1, 1, 1),
            Margin = new Thickness(0, 1, 3, 1), Cursor = System.Windows.Input.Cursors.Hand
        };
        if (!isHistory) root.ToolTip = name;
        root.MouseLeftButtonUp += (_, _) => SelectTab(name);
        root.MouseEnter += (_, _) => { if (_currentTab != name) root.SetResourceReference(Border.BackgroundProperty, "BtnFillHover"); };
        root.MouseLeave += (_, _) => UpdateTabVisuals();
        if (!isHistory) root.ContextMenu = BuildTabMenu(name!);

        TabStrip.Children.Add(root);
        _tabVisuals.Add((name, root, bar, label));
    }

    /// Selection = Chrome-style "attached" tab (content-coloured SurfaceElevated fill + Divider
    /// outline on the strip's TitleBarFill band) plus the accent bar — the bar carries it in
    /// themes where TitleBarFill ≈ SurfaceElevated (Grey). History's identity = shape (icon,
    /// SemiBold, group divider), so the two never compete.
    private void UpdateTabVisuals()
    {
        foreach (var (name, root, bar, label) in _tabVisuals)
        {
            if (name == _currentTab)
            {
                bar.SetResourceReference(Border.BackgroundProperty, "Accent");
                root.SetResourceReference(Border.BackgroundProperty, "SurfaceElevated");
                root.SetResourceReference(Border.BorderBrushProperty, "Divider");
                label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            }
            else
            {
                root.BorderBrush = System.Windows.Media.Brushes.Transparent;
                bar.Background = System.Windows.Media.Brushes.Transparent;
                root.Background = root.IsMouseOver
                    ? (System.Windows.Media.Brush)FindResource("BtnFillHover")
                    : System.Windows.Media.Brushes.Transparent;
                label.SetResourceReference(TextBlock.ForegroundProperty, name is null ? "TextPrimary" : "TextSecondary");
            }
        }
    }

    private ContextMenu BuildTabMenu(string name)
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, Action action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
            return mi;
        }

        Item(Strings.Snippet_AddAbove, () => AddTab(SnippetTabOrder.IndexOf(_tabs, name)));
        Item(Strings.Snippet_AddBelow, () => AddTab(SnippetTabOrder.IndexOf(_tabs, name) + 1));
        menu.Items.Add(new Separator());
        var up   = Item(Strings.Snippet_MoveUp,   () => RunTabOp(() => _snippets.MoveTab(name, -1)));
        var down = Item(Strings.Snippet_MoveDown, () => RunTabOp(() => _snippets.MoveTab(name, +1)));
        menu.Items.Add(new Separator());
        Item(Strings.Snippet_Edit,   () => OpenInEditor(name));
        Item(Strings.Snippet_Rename, () => RenameTab(name));
        menu.Items.Add(new Separator());
        Item(Strings.Snippet_Delete, () => DeleteTab(name));

        menu.Opened += (_, _) =>
        {
            var i = SnippetTabOrder.IndexOf(_tabs, name);
            up.IsEnabled   = i > 0;
            down.IsEnabled = i >= 0 && i < _tabs.Count - 1;
        };
        return menu;
    }

    private void SelectTab(string? name)
    {
        if (_closing) return;
        CommitPendingEdit();   // tabs aren't focusable, so clicking one doesn't move focus
        _currentTab = name;
        UpdateTabVisuals();
        Refresh();
        FocusList();
        var visual = _tabVisuals.FirstOrDefault(t => t.Name == name).Root;
        visual?.BringIntoView();
    }

    private void CycleTab(int delta)
    {
        var all = new List<string?> { null };
        all.AddRange(_tabs);
        var i = all.IndexOf(_currentTab);
        SelectTab(all[((i + delta) % all.Count + all.Count) % all.Count]);
    }

    private void AddTab(int position)
    {
        var name = AskTabName(Strings.Snippet_AddTab, "", null);
        if (name is null) return;
        if (RunTabOp(() => _snippets.CreateTab(name, position, Strings.Snippet_FileHeader)))
            SelectTab(name);
    }

    private void RenameTab(string name)
    {
        var newName = AskTabName(Strings.Snippet_Rename, name, name);
        if (newName is null || newName == name) return;
        // Read before RunTabOp: its rebuild clears _currentTab once the old file is gone.
        var wasCurrent = string.Equals(_currentTab, name, StringComparison.OrdinalIgnoreCase);
        if (RunTabOp(() => _snippets.RenameTab(name, newName)) && wasCurrent)
            SelectTab(newName);
    }

    private void DeleteTab(string name)
    {
        var path = _snippets.PathOf(name);
        var ok = Modal(() => MessageBox.Show(this,
            string.Format(Strings.Snippet_DeleteConfirmFormat, name, Path.GetFileName(path)),
            Strings.Snippet_Delete, MessageBoxButton.OKCancel, MessageBoxImage.Warning));
        if (ok != MessageBoxResult.OK) return;
        RunTabOp(() =>
        {
            if (File.Exists(path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            _snippets.SaveOrder();
        });
    }

    private void OpenInEditor(string name)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_snippets.PathOf(name))
                { UseShellExecute = true });
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    /// Runs a file operation, then rebuilds the tabs (the files may have changed either
    /// way). Errors (locked file, name clash on disk…) are shown, never thrown.
    private bool RunTabOp(Action op)
    {
        var ok = true;
        try { op(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or OperationCanceledException)
        {
            ok = false;
            ShowError(ex.Message);
        }
        BuildTabs();
        Refresh();
        return ok;
    }

    private string? AskTabName(string title, string initial, string? renaming)
    {
        var dlg = new SnippetTabNameDialog(title, initial, n => _snippets.Validate(n, renaming)) { Owner = this };
        return Modal(() => dlg.ShowDialog()) == true ? dlg.Result : null;
    }

    private void ShowError(string message) =>
        Modal(() => MessageBox.Show(this, string.Format(Strings.Snippet_ErrorFormat, message),
            Strings.ClipHistory_Title, MessageBoxButton.OK, MessageBoxImage.Error));

    private T Modal<T>(Func<T> show)
    {
        _modalDepth++;
        try { return show(); }
        finally
        {
            _modalDepth--;
            if (!_closing) { Activate(); FocusList(); }
        }
    }

    // ── Lists ───────────────────────────────────────────────────────────────

    private void Refresh()
    {
        _editingBox = null;
        if (_currentTab is null) { RefreshHistory(); return; }

        var entries = _snippets.ReadEntries(_currentTab);
        if (entries is null)
        {
            // File deleted / unreadable behind our back — the tab just disappears.
            _currentTab = null;
            BuildTabs();
            RefreshHistory();
            return;
        }

        var q = SearchBox.Text.Trim();
        _loadedEntries = entries;
        _entryCount = entries.Count;
        _slotRows = new ObservableCollection<SlotRow>(entries
            .Select((text, i) => new SlotRow { Index = i, Text = text, Preview = PreviewOf(text) })
            .Where(r => q.Length == 0 || r.Text.Contains(q, StringComparison.OrdinalIgnoreCase)));
        SnippetList.ItemsSource = _slotRows;
        Renumber();
        if (SnippetList.Items.Count > 0) SnippetList.SelectedIndex = 0;
        HistoryList.Visibility = Visibility.Collapsed;
        EmptyLabel.Visibility  = Visibility.Collapsed;
        SnippetList.Visibility = Visibility.Visible;
    }

    /// Row numbers exactly like History: 0–9 on the first ten rows (as displayed, i.e.
    /// after search filtering), nothing after. Also shows the "click to add" hint when an
    /// unfiltered tab is empty.
    private void Renumber()
    {
        for (var i = 0; i < _slotRows.Count; i++)
            _slotRows[i].Number = i < NumberedRows ? i.ToString() : "";
        SnippetEmptyLabel.Visibility = _currentTab is not null && _slotRows.Count == 0
                                       && SearchBox.Text.Trim().Length == 0
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshHistory()
    {
        SnippetList.Visibility = Visibility.Collapsed;
        SnippetEmptyLabel.Visibility = Visibility.Collapsed;
        var items = _history.Search(SearchBox.Text);
        HistoryList.ItemsSource = items
            .Select((e, i) => new Row(i < NumberedRows ? i.ToString() : "", PreviewOf(e.Text), e))
            .ToList();
        if (items.Count > 0) HistoryList.SelectedIndex = 0;
        EmptyLabel.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryList.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string PreviewOf(string text)
    {
        var oneLine = text.Trim().Replace("\r\n", " ⏎ ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
        return oneLine.Length > 300 ? oneLine[..300] : oneLine;
    }

    private void FocusList()
    {
        var list = ActiveList;
        list.Focus();
        if (list.SelectedIndex < 0) return;
        list.UpdateLayout();
        (list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) as UIElement)?.Focus();
    }

    private void MoveSelection(int delta)
    {
        var list = ActiveList;
        var count = list.Items.Count;
        if (count == 0) return;
        var i = Math.Clamp(list.SelectedIndex + delta, 0, count - 1);
        list.SelectedIndex = i;
        list.ScrollIntoView(list.SelectedItem);
    }

    // ── Keys ────────────────────────────────────────────────────────────────

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;

        if (_dragging && e.Key == Key.Escape) { EndDrag(drop: false); e.Handled = true; return; }

        // Inline slot editor (multi-line): Enter is a newline, Ctrl+Enter saves, Esc
        // cancels; every other key (digits included) is plain typing.
        if (_editingBox is { IsKeyboardFocusWithin: true })
        {
            if (e.Key == Key.Enter && mods == ModifierKeys.Control)
            {
                CommitPendingEdit(); FocusList(); e.Handled = true;
            }
            else if (e.Key == Key.Escape) { CancelEdit(); FocusList(); e.Handled = true; }
            return;
        }

        var searching = SearchBox.IsKeyboardFocusWithin;

        if (e.Key == Key.Tab && (mods & ModifierKeys.Control) != 0)
        {
            CycleTab((mods & ModifierKeys.Shift) != 0 ? -1 : +1);
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                if (searching && SearchBox.Text.Length > 0) { SearchBox.Clear(); FocusList(); }
                else if (searching) FocusList();
                else SafeClose();
                e.Handled = true;
                return;
            case Key.Up:
                MoveSelection(-1); e.Handled = true; return;
            case Key.Down:
                MoveSelection(+1); e.Handled = true; return;
            case Key.Left or Key.Right when !searching && mods == ModifierKeys.None:
                CycleTab(e.Key == Key.Left ? -1 : +1); e.Handled = true; return;
            case Key.Enter:
                if (mods == ModifierKeys.None)                { PasteSelected(plainText: false); e.Handled = true; }
                else if (mods == _plainTextModifier)          { PasteSelected(plainText: true);  e.Handled = true; }
                return;
        }

        if (searching || mods != ModifierKeys.None) return;
        var digit = e.Key switch
        {
            >= Key.D0 and <= Key.D9           => e.Key - Key.D0,
            >= Key.NumPad0 and <= Key.NumPad9 => e.Key - Key.NumPad0,
            _ => -1
        };
        if (digit < 0) return;
        if (_currentTab is null) PasteIndex(digit, plainText: false);
        else if (digit < _slotRows.Count) PasteSlot(_slotRows[digit], plainText: false);
        e.Handled = true;
    }

    private void PasteSelected(bool plainText)
    {
        if (_currentTab is null) PasteIndex(HistoryList.SelectedIndex, plainText);
        else if (SnippetList.SelectedItem is SlotRow row) PasteSlot(row, plainText);
    }

    private void HistoryList_MouseDoubleClick(object sender, MouseButtonEventArgs e) =>
        PasteIndex(HistoryList.SelectedIndex, plainText: false);

    private void SnippetList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_editingBox is not null || SnippetList.SelectedItem is not SlotRow row) return;
        // A fast double click on a row's ⋯ button must not also paste.
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is Button) return;
        PasteSlot(row, plainText: false);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    // ── Slot edit / delete ──────────────────────────────────────────────────

    /// Right-click, the menu key or Shift+F10 on an entry: select it and show its menu.
    /// Right-clicking empty space below the rows shows nothing.
    private void SnippetList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var source = (DependencyObject)e.OriginalSource;
        if (_editingBox is not null)
        {
            // Right-click inside the editor: no entry menu. Anywhere else: save first.
            if (source == _editingBox || _editingBox.IsAncestorOf(source)) { e.Handled = true; return; }
            CommitPendingEdit();
        }
        var item = ItemsControl.ContainerFromElement(SnippetList, source) as ListBoxItem;
        if (item?.DataContext is not SlotRow { IsNew: false } row || _currentTab is null)
        {
            e.Handled = true;
            return;
        }
        SnippetList.SelectedItem = row;
        SnippetList.ContextMenu = BuildEntryMenu(row);
    }

    /// The row's ⋯ button: the same menu as right-click, dropped below the button.
    private void SlotMore_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not SlotRow row || _currentTab is null) return;
        CommitPendingEdit();
        if (!_slotRows.Contains(row) || row.IsNew) return;   // the save rebuilt the list
        SnippetList.SelectedItem = row;
        var menu = BuildEntryMenu(row);
        menu.PlacementTarget = (UIElement)sender;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private ContextMenu BuildEntryMenu(SlotRow row)
    {
        var menu = new ContextMenu();
        void Item(string header, bool enabled, Action action)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        var tab = _currentTab!;
        Item(Strings.Snippet_AddAbove, true, () => InsertNew(row.Index, _slotRows.IndexOf(row)));
        Item(Strings.Snippet_AddBelow, true, () => InsertNew(row.Index + 1, _slotRows.IndexOf(row) + 1));
        menu.Items.Add(new Separator());
        Item(Strings.Snippet_MoveUp,   row.Index > 0,               () => MoveEntry(tab, row.Index, -1));
        Item(Strings.Snippet_MoveDown, row.Index < _entryCount - 1, () => MoveEntry(tab, row.Index, +1));
        menu.Items.Add(new Separator());
        Item(Strings.Snippet_Edit,   true, () => BeginEdit(row));
        Item(Strings.Snippet_Delete, true, () => { RunSlotOp(() => _snippets.DeleteEntry(tab, row.Index, _loadedEntries)); FocusList(); });
        return menu;
    }

    private void MoveEntry(string tab, int index, int delta)
    {
        RunSlotOp(() => _snippets.MoveEntry(tab, index, delta, _loadedEntries));
        SnippetList.SelectedItem = _slotRows.FirstOrDefault(r => r.Index == index + delta);
        FocusList();
    }

    // ── Ctrl+drag reorder ────────────────────────────────────────────────────
    // Ctrl+left-press on an entry arms a drag; moving past the system drag distance starts
    // it. A line shows the gap it will land in; releasing inside the list moves the entry
    // there (same conflict check as every write), releasing outside, Esc, or losing the
    // mouse capture cancels. Handled inside the list (no OLE drag-drop, which would go
    // through the clipboard machinery). Not on the History tab or while searching, where
    // the shown rows aren't the file's contiguous entries.

    private SlotRow? _dragRow;      // armed by Ctrl+press
    private Point _dragStart;
    private bool _dragging;
    private int _dropGap = -1;      // gap the entry lands in (see SnippetFile.MoveEntryTo)

    private void SnippetList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragRow = null;
        if (Keyboard.Modifiers != ModifierKeys.Control || _currentTab is null
            || SearchBox.Text.Trim().Length > 0) return;
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is Button || d is TextBox) return;   // ⋯ button, or the open editor itself
        CommitPendingEdit();   // may rebuild the list, so find the row afterwards
        var item = ItemsControl.ContainerFromElement(SnippetList, e.OriginalSource as DependencyObject) as ListBoxItem;
        if (item?.DataContext is not SlotRow { IsNew: false } row || !_slotRows.Contains(row)) return;
        _dragRow   = row;
        _dragStart = e.GetPosition(SnippetList);
        SnippetList.SelectedItem = row;
        e.Handled = true;      // no ListBox Ctrl+click selection toggling
    }

    private void SnippetList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragRow is null || e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(SnippetList);
        if (!_dragging)
        {
            if (Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragging = true;
            SnippetList.CaptureMouse();
            Mouse.OverrideCursor = System.Windows.Input.Cursors.SizeNS;
        }
        AutoScrollDuringDrag(pos.Y);
        ShowDropGap(e.GetPosition(SnippetList).Y);
        e.Handled = true;
    }

    private void SnippetList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) { _dragRow = null; return; }
        var p = e.GetPosition(SnippetList);
        var inside = p.X >= 0 && p.Y >= 0 && p.X <= SnippetList.ActualWidth && p.Y <= SnippetList.ActualHeight;
        EndDrag(drop: inside);
        e.Handled = true;
    }

    private void SnippetList_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragging) EndDrag(drop: false);
    }

    /// Picks the gap under `y` (list coordinates): before the first row whose middle is
    /// below it, else after the last row — and puts the line there.
    private void ShowDropGap(double y)
    {
        ListBoxItem? last = null;
        SlotRow? lastRow = null;
        foreach (var row in _slotRows)
        {
            if (SnippetList.ItemContainerGenerator.ContainerFromItem(row) is not ListBoxItem c || !c.IsVisible) continue;
            var top = c.TranslatePoint(new Point(0, 0), SnippetList).Y;
            if (y < top + c.ActualHeight / 2) { PlaceDropLine(c, top, row.Index); return; }
            last = c; lastRow = row;
        }
        if (last is not null && lastRow is not null)
            PlaceDropLine(last, last.TranslatePoint(new Point(0, 0), SnippetList).Y + last.ActualHeight, lastRow.Index + 1);
    }

    private void PlaceDropLine(ListBoxItem c, double yInList, int gap)
    {
        _dropGap = gap;
        var origin = SnippetList.TranslatePoint(new Point(0, 0), (UIElement)DropLine.Parent);
        Canvas.SetLeft(DropLine, origin.X + 4);
        Canvas.SetTop(DropLine, origin.Y + Math.Clamp(yInList, 0, SnippetList.ActualHeight) - 1);
        DropLine.Width = Math.Max(0, c.ActualWidth - 8);
        DropLine.Visibility = Visibility.Visible;
    }

    private void AutoScrollDuringDrag(double y)
    {
        const double edge = 24;
        if (FindScrollViewer(SnippetList) is not { } sv) return;
        if (y < edge) sv.LineUp();
        else if (y > SnippetList.ActualHeight - edge) sv.LineDown();
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is ScrollViewer sv) return sv;
            if (FindScrollViewer(c) is { } found) return found;
        }
        return null;
    }

    private void EndDrag(bool drop)
    {
        var row = _dragRow;
        var gap = _dropGap;
        _dragRow = null;
        _dragging = false;
        _dropGap = -1;
        DropLine.Visibility = Visibility.Collapsed;
        Mouse.OverrideCursor = null;
        if (SnippetList.IsMouseCaptured) SnippetList.ReleaseMouseCapture();   // raises LostMouseCapture: already reset
        if (!drop || row is null || gap < 0 || _currentTab is not { } tab) return;
        if (gap == row.Index || gap == row.Index + 1) return;                 // dropped where it already is
        RunSlotOp(() => _snippets.MoveEntryTo(tab, row.Index, gap, _loadedEntries));
        var landed = gap > row.Index ? gap - 1 : gap;
        SnippetList.SelectedItem = _slotRows.FirstOrDefault(r => r.Index == landed);
        FocusList();
    }

    /// Adds an unsaved row at list position `position` (file entry `fileIndex`) and opens
    /// its editor. Nothing is written until it's saved; Esc or saving it blank drops it.
    private void InsertNew(int fileIndex, int position)
    {
        if (_currentTab is null || position < 0) return;
        var row = new SlotRow { Index = fileIndex, IsNew = true };
        _slotRows.Insert(Math.Min(position, _slotRows.Count), row);
        Renumber();
        BeginEdit(row);
    }

    private void SnippetEmptyLabel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => InsertNew(0, 0);

    private void BeginEdit(SlotRow row)
    {
        if (_editingBox?.DataContext != row) CommitPendingEdit();
        if (!_slotRows.Contains(row)) return;   // the save rebuilt the list
        SnippetList.SelectedItem = row;
        SnippetList.ScrollIntoView(row);
        row.EditText = row.Text;
        row.IsEditing = true;
    }

    private void SlotEditor_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        AttachEditor(sender as TextBox);

    /// A row whose container is created while it's already in edit mode (e.g. Insert Below
    /// on the last row: the new item is appended, then scrolled into view) gets an editor
    /// that is visible from the start, so IsVisibleChanged never fires for it — without this
    /// the editor was never registered: Ctrl+Enter typed a newline and focus-loss didn't save.
    private void SlotEditor_Loaded(object sender, RoutedEventArgs e) => AttachEditor(sender as TextBox);

    private void AttachEditor(TextBox? tb)
    {
        if (tb is null || !tb.IsVisible || ReferenceEquals(_editingBox, tb)) return;
        _editingBox = tb;
        tb.Focus();
        tb.CaretIndex = tb.Text.Length;
    }

    /// Auto-save: focus leaving the editor (another row, the search box, a dialog, the window
    /// deactivating) saves it, like a spreadsheet cell. Only Esc discards.
    private void SlotEditor_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender == _editingBox) CommitPendingEdit();
    }

    /// Saves the open editor, if any, and leaves edit mode. A plain text change updates the
    /// row in place (no list rebuild), so a click that moved focus here still lands on its
    /// target row; an insert or a blank save (= delete) shifts entry numbers, so those
    /// rebuild the list. A new row saved blank is just dropped. While closing, errors are
    /// only logged — no message box on a closing window.
    private void CommitPendingEdit()
    {
        var box = _editingBox;
        _editingBox = null;   // first: collapsing the editor raises LostKeyboardFocus again
        if (box?.DataContext is not SlotRow row || _currentTab is not { } tab) return;

        var value = row.EditText.Replace("\r\n", "\n");
        var blank = string.IsNullOrWhiteSpace(value);
        row.IsEditing = false;
        if (row.IsNew && blank) { DropNewRow(row); return; }
        if (!row.IsNew && value == row.Text) return;
        try
        {
            if (row.IsNew) _snippets.InsertEntry(tab, row.Index, value, _loadedEntries);
            else _snippets.SetEntry(tab, row.Index, value, _loadedEntries);   // blank = delete
            if (!row.IsNew && !blank)
            {
                row.Text = value;
                row.Preview = PreviewOf(value);
                _loadedEntries[row.Index] = value;   // keep the snapshot in step with the file
                return;
            }
        }
        catch (SnippetConflictException)
        {
            OnSnippetConflict(blank ? null : value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_closing) LogService.Error($"Snippet save: {ex.Message}");
            else ShowError(ex.Message);
        }
        if (_closing) return;
        var index = row.Index;
        Refresh();
        SnippetList.SelectedItem = _slotRows.FirstOrDefault(r => r.Index == index) ?? _slotRows.LastOrDefault();
    }

    private void CancelEdit()
    {
        var box = _editingBox;
        _editingBox = null;
        if (box?.DataContext is not SlotRow row) return;
        row.IsEditing = false;
        if (row.IsNew) DropNewRow(row);
    }

    private void DropNewRow(SlotRow row)
    {
        _slotRows.Remove(row);
        Renumber();
    }

    private void RunSlotOp(Action op)
    {
        try { op(); }
        catch (SnippetConflictException) { OnSnippetConflict(null); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowError(ex.Message); }
        Refresh();
    }

    /// The tab's file changed on disk (e.g. edited in Notepad) since the list was loaded,
    /// so an index-based write was refused rather than landing on the wrong entry. The
    /// caller reloads the list; an unsaved edit (`draft`) goes to the clipboard so it isn't
    /// lost. While closing there's no message box — only the log and the clipboard.
    private void OnSnippetConflict(string? draft)
    {
        if (!string.IsNullOrWhiteSpace(draft)) _ = ClipboardService.TrySetTextAsync(draft);
        if (_closing) { LogService.Error($"Snippet save refused: '{_currentTab}' changed on disk"); return; }
        var msg = Strings.Snippet_Conflict;
        if (!string.IsNullOrWhiteSpace(draft)) msg += "\n" + Strings.Snippet_ConflictDraftCopied;
        Modal(() => MessageBox.Show(this, msg, Strings.ClipHistory_Title, MessageBoxButton.OK, MessageBoxImage.Information));
    }

    // ── Paste / close ───────────────────────────────────────────────────────

    private async void PasteIndex(int index, bool plainText)
    {
        if (_closing || index < 0 || index >= HistoryList.Items.Count) return;
        var entry = ((Row)HistoryList.Items[index]).Entry;

        // Close before pasting — see CLAUDE.md "Window closing race": the paste has to
        // SetForegroundWindow the source app, which a still-visible topmost window competes with.
        _closing = true;
        Close();
        _history.MoveToTop(entry);
        await ClipboardService.PasteHistoryEntryAsync(_sourceHwnd, entry, plainText);
    }

    /// Pastes a snippet slot and puts its text at the top of the history (so a plain
    /// Ctrl+V repeats it). The history paste path wraps the write in BeginOwnWrite, so the
    /// clipboard listener doesn't add it a second time.
    private async void PasteSlot(SlotRow row, bool plainText)
    {
        if (_closing || row.Text.Length == 0) return;
        _closing = true;
        Close();
        var entry = new ClipboardHistoryEntry(row.Text, new Dictionary<string, string>());
        _history.Add(entry);
        await ClipboardService.PasteHistoryEntryAsync(_sourceHwnd, entry, plainText);
    }

    /// Closes the window from outside (the clipboard-history hotkey's second press). Never
    /// call Close() directly from outside — see OnClosing.
    public void RequestClose() => SafeClose();

    private void SafeClose()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    /// [关键] Every close path (Esc, ×, clicking away, the hotkey, Alt+F4, app shutdown)
    /// passes here, so `_closing` is set before anything else can react. The window
    /// deactivates while it is being destroyed, and the Deactivated handler's SafeClose
    /// would otherwise call Close() a second time — WPF throws "Cannot ... Close ... while
    /// a Window is closing" (the hotkey used to call Close() directly, bypassing SafeClose,
    /// and crashed this way while a slot was being edited). An open edit is saved here too.
    protected override void OnClosing(CancelEventArgs e)
    {
        _closing = true;
        CommitPendingEdit();
        base.OnClosing(e);
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => SafeClose();
}
