using System.Net;
using System.Text.RegularExpressions;

namespace AuraTxt.Core.Util;

/// The final, site-independent stage of the dictionary scrapers (Youdao, WordReference,
/// Oxford): HTML fragment → readable plain text. Site-specific trimming (which section,
/// which noise blocks) stays in each client and runs before this.
internal static class HtmlText
{
    private static readonly Regex BlockEnd   = new(@"</(div|p|li|h[1-6]|tr|ul|ol|table)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LineBreak  = new(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Tag        = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex Spaces     = new(@"[^\S\n]+", RegexOptions.Compiled);
    private static readonly Regex PaddedLine = new(@" *\n *", RegexOptions.Compiled);
    private static readonly Regex BlankRun   = new(@"\n{3,}", RegexOptions.Compiled);

    /// Block ends and &lt;br&gt; become line breaks, remaining tags are dropped, entities
    /// decoded, runs of spaces collapsed, and at most one blank line kept. Trimmed.
    public static string ToPlainText(string html)
    {
        var s = BlockEnd.Replace(html, "\n");
        s = LineBreak.Replace(s, "\n");
        s = Tag.Replace(s, "");
        s = WebUtility.HtmlDecode(s);
        s = Spaces.Replace(s, " ");
        s = PaddedLine.Replace(s, "\n");
        s = BlankRun.Replace(s, "\n\n");
        return s.Trim();
    }
}
