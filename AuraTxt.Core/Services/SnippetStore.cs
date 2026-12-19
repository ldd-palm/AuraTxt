using System.Text;

namespace AuraTxt.Core.Services;

/// The snippet-tab directory (AppContext.BaseDirectory/snippets), see SPEC.md §5.12.
/// Every tab is a `<Name>.txt` file in it; `_order.txt` holds the tab order. Nothing is
/// cached: each read goes to disk and each write re-reads first, so edits made in an
/// external editor in between are never overwritten.
public sealed class SnippetStore
{
    public const string OrderFileName = "_order.txt";
    private const string OrderHeader =
        SnippetFile.CommentPrefix + " AuraTxt snippet tab order, one tab name per line.";

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public enum NameError { None, Invalid, Exists }

    public string Directory { get; }

    public SnippetStore(string directory) => Directory = directory;

    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "snippets");

    public string PathOf(string name) => Path.Combine(Directory, name + ".txt");

    /// Tab names in display order. Creates the directory if it doesn't exist yet.
    public List<string> ListTabs()
    {
        System.IO.Directory.CreateDirectory(Directory);
        var files = System.IO.Directory.EnumerateFiles(Directory, "*.txt")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(n => !string.IsNullOrEmpty(n) && !n!.StartsWith('_'))
            .Select(n => n!);
        return SnippetTabOrder.Reconcile(ReadOrder(), files);
    }

    /// The tab's entry texts, or null if its file is gone or unreadable.
    public List<string>? ReadEntries(string name)
    {
        try { return SnippetFile.GetEntries(ReadLines(PathOf(name))); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    // The entry operations address entries by index. `expected` is the entry list the
    // caller's index refers to (what the window loaded); when given and the file's entries
    // no longer match it — e.g. a line was inserted above in an external editor — the index
    // may point at a different entry, so nothing is written and SnippetConflictException is
    // thrown. Changes to comments or blank lines alone don't count.

    /// Replaces entry `index`; a blank value deletes it.
    public void SetEntry(string name, int index, string value, IReadOnlyList<string>? expected = null) =>
        Update(name, expected, l => SnippetFile.SetEntry(l, index, value));

    public void InsertEntry(string name, int index, string value, IReadOnlyList<string>? expected = null) =>
        Update(name, expected, l => SnippetFile.InsertEntry(l, index, value));

    public void DeleteEntry(string name, int index, IReadOnlyList<string>? expected = null) =>
        Update(name, expected, l => SnippetFile.DeleteEntry(l, index));

    public void MoveEntry(string name, int index, int delta, IReadOnlyList<string>? expected = null) =>
        Update(name, expected, l => SnippetFile.MoveEntry(l, index, delta));

    /// Moves entry `from` into gap `gap` (see SnippetFile.MoveEntryTo).
    public void MoveEntryTo(string name, int from, int gap, IReadOnlyList<string>? expected = null) =>
        Update(name, expected, l => SnippetFile.MoveEntryTo(l, from, gap));

    /// Re-read, check, change, write back — never from a cached copy.
    private void Update(string name, IReadOnlyList<string>? expected, Func<List<string>, List<string>> change)
    {
        var lines = ReadLines(PathOf(name));
        if (expected is not null && !SnippetFile.GetEntries(lines).SequenceEqual(expected))
            throw new SnippetConflictException(name);
        WriteLines(PathOf(name), change(lines));
    }

    /// Creates `<name>.txt` from the template and inserts the tab at `position` (index
    /// among the snippet tabs). `header` is the file's explanatory comment text.
    public void CreateTab(string name, int position, string header)
    {
        System.IO.Directory.CreateDirectory(Directory);
        using (var fs = new FileStream(PathOf(name), FileMode.CreateNew))
        {
            var bytes = Utf8NoBom.GetBytes(SnippetFile.JoinLines(SnippetFile.Template(header)));
            fs.Write(bytes);
        }
        WriteOrder(SnippetTabOrder.Insert(SnippetTabOrder.Remove(ListTabs(), name), name, position));
    }

    /// Renames the file (throws IOException if it's locked) and keeps its place in the order.
    public void RenameTab(string oldName, string newName)
    {
        var tabs = ListTabs();
        File.Move(PathOf(oldName), PathOf(newName));
        WriteOrder(SnippetTabOrder.Rename(tabs, oldName, newName));
    }

    public void MoveTab(string name, int delta) =>
        WriteOrder(SnippetTabOrder.Move(ListTabs(), name, delta));

    /// Rewrites the order file from the current files — call after a tab's file was
    /// deleted (the app sends it to the Recycle Bin itself).
    public void SaveOrder() => WriteOrder(ListTabs());

    /// Validates a tab name typed by the user. `exceptName` is the tab being renamed (so
    /// a case-only rename isn't reported as a clash).
    public NameError Validate(string name, string? exceptName = null)
    {
        var n = name.Trim();
        if (n.Length == 0 || n.Length > 64 || n != name
            || n.StartsWith('_') || n.StartsWith('.') || n.EndsWith('.')
            || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return NameError.Invalid;
        var clash = ListTabs().Any(t => string.Equals(t, n, StringComparison.OrdinalIgnoreCase)
                                     && !string.Equals(t, exceptName, StringComparison.OrdinalIgnoreCase));
        return clash ? NameError.Exists : NameError.None;
    }

    private List<string> ReadOrder()
    {
        var path = Path.Combine(Directory, OrderFileName);
        if (!File.Exists(path)) return new();
        try
        {
            return ReadLines(path).Where(l => !SnippetFile.IsComment(l) && l.Trim().Length > 0)
                                  .Select(l => l.Trim()).ToList();
        }
        catch (IOException) { return new(); }
    }

    private void WriteOrder(IEnumerable<string> tabs) =>
        WriteLines(Path.Combine(Directory, OrderFileName), tabs.Prepend(OrderHeader));

    private static List<string> ReadLines(string path) =>
        SnippetFile.SplitLines(File.ReadAllText(path, Encoding.UTF8));

    /// Every write drops blank lines at the start and end of the file (leftovers such as an
    /// old-format file's 20 empty slots); blank lines between entries stay, they're the
    /// user's grouping.
    private static void WriteLines(string path, IEnumerable<string> lines)
    {
        var list  = lines.ToList();
        var first = list.FindIndex(l => !string.IsNullOrWhiteSpace(l));
        var kept  = first < 0 ? [] : list.GetRange(first, list.FindLastIndex(l => !string.IsNullOrWhiteSpace(l)) - first + 1);
        File.WriteAllText(path, SnippetFile.JoinLines(kept), Utf8NoBom);
    }
}

/// A snippet tab file changed on disk since the caller loaded it, so an index-based write
/// was refused (see SnippetStore.SetEntry). Derives from IOException so existing
/// file-error handling still catches it.
public sealed class SnippetConflictException(string tab)
    : IOException($"Snippet tab '{tab}' was changed outside AuraTxt.");
