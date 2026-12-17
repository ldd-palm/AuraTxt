using System.Windows;
using System.Windows.Input;
using AuraTxt.Core.Models;
using AuraTxt.Core.Services;
using AuraTxt.Resources;
using AuraTxt.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace AuraTxt.Windows;

public partial class InteractiveWindow : Window
{
    private readonly ActionItem _action;
    private readonly string     _selectedText;
    private readonly ConfigRoot _cfg;
    private string              _currentPrompt;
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

    public InteractiveWindow(ActionItem action, string selectedText, ConfigRoot cfg, IntPtr sourceHwnd)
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
        if (AppState.SessionInteractiveWindowWidth.HasValue)
            Width = AppState.SessionInteractiveWindowWidth.Value;
        SizeChanged += (_, _) => AppState.SessionInteractiveWindowWidth = Width;

        TitleLabel.Text     = action.Name;
        var titleIcon = IconCacheService.GetIconSync(action.Icon);
        if (titleIcon is not null) { TitleIcon.Source = titleIcon; TitleIcon.Visibility = Visibility.Visible; }
        ResultText.FontSize = cfg.Settings.FontSize;
        UserInput.FontSize  = cfg.Settings.FontSize;
        Opacity             = cfg.Settings.ResultWindowOpacity;

        var items = cfg.AllEnabledModelRefs()
            .Where(r => !r.Ref.StartsWith("default/"))
            .Select(r => new ModelPickerItem(r.Ref, r.Label))
            .ToList();
        ModelPicker.ItemsSource       = items;
        ModelPicker.SelectedValuePath = "Id";

        var initial = cfg.ResolveModel(action.ModelId);
        if (initial is not null && !action.ModelId.StartsWith("default/"))
        {
            ModelPicker.SelectedValue = action.ModelId;
            _activeModel = initial;
        }

        AppState.ResultWindowOpened();
        // Keep LastProcessedText on close (re-armed only on deselect — see GlobalHookService).
        Closed += (_, _) =>
        {
            if (!_pinned) AppState.ResultWindowClosed(); // a pinned window already left the count
            AppState.MenuSuppressUntil  = DateTime.UtcNow.AddMilliseconds(AppState.ResultWindowClosedCooldownMs);
            _streamCts?.Cancel();
        };
        Deactivated += (_, _) => CloseOnUnfocus();
    }

    /// Settings.AutoCloseOnUnfocus — see ResultWindow.CloseOnUnfocus.
    public void CloseOnUnfocus()
    {
        if (!_cfg.Settings.AutoCloseOnUnfocus) return;
        if (_closing || _editing || _pinned) return;
        // See ResultWindow.CloseOnUnfocus: hide out of the z-order immediately so Windows
        // doesn't "ding" when resolving the outside click, then close next cycle.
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

    private async void RegenBtn_Click(object sender, RoutedEventArgs e) => await GenerateAsync();

    private async Task GenerateAsync()
    {
        if (_activeModel is null)
        {
            ResultText.Text = "[Error] Please select a model first.";
            return;
        }

        _streamCts?.Cancel();
        _streamCts = new CancellationTokenSource();
        var ct = _streamCts.Token;
        _hasResult = false;
        ReplaceBtn.IsEnabled = false;

        LogService.Info($"ACTION [{_action.Id}] model={_action.ModelId} text_len={_selectedText.Length} user_input_len={UserInput.Text.Length}");

        ResultText.Text = "Processing…";
        var firstChunk = true;
        var slash = _action.ModelId.IndexOf('/');
        var providerId = slash >= 0 ? _action.ModelId[..slash] : _action.ModelId;
        try
        {
            await foreach (var delta in new AiClient().StreamAsync(
                providerId, _activeModel.Value.provider, _activeModel.Value.model,
                _action, _selectedText, UserInput.Text, promptOverride: _currentPrompt, ct: ct))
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
            LogService.Error($"GenerateAsync failed for action [{_action.Id}]", ex);
            if (!ct.IsCancellationRequested)
                ResultText.Text = FormatError(ex);
        }
    }

    private async void CopyBtn_Click(object sender, RoutedEventArgs e)
    {
        if (await ClipboardService.TrySetTextAsync(ResultText.Text))
            await FlashCopyFeedback();
    }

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
        _editing = true;
        try
        {
            var dlg = new PromptEditDialog(_currentPrompt, _action.Prompt) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                _currentPrompt = dlg.Result;
                if (dlg.Saved) _ = PromptEditDialog.FlashSavedAsync(TitleLabel);
            }
        }
        finally { _editing = false; }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) { _closing = true; Close(); }
    private void SafeClose() { if (_closing || _editing || _pinned) return; _closing = true; Close(); }
    private void PinBtn_Click(object sender, RoutedEventArgs e)
    {
        _pinned        = !_pinned;
        PinBtn.Opacity = _pinned ? 1.0 : 0.45;
        if (_pinned) AppState.ResultWindowClosed(); else AppState.ResultWindowOpened();
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)             { SafeClose(); e.Handled = true; return; }
        // Bare-letter shortcuts only: let Ctrl+C etc. tunnel to the TextBox (copy selection),
        // and never hijack typing in an editable TextBox (UserInput).
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox { IsReadOnly: false }) return;

        if (e.Key == Key.P)      { EditBtn_Click(sender, new RoutedEventArgs());    e.Handled = true; }
        else if (e.Key == Key.G) { RegenBtn_Click(sender, new RoutedEventArgs());   e.Handled = true; }
        else if (e.Key == Key.R) { ReplaceBtn_Click(sender, new RoutedEventArgs()); e.Handled = true; }
        else if (e.Key == Key.C) { CopyBtn_Click(sender, new RoutedEventArgs());    e.Handled = true; }
        else if (e.Key == Key.T) { PinBtn_Click(sender, new RoutedEventArgs());     e.Handled = true; }
    }

    private static string FormatError(Exception ex)
    {
        var msg = $"[Error] {ex.Message}";
        if (ex.InnerException is not null)
            msg += $"\n→ {ex.InnerException.Message}";
        return msg;
    }

    private void UserInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Return && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            e.Handled = true;
            _ = GenerateAsync();
        }
    }

    private record ModelPickerItem(string Id, string Label);
}
