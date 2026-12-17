using System.Windows;
using System.Windows.Input;
using AuraTxt.Core.Models;
using AuraTxt.Core.Services;
using AuraTxt.Resources;
using AuraTxt.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace AuraTxt.Windows;

public partial class ResultWindow : Window
{
    private readonly ActionItem   _action;
    private readonly string       _selectedText;
    private readonly ConfigRoot   _cfg;
    private string                _currentPrompt;
    private (ProviderConfig provider, ModelEntry model)? _activeModel;
    private bool _closing;
    // True once a run has finished with real text in ResultText. Replace (button and R key)
    // only acts on that — not on "Processing…", an error, or an empty response (M6).
    private bool _hasResult;
    // The window the user was in when this action fired, handed in by whoever triggered it
    // (captured before any await, so a second trigger can't swap it — see SPEC §5.3).
    private readonly IntPtr _sourceHwnd;
    private bool _editing;
    private bool _pinned;
    private CancellationTokenSource? _streamCts;

    public ResultWindow(ActionItem action, string selectedText, ConfigRoot cfg, IntPtr sourceHwnd)
    {
        InitializeComponent();
        _sourceHwnd    = sourceHwnd;
        _action        = action;
        _selectedText  = selectedText;
        _cfg           = cfg;
        _currentPrompt = PromptService.Resolve(action.Prompt);   // path → file content (or inline)

        // Allow resize by dragging window edges
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            ResizeBorderThickness = new Thickness(6),
            CaptionHeight = 0,
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            UseAeroCaptionButtons = false
        });
        MinWidth = 320;
        MinHeight = 200;
        if (AppState.SessionResultWindowWidth.HasValue)
            Width = AppState.SessionResultWindowWidth.Value;
        SizeChanged += (_, _) => AppState.SessionResultWindowWidth = Width;

        TitleLabel.Text     = action.Name;
        var titleIcon = IconCacheService.GetIconSync(action.Icon);
        if (titleIcon is not null) { TitleIcon.Source = titleIcon; TitleIcon.Visibility = Visibility.Visible; }
        ResultText.FontSize = cfg.Settings.FontSize;
        Opacity             = cfg.Settings.ResultWindowOpacity;

        // Populate model picker with enabled user models + built-in models (Terminal and
        // Clipboard_Paste excluded — Terminal runs a shell command template, Paste doesn't
        // open this window at all (see HotkeyService.ShowResultFor); neither fits "switch
        // model and rerun this text").
        // Built-ins display in config.json's Models["default"].Models order (user-editable there).
        var items = cfg.AllEnabledModelRefs()
            .Where(r => r.Ref != "default/Terminal" && r.Ref != "default/Clipboard_Paste")
            .Select(r =>
            {
                var isBuiltIn = r.Ref.StartsWith("default/");
                // Built-in labels come back as "Built-in / {Alias}" — drop the prefix so the
                // picker shows the bare alias; the Accent-color trigger already marks it as
                // built-in without needing the text label to repeat that.
                var label = isBuiltIn ? r.Label["Built-in / ".Length..] : r.Label;
                return new ModelPickerItem(r.Ref, label, isBuiltIn);
            })
            .ToList();
        ModelPicker.ItemsSource       = items;
        ModelPicker.SelectedValuePath = "Id";

        // Set initial model selection
        var initial = cfg.ResolveModel(action.ModelId);
        _activeModel = initial;
        if (initial is not null)
            ModelPicker.SelectedValue = action.ModelId;

        AppState.ResultWindowOpened();
        // Keep LastProcessedText on close — the source text is still highlighted,
        // so clearing it here would let the next click re-pop the menu. It is
        // re-armed only when the user deselects (see GlobalHookService.OnMouseUp).
        Closed += (_, _) =>
        {
            if (!_pinned) AppState.ResultWindowClosed(); // a pinned window already left the count
            AppState.MenuSuppressUntil  = DateTime.UtcNow.AddMilliseconds(AppState.ResultWindowClosedCooldownMs);
            _streamCts?.Cancel();
        };
        Deactivated += (_, _) => CloseOnUnfocus();

        Loaded += async (_, _) => await RunAsync();
    }

    /// Settings.AutoCloseOnUnfocus: called on Deactivated, and by GlobalHookService on any
    /// click outside AuraTxt's own windows — the window often never gets activated in the
    /// first place (opened from the non-activating action menu / a hotkey while another
    /// app holds the foreground), so Deactivated alone can't be relied on.
    public void CloseOnUnfocus()
    {
        if (!_cfg.Settings.AutoCloseOnUnfocus) return;
        if (_closing || _editing || _pinned) return;
        // Clicking outside this borderless, transparent, topmost window makes Windows play
        // its default "ding" while resolving the click's activation change (closing via the
        // title-bar button does not, since the click lands inside the window). Hiding the
        // window out of the z-order immediately — before that resolution — avoids the sound;
        // the real Close() then runs on the next dispatcher cycle.
        Visibility = Visibility.Hidden;
        Dispatcher.BeginInvoke(new Action(SafeClose));
    }

    private void ModelPicker_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (ModelPicker.SelectedValue is string id)
        {
            _activeModel = _cfg.ResolveModel(id);
            _action.ModelId = id;
            // Read-modify-write on a fresh load: writing back our stale snapshot (_cfg)
            // would clobber any change auracfg saved while this window was open.
            try
            {
                var svc   = new ConfigService();
                var fresh = svc.Load();
                var a     = fresh.Actions.FirstOrDefault(x => x.Id == _action.Id);
                if (a is not null) { a.ModelId = id; svc.Save(fresh); }
            }
            catch (Exception ex) { LogService.Error($"Failed to persist model selection", ex); }
        }
    }

    private async Task RunAsync()
    {
        LogService.Info($"ACTION [{_action.Id}] model={_action.ModelId} text_len={_selectedText.Length}");

        _streamCts?.Cancel();
        _streamCts = new CancellationTokenSource();
        var ct = _streamCts.Token;
        _hasResult = false;
        ReplaceBtn.IsEnabled = false;

        var resolved = _activeModel ?? _cfg.ResolveModel(_action.ModelId);
        if (resolved is null)
        { ResultText.Text = FormatError(new InvalidOperationException($"Model not found: {_action.ModelId}")); return; }

        ResultText.Text = "Processing…";
        var firstChunk = true;
        var slash = _action.ModelId.IndexOf('/');
        var providerId = slash >= 0 ? _action.ModelId[..slash] : _action.ModelId;
        try
        {
            await foreach (var delta in new AiClient().StreamAsync(
                providerId, resolved.Value.provider, resolved.Value.model, _action, _selectedText, "",
                promptOverride: _currentPrompt, ct: ct))
            {
                if (firstChunk) { ResultText.Text = ""; firstChunk = false; }
                ResultText.AppendText(delta);
            }
                if (!ct.IsCancellationRequested)
                {
                    if (firstChunk || string.IsNullOrWhiteSpace(ResultText.Text))
                        ResultText.Text = Strings.Common_NoResult;
                    else { _hasResult = true; ReplaceBtn.IsEnabled = true; }
                }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error($"Stream failed for action [{_action.Id}]", ex);
            if (!ct.IsCancellationRequested)
                ResultText.Text = (string.IsNullOrEmpty(ResultText.Text) ? "" : ResultText.Text + "\n") + FormatError(ex);
        }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) { _closing = true; Close(); }
    private void SafeClose() { if (_closing || _editing || _pinned) return; _closing = true; Close(); }
    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        _pinned      = !_pinned;
        PinBtn.Opacity = _pinned ? 1.0 : 0.45;
        if (_pinned) AppState.ResultWindowClosed(); else AppState.ResultWindowOpened();
    }
    private async void RegenBtn_Click(object sender, RoutedEventArgs e) => await RunAsync();
    private async void CopyBtn_Click(object sender, RoutedEventArgs e)
    {
        if (await ClipboardService.TrySetTextAsync(ResultText.Text))
            await FlashCopyFeedback();
    }

    // Brief ✅ flash so the user gets visible confirmation instead of guessing
    // whether the click landed — previously the only sign of failure was nothing
    // happening, which is why this needed 2-3 clicks half the time.
    private async Task FlashCopyFeedback()
    {
        var original = CopyBtn.Content;
        CopyBtn.Content = "✅";
        await Task.Delay(700);
        CopyBtn.Content = original;
    }
    private async void ReplaceBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_hasResult) return;
        var text = ResultText.Text;
        var hwnd = _sourceHwnd;
        _closing = true;
        Close();
        await ClipboardService.ReplaceInSourceWindowAsync(hwnd, text);
    }

    private void EditBtn_Click(object sender, RoutedEventArgs e)
    {
        // Built-in models don't use custom prompts — show read-only notice instead.
        if (_activeModel?.model.TargetModel is "Google_Translate" or "Youdao_Dict" or "WordReference_Dict" or "Oxford_Dict")
        {
            _editing = true;
            try
            {
                var langCode = _cfg.Settings.TargetLanguage;
                var msg = $"Built-in models do not support custom prompts.\n\n" +
                          $"The current target language is {langCode}.\n" +
                          $"To change the target language, go to General Settings in auracfg.";
                var dlg = new PromptEditDialog(msg, readOnly: true) { Owner = this };
                dlg.ShowDialog();
            }
            finally { _editing = false; }
            return;
        }

        _editing = true;
        try
        {
            var dlg = new PromptEditDialog(_currentPrompt, _action.Prompt) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _currentPrompt = dlg.Result;
                if (dlg.Saved) _ = PromptEditDialog.FlashSavedAsync(TitleLabel);
                _ = RunAsync();
            }
        }
        finally { _editing = false; }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)         { SafeClose(); e.Handled = true; return; }
        // Bare-letter shortcuts only: let Ctrl+C etc. tunnel to the TextBox (copy selection),
        // and never hijack typing in an editable TextBox.
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox { IsReadOnly: false }) return;

        if (e.Key == Key.P)      { EditBtn_Click(sender, new RoutedEventArgs());    e.Handled = true; }
        else if (e.Key == Key.G) { RegenBtn_Click(sender, new RoutedEventArgs());   e.Handled = true; }
        else if (e.Key == Key.R) { ReplaceBtn_Click(sender, new RoutedEventArgs()); e.Handled = true; }
        else if (e.Key == Key.C) { CopyBtn_Click(sender, new RoutedEventArgs());    e.Handled = true; }
        else if (e.Key == Key.T) { PinBtn_Click(sender, new RoutedEventArgs());     e.Handled = true; }
    }

    private void TitleBar_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private static string FormatError(Exception ex)
    {
        var msg = $"[Error] {ex.Message}";
        if (ex.InnerException is not null)
            msg += $"\n→ {ex.InnerException.Message}";
        return msg;
    }

    private record ModelPickerItem(string Id, string Label, bool IsBuiltIn);
}
