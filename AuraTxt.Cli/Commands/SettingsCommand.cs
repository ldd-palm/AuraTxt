using AuraTxt.Core.Models;
using AuraTxt.Core.Services;

namespace AuraTxt.Cli.Commands;

public class SettingsCommand(ConfigService config)
{
    public Task<int> ExecuteAsync(string[] args) => Task.FromResult(
        args.Length == 0 || args[0] == "--show" ? Show() :
        args[0] == "--set" ? Set(ArgParser.Parse(args[1..], SetOptions)) : PrintHelp());

    private static readonly string[] SetOptions =
    [
        "font-size", "opacity", "delay-ms", "target-lang", "theme", "voice", "prompt-editor",
        "config-editor", "terminal-console", "force-popup-key", "auto-close", "clipboard-history",
        "clipboard-hotkey", "clipboard-size", "clipboard-plain-key",
    ];

    private int Show()
    {
        var s = config.Load().Settings;
        Console.WriteLine($"font-size:      {s.FontSize}");
        Console.WriteLine($"opacity:        {s.ResultWindowOpacity}");
        Console.WriteLine($"delay-ms:       {s.MenuTriggerDelayMs}");
        Console.WriteLine($"target-lang:    {s.TargetLanguage}");
        Console.WriteLine($"theme:          {s.Theme}");
        Console.WriteLine($"voice:          {s.SpeechVoice}");
        Console.WriteLine($"prompt-editor:  {(string.IsNullOrEmpty(s.PromptEditor) ? "(notepad.exe)" : s.PromptEditor)}");
        Console.WriteLine($"config-editor:  {(string.IsNullOrEmpty(s.ConfigEditor) ? "(auracfg)" : s.ConfigEditor)}");
        Console.WriteLine($"terminal-console: {(s.TerminalUseConsoleWindow ? "on" : "off")}");
        Console.WriteLine($"force-popup-key: {(string.IsNullOrEmpty(s.ForcePopupDoubleTapKey) ? "none" : s.ForcePopupDoubleTapKey)}");
        Console.WriteLine($"auto-close:     {(s.AutoCloseOnUnfocus ? "on" : "off")}");
        Console.WriteLine($"clipboard-history: {(s.ClipboardHistoryEnabled ? "on" : "off")}");
        Console.WriteLine($"clipboard-hotkey:{(string.IsNullOrEmpty(s.ClipboardHistoryHotkey) ? "none" : s.ClipboardHistoryHotkey)}");
        Console.WriteLine($"clipboard-size: {s.ClipboardHistorySize}");
        Console.WriteLine($"clipboard-plain-key: {s.ClipboardHistoryPlainTextKey}");
        return 0;
    }

    private int Set(Dictionary<string, string> opts)
    {
        var cfg = config.Load();
        var s   = cfg.Settings;
        // Every option is validated before anything is saved (Save runs only at the end), so
        // a bad value exits 1 with nothing written — never a silent "Settings saved".
        int Bad(string option, string value, string expected)
        {
            Console.WriteLine($"✗ Invalid --{option}: \"{value}\" ({expected})");
            return 1;
        }
        if (opts.TryGetValue("font-size", out var fs))
        {
            if (!int.TryParse(fs, out var fsi) || !AppSettings.IsValidFontSize(fsi))
                return Bad("font-size", fs, "a whole number greater than 0");
            s.FontSize = fsi;
        }
        if (opts.TryGetValue("opacity", out var op))
        {
            if (!double.TryParse(op, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var opd)
                || !double.IsFinite(opd))
                return Bad("opacity", op, "a number from 0.1 to 1.0");
            s.ResultWindowOpacity = Math.Clamp(opd, 0.1, 1.0);
        }
        if (opts.TryGetValue("delay-ms", out var dm))
        {
            if (!int.TryParse(dm, out var dmi)) return Bad("delay-ms", dm, "a whole number of milliseconds");
            s.MenuTriggerDelayMs = Math.Max(0, dmi);
        }
        if (opts.TryGetValue("target-lang", out var tl) && !string.IsNullOrWhiteSpace(tl))
            s.TargetLanguage = tl.Trim();
        if (opts.TryGetValue("theme", out var th) && !string.IsNullOrWhiteSpace(th))
            s.Theme = th.Trim();
        if (opts.TryGetValue("voice", out var vc) && !string.IsNullOrWhiteSpace(vc))
            s.SpeechVoice = vc.Trim();
        if (opts.TryGetValue("prompt-editor", out var pe))
            s.PromptEditor = pe.Trim();
        if (opts.TryGetValue("config-editor", out var ce))
            s.ConfigEditor = ce.Trim();
        if (opts.TryGetValue("terminal-console", out var tc))
        {
            if (!AppSettings.TryParseSwitch(tc, out var tcb)) return Bad("terminal-console", tc, "on/off or true/false");
            s.TerminalUseConsoleWindow = tcb;
        }
        if (opts.TryGetValue("auto-close", out var ac))
        {
            if (!AppSettings.TryParseSwitch(ac, out var acb)) return Bad("auto-close", ac, "on/off or true/false");
            s.AutoCloseOnUnfocus = acb;
        }
        if (opts.TryGetValue("clipboard-history", out var chv))
        {
            if (!AppSettings.TryParseSwitch(chv, out var chb)) return Bad("clipboard-history", chv, "on/off or true/false");
            s.ClipboardHistoryEnabled = chb;
        }
        if (opts.TryGetValue("clipboard-size", out var cs))
        {
            if (!int.TryParse(cs, out var csi)) return Bad("clipboard-size", cs, $"a whole number from 1 to {AppSettings.ClipboardHistoryMaxSize}");
            s.ClipboardHistorySize = Math.Clamp(csi, 1, AppSettings.ClipboardHistoryMaxSize);
        }
        if (opts.TryGetValue("clipboard-plain-key", out var cp))
        {
            var match = AppSettings.ClipboardPlainTextKeys.FirstOrDefault(k => k.Equals(cp.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                Console.WriteLine($"✗ Invalid --clipboard-plain-key: \"{cp}\" (one of {string.Join(", ", AppSettings.ClipboardPlainTextKeys)})");
                return 1;
            }
            s.ClipboardHistoryPlainTextKey = match;
        }
        if (opts.TryGetValue("clipboard-hotkey", out var ch))
        {
            if (string.IsNullOrWhiteSpace(ch) || ch.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                s.ClipboardHistoryHotkey = "";
            }
            else
            {
                // RegisterHotKey-backed like action hotkeys → same validator and defaults.
                var (res, conflict) = new HotkeyValidator().Validate(ch, cfg.Actions,
                    others: HotkeyValidator.SettingsHotkeys(s, except: HotkeyValidator.ClipboardHistoryName));
                if (res != HotkeyValidationResult.Valid)
                {
                    Console.WriteLine(res == HotkeyValidationResult.Conflict
                        ? $"✗ \"{ch}\" is already used by \"{conflict}\""
                        : $"✗ Invalid --clipboard-hotkey: \"{ch}\" (e.g. Ctrl+`, Alt+V, or \"none\")");
                    return 1;
                }
                s.ClipboardHistoryHotkey = HotkeyValidator.Canonical(ch);
            }
        }
        if (opts.TryGetValue("force-popup-key", out var fp))
        {
            if (string.IsNullOrWhiteSpace(fp) || fp.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                s.ForcePopupDoubleTapKey = "";
            }
            else
            {
                // Same validator as action hotkeys (AuraTxt.Cli.Commands.ActionCommand),
                // just requireModifier:false + CtrlAltShiftOnly — see
                // GlobalHookService.LoadForcePopupCombo for why "Win" isn't allowed here.
                var (res, conflict) = new HotkeyValidator().Validate(fp, cfg.Actions,
                    requireModifier: false, allowedModifiers: HotkeyValidator.CtrlAltShiftOnly,
                    others: HotkeyValidator.SettingsHotkeys(s, except: HotkeyValidator.ForcePopupName));
                if (res == HotkeyValidationResult.InvalidFormat)
                {
                    Console.WriteLine($"✗ Invalid --force-popup-key format: \"{fp}\" (e.g. F1, Ctrl+F1, or \"none\")");
                    return 1;
                }
                if (res == HotkeyValidationResult.SystemReserved)
                {
                    Console.WriteLine($"✗ System reserved key: {fp}");
                    return 1;
                }
                if (res == HotkeyValidationResult.Conflict)
                {
                    Console.WriteLine($"✗ \"{fp}\" is already used by \"{conflict}\"");
                    return 1;
                }
                s.ForcePopupDoubleTapKey = HotkeyValidator.Canonical(fp);
            }
        }
        config.SaveWithBackup(cfg);
        Console.WriteLine("✓ Settings saved");
        return 0;
    }

    private static int PrintHelp()
    {
        Console.WriteLine("auracfg settings --show");
        Console.WriteLine("auracfg settings --set [--font-size <n>] [--opacity <0-1>] [--delay-ms <n>] [--target-lang <code>] [--theme <id>] [--voice <name>] [--prompt-editor <exe>] [--config-editor <exe>] [--terminal-console on|off] [--force-popup-key <combo>|none] [--auto-close on|off] [--clipboard-history on|off] [--clipboard-hotkey <combo>|none] [--clipboard-size <1-100>] [--clipboard-plain-key Shift+Enter|Ctrl+Enter|Alt+Enter]");
        return 1;
    }
}
