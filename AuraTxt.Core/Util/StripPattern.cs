namespace AuraTxt.Core.Util;

/// The one rule for a profile's strip_patterns entry ("<open>...<close>"), shared by
/// TagStripFilter, the profile loader, `auracfg profile --validate` and doctor.
public static class StripPattern
{
    public const string Separator = "...";

    /// Null when valid, otherwise why not. Both tags must be non-empty: an empty one
    /// matches at index 0 without consuming anything, and TagStripFilter.Feed would then
    /// loop forever on the first chunk.
    public static string? Error(string? pattern)
    {
        if (pattern is null) return "strip pattern is null";
        var idx = pattern.IndexOf(Separator, StringComparison.Ordinal);
        if (idx < 0) return $"strip pattern must contain '{Separator}': \"{pattern}\"";
        if (idx == 0) return $"strip pattern has an empty opening tag: \"{pattern}\"";
        if (idx + Separator.Length == pattern.Length) return $"strip pattern has an empty closing tag: \"{pattern}\"";
        return null;
    }
}
