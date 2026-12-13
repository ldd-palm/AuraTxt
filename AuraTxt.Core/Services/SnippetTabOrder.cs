namespace AuraTxt.Core.Services;

/// Pure list logic for the snippet-tab order (snippets/_order.txt), see SPEC.md §5.12.
/// Names compare case-insensitively, as Windows file names do.
public static class SnippetTabOrder
{
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;

    /// The tabs to show: names from `order` that still have a file (in order, first
    /// occurrence wins), then files missing from `order`, sorted by name. Result uses the
    /// file's own spelling.
    public static List<string> Reconcile(IEnumerable<string> order, IEnumerable<string> files)
    {
        var byName = new Dictionary<string, string>(Cmp);
        foreach (var f in files) byName.TryAdd(f, f);

        var result = new List<string>();
        var used = new HashSet<string>(Cmp);
        foreach (var name in order)
            if (byName.TryGetValue(name.Trim(), out var file) && used.Add(file)) result.Add(file);

        result.AddRange(byName.Values.Where(f => !used.Contains(f))
                                     .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase));
        return result;
    }

    /// Inserts `name` at `index` (clamped to the list).
    public static List<string> Insert(IReadOnlyList<string> tabs, string name, int index)
    {
        var result = tabs.ToList();
        result.Insert(Math.Clamp(index, 0, result.Count), name);
        return result;
    }

    /// Moves `name` by `delta` (-1 up, +1 down). No-op at either end or if absent.
    public static List<string> Move(IReadOnlyList<string> tabs, string name, int delta)
    {
        var result = tabs.ToList();
        var i = IndexOf(result, name);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= result.Count) return result;
        (result[i], result[j]) = (result[j], result[i]);
        return result;
    }

    public static List<string> Rename(IReadOnlyList<string> tabs, string oldName, string newName) =>
        tabs.Select(t => Cmp.Equals(t, oldName) ? newName : t).ToList();

    public static List<string> Remove(IReadOnlyList<string> tabs, string name) =>
        tabs.Where(t => !Cmp.Equals(t, name)).ToList();

    public static int IndexOf(IReadOnlyList<string> tabs, string name)
    {
        for (var i = 0; i < tabs.Count; i++)
            if (Cmp.Equals(tabs[i], name)) return i;
        return -1;
    }
}
