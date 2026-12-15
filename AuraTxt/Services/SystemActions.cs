using AuraTxt.Core.Models;
using AuraTxt.Core.Services;

namespace AuraTxt.Services;

/// The built-in actions without a model (copy / speech / google). The action menu and the
/// action hotkeys both run them through here, so they share the selection state change,
/// the retrying clipboard write and the error logging. Closing the menu stays with the caller.
public static class SystemActions
{
    public static void Run(string actionId, string text, AppSettings settings)
    {
        AppState.MarkActionTaken(); // SPEC §5.4: an action ran for this selection
        switch (actionId)
        {
            case "copy":
                // Clipboard.SetText can throw when another process holds the clipboard;
                // TrySetTextAsync retries off the UI thread.
                _ = CopyAsync(text);
                break;
            case "speech":
                SpeechService.Speak(text, settings.SpeechVoice);
                break;
            case "google":
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                        "https://www.google.com/search?q=" + Uri.EscapeDataString(text))
                        { UseShellExecute = true });
                }
                catch (Exception ex) { LogService.Error("Google search failed", ex); }
                break;
        }
    }

    private static async Task CopyAsync(string text)
    {
        if (!await ClipboardService.TrySetTextAsync(text))
            LogService.Error("Copy action failed: clipboard write did not succeed after retries");
    }
}
