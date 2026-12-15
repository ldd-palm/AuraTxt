using AuraTxt.Core.Constants;
using AuraTxt.Core.Models;

namespace AuraTxt.Core.Services;

public enum HotkeyValidationResult { Valid, InvalidFormat, SystemReserved, Conflict }

public class HotkeyValidator
{
    private static readonly HashSet<string> Modifiers =
        new(StringComparer.OrdinalIgnoreCase) { "Ctrl", "Alt", "Shift", "Win" };

    private static readonly HashSet<string> Keys =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "A","B","C","D","E","F","G","H","I","J","K","L","M",
            "N","O","P","Q","R","S","T","U","V","W","X","Y","Z",
            "F1","F2","F3","F4","F5","F6","F7","F8","F9","F10","F11","F12",
            "0","1","2","3","4","5","6","7","8","9",
            "Space","Tab","Enter","Escape","Delete","Insert",
            "Home","End","PageUp","PageDown","Left","Right","Up","Down",
            "`" // backtick/tilde key (VK_OEM_3) — e.g. the clipboard-history default Ctrl+`
        };

    /// Modifier set for callers that can't represent "Win" as a held modifier at
    /// detection time (e.g. a global keyboard-hook double-tap gesture, unlike an OS-level
    /// RegisterHotKey registration) — pass to IsValidFormat/Validate's allowedModifiers.
    public static readonly HashSet<string> CtrlAltShiftOnly =
        new(StringComparer.OrdinalIgnoreCase) { "Ctrl", "Alt", "Shift" };

    /// `requireModifier: false` allows a bare key with no modifier at all (e.g. "F1") —
    /// action hotkeys can't do this (RegisterHotKey can't claim an unmodified key
    /// globally), but a caller detecting its own gesture off the raw keyboard hook can.
    public bool IsValidFormat(string hotkey, bool requireModifier = true, IReadOnlySet<string>? allowedModifiers = null)
    {
        if (string.IsNullOrWhiteSpace(hotkey)) return false;
        var parts = hotkey.Split('+');
        if (requireModifier && parts.Length < 2) return false;
        var key     = parts[^1].Trim();
        var mods    = parts[..^1].Select(p => p.Trim()).ToArray();
        var allowed = allowedModifiers ?? Modifiers;
        return (!requireModifier || mods.Length > 0)
            && mods.All(m => allowed.Contains(m))
            && Keys.Contains(key);
    }

    /// `others`: non-action hotkeys that also claim a combo (see SettingsHotkeys), so an
    /// action can't take the clipboard-history hotkey and vice versa.
    public (HotkeyValidationResult result, string? conflictName) Validate(
        string hotkey, IEnumerable<ActionItem> existing, string? excludeId = null,
        bool requireModifier = true, IReadOnlySet<string>? allowedModifiers = null,
        IEnumerable<(string Name, string Hotkey)>? others = null)
    {
        if (!IsValidFormat(hotkey, requireModifier, allowedModifiers))
            return (HotkeyValidationResult.InvalidFormat, null);

        // Compare canonical forms: "Alt+Ctrl+T" is the same combo as "Ctrl+Alt+T", and
        // "Win + L" is still Win+L.
        var canon = Canonical(hotkey);
        if (ReservedCanonical.Contains(canon))
            return (HotkeyValidationResult.SystemReserved, null);

        var claimed = existing
            .Where(a => a.Id != excludeId)
            .Select(a => (a.Name, a.Hotkey))
            .Concat(others ?? []);
        foreach (var (name, hk) in claimed)
            if (!string.IsNullOrWhiteSpace(hk) && string.Equals(Canonical(hk), canon, StringComparison.OrdinalIgnoreCase))
                return (HotkeyValidationResult.Conflict, name);

        return (HotkeyValidationResult.Valid, null);
    }

    public const string ClipboardHistoryName = "Clipboard history";
    public const string ForcePopupName       = "Force popup";

    /// The hotkeys Settings owns, as (name, combo) for Validate's `others`. `except` leaves
    /// out the one being edited.
    public static IEnumerable<(string Name, string Hotkey)> SettingsHotkeys(AppSettings s, string? except = null)
    {
        if (except != ClipboardHistoryName && !string.IsNullOrWhiteSpace(s.ClipboardHistoryHotkey))
            yield return (ClipboardHistoryName, s.ClipboardHistoryHotkey);
        if (except != ForcePopupName && !string.IsNullOrWhiteSpace(s.ForcePopupDoubleTapKey))
            yield return (ForcePopupName, s.ForcePopupDoubleTapKey);
    }

    private static readonly string[] ModifierOrder = ["Ctrl", "Alt", "Shift", "Win"];

    /// Canonical spelling of a combo: segments trimmed, modifiers de-duplicated and ordered
    /// Ctrl, Alt, Shift, Win, each part in its canonical case ("alt+ctrl+t" → "Ctrl+Alt+T").
    /// Unknown parts are kept as typed, so an invalid combo stays recognisably invalid.
    public static string Canonical(string hotkey)
    {
        var parts = hotkey.Split('+').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        var mods  = ModifierOrder.Where(m => parts.Contains(m, StringComparer.OrdinalIgnoreCase));
        var rest  = parts.Where(p => !Modifiers.Contains(p))
                         .Select(p => Keys.TryGetValue(p, out var k) ? k : p);
        return string.Join("+", mods.Concat(rest));
    }

    private static readonly HashSet<string> ReservedCanonical =
        new(SystemKeys.Reserved.Select(Canonical), StringComparer.OrdinalIgnoreCase);
}
