using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using AuraTxt.Core.Services;
using AuraTxt.Resources;
using AuraTxt.Windows;

namespace AuraTxt.Services;

public class TrayIconManager : IDisposable
{
    private readonly TaskbarIcon _icon;
    private readonly ConfigService _config;
    private readonly MenuItem _toggleMonitorItem = null!;
    private readonly MenuItem _toggleMenuItem = null!;
    private readonly MenuItem _saveClipItem = null!;
    private readonly MenuItem _settingsItem = null!;
    private readonly MenuItem _aboutItem = null!;
    private readonly MenuItem _reloadItem = null!;
    private readonly MenuItem _exitItem = null!;
    private UpdateInfo? _pendingUpdate;

    // Same blue as AboutWindow's "up to date" status text, reused here for the
    // update-available hint so the two surfaces read consistently.
    private static readonly System.Windows.Media.SolidColorBrush UpdateHintBrush =
        new(System.Windows.Media.Color.FromRgb(0x25, 0x63, 0xEB));

    /// The app's single tray icon, for services that need to tell the user something.
    private static TrayIconManager? _current;

    /// Shows a tray notification (any thread). No-op before the tray exists.
    public static void Notify(string message, NotificationIcon icon = NotificationIcon.Info) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            _current?._icon.ShowNotification("AuraTxt", message, icon));

    public TrayIconManager(ConfigService config, Action onReload, Action onExit, Action? onToggleMonitor = null,
        ClipboardHistoryService? clipHistory = null)
    {
        _current = this;
        _config = config;
        _icon = new TaskbarIcon
        {
            ToolTipText = "AuraTxt"
        };

        SetTrayIcon();

        var menu = new ContextMenu();

        _toggleMonitorItem = new MenuItem { Header = Strings.Tray_ServicePause };
        _toggleMonitorItem.Click += (_, _) => ToggleMonitoring(onToggleMonitor);

        // Left-click the tray icon itself toggles pause/resume too — same effect as
        // the "Service: Pause/Resume" menu item, just without opening the menu first.
        _icon.TrayLeftMouseUp += (_, _) => ToggleMonitoring(onToggleMonitor);

        _toggleMenuItem = new MenuItem { Header = Strings.Tray_HideMenu };
        _toggleMenuItem.Click += (_, _) =>
        {
            AppState.IsMenuHidden = !AppState.IsMenuHidden;
            _toggleMenuItem.Header = AppState.IsMenuHidden ? Strings.Tray_ShowMenu : Strings.Tray_HideMenu;
        };

        // Manual save point for the clipboard history (also saved on exit/shutdown/pause).
        // Greyed out while the feature is off — the file isn't touched then.
        _saveClipItem = new MenuItem { Header = Strings.Tray_SaveClipboardHistory };
        _saveClipItem.Click += (_, _) =>
        {
            var saved = clipHistory?.Save();
            _icon.ShowNotification("AuraTxt",
                saved is { } n ? string.Format(Strings.Tray_ClipboardHistorySavedFormat, n) : Strings.Tray_ClipboardHistorySaveFailed,
                saved is null ? NotificationIcon.Warning : NotificationIcon.Info);
        };

        _reloadItem = new MenuItem { Header = Strings.Tray_ReloadSettings };
        _reloadItem.Click += (_, _) => onReload();

        _settingsItem = new MenuItem { Header = $"{Strings.Tray_Settings} (auracfg)" };
        _settingsItem.Click += (_, _) =>
        {
            var configEditor = config.Load().Settings.ConfigEditor;
            if (string.IsNullOrEmpty(configEditor))
            {
                var auracfg = System.IO.Path.Combine(AppContext.BaseDirectory, "auracfg.exe");
                if (System.IO.File.Exists(auracfg))
                    System.Diagnostics.Process.Start(auracfg);
                else
                    System.Windows.MessageBox.Show("auracfg.exe not found in app directory.", "AuraTxt");
            }
            else
            {
                var cfgPath = System.IO.Path.Combine(AppContext.BaseDirectory, "config.json");
                System.Diagnostics.Process.Start(configEditor, cfgPath);
            }
        };

        _aboutItem = new MenuItem { Header = Strings.Tray_About };
        _aboutItem.Click += (_, _) => new AboutWindow(_config, this).Show();

        menu.Opened += (_, _) =>
        {
            var editor = config.Load().Settings.ConfigEditor;
            var name = string.IsNullOrEmpty(editor)
                ? "auracfg"
                : System.IO.Path.GetFileNameWithoutExtension(editor);
            _settingsItem.Header = $"{Strings.Tray_Settings} ({name})";
            _saveClipItem.IsEnabled = clipHistory?.IsActive == true;

            if (_pendingUpdate is { } pending)
            {
                var header = new TextBlock();
                header.Inlines.Add(new Run(Strings.Tray_About));
                header.Inlines.Add(new Run($"  ⬆ v{pending.Version}") { Foreground = UpdateHintBrush });
                _aboutItem.Header = header;
            }
            else
            {
                _aboutItem.Header = Strings.Tray_About;
            }
        };

        _exitItem = new MenuItem { Header = Strings.Tray_Exit };
        _exitItem.Click += (_, _) => onExit();

        menu.Items.Add(_toggleMonitorItem);
        menu.Items.Add(_toggleMenuItem);
        menu.Items.Add(_saveClipItem);
        menu.Items.Add(_reloadItem);
        menu.Items.Add(_settingsItem);
        menu.Items.Add(_aboutItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(_exitItem);

        _icon.ContextMenu = menu;
        _icon.ForceCreate();
    }

    /// Shared by the tray icon's left-click and the "Service: Pause/Resume" menu
    /// item — both flip AppState.IsMonitoringPaused, refresh the menu label and
    /// icon, and notify App.xaml.cs to (un)register hotkeys.
    private void ToggleMonitoring(Action? onToggleMonitor)
    {
        AppState.IsMonitoringPaused = !AppState.IsMonitoringPaused;
        _toggleMonitorItem.Header = AppState.IsMonitoringPaused
            ? Strings.Tray_ServiceResume : Strings.Tray_ServicePause;
        SetTrayIcon();
        onToggleMonitor?.Invoke();
    }

    private void SetTrayIcon()
    {
        var iconName = AppState.IsMonitoringPaused ? "aruatxt_paused.ico" : "aruatxt_active.ico";
        try
        {
            _icon.IconSource = new System.Windows.Media.Imaging.BitmapImage(
                new Uri($"pack://application:,,,/Resources/{iconName}"));
        }
        catch { /* icon optional */ }
    }

    public void RefreshIcon() => SetTrayIcon();

    /// Re-applies localized labels to the static-text menu items after a language
    /// change via "Reload Settings". _settingsItem/_aboutItem don't need this —
    /// their Header is already recomputed every menu.Opened.
    public void RefreshMenuText()
    {
        _toggleMonitorItem.Header = AppState.IsMonitoringPaused
            ? Strings.Tray_ServiceResume : Strings.Tray_ServicePause;
        _toggleMenuItem.Header = AppState.IsMenuHidden
            ? Strings.Tray_ShowMenu : Strings.Tray_HideMenu;
        _saveClipItem.Header = Strings.Tray_SaveClipboardHistory;
        _reloadItem.Header = Strings.Tray_ReloadSettings;
        _exitItem.Header = Strings.Tray_Exit;
    }

    /// Silent startup check only — does nothing if the user has turned it off, and
    /// never surfaces a failure or "no update" result (both are non-events for a
    /// background check nobody asked for). Manual checks live in AboutWindow, which
    /// calls UpdateService directly for its own inline feedback instead of going
    /// through this method. See docs/superpowers/specs/2026-07-24-tray-menu-about-redesign.md §5.
    public async Task CheckForUpdatesAsync()
    {
        if (!_config.Load().Settings.AutoUpdateCheckEnabled) return;

        var current = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version
            ?? new Version(0, 0);

        UpdateInfo? info;
        try
        {
            info = await UpdateService.CheckAsync(current);
        }
        catch
        {
            return;
        }

        if (info is null) return;

        Application.Current.Dispatcher.Invoke(() =>
        {
            _pendingUpdate = info;

            var cfg = _config.Load();
            if (info.Version != cfg.Settings.LastNotifiedUpdateVersion)
            {
                _icon.ShowNotification("AuraTxt", $"Version {info.Version} is available.", NotificationIcon.Info);
                cfg.Settings.LastNotifiedUpdateVersion = info.Version;
                _config.Save(cfg);
            }
        });
    }

    /// Lets AboutWindow's own independent update check update the tray's shared
    /// pending-update state without going through the balloon-showing path above —
    /// About shows its result inline, a balloon on top would be redundant.
    public void NotePendingUpdate(UpdateInfo? info) => _pendingUpdate = info;

    public void Dispose() => _icon.Dispose();
}
