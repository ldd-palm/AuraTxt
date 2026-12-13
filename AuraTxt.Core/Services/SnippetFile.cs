namespace AuraTxt.Core.Services;

/// Line-level logic for one snippet-tab file (snippets/&lt;Tab&gt;.txt), see SPEC.md §5.12.
/// One snippet per line: the Nth non-comment line is slot N-1, an empty line is an empty
/// slot, and lines starting with `--//--` are comments (kept in place, never shown).
/// Inside a line `\n` is a newline and `\\` a literal backslash (so `\\n` is a literal
/// `\n`). Pure functions over the raw line list, so a write can re-read the file and
/// change exactly one line without clobbering edits made in an external editor.
public static class SnippetFile
{
    public const string CommentPrefix = "--//--";
    public const int DefaultSlots = 20;

    public static bool IsComment(string line) => line.StartsWith(CommentPrefix, StringComparison.Ordinal);

    /// Splits file content into lines (CRLF, LF or CR). A trailing newline doesn't add an
    /// extra empty line; a leading BOM is dropped.
    public static List<string> SplitLines(string content)
    {
        if (content.Length > 0 && content[0] == '\uFEFF') content = content[1..];
        var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    /// CRLF-joined with a trailing CRLF — the on-disk form.
    public static string JoinLines(IEnumerable<string> lines) =>
        string.Concat(lines.Select(l => l + "\r\n"));

    /// Slot text -> one file line.
    public static string Escape(string value) =>
        value.Replace("\r\n", "\n").Replace('\r', '\n')
             .Replace("\\", "\\\\").Replace("\n", "\\n");

    /// One file line -> slot text. Only `\n` and `\\` are escapes; any other backslash
    /// is kept literally (so a hand-typed `C:\temp` survives).
    public static string Unescape(string line)
    {
        if (!line.Contains('\\')) return line;
        var sb = new System.Text.StringBuilder(line.Length);
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '\\' && i + 1 < line.Length && line[i + 1] is 'n' or '\\')
            {
                sb.Append(line[i + 1] == 'n' ? '\n' : '\\');
                i++;
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// Decoded slot texts ("" = empty slot), padded to at least DefaultSlots.
    public static List<string> GetSlots(IReadOnlyList<string> lines)
    {
        var slots = lines.Where(l => !IsComment(l))
                         .Select(l => string.IsNullOrWhiteSpace(l) ? "" : Unescape(l))
                         .ToList();
        while (slots.Count < DefaultSlots) slots.Add("");
        return slots;
    }

    /// Replaces slot `index` (appending empty lines if the file has fewer slots).
    public static List<string> SetSlot(IReadOnlyList<string> lines, int index, string value)
    {
        var result = lines.ToList();
        while (SlotCount(result) <= index) result.Add("");
        result[LineOfSlot(result, index)] = Escape(value);
        return Normalize(result);
    }

    /// Removes slot `index`; later slots move up one. No-op past the last slot line.
    public static List<string> DeleteSlot(IReadOnlyList<string> lines, int index)
    {
        var result = lines.ToList();
        if (index < SlotCount(result)) result.RemoveAt(LineOfSlot(result, index));
        return Normalize(result);
    }

    /// Swaps slot `index` with slot `index + delta` (-1 up, +1 down); comments stay put.
    /// No-op if either slot would be negative.
    public static List<string> MoveSlot(IReadOnlyList<string> lines, int index, int delta)
    {
        var result = lines.ToList();
        var target = index + delta;
        if (index < 0 || target < 0) return Normalize(result);
        while (SlotCount(result) <= Math.Max(index, target)) result.Add("");
        int a = LineOfSlot(result, index), b = LineOfSlot(result, target);
        (result[a], result[b]) = (result[b], result[a]);
        return Normalize(result);
    }

    /// A new tab's file: the explanatory comment plus DefaultSlots empty lines.
    public static List<string> Template(string header) =>
        Normalize(new List<string> { CommentPrefix + " " + header });

    /// Keeps exactly max(DefaultSlots, last non-empty slot + 1) slot lines, so the file
    /// always shows the default 20 slot lines for hand editing without growing a tail of
    /// empty lines. Comments stay where they are.
    private static List<string> Normalize(List<string> lines)
    {
        while (SlotCount(lines) > DefaultSlots)
        {
            var last = LineOfSlot(lines, SlotCount(lines) - 1);
            if (!string.IsNullOrWhiteSpace(lines[last])) break;
            lines.RemoveAt(last);
        }
        while (SlotCount(lines) < DefaultSlots) lines.Add("");
        return lines;
    }

    private static int SlotCount(List<string> lines) => lines.Count(l => !IsComment(l));

    private static int LineOfSlot(List<string> lines, int index)
    {
        var seen = -1;
        for (var i = 0; i < lines.Count; i++)
            if (!IsComment(lines[i]) && ++seen == index) return i;
        throw new ArgumentOutOfRangeException(nameof(index));
    }
}
