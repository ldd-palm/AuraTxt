namespace AuraTxt.Core.Services;

/// Line-level logic for one snippet-tab file (snippets/&lt;Tab&gt;.txt), see SPEC.md §5.12.
/// One snippet per line: every non-blank, non-comment line is an entry, numbered in file
/// order from 0. Blank lines and lines starting with `--//--` are ignored but kept in
/// place on write (so users can group entries with blank lines). Inside a line `\n` is a
/// newline and `\\` a literal backslash (so `\\n` is a literal `\n`). Pure functions over
/// the raw line list, so a write can re-read the file and change exactly one line without
/// clobbering edits made in an external editor.
public static class SnippetFile
{
    public const string CommentPrefix = "--//--";

    public static bool IsComment(string line) => line.StartsWith(CommentPrefix, StringComparison.Ordinal);

    private static bool IsEntry(string line) => !IsComment(line) && !string.IsNullOrWhiteSpace(line);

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

    /// Entry text -> one file line. An entry that would start with the comment prefix
    /// gets a leading `\` (`\--//--…`), or it would read back as a comment and vanish.
    public static string Escape(string value)
    {
        var line = value.Replace("\r\n", "\n").Replace('\r', '\n')
                        .Replace("\\", "\\\\").Replace("\n", "\\n");
        return IsComment(line) ? "\\" + line : line;
    }

    /// One file line -> entry text. Only `\n` and `\\` are escapes, plus a leading
    /// `\--//--` (an entry, not a comment — see Escape); any other backslash is kept
    /// literally (so a hand-typed `C:\temp` survives).
    public static string Unescape(string line)
    {
        if (!line.Contains('\\')) return line;
        var sb = new System.Text.StringBuilder(line.Length);
        var start = line.StartsWith("\\" + CommentPrefix, StringComparison.Ordinal) ? 1 : 0;
        for (var i = start; i < line.Length; i++)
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

    /// Decoded entry texts, in file order.
    public static List<string> GetEntries(IReadOnlyList<string> lines) =>
        lines.Where(IsEntry).Select(Unescape).ToList();

    /// Replaces entry `index`; a blank `value` deletes it. No-op if `index` doesn't exist.
    public static List<string> SetEntry(IReadOnlyList<string> lines, int index, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return DeleteEntry(lines, index);
        var result = lines.ToList();
        var line = LineOfEntry(result, index);
        if (line >= 0) result[line] = Escape(value);
        return result;
    }

    /// Inserts `value` as entry `index` (before the current entry `index`; at or past the
    /// end = after the last entry). A blank `value` inserts nothing.
    public static List<string> InsertEntry(IReadOnlyList<string> lines, int index, string value)
    {
        var result = lines.ToList();
        if (string.IsNullOrWhiteSpace(value)) return result;
        var line = LineOfEntry(result, Math.Max(0, index));
        if (line < 0)
        {
            var last = result.FindLastIndex(IsEntry);
            line = last >= 0 ? last + 1 : result.Count;
        }
        result.Insert(line, Escape(value));
        return result;
    }

    /// Removes entry `index`; later entries move up one. No-op if it doesn't exist.
    public static List<string> DeleteEntry(IReadOnlyList<string> lines, int index)
    {
        var result = lines.ToList();
        var line = LineOfEntry(result, index);
        if (line >= 0) result.RemoveAt(line);
        return result;
    }

    /// Swaps entry `index` with entry `index + delta` (-1 up, +1 down); comments and blank
    /// lines stay put. No-op if either entry doesn't exist.
    public static List<string> MoveEntry(IReadOnlyList<string> lines, int index, int delta)
    {
        var result = lines.ToList();
        int a = LineOfEntry(result, index), b = LineOfEntry(result, index + delta);
        if (a >= 0 && b >= 0) (result[a], result[b]) = (result[b], result[a]);
        return result;
    }

    /// Drag-and-drop reorder: moves entry `from` into gap `gap` — the gap just before entry
    /// `gap`, or after the last entry when `gap` equals the entry count. Only that line
    /// moves; blank lines and comments keep their place. Out of range, or dropping into the
    /// gap on either side of the entry itself, is a no-op.
    public static List<string> MoveEntryTo(IReadOnlyList<string> lines, int from, int gap)
    {
        var result = lines.ToList();
        var count  = result.Count(IsEntry);
        var src    = LineOfEntry(result, from);
        if (src < 0 || gap < 0 || gap > count || gap == from || gap == from + 1) return result;
        var dst = gap < count ? LineOfEntry(result, gap) : result.FindLastIndex(IsEntry) + 1;
        var line = result[src];
        result.RemoveAt(src);
        if (src < dst) dst--;
        result.Insert(dst, line);
        return result;
    }

    /// A new tab's file: just the explanatory comment.
    public static List<string> Template(string header) => new() { CommentPrefix + " " + header };

    /// File line of entry `index`, or -1.
    private static int LineOfEntry(List<string> lines, int index)
    {
        if (index < 0) return -1;
        var seen = -1;
        for (var i = 0; i < lines.Count; i++)
            if (IsEntry(lines[i]) && ++seen == index) return i;
        return -1;
    }
}
