using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AuraTxt.Core.Adapters;
using AuraTxt.Core.Models;
using AuraTxt.Core.Util;

namespace AuraTxt.Core.Services;

public class AiClient
{
    private readonly Func<string, IAdapter> _getAdapter;

    public AiClient() : this(AdapterRegistry.Get) { }
    public AiClient(Func<string, IAdapter> getAdapter) => _getAdapter = getAdapter;

    public async Task<string> CompleteAsync(
        string providerId, ProviderConfig provider, ModelEntry model,
        ActionItem action, string selectedText, string userInput = "",
        CancellationToken ct = default)
    {
        if (providerId == "default")
            return await BuiltinDispatch(model, action, selectedText, userInput, ct);

        var (req, stripPatterns) = BuildRequest(provider, model, action, selectedText, userInput);
        var result = await _getAdapter(provider.AdapterType).CompleteAsync(req, ct);
        return ApplyStrip(result, stripPatterns);
    }

    public async IAsyncEnumerable<string> StreamAsync(
        string providerId, ProviderConfig provider, ModelEntry model,
        ActionItem action, string selectedText, string userInput = "",
        string? promptOverride = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (providerId == "default")
        {
            yield return await BuiltinDispatch(model, action, selectedText, userInput, ct);
            yield break;
        }

        var (req, stripPatterns) = BuildRequest(provider, model, action, selectedText, userInput, promptOverride);
        var rawStream = _getAdapter(provider.AdapterType).StreamAsync(req, ct);

        if (stripPatterns.Count == 0)
        {
            await foreach (var chunk in rawStream) yield return chunk;
            yield break;
        }

        var filter = new TagStripFilter(stripPatterns);
        await foreach (var chunk in rawStream)
        {
            var out_ = filter.Feed(chunk);
            if (!string.IsNullOrEmpty(out_)) yield return out_;
        }
        var tail = filter.Flush();
        if (!string.IsNullOrEmpty(tail)) yield return tail;
    }

    // ── Internal (testable) ────────────────────────────────────────────────

    internal (AdapterRequest Req, List<string> StripPatterns) BuildRequest(
        ProviderConfig provider, ModelEntry model, ActionItem action,
        string selectedText, string userInput, string? promptOverride = null)
    {
        var adapterType = AdapterRegistry.Normalise(provider.AdapterType);
        var profile = ProfileService.Resolve(model, adapterType);

        // promptOverride lets a window run a one-off edited prompt (ResultWindow/
        // InteractiveWindow Edit Prompt) without touching the stored file; null = use the
        // action's own prompt (resolving a file ref to its content).
        var systemPrompt = PromptService.Resolve(ConfigService.DefaultSettings?.SystemPrompt ?? "");
        var values = new Dictionary<string, string>
        {
            ["SelectedText"]   = EscapeDataTags(selectedText),
            ["UserInput"]      = EscapeDataTags(userInput),
            ["TargetLanguage"] = ConfigService.DefaultSettings?.TargetLanguage ?? "zh-CN",
        };
        // One pass over the template: inserted text is never scanned again, so a selection
        // that literally contains "{UserInput}" stays as written instead of being replaced.
        var template   = promptOverride ?? PromptService.Resolve(action.Prompt);
        var userPrompt = Placeholder.Replace(template, m => values[m.Groups[1].Value]);
        // A prompt with no {SelectedText} (typically one rewritten on the fly in the result
        // window, e.g. "explain the selected text") would never show the model the selection.
        // Attach it as the usual data block instead of silently dropping it.
        if (!template.Contains("{SelectedText}") && !string.IsNullOrWhiteSpace(selectedText))
            userPrompt += $"\n\n<source_text>{values["SelectedText"]}</source_text>\n\n{PromptService.GenericReminder}";

        var @params = new Dictionary<string, JsonNode?>();
        foreach (var (k, v) in profile.RecommendedParams)
            @params[k] = v?.DeepClone();

        var extraBody = new JsonObject();
        if (profile.Thinking is not null)
        {
            var payload = action.ThinkingMode == "enable_high"
                ? profile.Thinking.Modes.EnableHigh
                : profile.Thinking.Modes.Disable;
            // Empty payload means "send nothing" — model doesn't accept the thinking field
            if (payload.Count > 0)
                JsonPathSetter.SetPath(extraBody, profile.Thinking.Location, payload.DeepClone()!.AsObject());
        }

        var req = new AdapterRequest
        {
            BaseUrl      = provider.BaseUrl,
            ApiKey       = provider.ApiKey,
            TargetModel  = model.TargetModel,
            SystemPrompt = systemPrompt,
            UserPrompt   = userPrompt,
            ExtraBody    = extraBody,
            Params       = @params
        };
        return (req, profile.StripPatterns);
    }

    private static readonly Regex Placeholder =
        new(@"\{(SelectedText|UserInput|TargetLanguage)\}", RegexOptions.Compiled);

    private static readonly Regex ClosingDataTag =
        new(@"<(/\s*(?:source_text|user_draft)\s*>)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// Selected text / user input that contains a closing data tag (e.g. "</source_text>")
    /// would end the prompt's data boundary early and turn the rest into instructions.
    /// Swap its "<" for a fullwidth "＜" so the text stays readable but can't close the tag.
    internal static string EscapeDataTags(string text) =>
        ClosingDataTag.Replace(text, "＜$1");

    // ── Private helpers ────────────────────────────────────────────────────

    private static string ApplyStrip(string text, List<string> patterns)
    {
        if (patterns.Count == 0) return text;
        var f = new TagStripFilter(patterns);
        return f.Feed(text) + f.Flush();
    }

    private static async Task<string> BuiltinDispatch(
        ModelEntry model, ActionItem action, string selectedText, string userInput, CancellationToken ct)
    {
        var lang = ConfigService.DefaultSettings?.TargetLanguage ?? "zh-CN";
        return model.TargetModel switch
        {
            "Google_Translate"   => await new GoogleTranslateClient().TranslateAsync(selectedText, "auto", lang, ct),
            "Youdao_Dict"        => await new YoudaoClient().DictionaryAsync(selectedText, ct),
            "WordReference_Dict" => await new WordReferenceClient().DictionaryAsync(selectedText, lang, ct),
            "Oxford_Dict"        => await new OxfordDictionaryClient().DictionaryAsync(selectedText, ct),
            "Terminal"           => await TerminalClient.RunAsync(action.Prompt, selectedText, userInput, ct),
            "Clipboard_Paste"    => "Paste does not support connection testing.",
            _                    => $"[Error] Unknown built-in model: {model.TargetModel}"
        };
    }
}
