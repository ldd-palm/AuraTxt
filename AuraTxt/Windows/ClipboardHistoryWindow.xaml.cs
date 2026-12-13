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
using Orientation = System.Windows.Controls.Orientation;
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
/// Right switch tabs. In a snippet tab 0–9 do nothing; pasting a slot also puts its text
/// at the top of the history.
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

    public static ClipboardHistoryWindow? Current { get; private set; }

    private sealed record Row(string Number, string Preview, ClipboardHistoryEntry Entry);

    /// Every property notifies: the row's editor binds EditText once when the row is
    /// created, so a non-notifying EditText left the editor empty (the old content looked
    /// "cleared" on Edit).
    private sealed class SlotRow : INotifyPropertyChanged
    {
        public int Index { get; init; }
        public string Number => Index.ToString();

        private string _text = "", _preview = "", _editText = "";
        private bool _isEditing;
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
        if (RunTabOp(() => _snippets.RenameTab(name, newName)) && _currentTab == name)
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

        var slots = _snippets.ReadSlots(_currentTab);
        if (slots is null)
        {
            // File deleted / unreadable behind our back — the tab just disappears.
            _currentTab = null;
            BuildTabs();
            RefreshHistory();
            return;
        }

        var q = SearchBox.Text.Trim();
        SnippetList.ItemsSource = slots
            .Select((text, i) => new SlotRow { Index = i, Text = text, Preview = PreviewOf(text) })
            .Where(r => q.Length == 0 || r.Text.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (SnippetList.Items.Count > 0) SnippetList.SelectedIndex = 0;
        HistoryList.Visibility = Visibility.Collapsed;
        EmptyLabel.Visibility  = Visibility.Collapsed;
        SnippetList.Visibility = Visibility.Visible;
    }

    private void RefreshHistory()
    {
        SnippetList.Visibility = Visibility.Collapsed;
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

        if (searching || mods != ModifierKeys.None || _currentTab is not null) return;
        var digit = e.Key switch
        {
            >= Key.D0 and <= Key.D9           => e.Key - Key.D0,
            >= Key.NumPad0 and <= Key.NumPad9 => e.Key - Key.NumPad0,
            _ => -1
        };
        if (digit < 0) return;
        PasteIndex(digit, plainText: false);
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
        PasteSlot(row, plainText: false);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    // ── Slot edit / delete ──────────────────────────────────────────────────

    /// Right-click on a slot: select it and show Move Up / Move Down / Edit / Delete.
    /// Right-clicking empty space below the rows shows nothing.
    private void SnippetList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var source = (DependencyObject)e.OriginalSource;
        if (_editingBox is not null)
        {
            // Right-click inside the editor: no slot menu. Anywhere else: save first.
            if (source == _editingBox || _editingBox.IsAncestorOf(source)) { e.Handled = true; return; }
            CommitPendingEdit();
        }
        var item = ItemsControl.ContainerFromElement(SnippetList, source) as ListBoxItem;
        if (item?.DataContext is not SlotRow row || _currentTab is null)
        {
            e.Handled = true;
            return;
        }
        SnippetList.SelectedItem = row;

        var menu = new ContextMenu();
        void Item(string header, bool enabled, Action action)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        var slotCount = _snippets.ReadSlots(_currentTab)?.Count ?? 0;
        var tab = _currentTab;
        Item(Strings.Snippet_MoveUp,   row.Index > 0,             () => MoveSlot(tab, row.Index, -1));
        Item(Strings.Snippet_MoveDown, row.Index < slotCount - 1, () => MoveSlot(tab, row.Index, +1));
        menu.Items.Add(new Separator());
        Item(Strings.Snippet_Edit,   true, () => BeginEdit(row));
        Item(Strings.Snippet_Delete, row.Text.Length > 0, () => { RunSlotOp(() => _snippets.DeleteSlot(tab, row.Index)); FocusList(); });
        SnippetList.ContextMenu = menu;
    }

    private void MoveSlot(string tab, int index, int delta)
    {
        RunSlotOp(() => _snippets.MoveSlot(tab, index, delta));
        SnippetList.SelectedItem = SnippetList.Items.OfType<SlotRow>().FirstOrDefault(r => r.Index == index + delta);
        FocusList();
    }

    private void BeginEdit(SlotRow row)
    {
        CommitPendingEdit();
        SnippetList.SelectedItem = row;
        row.EditText = row.Text;
        row.IsEditing = true;
    }

    private void SlotEditor_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox tb || !tb.IsVisible) return;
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

    /// Saves the open editor, if any, and leaves edit mode. Updates the row in place (no
    /// list rebuild), so a click that moved focus here still lands on its target row.
    /// While closing, errors are only logged — no message box on a closing window.
    private void CommitPendingEdit()
    {
        var box = _editingBox;
        _editingBox = null;   // first: collapsing the editor raises LostKeyboardFocus again
        if (box?.DataContext is not SlotRow row || _currentTab is not { } tab) return;

        var value = row.EditText.Replace("\r\n", "\n");
        row.IsEditing = false;
        if (value == row.Text) return;
        try
        {
            _snippets.SetSlot(tab, row.Index, value);
            row.Text = value;
            row.Preview = PreviewOf(value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_closing) LogService.Error($"Snippet save: {ex.Message}");
            else ShowError(ex.Message);
        }
    }

    private void CancelEdit()
    {
        var box = _editingBox;
        _editingBox = null;
        if (box?.DataContext is SlotRow row) row.IsEditing = false;
    }

    private void RunSlotOp(Action op)
    {
        try { op(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowError(ex.Message); }
        Refresh();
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

    private void SafeClose()
    {
        if (_closing) return;
        _closing = true;
        CommitPendingEdit();   // closing (Esc, ×, clicking away) also saves an open edit
        Close();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => SafeClose();
}
