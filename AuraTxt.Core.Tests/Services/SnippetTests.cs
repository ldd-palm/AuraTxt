using AuraTxt.Core.Services;
using Xunit;

namespace AuraTxt.Core.Tests.Services;

public class SnippetFileTests
{
    private const string C = SnippetFile.CommentPrefix;

    [Theory]
    [InlineData("a\nb", @"a\nb")]
    [InlineData("a\r\nb", @"a\nb")]
    [InlineData(@"C:\dir", @"C:\\dir")]
    [InlineData(@"literal \n", @"literal \\n")]
    public void Escape_Unescape_RoundTrip(string value, string line)
    {
        Assert.Equal(line, SnippetFile.Escape(value));
        Assert.Equal(value.Replace("\r\n", "\n"), SnippetFile.Unescape(line));
    }

    [Fact]
    public void Unescape_KeepsUnknownBackslashSequences()
    {
        Assert.Equal(@"C:\temp\", SnippetFile.Unescape(@"C:\temp\"));
    }

    [Fact]
    public void GetSlots_SkipsComments_EmptyLinesAreEmptySlots_PadsTo20()
    {
        var slots = SnippetFile.GetSlots([C + " header", "a", "", C + " mid", @"b\nc"]);
        Assert.Equal(20, slots.Count);
        Assert.Equal(["a", "", "b\nc"], slots.Take(3));
        Assert.All(slots.Skip(3), s => Assert.Equal("", s));
    }

    [Fact]
    public void GetSlots_MoreThan20Lines_ShowsAll()
    {
        var lines = Enumerable.Range(0, 25).Select(i => $"s{i}").ToList();
        var slots = SnippetFile.GetSlots(lines);
        Assert.Equal(25, slots.Count);
        Assert.Equal("s24", slots[24]);
    }

    [Fact]
    public void SplitLines_HandlesCrlfLfAndBom()
    {
        Assert.Equal(["a", "b", "c"], SnippetFile.SplitLines("\uFEFFa\r\nb\nc\r\n"));
        Assert.Equal(["a", ""], SnippetFile.SplitLines("a\n\n"));
    }

    [Fact]
    public void SetSlot_ReplacesOnlyThatLine_KeepsComments()
    {
        var lines = SnippetFile.SetSlot([C + " h", "a", C + " mid", "b"], 1, "x\ny");
        Assert.Equal([C + " h", "a", C + " mid", @"x\ny"], lines.Take(4));
        Assert.Equal(20, SnippetFile.GetSlots(lines).Count);
    }

    [Fact]
    public void SetSlot_PastEnd_AppendsEmptySlots()
    {
        var lines = SnippetFile.SetSlot(SnippetFile.Template("h"), 22, "z");
        var slots = SnippetFile.GetSlots(lines);
        Assert.Equal(23, slots.Count);
        Assert.Equal("z", slots[22]);
    }

    [Fact]
    public void DeleteSlot_LaterSlotsMoveUp_StillPaddedTo20()
    {
        var lines = SnippetFile.DeleteSlot([C + " h", "a", "b", "c"], 1);
        var slots = SnippetFile.GetSlots(lines);
        Assert.Equal(["a", "c", ""], slots.Take(3));
        Assert.Equal(20, lines.Count(l => !SnippetFile.IsComment(l)));
    }

    [Fact]
    public void DeleteSlot_TrimsTrailingEmptyLinesBeyond20()
    {
        var lines = new List<string> { C };
        lines.AddRange(Enumerable.Range(0, 21).Select(i => i == 20 ? "last" : ""));
        var result = SnippetFile.DeleteSlot(lines, 20);
        Assert.Equal(20, result.Count(l => !SnippetFile.IsComment(l)));
    }

    [Fact]
    public void MoveSlot_SwapsNeighbours_KeepsComments()
    {
        var lines = SnippetFile.MoveSlot([C + " h", "a", C + " mid", "b", "c"], 1, -1);
        Assert.Equal([C + " h", "b", C + " mid", "a", "c"], lines.Take(5));
        Assert.Equal(["b", "a", "c"], SnippetFile.GetSlots(SnippetFile.MoveSlot(["a", "b", "c"], 0, +1)).Take(3));
    }

    [Fact]
    public void MoveSlot_AboveFirst_IsNoOp_PastEnd_GrowsOnlyIfNonEmpty()
    {
        Assert.Equal("a", SnippetFile.GetSlots(SnippetFile.MoveSlot(["a"], 0, -1))[0]);
        Assert.Equal(20, SnippetFile.GetSlots(SnippetFile.MoveSlot(SnippetFile.Template("h"), 19, +1)).Count);
        var filled = SnippetFile.SetSlot(SnippetFile.Template("h"), 19, "x");
        var slots = SnippetFile.GetSlots(SnippetFile.MoveSlot(filled, 19, +1));
        Assert.Equal(21, slots.Count);
        Assert.Equal("x", slots[20]);
    }

    [Fact]
    public void Template_IsHeaderPlus20EmptyLines()
    {
        var t = SnippetFile.Template("help");
        Assert.Equal(C + " help", t[0]);
        Assert.Equal(21, t.Count);
        Assert.All(t.Skip(1), l => Assert.Equal("", l));
    }
}

public class SnippetTabOrderTests
{
    [Fact]
    public void Reconcile_OrderFirst_UnlistedFilesSortedAfter_MissingIgnored()
    {
        var tabs = SnippetTabOrder.Reconcile(["B", "gone", "a"], ["A", "B", "z", "c"]);
        Assert.Equal(["B", "A", "c", "z"], tabs);
    }

    [Fact]
    public void Reconcile_DuplicateOrderEntriesCountOnce()
    {
        Assert.Equal(["a", "b"], SnippetTabOrder.Reconcile(["a", "A", "b"], ["a", "b"]));
    }

    [Theory]
    [InlineData(0, new[] { "n", "a", "b" })]
    [InlineData(2, new[] { "a", "b", "n" })]
    [InlineData(99, new[] { "a", "b", "n" })]
    public void Insert_AtPosition(int index, string[] expected)
    {
        Assert.Equal(expected, SnippetTabOrder.Insert(["a", "b"], "n", index));
    }

    [Fact]
    public void Move_SwapsNeighbours_NoOpAtEnds()
    {
        Assert.Equal(["b", "a", "c"], SnippetTabOrder.Move(["a", "b", "c"], "b", -1));
        Assert.Equal(["a", "b", "c"], SnippetTabOrder.Move(["a", "b", "c"], "a", -1));
        Assert.Equal(["a", "b", "c"], SnippetTabOrder.Move(["a", "b", "c"], "c", +1));
    }

    [Fact]
    public void Rename_KeepsPosition()
    {
        Assert.Equal(["a", "X", "c"], SnippetTabOrder.Rename(["a", "b", "c"], "B", "X"));
    }
}

public class SnippetStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "auratxt-snip-" + Guid.NewGuid().ToString("N"));
    private SnippetStore Store => new(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void ListTabs_CreatesDir_SkipsUnderscoreFiles()
    {
        Assert.Empty(Store.ListTabs());
        File.WriteAllText(Path.Combine(_dir, "b.txt"), "");
        File.WriteAllText(Path.Combine(_dir, "a.txt"), "");
        File.WriteAllText(Path.Combine(_dir, "_notes.txt"), "");
        Assert.Equal(["a", "b"], Store.ListTabs());
    }

    [Fact]
    public void CreateTab_InsertsAtPosition_AndWritesTemplate()
    {
        Store.CreateTab("one", 0, "help");
        Store.CreateTab("three", 1, "help");
        Store.CreateTab("two", 1, "help");
        Assert.Equal(["one", "two", "three"], Store.ListTabs());
        Assert.Equal(20, Store.ReadSlots("two")!.Count);
        Assert.StartsWith(SnippetFile.CommentPrefix + " help", File.ReadAllText(Store.PathOf("two")));
    }

    [Fact]
    public void CreateTab_ExistingFile_Throws()
    {
        Store.CreateTab("a", 0, "h");
        Assert.Throws<IOException>(() => Store.CreateTab("a", 0, "h"));
    }

    [Fact]
    public void SetSlot_RereadsFile_KeepsExternalEdits()
    {
        Store.CreateTab("t", 0, "h");
        // External editor writes slot 0 after the tab was created.
        File.WriteAllText(Store.PathOf("t"), SnippetFile.CommentPrefix + " h\r\nexternal\r\n");
        Store.SetSlot("t", 1, "mine");
        Assert.Equal(["external", "mine"], Store.ReadSlots("t")!.Take(2));
    }

    [Fact]
    public void DeleteSlot_ShiftsUp()
    {
        Store.CreateTab("t", 0, "h");
        Store.SetSlot("t", 0, "a");
        Store.SetSlot("t", 1, "b");
        Store.DeleteSlot("t", 0);
        Assert.Equal("b", Store.ReadSlots("t")![0]);
    }

    [Fact]
    public void RenameTab_KeepsPosition_MoveTabSwaps()
    {
        Store.CreateTab("a", 0, "h");
        Store.CreateTab("b", 1, "h");
        Store.CreateTab("c", 2, "h");
        Store.RenameTab("b", "B2");
        Assert.Equal(["a", "B2", "c"], Store.ListTabs());
        Store.MoveTab("c", -1);
        Assert.Equal(["a", "c", "B2"], Store.ListTabs());
    }

    [Fact]
    public void ReadSlots_MissingFile_ReturnsNull()
    {
        Assert.Null(Store.ReadSlots("nope"));
    }

    [Theory]
    [InlineData("", SnippetStore.NameError.Invalid)]
    [InlineData(" pad", SnippetStore.NameError.Invalid)]
    [InlineData("_x", SnippetStore.NameError.Invalid)]
    [InlineData("a/b", SnippetStore.NameError.Invalid)]
    [InlineData("a?", SnippetStore.NameError.Invalid)]
    [InlineData("dot.", SnippetStore.NameError.Invalid)]
    [InlineData("EXISTING", SnippetStore.NameError.Exists)]
    [InlineData("地址", SnippetStore.NameError.None)]
    public void Validate(string name, SnippetStore.NameError expected)
    {
        Store.CreateTab("existing", 0, "h");
        Assert.Equal(expected, Store.Validate(name));
    }

    [Fact]
    public void Validate_CaseOnlyRenameOfSelf_IsAllowed()
    {
        Store.CreateTab("abc", 0, "h");
        Assert.Equal(SnippetStore.NameError.None, Store.Validate("ABC", exceptName: "abc"));
    }
}
