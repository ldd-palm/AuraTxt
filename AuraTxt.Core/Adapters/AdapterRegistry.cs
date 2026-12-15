namespace AuraTxt.Core.Adapters;

public static class AdapterRegistry
{
    private static readonly OpenAICompatibleAdapter _oai = new();
    private static readonly GeminiNativeAdapter     _gem = new();

    /// The one place a provider's AdapterType string is interpreted. Maps the old names
    /// (generic, nim → openai_compatible; gemini → gemini_native) so existing config.json
    /// files keep working; anything else throws — profile lookup, request building and
    /// `auracfg doctor` all go through here, so they agree on what's valid.
    public static string Normalise(string adapterType) => adapterType.ToLowerInvariant() switch
    {
        "gemini_native" or "gemini"               => "gemini_native",
        "openai_compatible" or "generic" or "nim" => "openai_compatible",
        _ => throw new ArgumentException($"Unknown adapter type: '{adapterType}' (use openai_compatible or gemini_native)")
    };

    /// Returns the adapter for the given type string (see Normalise).
    public static IAdapter Get(string adapterType) =>
        Normalise(adapterType) == "gemini_native" ? _gem : _oai;
}
