using AuraTxt.Core.Models;
using AuraTxt.Core.Services;
using Xunit;

namespace AuraTxt.Core.Tests.Services;

public class HotkeyValidatorTests
{
    private readonly HotkeyValidator _v = new();
    private readonly List<ActionItem> _none = new();

    [Theory]
    [InlineData("Alt+T",        true)]
    [InlineData("Ctrl+Shift+R", true)]
    [InlineData("Win+F1",       true)]
    [InlineData("T",            false)]
    [InlineData("Alt",          false)]
    [InlineData("",             false)]
    [InlineData("Ctrl+",        false)]
    [InlineData("Ctrl+`",       true)]
    [InlineData("`",            false)]
    public void IsValidFormat(string hotkey, bool expected) =>
        Assert.Equal(expected, _v.IsValidFormat(hotkey));

    [Fact]
    public void Validate_ReturnsSystemReserved_ForWinL()
    {
        var (result, _) = _v.Validate("Win+L", _none);
        Assert.Equal(HotkeyValidationResult.SystemReserved, result);
    }

    [Fact]
    public void Validate_ReturnsConflict_WhenHotkeyUsed()
    {
        var actions = new List<ActionItem>
        {
            new() { Id = "translate", Name = "翻译", Hotkey = "Alt+T" }
        };
        var (result, name) = _v.Validate("Alt+T", actions);
        Assert.Equal(HotkeyValidationResult.Conflict, result);
        Assert.Equal("翻译", name);
    }

    [Fact]
    public void Validate_ExcludesOwnId_OnUpdate()
    {
        var actions = new List<ActionItem>
        {
            new() { Id = "translate", Name = "翻译", Hotkey = "Alt+T" }
        };
        var (result, _) = _v.Validate("Alt+T", actions, excludeId: "translate");
        Assert.Equal(HotkeyValidationResult.Valid, result);
    }

    [Fact]
    public void Validate_ReturnsValid_ForUnusedHotkey()
    {
        var (result, _) = _v.Validate("Alt+Q", _none);
        Assert.Equal(HotkeyValidationResult.Valid, result);
    }

    [Theory]
    [InlineData("alt+ctrl+t",       "Ctrl+Alt+T")]
    [InlineData(" Win + l ",        "Win+L")]
    [InlineData("shift+CTRL+f12",   "Ctrl+Shift+F12")]
    [InlineData("Ctrl+Ctrl+`",      "Ctrl+`")]
    [InlineData("pageup+ctrl",      "Ctrl+PageUp")]
    public void Canonical_OrdersModifiersAndFixesCase(string input, string expected) =>
        Assert.Equal(expected, HotkeyValidator.Canonical(input));

    [Fact]
    public void Validate_ModifierOrderDoesNotHideAConflict()
    {
        var existing = new List<ActionItem> { new() { Id = "a", Name = "A", Hotkey = "Ctrl+Alt+T" } };
        var (result, name) = _v.Validate("Alt+Ctrl+T", existing);
        Assert.Equal(HotkeyValidationResult.Conflict, result);
        Assert.Equal("A", name);
    }

    [Fact]
    public void Validate_SpacesDoNotHideAReservedKey()
    {
        var (result, _) = _v.Validate("Win + L", _none);
        Assert.Equal(HotkeyValidationResult.SystemReserved, result);
    }

    [Fact]
    public void Validate_ChecksSettingsHotkeysToo()
    {
        var s = new AppSettings { ClipboardHistoryHotkey = "Ctrl+`", ForcePopupDoubleTapKey = "Ctrl+F1" };
        var (r1, n1) = _v.Validate("ctrl+`", _none, others: HotkeyValidator.SettingsHotkeys(s));
        Assert.Equal(HotkeyValidationResult.Conflict, r1);
        Assert.Equal(HotkeyValidator.ClipboardHistoryName, n1);
        // editing the clipboard-history hotkey itself: leave it out of the check
        var (r2, _) = _v.Validate("Ctrl+`", _none,
            others: HotkeyValidator.SettingsHotkeys(s, except: HotkeyValidator.ClipboardHistoryName));
        Assert.Equal(HotkeyValidationResult.Valid, r2);
    }
}
