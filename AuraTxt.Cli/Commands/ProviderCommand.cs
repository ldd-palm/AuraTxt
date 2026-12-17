using AuraTxt.Core.Models;
using AuraTxt.Core.Services;

namespace AuraTxt.Cli.Commands;

public class ProviderCommand(ConfigService config)
{
    public Task<int> ExecuteAsync(string[] args) => Task.FromResult(args.Length == 0
        ? PrintHelp()
        : args[0] switch
        {
            "--list"         => List(),
            "--set"          => Set(ArgParser.Parse(args[1..], "id", "display", "url", "key", "model", "alias", "profile")),
            "--add-model"    => AddModel(ArgParser.Parse(args[1..], "id", "model", "alias", "profile")),
            "--update"       => Update(ArgParser.Parse(args[1..], "id", "display", "url", "key")),
            "--delete"       => Delete(ArgParser.Parse(args[1..], "id", "force")),
            "--delete-model" => DeleteModel(ArgParser.Parse(args[1..], "id", "model")),
            "--update-model" => UpdateModel(ArgParser.Parse(args[1..], "id", "model", "alias", "profile", "enabled")),
            _                => PrintHelp()
        });

    private int List()
    {
        var cfg = config.Load();
        if (!cfg.Models.Any()) { Console.WriteLine("(no providers configured)"); return 0; }
        Console.WriteLine($"{"ID",-14} {"Name",-16} Models");
        Console.WriteLine(new string('-', 55));
        foreach (var (id, p) in cfg.Models)
        {
            var aliases = string.Join(", ", p.Models.Select(m => m.Alias));
            Console.WriteLine($"{id,-14} {p.DisplayName,-16} {aliases}");
        }
        return 0;
    }

    private int Set(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("id", out var id)) return Err("Missing --id");
        if (id == "default") return Err("Cannot modify built-in 'default' provider", 2);
        var cfg = config.Load();
        var replacement = new ProviderConfig
        {
            DisplayName = opts.GetValueOrDefault("display", ""),
            BaseUrl     = opts.GetValueOrDefault("url", ""),
            ApiKey      = opts.GetValueOrDefault("key", ""),
            // No flag sets it, so replacing an existing provider keeps its adapter type.
            AdapterType = cfg.Models.TryGetValue(id, out var existing) ? existing.AdapterType : new ProviderConfig().AdapterType,
            Models      = new()
        };
        if (opts.TryGetValue("model", out var tm))
            replacement.Models.Add(new ModelEntry
            {
                TargetModel = tm,
                Alias       = opts.GetValueOrDefault("alias", tm),
                ProfileId   = opts.GetValueOrDefault("profile", "")
            });
        // --set replaces the whole model list; don't let it strand actions that the
        // --delete-model guard would have protected.
        var broken = cfg.ActionsBrokenByReplacing(id, replacement);
        if (broken.Count > 0)
        {
            Console.Error.WriteLine($"Replacing provider '{id}' would remove models still used by {broken.Count} action(s):");
            broken.ForEach(a => Console.Error.WriteLine($"  - {a.Name} ({a.Id}) -> {a.ModelId}"));
            Console.Error.WriteLine("Use --update to change only the URL/key, or rebind those actions first.");
            return 2;
        }
        cfg.Models[id] = replacement;
        config.SaveWithBackup(cfg);
        Console.WriteLine($"✓ Provider '{id}' saved");
        return 0;
    }

    private int AddModel(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("id", out var id))    return Err("Missing --id");
        if (!opts.TryGetValue("model", out var tm)) return Err("Missing --model");
        if (id == "default") return Err("Cannot modify built-in 'default' provider", 2);
        var cfg = config.Load();
        if (!cfg.Models.TryGetValue(id, out var p)) return Err($"Provider '{id}' not found", 2);
        if (p.HasModel(tm)) return Err($"Model '{tm}' already exists in provider '{id}'", 2);
        p.Models.Add(new ModelEntry
        {
            TargetModel = tm,
            Alias       = opts.GetValueOrDefault("alias", tm),
            ProfileId   = opts.GetValueOrDefault("profile", "")
        });
        config.SaveWithBackup(cfg);
        Console.WriteLine($"✓ Model '{tm}' added to '{id}'");
        return 0;
    }

    private int Update(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("id", out var id)) return Err("Missing --id");
        if (id == "default") return Err("Cannot modify built-in 'default' provider", 2);
        var cfg = config.Load();
        if (!cfg.Models.TryGetValue(id, out var p)) return Err($"Provider '{id}' not found", 2);
        if (opts.TryGetValue("display", out var d)) p.DisplayName = d;
        if (opts.TryGetValue("url",     out var u)) p.BaseUrl     = u;
        if (opts.TryGetValue("key",     out var k)) p.ApiKey      = k;
        config.SaveWithBackup(cfg);
        Console.WriteLine($"✓ Provider '{id}' updated");
        return 0;
    }

    private int Delete(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("id", out var id)) return Err("Missing --id");
        if (id == "default") return Err("Cannot delete built-in 'default' provider", 2);
        var cfg   = config.Load();
        if (!cfg.Models.ContainsKey(id)) return Err($"Provider '{id}' not found", 2);
        var bound = cfg.Actions.Where(a => a.ModelId.StartsWith($"{id}/")).ToList();
        bool force = opts.ContainsKey("force");
        if (bound.Count > 0 && !force)
        {
            Console.Error.WriteLine($"Provider '{id}' is used by {bound.Count} action(s):");
            bound.ForEach(a => Console.Error.WriteLine($"  - {a.Name} ({a.Id})"));
            Console.Error.WriteLine("Use --force to delete along with all bound actions");
            return 2;
        }
        if (force) cfg.Actions.RemoveAll(a => a.ModelId.StartsWith($"{id}/"));
        cfg.Models.Remove(id);
        config.SaveWithBackup(cfg);
        Console.WriteLine("✓ Deleted");
        return 0;
    }

    private int DeleteModel(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("id",    out var id)) return Err("Missing --id");
        if (!opts.TryGetValue("model", out var tm)) return Err("Missing --model");
        if (id == "default") return Err("Cannot modify built-in 'default' provider", 2);
        var cfg = config.Load();
        if (!cfg.Models.TryGetValue(id, out var p)) return Err($"Provider '{id}' not found", 2);
        if (p.Models.FirstOrDefault(m => m.TargetModel == tm) is null)
            return Err($"Model '{tm}' not found in provider '{id}'", 2);
        var bound = cfg.ActionsUsingModel(id, tm);
        if (bound.Count > 0)
        {
            Console.Error.WriteLine($"Model '{tm}' is used by {bound.Count} action(s):");
            bound.ForEach(a => Console.Error.WriteLine($"  - {a.Name} ({a.Id})"));
            return 2;
        }
        p.Models.RemoveAll(m => m.TargetModel == tm);
        config.SaveWithBackup(cfg);
        Console.WriteLine($"✓ Model '{tm}' removed from '{id}'");
        if (p.Models.Count == 0) Console.WriteLine($"  Warning: provider '{id}' now has no models");
        return 0;
    }

    private int UpdateModel(Dictionary<string, string> opts)
    {
        if (!opts.TryGetValue("id",    out var id)) return Err("Missing --id");
        if (!opts.TryGetValue("model", out var tm)) return Err("Missing --model");
        if (id == "default") return Err("Cannot modify built-in 'default' provider", 2);
        var cfg = config.Load();
        if (!cfg.Models.TryGetValue(id, out var p)) return Err($"Provider '{id}' not found", 2);
        var entry = p.Models.FirstOrDefault(m => m.TargetModel == tm);
        if (entry is null) return Err($"Model '{tm}' not found in provider '{id}'", 2);
        if (opts.TryGetValue("alias",   out var al)) entry.Alias     = al;
        if (opts.TryGetValue("profile", out var pf)) entry.ProfileId = pf;
        if (opts.TryGetValue("enabled", out var en))
        {
            var enable = en == "true";
            // Same rule as the TUI: a model an action still uses can't be disabled.
            var bound = enable ? [] : cfg.ActionsUsingModel(id, tm);
            if (bound.Count > 0)
            {
                Console.Error.WriteLine($"Model '{tm}' is used by {bound.Count} action(s), update those first:");
                bound.ForEach(a => Console.Error.WriteLine($"  - {a.Name} ({a.Id})"));
                return 2;
            }
            entry.Enabled = enable;
        }
        config.SaveWithBackup(cfg);
        Console.WriteLine($"✓ Model '{tm}' in '{id}' updated");
        return 0;
    }

    private static int Err(string msg, int code = 1)
    {
        Console.Error.WriteLine(msg);
        return code;
    }

    private static int PrintHelp()
    {
        Console.WriteLine("auracfg provider --list");
        Console.WriteLine("auracfg provider --set    --id <id> --display <name> --url <url> --key <key> [--model <name>] [--alias <alias>] [--profile <id>]");
        Console.WriteLine("auracfg provider --add-model --id <id> --model <name> [--alias <alias>] [--profile <id>]");
        Console.WriteLine("auracfg provider --update --id <id> [--display|--url|--key]");
        Console.WriteLine("auracfg provider --delete       --id <id> [--force]");
        Console.WriteLine("auracfg provider --delete-model --id <id> --model <name>");
        Console.WriteLine("auracfg provider --update-model --id <id> --model <name> [--alias <alias>] [--profile <id>] [--enabled <true|false>]");
        Console.WriteLine("Note: thinking is set per action (Thinking On/Off in the auracfg menu), not per model.");
        return 1;
    }
}
