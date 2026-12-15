using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AuraTxt.Core.Models;
using AuraTxt.Core.Services;
using AuraTxt.Services;

namespace AuraTxt;

public partial class App : Application
{
    private TrayIconManager? _tray;
    private GlobalHookService? _hook;
    private HotkeyService? _hotkeys;
    private ConfigService? _config;
    private ClipboardHistoryService? _clipHistory;
    private System.Threading.Mutex? _instanceMutex;

    private static string ExePath =>
        System.IO.Path.Combine(AppContext.BaseDirectory, "AuraTxt.exe");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Single-instance guard
        _instanceMutex = new System.Threading.Mutex(
            initiallyOwned: true,
            name: "Global\\AuraTxt-SingleInstance-{A3F2C8D1-6E4B-4A9F-B7E2-1C5D8F3A2B6E}",
            out bool createdNew);
        if (!createdNew)
        {
            _instanceMutex.Dispose();
            System.Windows.MessageBox.Show(
                "AuraTxt is already running.\nCheck the system tray.",
                "AuraTxt", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // Parse --log / -log flag
        if (e.Args.Any(a => a == "--log" || a == "-log"))
        {
            LogService.Enabled = true;
            LogService.LogPath = System.IO.Path.Combine(AppContext.BaseDirectory, "auratxt.log");
            LogService.Info("=== AuraTxt session start ===");
        }

        DispatcherUnhandledException += (_, ex) =>
        {
            System.Windows.MessageBox.Show($"UI thread exception:\n{ex.Exception}", "AuraTxt Error");
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
            System.Windows.MessageBox.Show($"Unhandled exception:\n{ex.ExceptionObject}", "AuraTxt Error");

        try
        {
            ThemeService.EnsureScaffold();   // create themes/ dir + default light.json/dark.json
            PromptService.EnsureScaffold();   // ensure Prompts dir + default system.md/template.md
            ProfileService.EnsureScaffold();  // seed profiles/ dir + embedded JSONs
            _config  = new ConfigService();
            LocalizationService.Apply(_config.Load().Settings.UiLanguage);
            StartupService.Apply(_config.Load().Settings.StartOnBoot, ExePath);
            ApplyTheme(_config.Load().Settings.Theme);
            _clipHistory = new ClipboardHistoryService();
            _clipHistory.Apply(_config.Load().Settings);
            _hotkeys = new HotkeyService(_config, _clipHistory);
            _tray    = new TrayIconManager(_config, ReloadConfig, () => Shutdown(), () =>
            {
                ApplyHotkeys(_config!.Load());
                // Pause only unregisters hotkeys (incl. the history one) — the clipboard
                // keeps being recorded. Pause/resume is also a save point.
                _clipHistory!.Save();
            }, _clipHistory);
            _hook    = new GlobalHookService(_config);
            _hook.Start();
            ApplyHotkeys(_config.Load());
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;

            _ = _tray.CheckForUpdatesAsync();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Startup failed:\n{ex.GetType().Name}: {ex.Message}\n\n{ex.StackTrace}", "AuraTxt Error");
            Shutdown();
        }
    }

    /// <summary>Loads a theme JSON file and inserts it into the app's merged dictionaries.</summary>
    internal static void ApplyTheme(string themeId)
    {
        var tf = ThemeService.LoadTheme(themeId);
        var dict = new ResourceDictionary();

        foreach (var (key, value) in tf.Colors)
        {
            if (value.StartsWith("#"))
            {
                try
                {
                    var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(value);
                    dict[key] = new SolidColorBrush(color);
                }
                catch { /* skip malformed color */ }
            }
            else
            {
                // Numeric value (e.g. ShadowOpacity)
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    dict[key] = d;
            }
        }

        // Replace any existing theme dictionary (first position); Styles.xaml stays put.
        var merged = Current.Resources.MergedDictionaries;
        if (merged.Count > 0 && merged[0].Source is null)
            merged.RemoveAt(0);
        merged.Insert(0, dict);
    }

    /// The single place hotkeys are (un)registered — startup, pause toggle, Reload and
    /// sleep/resume all go through it, so a paused app never gets its hotkeys back.
    private void ApplyHotkeys(ConfigRoot cfg)
    {
        if (AppState.IsMonitoringPaused) _hotkeys!.UnregisterAll();
        else                             _hotkeys!.RegisterAll(cfg);
    }

    private void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                _hook?.Stop();
                _hook?.Start();
                // Re-assert hotkeys per the pause state; never turn paused hotkeys back on.
                if (_hotkeys is not null && _config is not null) ApplyHotkeys(_config.Load());
            }
            catch (Exception ex) { LogService.Error("Hook reinit after resume failed", ex); }
        });
    }

    private void ReloadConfig()
    {
        try
        {
            ProfileService.Reload();
            var cfg = _config!.Load();
            LocalizationService.Apply(cfg.Settings.UiLanguage);
            StartupService.Apply(cfg.Settings.StartOnBoot, ExePath);
            ApplyTheme(cfg.Settings.Theme);
            _clipHistory!.Apply(cfg.Settings);

            // Stop()+Start() reinstalls the low-level mouse/keyboard hook — the same recovery
            // OnPowerModeChanged already performs after sleep/resume, now also reachable
            // on demand from the tray. Windows can silently unhook WH_MOUSE_LL outside the
            // sleep/resume case too (LowLevelHooksTimeout); this gives the user a lighter-weight
            // fix than quitting and relaunching the whole app when that happens.
            _hook!.Stop();
            _hook!.Start();
            ApplyHotkeys(cfg);

            _tray!.RefreshIcon();
            _tray!.RefreshMenuText();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Reload failed:\n{ex.Message}", "AuraTxt Error");
        }
    }

    /// Windows shutdown/logoff: OnExit isn't guaranteed to get to run in the short window
    /// Windows allows, so save the clipboard history here first.
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _clipHistory?.Save();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _hook?.Stop();
        _hotkeys?.UnregisterAll();
        _clipHistory?.Save();
        _clipHistory?.Dispose();
        _tray?.Dispose();
        try { _instanceMutex?.ReleaseMutex(); } catch { }
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
