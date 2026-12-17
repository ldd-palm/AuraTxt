using AuraTxt.Core.Models;
using AuraTxt.Core.Services;
using System.IO;

namespace AuraTxt.Cli.Commands;

public class ActionCommand(ConfigService config)
{
    private readonly HotkeyValidator _hv = new();

    public Task<int> ExecuteAsync(string[] args) => Task.FromResult(args.Length == 0
        ? PrintHelp()
        : args[0] switch
        {
            "--list"   => List(),
            "--set"    => Set(ArgParser.Parse(args[1..], "id", "name", "icon", "model-id", "interactive", "hotkey", "prompt", "enabled", "order")),
            "--update" => Update(ArgParser.Parse(args[1..], "id", "name", "icon", "model-id", "interactive", "hotkey", "prompt", "enabled", "order")),
            "--delete" => Delete(ArgParser.Parse(args[1..], "id")),
            _          => PrintHelp()
        });

    private int List()
    {
        var cfg = config.Load();
        if (!cfg.Actions.Any()) { Console.WriteLine("(no actions configured)"); return 0; }
        var sorted = cfg.Actions
            .OrderBy(a => a.Enabled ? 0 : 1)
            .ThenBy(a => a.Order)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Console.WriteLine($"{"ID",-15} {"Name",-15} {"Model",-20} {"Inter.",-6} {"Hotkey",-12} {"Order"}");
        Console.WriteLine(new string('-', 80));
        foreach (var a in sorted)
            Console.WriteLine($"{a.Id,-15} {a.Name,-15} {a.ModelId,-20} {a.IsInteractive,-6} {a.Hotkey,-12} {a.Order}");
        return 0;
    }

    private int Set(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("id", out var id)) return Err("Missing --id");
        var cfg = config.Load();

        if (opts.TryGetValue("hotkey", out var hk) && !string.IsNullOrEmpty(hk))
        {
            if (id == "copy") return Err("Copy action hotkey is fixed and cannot be changed.", 2);
            var (res, conflict) = _hv.Validate(hk, cfg.Actions.Where(a => a.Id != id),
                others: HotkeyValidator.SettingsHotkeys(cfg.Settings));
            if (res == HotkeyValidationResult.InvalidFormat)
                return Err($"Invalid hotkey format: {hk} (example: Alt+T)");
            if (res == HotkeyValidationResult.SystemReserved)
                return Err($"System reserved key: {hk}", 2);
            if (res == HotkeyValidationResult.Conflict)
                return Err($"Hotkey {hk} already used by \"{conflict}\"", 2);
        }

        if (opts.TryGetValue("model-id", out var mid) && !string.IsNullOrEmpty(mid)
            && !mid.StartsWith("$") && !mid.Contains('/'))
            return Err($"ModelId \"{mid}\" must use format providerId/TargetModel (e.g. openai/gpt-4o)", 1);

        var idx  = cfg.Actions.FindIndex(a => a.Id == id);
        int.TryParse(opts.GetValueOrDefault("order", "0"), out var order);
        var item = new ActionItem
        {
            Id            = id,
            Name          = opts.GetValueOrDefault("name", ""),
            Icon          = opts.GetValueOrDefault("icon", ""),
            ModelId       = opts.GetValueOrDefault("model-id", ""),
            IsInteractive = opts.GetValueOrDefault("interactive", "false") == "true",
            Hotkey        = HotkeyValidator.Canonical(opts.GetValueOrDefault("hotkey", "")),
            Prompt        = opts.GetValueOrDefault("prompt", ""),
            Enabled       = opts.GetValueOrDefault("enabled", "true") == "true",
            Order         = order
        };

        if (idx >= 0)
        {
            // --set replaces the action, but must not reset what no CLI flag can set:
            // a system action would otherwise lose IsSystem (becoming deletable) and any
            // action its ThinkingMode.
            item.IsSystem     = cfg.Actions[idx].IsSystem;
            item.ThinkingMode = cfg.Actions[idx].ThinkingMode;
            cfg.Actions[idx]  = item;
        }
        else cfg.Actions.Add(item);
        config.SaveWithBackup(cfg);
        Console.WriteLine($"✓ Action '{id}' saved");
        DownloadIconIfNeeded(item.Icon);
        return 0;
    }

    private int Update(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("id", out var id)) return Err("Missing --id");
        var cfg  = config.Load();
        var item = cfg.Actions.FirstOrDefault(a => a.Id == id);
        if (item is null) return Err($"Action '{id}' not found", 2);

        if (opts.TryGetValue("hotkey", out var hk) && !string.IsNullOrEmpty(hk))
        {
            if (id == "copy") return Err("Copy action hotkey is fixed and cannot be changed.", 2);
            var (res, conflict) = _hv.Validate(hk, cfg.Actions, excludeId: id,
                others: HotkeyValidator.SettingsHotkeys(cfg.Settings));
            if (res == HotkeyValidationResult.InvalidFormat)
                return Err($"Invalid hotkey format: {hk} (example: Alt+T)");
            if (res == HotkeyValidationResult.SystemReserved)
                return Err($"System reserved key: {hk}", 2);
            if (res == HotkeyValidationResult.Conflict)
                return Err($"Hotkey {hk} already used by \"{conflict}\"", 2);
            item.Hotkey = HotkeyValidator.Canonical(hk);
        }

        if (opts.TryGetValue("name",        out var n))  item.Name          = n;
        if (opts.TryGetValue("icon",        out var ic)) item.Icon          = ic;
        if (opts.TryGetValue("model-id",    out var m))  item.ModelId       = m;
        if (opts.TryGetValue("prompt",      out var p))  item.Prompt        = p;
        if (opts.TryGetValue("interactive", out var iv)) item.IsInteractive = iv == "true";
        if (opts.TryGetValue("enabled",     out var en)) item.Enabled      = en == "true";
        if (opts.TryGetValue("order",       out var or) && int.TryParse(or, out var ov)) item.Order = ov;

        config.SaveWithBackup(cfg);
        Console.WriteLine($"✓ Action '{id}' updated");
        if (opts.ContainsKey("icon")) DownloadIconIfNeeded(item.Icon);
        return 0;
    }

    private int Delete(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("id", out var id)) return Err("Missing --id");
        var cfg  = config.Load();
        var item = cfg.Actions.FirstOrDefault(a => a.Id == id);
        if (item is null) return Err($"Action '{id}' not found", 2);

        if (item.IsSystem) return Err($"Cannot delete system action '{id}'", 2);

        cfg.Actions.RemoveAll(a => a.Id == id);
        config.SaveWithBackup(cfg);
        Console.WriteLine("✓ Deleted");
        return 0;
    }

    private static void DownloadIconIfNeeded(string icon)
    {
        if (string.IsNullOrWhiteSpace(icon)) return;
        Console.Write($"  Downloading icon '{icon}'... ");
        var ok = IconDownloadService.EnsureDownloadedAsync(icon).GetAwaiter().GetResult();
        Console.WriteLine(ok ? "✓" : "✗ (not found on lucide.dev — will use text fallback)");
    }

    private static int Err(string msg, int code = 1)
    {
        Console.Error.WriteLine(msg);
        return code;
    }

    private static int PrintHelp()
    {
        Console.WriteLine("auracfg action --list");
        Console.WriteLine("auracfg action --set    --id <id> --name <name> --icon <lucide> --model-id <id> --interactive <true|false> --prompt \"<text>\" [--hotkey <key>] [--enabled <true|false>] [--order <int>]");
        Console.WriteLine("auracfg action --update --id <id> [any field including --enabled] [--order <int>]");
        Console.WriteLine("auracfg action --delete --id <id>");
        return 1;
    }
}
