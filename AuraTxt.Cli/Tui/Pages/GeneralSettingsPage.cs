using AuraTxt.Cli.Tui.Flows;
using AuraTxt.Core.Models;
using AuraTxt.Core.Services;

namespace AuraTxt.Cli.Tui.Pages;

public class GeneralSettingsPage : PageBase
{
    public override string Title => "General Settings";

    public override Task<PageResult> RunAsync(TuiApp app, CancellationToken ct)
    {
        while (true)
        {
            var s     = app.Cfg.Settings;
            var items = BuildItems(s);
            var (cursor, sel) = BuildCursorState(items);
            app.Renderer.DrawFrame(app.GetBreadcrumb(), items, cursor, FooterWith());

            var key = app.Renderer.ReadMenuKey();
            switch (key)
            {
                case MenuKey.Arrow a:
                    if (a.Up) MoveUp(sel.Count); else MoveDown(sel.Count);
                    break;

                case MenuKey.Confirm:
                    var done = HandleKey(items[cursor].Key, s, app);
                    if (done) return Task.FromResult(PageResult.Back());
                    break;

                case MenuKey.Number n:
                    JumpTo(sel, items, n.N.ToString());
                    HandleKey(n.N.ToString(), s, app);
                    break;

                case MenuKey.Letter l:
                    JumpTo(sel, items, l.C.ToString());
                    HandleKey(l.C.ToString(), s, app);
                    break;

                case MenuKey.Escape:
                    return Task.FromResult(PageResult.Back());
                case MenuKey.Quit:
                    return Task.FromResult(PageResult.Exit());
            }
        }
    }

    private static IReadOnlyList<MenuItem> BuildItems(AppSettings s) =>
    [
        new MenuItem("1", "Font Size",       $"{s.FontSize}"),
        new MenuItem("2", "Window Opacity",  $"{s.ResultWindowOpacity:F2}"),
        new MenuItem("3", "Trigger Delay",   $"{s.MenuTriggerDelayMs} ms"),
        new MenuItem("4", "System Prompt",   TuiRenderer.PromptLabel(s.SystemPrompt)),
        new MenuItem("5", "Target Language", TuiApp.LangLabel(s.TargetLanguage)),
        new MenuItem("6", "Theme",           s.Theme),
        new MenuItem("7", "Speech Voice",    s.SpeechVoice),
        new MenuItem("8", "Prompt Editor",   string.IsNullOrEmpty(s.PromptEditor) ? "notepad.exe (default)" : s.PromptEditor),
        new MenuItem("9", "Config Editor",   string.IsNullOrEmpty(s.ConfigEditor) ? "auracfg (default)"    : s.ConfigEditor),
        new MenuItem("T", "Terminal Output", s.TerminalUseConsoleWindow ? "Console window" : "Result window (default)"),
        new MenuItem("U", "UI Language (AuraTxt)", UiLanguageLabel(s.UiLanguage)),
        new MenuItem("B", "Start on Boot",   s.StartOnBoot ? "Enabled" : "Disabled"),
        new MenuItem("I", "Ignored Processes", string.IsNullOrEmpty(s.IgnoredProcesses) ? "(none)" : s.IgnoredProcesses),
        new MenuItem("F", "Pause on Fullscreen App", s.PauseOnFullscreenApp ? "Enabled" : "Disabled"),
        new MenuItem("P", "Paste Clipboard History",  s.PasteUseClipboardHistory ? "Enabled (Win+V panel)" : "Disabled (direct paste)"),
        new MenuItem("D", "Force Popup Key", string.IsNullOrEmpty(s.ForcePopupDoubleTapKey) ? "None" : s.ForcePopupDoubleTapKey),
        new MenuItem("A", "Auto-close on Unfocus", s.AutoCloseOnUnfocus ? "Enabled" : "Disabled"),
        new MenuItem("C", "Clipboard History", s.ClipboardHistoryEnabled ? "Enabled" : "Disabled"),
        new MenuItem("H", "Clipboard History Key", string.IsNullOrEmpty(s.ClipboardHistoryHotkey) ? "None (off)" : s.ClipboardHistoryHotkey),
        new MenuItem("N", "Clipboard History Size", $"{s.ClipboardHistorySize}"),
        new MenuItem("E", "Plain-text Paste Key", s.ClipboardHistoryPlainTextKey),
    ];

    private bool HandleKey(string key, AppSettings s, TuiApp app)
    {
        switch (key)
        {
            case "1":
                var fs = app.Renderer.Ask("Font size", s.FontSize.ToString());
                if (int.TryParse(fs, out var fv) && AppSettings.IsValidFontSize(fv)) { s.FontSize = fv; app.MarkDirty(); app.Renderer.SetNotice($"Font size → {fv}"); }
                break;
            case "2":
                var op = app.Renderer.Ask("Opacity (0.1–1.0)", s.ResultWindowOpacity.ToString("F2"));
                if (double.TryParse(op, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var ov))
                { s.ResultWindowOpacity = Math.Clamp(ov, 0.1, 1.0); app.MarkDirty(); app.Renderer.SetNotice($"Opacity → {s.ResultWindowOpacity:F2}"); }
                break;
            case "3":
                var dm = app.Renderer.Ask("Trigger delay ms", s.MenuTriggerDelayMs.ToString());
                if (int.TryParse(dm, out var dv) && dv >= 0) { s.MenuTriggerDelayMs = dv; app.MarkDirty(); app.Renderer.SetNotice($"Delay → {dv} ms"); }
                break;
            case "4":
                SystemPromptFlow.Run(s, app);
                break;
            case "5":
                SelectLanguage(s, app);
                break;
            case "6":
                SelectTheme(s, app);
                break;
            case "7":
                SelectVoice(s, app);
                break;
            case "8":
                var pe = app.Renderer.Ask("Prompt editor (blank = notepad.exe)", s.PromptEditor);
                s.PromptEditor = pe; app.MarkDirty();
                app.Renderer.SetNotice($"Prompt editor → {(string.IsNullOrEmpty(pe) ? "notepad.exe" : pe)}");
                break;
            case "9":
                var ce = app.Renderer.Ask("Config editor (blank = auracfg)", s.ConfigEditor);
                s.ConfigEditor = ce; app.MarkDirty();
                app.Renderer.SetNotice($"Config editor → {(string.IsNullOrEmpty(ce) ? "auracfg" : ce)}");
                break;
            case "T":
                s.TerminalUseConsoleWindow = !s.TerminalUseConsoleWindow; app.MarkDirty();
                app.Renderer.SetNotice($"Terminal Output → {(s.TerminalUseConsoleWindow ? "Console window" : "Result window")}");
                break;
            case "U":
                SelectUiLanguage(s, app);
                break;
            case "B":
                s.StartOnBoot = !s.StartOnBoot; app.MarkDirty();
                app.Renderer.SetNotice($"Start on Boot → {(s.StartOnBoot ? "Enabled" : "Disabled")} (use Reload Settings in AuraTxt's tray menu to apply)");
                break;
            case "I":
                var ip = app.Renderer.Ask("Ignored processes, semicolon-separated (e.g. csgo;VALORANT-Win64-Shipping)", s.IgnoredProcesses);
                s.IgnoredProcesses = ip; app.MarkDirty();
                app.Renderer.SetNotice($"Ignored Processes → {(string.IsNullOrEmpty(ip) ? "(none)" : ip)}");
                break;
            case "F":
                s.PauseOnFullscreenApp = !s.PauseOnFullscreenApp; app.MarkDirty();
                app.Renderer.SetNotice($"Pause on Fullscreen App → {(s.PauseOnFullscreenApp ? "Enabled" : "Disabled")}");
                break;
            case "P":
                s.PasteUseClipboardHistory = !s.PasteUseClipboardHistory; app.MarkDirty();
                app.Renderer.SetNotice($"Paste Clipboard History → {(s.PasteUseClipboardHistory ? "Enabled (Win+V panel)" : "Disabled (direct paste)")}");
                break;
            case "D":
                // Same capture UX as an action's own hotkey (see ActionDetailPage.EditHotkey)
                // — requireModifier:false and CtrlAltShiftOnly because this is a double-tap
                // gesture detected off the raw keyboard hook, not a RegisterHotKey
                // registration: it can be a bare key like "F1", but can't track "Win" held
                // (see GlobalHookService.LoadForcePopupCombo).
                var fk = HotkeyCapture.Capture(app.Cfg.Actions, requireModifier: false, allowedModifiers: HotkeyValidator.CtrlAltShiftOnly,
                    others: HotkeyValidator.SettingsHotkeys(s, except: HotkeyValidator.ForcePopupName));
                if (fk is null) break; // Esc — leave unchanged
                s.ForcePopupDoubleTapKey = fk;
                app.MarkDirty();
                app.Renderer.SetNotice($"Force Popup Key → {(string.IsNullOrEmpty(fk) ? "None" : fk)} (use Reload Settings in AuraTxt's tray menu to apply)");
                break;
            case "A":
                s.AutoCloseOnUnfocus = !s.AutoCloseOnUnfocus; app.MarkDirty();
                app.Renderer.SetNotice($"Auto-close on Unfocus → {(s.AutoCloseOnUnfocus ? "Enabled" : "Disabled")}");
                break;
            case "C":
                s.ClipboardHistoryEnabled = !s.ClipboardHistoryEnabled; app.MarkDirty();
                app.Renderer.SetNotice($"Clipboard History → {(s.ClipboardHistoryEnabled ? "Enabled" : "Disabled")} (use Reload Settings in AuraTxt's tray menu to apply)");
                break;
            case "H":
                // Registered via RegisterHotKey like action hotkeys, so same rules (modifier
                // required) and must not collide with one of them.
                var hk = HotkeyCapture.Capture(app.Cfg.Actions,
                    others: HotkeyValidator.SettingsHotkeys(s, except: HotkeyValidator.ClipboardHistoryName));
                if (hk is null) break; // Esc — leave unchanged
                s.ClipboardHistoryHotkey = hk;
                app.MarkDirty();
                app.Renderer.SetNotice($"Clipboard History Key → {(string.IsNullOrEmpty(hk) ? "None (off)" : hk)} (use Reload Settings in AuraTxt's tray menu to apply)");
                break;
            case "N":
                var hs = app.Renderer.Ask($"Clipboard history size (1–{AppSettings.ClipboardHistoryMaxSize})", s.ClipboardHistorySize.ToString());
                if (int.TryParse(hs, out var hv) && hv > 0)
                {
                    s.ClipboardHistorySize = Math.Min(hv, AppSettings.ClipboardHistoryMaxSize); app.MarkDirty();
                    app.Renderer.SetNotice($"Clipboard History Size → {s.ClipboardHistorySize} (use Reload Settings in AuraTxt's tray menu to apply)");
                }
                break;
            case "E":
                // Cycle through the fixed set — it's a key inside the history window, so it
                // must stay an Enter variant that can't collide with digits/arrows/Esc.
                var keys = AppSettings.ClipboardPlainTextKeys;
                var idx  = Array.IndexOf(keys, s.ClipboardHistoryPlainTextKey);
                s.ClipboardHistoryPlainTextKey = keys[(idx + 1) % keys.Length]; app.MarkDirty();
                app.Renderer.SetNotice($"Plain-text Paste Key → {s.ClipboardHistoryPlainTextKey}");
                break;
        }
        return false;
    }

    private static void SelectLanguage(AppSettings s, TuiApp app)
    {
        var langs  = TuiApp.TranslateLanguages;
        var labels = langs.Select(l => $"{l.Name} ({l.Code})").Append("Custom code...").ToList();
        var choice = app.Renderer.SelectFromList("Target Language", labels, TuiApp.LangLabel(s.TargetLanguage));

        string code;
        if (choice.StartsWith("Custom"))
            code = app.Renderer.Ask("Language code (e.g. th, vi)");
        else
            code = langs.First(l => $"{l.Name} ({l.Code})" == choice).Code;

        if (!string.IsNullOrWhiteSpace(code))
        { s.TargetLanguage = code; app.MarkDirty(); app.Renderer.SetNotice($"Language → {TuiApp.LangLabel(code)}"); }
    }

    private static void SelectUiLanguage(AppSettings s, TuiApp app)
    {
        var labels = LocalizationService.SupportedLanguages.Select(l => l.Name).ToList();
        var choice = app.Renderer.SelectFromList("UI Language (AuraTxt windows and tray; auracfg stays in English)", labels, UiLanguageLabel(s.UiLanguage));
        var code   = LocalizationService.SupportedLanguages.First(l => l.Name == choice).Code;
        s.UiLanguage = code; app.MarkDirty();
        app.Renderer.SetNotice($"UI Language → {choice} (use Reload Settings in AuraTxt's tray menu to apply)");
    }

    private static string UiLanguageLabel(string code) =>
        LocalizationService.SupportedLanguages.FirstOrDefault(l => l.Code == code).Name ?? code;

    private static void SelectTheme(AppSettings s, TuiApp app)
    {
        ThemeService.EnsureScaffold();
        var themes = ThemeService.ListThemes();
        if (themes.Count == 0) { app.Renderer.SetNotice("No themes found.", NoticeKind.Warning); return; }
        var labels = themes.Select(t => $"{t.Name} — {t.Description}").ToList();
        var choice = app.Renderer.SelectFromList("Theme", labels, $"{themes.FirstOrDefault(t => t.Id == s.Theme)?.Name} — {themes.FirstOrDefault(t => t.Id == s.Theme)?.Description}");
        var theme  = themes.FirstOrDefault(t => $"{t.Name} — {t.Description}" == choice);
        if (theme != null) { s.Theme = theme.Id; app.MarkDirty(); app.Renderer.SetNotice($"Theme → {theme.Name}"); }
    }

    private static void SelectVoice(AppSettings s, TuiApp app)
    {
        var voices = SpeechService.GetInstalledVoices();
        if (voices.Count == 0) { app.Renderer.SetNotice("No TTS voices found.", NoticeKind.Warning); return; }
        var choice = app.Renderer.SelectFromList("Speech Voice", voices, s.SpeechVoice);
        s.SpeechVoice = choice; app.MarkDirty();
        app.Renderer.SetNotice($"Voice → {choice}");
    }
}
