using AuraTxt.Core.Adapters;
using AuraTxt.Core.Models;
using AuraTxt.Core.Services;

namespace AuraTxt.Cli.Commands;

public class DoctorCommand(ConfigService config)
{
    private int _errors, _warnings;

    /// `auracfg doctor`: load config.json, then check it.
    public int Execute()
    {
        _errors = _warnings = 0;
        Console.WriteLine("Running config diagnostics...");

        ConfigRoot cfg;
        try
        {
            cfg = config.Load();
            Ok("JSON syntax valid");
        }
        catch (Exception ex)
        {
            Error($"JSON parse error: {ex.Message}");
            PrintSummary();
            return 2;
        }
        return CheckLoaded(cfg, config.LoadFixes);
    }

    /// Checks an already-loaded config (the TUI passes its in-memory one, no temp file).
    /// `loadFixes`: invalid values Load already replaced (ConfigService.LoadFixes) — the
    /// ConfigRoot no longer shows them, so they're reported from here.
    public int Check(ConfigRoot cfg, IReadOnlyList<string> loadFixes)
    {
        _errors = _warnings = 0;
        Console.WriteLine("Running config diagnostics...");
        return CheckLoaded(cfg, loadFixes);
    }

    private int CheckLoaded(ConfigRoot cfg, IReadOnlyList<string> loadFixes)
    {

        var dupIds = cfg.Actions
            .GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        foreach (var id in dupIds)
            Error($"Duplicate Action ID: \"{id}\"");
        if (!dupIds.Any())
            Ok("No duplicate Action IDs");

        int badRefs = 0;
        foreach (var action in cfg.Actions)
        {
            if (action.IsSystem) continue;   // system actions (copy/speech) have no ModelId
            if (!action.ModelId.Contains('/'))
            {
                Error($"Action \"{action.Id}\": ModelId \"{action.ModelId}\" missing '/' — expected format providerId/TargetModel");
                badRefs++;
                continue;
            }
            if (cfg.ResolveModel(action.ModelId) is null)
            {
                Error($"Action \"{action.Id}\": ModelId \"{action.ModelId}\" — provider or model not found");
                badRefs++;
            }
        }
        if (badRefs == 0 && cfg.Actions.Any())
            Ok("All Action ModelIds resolve correctly");

        foreach (var (id, p) in cfg.Models.Where(kv => kv.Key != "default"))
        {
            if (p.Models.Count == 0)
                Warn($"Provider \"{id}\": has no models configured");
            foreach (var dup in p.DuplicateModels())
                Error($"Provider \"{id}\": model \"{dup}\" is listed more than once (only the first is used; remove the extra entry)");
        }

        var hv   = new HotkeyValidator();
        var seen = new List<ActionItem>();
        foreach (var a in cfg.Actions.Where(a => !string.IsNullOrEmpty(a.Hotkey)))
        {
            var (res, conflictName) = hv.Validate(a.Hotkey, seen, others: HotkeyValidator.SettingsHotkeys(cfg.Settings));
            if (res == HotkeyValidationResult.InvalidFormat)
                Error($"Action \"{a.Id}\": invalid hotkey format \"{a.Hotkey}\"");
            else if (res == HotkeyValidationResult.Conflict)
                Warn($"Action \"{a.Id}\" and \"{conflictName}\" share hotkey {a.Hotkey}");
            seen.Add(a);
        }

        // Prompt file references must point to existing files.
        // Terminal actions (ModelId == default/Terminal) store a cmd.exe command
        // template in Prompt, not a file ref — see SPEC.md §3/§9.3.
        int badPrompts = 0;
        foreach (var a in cfg.Actions)
        {
            if (a.ModelId.Equals("default/Terminal", StringComparison.OrdinalIgnoreCase)) continue;
            if (PromptService.IsFileRef(a.Prompt) && !File.Exists(PromptService.ResolveFullPath(a.Prompt)))
            {
                Error($"Action \"{a.Id}\": prompt file not found — {a.Prompt}");
                badPrompts++;
            }
        }
        if (PromptService.IsFileRef(cfg.Settings.SystemPrompt) && !File.Exists(PromptService.ResolveFullPath(cfg.Settings.SystemPrompt)))
        {
            Error($"System prompt file not found — {cfg.Settings.SystemPrompt}");
            badPrompts++;
        }
        if (badPrompts == 0)
            Ok("All prompt files exist");

        // 1. ThinkingMode legality — Load has already replaced invalid values, so the
        //    stored ones come from loadFixes; the loop catches any set in memory since.
        int badThinking = 0;
        foreach (var fix in loadFixes) { Error(fix); badThinking++; }
        foreach (var action in cfg.Actions)
        {
            if (action.ThinkingMode is not ("disable" or "enable_high"))
            { Error($"Action \"{action.Id}\": invalid ThinkingMode \"{action.ThinkingMode}\""); badThinking++; }
        }
        if (badThinking == 0)
            Ok("All Action ThinkingMode values are valid");

        // 2. Profile resolution success
        int badProfiles = 0;
        foreach (var (pid, provider) in cfg.Models.Where(kv => kv.Key != "default"))
        {
            // Same rule the app uses to pick an adapter — an unknown type fails every request.
            try { AdapterRegistry.Normalise(provider.AdapterType); }
            catch (ArgumentException ex) { Error($"Provider \"{pid}\": {ex.Message}"); badProfiles++; continue; }

            foreach (var model in provider.Models)
            {
                try { ProfileService.Resolve(model, provider.AdapterType); }
                catch (ProfileNotFoundException ex) { Error(ex.Message); badProfiles++; }
                catch (ProfileAdapterMismatchException ex) { Error(ex.Message); badProfiles++; }
            }
        }
        if (badProfiles == 0 && cfg.Models.Any(kv => kv.Key != "default"))
            Ok("All models resolve to a compatible profile");

        // 3. enable_high with null-thinking profile
        foreach (var action in cfg.Actions.Where(a => a.ThinkingMode == "enable_high" && !string.IsNullOrEmpty(a.ModelId)))
        {
            var resolved = cfg.ResolveModel(action.ModelId);
            if (resolved is null) continue;
            var (provider, model) = resolved.Value;
            try
            {
                var profile = ProfileService.Resolve(model, provider.AdapterType);
                if (profile.Thinking is null)
                    Warn($"Action \"{action.Id}\" has ThinkingMode=enable_high but profile \"{profile.Id}\" has thinking=null (will have no effect)");
            }
            catch { }
        }

        // 4. StripPatterns format — the loader already dropped invalid ones (they'd hang
        //    TagStripFilter), so report what it dropped.
        foreach (var issue in ProfileService.LoadIssues)
            Error(issue);

        // 5. Capabilities vs action type
        foreach (var action in cfg.Actions.Where(a => !a.IsSystem && !string.IsNullOrEmpty(a.ModelId)))
        {
            var resolved = cfg.ResolveModel(action.ModelId);
            if (resolved is null) continue;
            var (provider, model) = resolved.Value;
            try
            {
                var profile = ProfileService.Resolve(model, provider.AdapterType);
                if (action.IsInteractive && !profile.Capabilities.MultiTurn)
                    Warn($"Action \"{action.Id}\" is interactive but profile \"{profile.Id}\" declares multi_turn=false");
                if (!action.IsInteractive && !profile.Capabilities.Streaming)
                    Warn($"Action \"{action.Id}\" uses streaming but profile \"{profile.Id}\" declares streaming=false");
            }
            catch { }
        }

        PrintSummary();
        return _errors > 0 ? 2 : _warnings > 0 ? 1 : 0;
    }

    private void PrintSummary()
    {
        Console.WriteLine();
        if (_errors == 0 && _warnings == 0)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("✓ 0 errors, 0 warnings — config is healthy");
        }
        else
        {
            Console.WriteLine($"{_errors} error(s), {_warnings} warning(s) found. Edit config.json manually to fix.");
        }
        Console.ResetColor();
    }

    private void Ok(string msg)
    {
        Console.ForegroundColor = ConsoleColor.Green;
        Console.Write("  [OK]    ");
        Console.ResetColor();
        Console.WriteLine(msg);
    }

    private void Warn(string msg)
    {
        _warnings++;
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.Write("  [WARN]  ");
        Console.ResetColor();
        Console.WriteLine(msg);
    }

    private void Error(string msg)
    {
        _errors++;
        Console.ForegroundColor = ConsoleColor.Red;
        Console.Write("  [ERROR] ");
        Console.ResetColor();
        Console.WriteLine(msg);
    }
}
