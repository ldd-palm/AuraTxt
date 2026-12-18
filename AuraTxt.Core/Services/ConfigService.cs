using System.Text.Json;
using AuraTxt.Core.Models;

namespace AuraTxt.Core.Services;

public class ConfigService
{
    private static readonly string DefaultConfigDir = AppContext.BaseDirectory;

    public static string DefaultConfigPath =>
        Path.Combine(DefaultConfigDir, "config.json");

    private readonly string _path;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public ConfigService() : this(DefaultConfigPath) { }
    public ConfigService(string path) => _path = path;

    // mtime-keyed JSON text cache: Load() sits on the hot path (every text selection),
    // so skip the disk read when the file hasn't changed. Deserialization still runs
    // per call — every caller gets a fresh, independently mutable ConfigRoot.
    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, (DateTime Mtime, string Json)> JsonCache = new();

    /// Last loaded settings — used by AiClient for TargetLanguage and SystemPrompt.
    public static AppSettings? DefaultSettings { get; private set; }

    /// Invalid stored values the last Load() had to replace to keep running (e.g. an unknown
    /// ThinkingMode → "disable"). The file on disk still has the bad value; `auracfg doctor`
    /// reports these, since by the time it sees the ConfigRoot they've already been fixed.
    public IReadOnlyList<string> LoadFixes { get; private set; } = [];

    public ConfigRoot Load()
    {
        LoadFixes = [];
        if (!File.Exists(_path))
            return CreateDefault();

        // Retry on transient file locks (e.g. another process is mid-save).
        for (int retry = 0; ; retry++)
        {
            try
            {
                var mtime = File.GetLastWriteTimeUtc(_path);
                string json;
                lock (CacheLock)
                {
                    if (JsonCache.TryGetValue(_path, out var cached) && cached.Mtime == mtime)
                        json = cached.Json;
                    else
                    {
                        json = File.ReadAllText(_path);
                        JsonCache[_path] = (mtime, json);
                    }
                }
                var cfg = JsonSerializer.Deserialize<ConfigRoot>(json, JsonOpts) ?? CreateDefault();

                LoadFixes = NormaliseThinkingModes(cfg);
                EnsureSystemAction(cfg, "copy",   "Copy",   "clipboard-copy", "");
                EnsureSystemAction(cfg, "speech", "Speech", "speech",         "Ctrl+E");
                EnsureSystemAction(cfg, "google", "Google", "search",         "");
                EnsureBuiltinModel(cfg, "Terminal", "Terminal");
                RemoveRetiredBuiltinModel(cfg, "Deepl_Translate", "Google_Translate");
                EnsureBuiltinModel(cfg, "WordReference_Dict", "WordRef");
                EnsureBuiltinModel(cfg, "Oxford_Dict", "Oxford");
                EnsureBuiltinModel(cfg, "Clipboard_Paste", "Paste");
                NormalisePromptPaths(cfg);
                DefaultSettings = cfg.Settings;
                return cfg;
            }
            catch (IOException) when (retry < 3)
            {
                Thread.Sleep(100);
            }
        }
    }

    public void Save(ConfigRoot config)
    {
        var dir = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(dir);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, JsonOpts));
        File.Move(tmp, _path, overwrite: true);
        ForgetCached();
    }

    /// Drops this file from Load's mtime cache. Called after every write we make: two
    /// writes within one system-clock tick get the same mtime, and the cache would then
    /// keep serving the previous content.
    private void ForgetCached()
    {
        lock (CacheLock) JsonCache.Remove(_path);
    }

    /// Copies current config.json → config.json.bak, then saves new content.
    public void SaveWithBackup(ConfigRoot config)
    {
        if (File.Exists(_path))
            File.Copy(_path, _path + ".bak", overwrite: true);
        Save(config);
    }

    /// Restores config.json from config.json.bak.
    public void Restore()
    {
        var bak = _path + ".bak";
        if (!File.Exists(bak))
            throw new FileNotFoundException("No backup found at " + bak, bak);
        File.Copy(bak, _path, overwrite: true);   // keeps the .bak's mtime
        ForgetCached();
    }

    private static void EnsureSystemAction(ConfigRoot cfg, string id, string name, string icon, string hotkey)
    {
        if (cfg.Actions.Any(a => a.Id == id)) return;
        cfg.Actions.Add(new ActionItem
        {
            Id = id, Name = name, Icon = icon, Hotkey = hotkey,
            Enabled = true, IsSystem = true, ThinkingMode = "disable"
        });
    }

    /// Migration guard: injects a missing built-in model into Models["default"] in-memory
    /// (not persisted), so existing config.json files gain new built-ins after an upgrade
    /// without being rewritten. Mirrors EnsureSystemAction's non-destructive contract.
    private static void EnsureBuiltinModel(ConfigRoot cfg, string targetModel, string alias)
    {
        if (!cfg.Models.TryGetValue("default", out var def))
        {
            def = new ProviderConfig { DisplayName = "Built-in", AdapterType = "openai_compatible" };
            cfg.Models["default"] = def;
        }
        if (def.Models.Any(m => m.TargetModel == targetModel)) return;
        def.Models.Add(new ModelEntry { TargetModel = targetModel, Alias = alias, Enabled = true });
    }

    /// Migration guard for a removed built-in (e.g. DeepL, retired 2026-12-13 when its web
    /// API stopped working): drops it from Models["default"] and repoints actions that used
    /// it to `replacement`, in-memory only — same non-destructive contract as
    /// EnsureBuiltinModel; the file changes on the next explicit Save.
    private static void RemoveRetiredBuiltinModel(ConfigRoot cfg, string targetModel, string replacement)
    {
        if (cfg.Models.TryGetValue("default", out var def))
            def.Models.RemoveAll(m => m.TargetModel == targetModel);
        foreach (var a in cfg.Actions)
            if (string.Equals(a.ModelId, "default/" + targetModel, StringComparison.OrdinalIgnoreCase))
                a.ModelId = "default/" + replacement;
    }

    /// Migration guard: rewrites absolute prompt-file paths that live inside the portable
    /// folder to paths relative to AppContext.BaseDirectory, in-memory only (not persisted
    /// until the next explicit Save) — mirrors EnsureBuiltinModel's non-destructive contract.
    /// Lets configs carried over from before relative-path support self-heal on load.
    private static void NormalisePromptPaths(ConfigRoot cfg)
    {
        foreach (var action in cfg.Actions)
            action.Prompt = PromptService.ToRelativeIfInsideBase(action.Prompt);
        cfg.Settings.SystemPrompt = PromptService.ToRelativeIfInsideBase(cfg.Settings.SystemPrompt);
    }

    private static List<string> NormaliseThinkingModes(ConfigRoot cfg)
    {
        var fixes = new List<string>();
        foreach (var action in cfg.Actions)
        {
            if (action.ThinkingMode is not ("disable" or "enable_high"))
            {
                var msg = $"Action \"{action.Id}\": invalid ThinkingMode \"{action.ThinkingMode}\" (running as \"disable\")";
                LogService.Error(msg);
                fixes.Add(msg);
                action.ThinkingMode = "disable";
            }
        }
        return fixes;
    }

    private ConfigRoot CreateDefault()
    {
        var cfg = new ConfigRoot();

        // Point the default SystemPrompt at the scaffolded file instead of leaving
        // AppSettings' inline-text fallback — otherwise Prompt Library shows the
        // freshly-seeded system.md as "(unused)" even though it's the live default.
        PromptService.EnsureScaffold();
        cfg.Settings.SystemPrompt = PromptService.ToRelativeIfInsideBase(PromptService.SystemFile);

        cfg.Models["default"] = new ProviderConfig
        {
            DisplayName = "Built-in",
            BaseUrl     = "",
            ApiKey      = "",
            AdapterType = "openai_compatible",
            Models      = new()
            {
                new ModelEntry { TargetModel = "Google_Translate",   Alias = "GTrans",   Enabled = true },
                new ModelEntry { TargetModel = "Youdao_Dict",        Alias = "Youdao",   Enabled = true },
                new ModelEntry { TargetModel = "WordReference_Dict", Alias = "WordRef",  Enabled = true },
                new ModelEntry { TargetModel = "Oxford_Dict",        Alias = "Oxford",   Enabled = true },
                new ModelEntry { TargetModel = "Terminal",           Alias = "Terminal", Enabled = true },
                new ModelEntry { TargetModel = "Clipboard_Paste",    Alias = "Paste",    Enabled = true }
            }
        };

        cfg.Actions.Add(new ActionItem
        {
            Id           = "copy",
            Name         = "Copy",
            Icon         = "clipboard-copy",
            Hotkey       = "",
            Enabled      = true,
            IsSystem     = true,
            ThinkingMode = "disable"
        });
        cfg.Actions.Add(new ActionItem
        {
            Id           = "speech",
            Name         = "Speech",
            Icon         = "speech",
            Hotkey       = "Ctrl+E",
            Enabled      = true,
            IsSystem     = true,
            ThinkingMode = "disable"
        });
        cfg.Actions.Add(new ActionItem
        {
            Id           = "google",
            Name         = "Google",
            Icon         = "search",
            Hotkey       = "",
            Enabled      = true,
            IsSystem     = true,
            ThinkingMode = "disable"
        });

        DefaultSettings = cfg.Settings;
        Save(cfg);
        return cfg;
    }
}
