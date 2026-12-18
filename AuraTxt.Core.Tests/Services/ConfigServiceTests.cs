using AuraTxt.Core.Models;
using AuraTxt.Core.Services;
using Xunit;

namespace AuraTxt.Core.Tests.Services;

public class ConfigServiceTests : IDisposable
{
    private readonly string _tmpPath =
        Path.Combine(Path.GetTempPath(), $"auratxt_test_{Guid.NewGuid()}.json");
    private readonly ConfigService _svc;

    public ConfigServiceTests() => _svc = new ConfigService(_tmpPath);

    [Fact]
    public void Load_CreatesDefaultWithBuiltinProvider_WhenFileAbsent()
    {
        var cfg = _svc.Load();
        Assert.True(cfg.Models.ContainsKey("default"));
        var def = cfg.Models["default"];
        Assert.Equal(6, def.Models.Count);
        Assert.Equal("Google_Translate",   def.Models[0].TargetModel);
        Assert.Equal("Youdao_Dict",        def.Models[1].TargetModel);
        Assert.Equal("WordReference_Dict", def.Models[2].TargetModel);
        Assert.Equal("Oxford_Dict",        def.Models[3].TargetModel);
        Assert.Equal("Terminal",           def.Models[4].TargetModel);
        Assert.Equal("Clipboard_Paste",    def.Models[5].TargetModel);
    }

    [Fact]
    public void Load_ReportsTheThinkingModesItHadToFix()
    {
        var cfg = _svc.Load();
        cfg.Actions.Add(new ActionItem { Id = "x", ThinkingMode = "invalid-mode" });
        _svc.Save(cfg);

        var reloaded = _svc.Load();

        Assert.Equal("disable", reloaded.Actions.Single(a => a.Id == "x").ThinkingMode); // runtime still safe
        var fix = Assert.Single(_svc.LoadFixes);
        Assert.Contains("invalid-mode", fix);
        Assert.Contains("\"x\"", fix);

        _svc.Save(reloaded);
        _svc.Load();
        Assert.Empty(_svc.LoadFixes); // nothing left to fix
    }

    [Fact]
    public void Load_InjectsTerminalBuiltin_ForExistingConfigMissingIt()
    {
        // Simulate an old config.json saved before the Terminal built-in existed.
        var cfg = _svc.Load();
        cfg.Models["default"].Models.RemoveAll(m => m.TargetModel == "Terminal");
        _svc.Save(cfg);
        var onDiskBefore = File.ReadAllText(_tmpPath);

        var reloaded = _svc.Load();

        Assert.Contains(reloaded.Models["default"].Models, m => m.TargetModel == "Terminal");
        Assert.Equal(onDiskBefore, File.ReadAllText(_tmpPath)); // in-memory only, not persisted
    }

    [Fact]
    public void Load_RemovesRetiredDeeplBuiltin_AndRepointsItsActionsToGoogle()
    {
        // Simulate a config.json saved while the (now removed) DeepL built-in existed.
        var cfg = _svc.Load();
        cfg.Models["default"].Models.Insert(1,
            new ModelEntry { TargetModel = "Deepl_Translate", Alias = "DeepL", Enabled = true });
        cfg.Actions.Add(new ActionItem { Id = "tr", Name = "Translate", ModelId = "default/Deepl_Translate" });
        _svc.Save(cfg);
        var onDiskBefore = File.ReadAllText(_tmpPath);

        var reloaded = _svc.Load();

        Assert.DoesNotContain(reloaded.Models["default"].Models, m => m.TargetModel == "Deepl_Translate");
        Assert.Equal("default/Google_Translate", reloaded.Actions.Single(a => a.Id == "tr").ModelId);
        Assert.Equal(onDiskBefore, File.ReadAllText(_tmpPath)); // in-memory only, not persisted
    }

    [Fact]
    public void Load_InjectsClipboardPasteBuiltin_ForExistingConfigMissingIt()
    {
        // Simulate an old config.json saved before the Clipboard_Paste built-in existed.
        var cfg = _svc.Load();
        cfg.Models["default"].Models.RemoveAll(m => m.TargetModel == "Clipboard_Paste");
        _svc.Save(cfg);
        var onDiskBefore = File.ReadAllText(_tmpPath);

        var reloaded = _svc.Load();

        Assert.Contains(reloaded.Models["default"].Models, m => m.TargetModel == "Clipboard_Paste");
        Assert.Equal(onDiskBefore, File.ReadAllText(_tmpPath)); // in-memory only, not persisted
    }

    [Fact]
    public void Load_InjectsWordReferenceBuiltin_ForExistingConfigMissingIt()
    {
        // Simulate an old config.json saved before the WordReference built-in existed.
        var cfg = _svc.Load();
        cfg.Models["default"].Models.RemoveAll(m => m.TargetModel == "WordReference_Dict");
        _svc.Save(cfg);
        var onDiskBefore = File.ReadAllText(_tmpPath);

        var reloaded = _svc.Load();

        Assert.Contains(reloaded.Models["default"].Models, m => m.TargetModel == "WordReference_Dict");
        Assert.Equal(onDiskBefore, File.ReadAllText(_tmpPath)); // in-memory only, not persisted
    }

    [Fact]
    public void Load_InjectsOxfordBuiltin_ForExistingConfigMissingIt()
    {
        // Simulate an old config.json saved before the Oxford built-in existed.
        var cfg = _svc.Load();
        cfg.Models["default"].Models.RemoveAll(m => m.TargetModel == "Oxford_Dict");
        _svc.Save(cfg);
        var onDiskBefore = File.ReadAllText(_tmpPath);

        var reloaded = _svc.Load();

        Assert.Contains(reloaded.Models["default"].Models, m => m.TargetModel == "Oxford_Dict");
        Assert.Equal(onDiskBefore, File.ReadAllText(_tmpPath)); // in-memory only, not persisted
    }

    [Fact]
    public void Load_NormalisesPromptPaths_ForActionsAndSystemPrompt_InsideBaseDirectory()
    {
        // Simulate a config carried over from before relative prompt paths were supported.
        var fileName = $"auratxt_prompt_{Guid.NewGuid()}.md";
        var full = Path.Combine(AppContext.BaseDirectory, fileName);
        File.WriteAllText(full, "content");
        try
        {
            var cfg = _svc.Load();
            cfg.Actions.Add(new ActionItem { Id = "t", Name = "T", Prompt = full });
            cfg.Settings.SystemPrompt = full;
            _svc.Save(cfg);

            var reloaded = _svc.Load();

            Assert.Equal(fileName, reloaded.Actions.First(a => a.Id == "t").Prompt);
            Assert.Equal(fileName, reloaded.Settings.SystemPrompt);
        }
        finally { File.Delete(full); }
    }

    [Fact]
    public void SaveAndLoad_RoundTrip()
    {
        var cfg = _svc.Load();
        cfg.Models["openai"] = new ProviderConfig
        {
            DisplayName = "OpenAI",
            Models      = new() { new ModelEntry { TargetModel = "gpt-4o", Alias = "4o" } }
        };
        _svc.Save(cfg);
        var loaded = _svc.Load();
        Assert.True(loaded.Models.ContainsKey("openai"));
        Assert.Equal("OpenAI", loaded.Models["openai"].DisplayName);
        Assert.Equal("gpt-4o", loaded.Models["openai"].Models[0].TargetModel);
    }

    [Fact]
    public void Save_NoTempFileRemains()
    {
        _svc.Save(_svc.Load());
        Assert.False(File.Exists(_tmpPath + ".tmp"));
    }

    [Fact]
    public void SaveWithBackup_CreatesBakFile()
    {
        var cfg = _svc.Load();
        _svc.SaveWithBackup(cfg);
        Assert.True(File.Exists(_tmpPath + ".bak"));
    }

    [Fact]
    public void Restore_RestoresFromBak()
    {
        var original = _svc.Load();
        original.Settings.FontSize = 14;
        _svc.SaveWithBackup(original);

        var changed = _svc.Load();
        changed.Settings.FontSize = 99;
        _svc.Save(changed);
        Assert.Equal(99, _svc.Load().Settings.FontSize);

        _svc.Restore();
        Assert.Equal(14, _svc.Load().Settings.FontSize);
    }

    // Two writes within one system-clock tick (1–15 ms, easily hit on a fast CI runner) get
    // the same mtime, and Load's mtime-keyed cache then served the old JSON.
    [Fact]
    public void Load_AfterSave_SeesNewContent_EvenWithAnUnchangedMtime()
    {
        var cfg = _svc.Load();
        cfg.Settings.FontSize = 14;
        _svc.Save(cfg);
        var mtime = File.GetLastWriteTimeUtc(_tmpPath);
        Assert.Equal(14, _svc.Load().Settings.FontSize);   // now cached

        cfg.Settings.FontSize = 99;
        _svc.Save(cfg);
        File.SetLastWriteTimeUtc(_tmpPath, mtime);         // same tick as the first write

        Assert.Equal(99, _svc.Load().Settings.FontSize);
    }

    [Fact]
    public void Restore_ThrowsWhenNoBakExists()
    {
        Assert.Throws<FileNotFoundException>(() => _svc.Restore());
    }

    public void Dispose()
    {
        foreach (var f in new[] { _tmpPath, _tmpPath + ".bak", _tmpPath + ".tmp" })
            if (File.Exists(f)) File.Delete(f);
    }
}
