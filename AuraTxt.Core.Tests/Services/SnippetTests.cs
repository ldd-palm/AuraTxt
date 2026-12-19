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
    public void SplitLines_HandlesCrlfLfAndBom()
    {
        Assert.Equal(["a", "b", "c"], SnippetFile.SplitLines("\uFEFFa\r\nb\nc\r\n"));
        Assert.Equal(["a", ""], SnippetFile.SplitLines("a\n\n"));
    }

    [Fact]
    public void GetEntries_SkipsCommentsAndBlankLines()
    {
        Assert.Equal(["a", "b\nc"], SnippetFile.GetEntries([C + " header", "a", "", "   ", C + " mid", @"b\nc"]));
    }

    [Fact]
    public void GetEntries_OldTwentyBlankLineFile_IsEmpty()
    {
        var old = new List<string> { C + " h" };
        old.AddRange(Enumerable.Repeat("", 20));
        Assert.Empty(SnippetFile.GetEntries(old));
    }

    [Fact]
    public void SetEntry_ReplacesOnlyThatLine_KeepsCommentsAndBlanks()
    {
        var lines = SnippetFile.SetEntry([C + " h", "a", "", C + " mid", "b"], 1, "x\ny");
        Assert.Equal([C + " h", "a", "", C + " mid", @"x\ny"], lines);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void SetEntry_Blank_DeletesTheEntry(string blank)
    {
        Assert.Equal(["a", "c"], SnippetFile.SetEntry(["a", "b", "c"], 1, blank));
    }

    [Fact]
    public void SetEntry_MissingIndex_IsNoOp()
    {
        Assert.Equal(["a"], SnippetFile.SetEntry(["a"], 5, "x"));
    }

    [Theory]
    [InlineData(0, new[] { C, "n", "a", "", "b", C + " tail" })]
    [InlineData(1, new[] { C, "a", "", "n", "b", C + " tail" })]
    [InlineData(2, new[] { C, "a", "", "b", "n", C + " tail" })]
    [InlineData(9, new[] { C, "a", "", "b", "n", C + " tail" })]
    public void InsertEntry_BeforeIndex_OrAfterLastEntry(int index, string[] expected)
    {
        Assert.Equal(expected, SnippetFile.InsertEntry([C, "a", "", "b", C + " tail"], index, "n"));
    }

    [Fact]
    public void InsertEntry_IntoEmptyFile_AppendsAfterHeader_BlankInsertsNothing()
    {
        Assert.Equal([C + " h", "n"], SnippetFile.InsertEntry(SnippetFile.Template("h"), 0, "n"));
        Assert.Equal([C + " h"], SnippetFile.InsertEntry(SnippetFile.Template("h"), 0, " "));
    }

    [Fact]
    public void DeleteEntry_LaterEntriesMoveUp_BlanksStay()
    {
        Assert.Equal(["a", "", "c"], SnippetFile.DeleteEntry(["a", "", "b", "c"], 1));
    }

    [Fact]
    public void MoveEntry_SwapsNeighbours_SkippingBlanksAndComments()
    {
        Assert.Equal([C + " h", "b", "", C + " mid", "a"], SnippetFile.MoveEntry([C + " h", "a", "", C + " mid", "b"], 0, +1));
    }

    [Fact]
    public void MoveEntry_PastEitherEnd_IsNoOp()
    {
        Assert.Equal(["a", "b"], SnippetFile.MoveEntry(["a", "b"], 0, -1));
        Assert.Equal(["a", "b"], SnippetFile.MoveEntry(["a", "b"], 1, +1));
    }

    [Fact]
    public void Template_IsJustTheHeader()
    {
        Assert.Equal([C + " help"], SnippetFile.Template("help"));
    }

    [Theory]
    [InlineData("--//--Hello")]          // would read back as a comment and vanish (M7)
    [InlineData("--//-- two\nlines")]
    [InlineData("\\--//--literal")]      // a real leading backslash survives too
    [InlineData("a --//-- b")]           // prefix only matters at the start
    public void EntryStartingWithCommentPrefix_RoundTrips(string value)
    {
        var lines = SnippetFile.SetEntry([C + " header", "old"], 0, value);
        Assert.Equal([value], SnippetFile.GetEntries(lines));
    }

    [Fact]
    public void HandWrittenComment_IsStillAComment()
    {
        Assert.Empty(SnippetFile.GetEntries([C + "note", C + " note 2"]));
    }

    // Drag-and-drop reorder: entry `from` goes into gap `gap` (the gap before entry `gap`;
    // gap == count is the end). Only that line moves — blank lines and comments stay put.
    [Theory]
    [InlineData(0, 3, "B,C,A")]   // down to the end
    [InlineData(2, 0, "C,A,B")]   // up to the start
    [InlineData(0, 2, "B,A,C")]   // down one
    [InlineData(2, 1, "A,C,B")]   // up one
    [InlineData(1, 1, "A,B,C")]   // its own gap: no-op
    [InlineData(1, 2, "A,B,C")]   // the gap right after it: no-op
    public void MoveEntryTo_MovesIntoTheGap(int from, int gap, string expected)
    {
        var lines = SnippetFile.MoveEntryTo([C + " h", "A", "", "B", C + " note", "C", ""], from, gap);
        Assert.Equal(expected.Split(','), SnippetFile.GetEntries(lines));
    }

    [Fact]
    public void MoveEntryTo_LeavesBlankLinesAndCommentsInPlace()
    {
        var lines = SnippetFile.MoveEntryTo([C + " h", "A", "", "B", C + " note", "C"], 0, 3);
        Assert.Equal([C + " h", "", "B", C + " note", "C", "A"], lines);
    }

    [Fact]
    public void MoveEntryTo_OutOfRange_IsNoOp()
    {
        string[] lines = ["A", "B"];
        Assert.Equal(lines, SnippetFile.MoveEntryTo(lines, 5, 0));
        Assert.Equal(lines, SnippetFile.MoveEntryTo(lines, 0, 9));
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
    public void CreateTab_InsertsAtPosition_AndWritesHeaderOnly()
    {
        Store.CreateTab("one", 0, "help");
        Store.CreateTab("three", 1, "help");
        Store.CreateTab("two", 1, "help");
        Assert.Equal(["one", "two", "three"], Store.ListTabs());
        Assert.Empty(Store.ReadEntries("two")!);
        Assert.Equal(SnippetFile.CommentPrefix + " help\r\n", File.ReadAllText(Store.PathOf("two")));
    }

    [Fact]
    public void CreateTab_ExistingFile_Throws()
    {
        Store.CreateTab("a", 0, "h");
        Assert.Throws<IOException>(() => Store.CreateTab("a", 0, "h"));
    }

    [Fact]
    public void InsertEntry_RereadsFile_KeepsExternalEdits()
    {
        Store.CreateTab("t", 0, "h");
        // External editor writes an entry after the tab was created.
        File.WriteAllText(Store.PathOf("t"), SnippetFile.CommentPrefix + " h\r\nexternal\r\n");
        Store.InsertEntry("t", 1, "mine");
        Assert.Equal(["external", "mine"], Store.ReadEntries("t")!);
    }

    [Fact]
    public void SetDeleteMove_Entries()
    {
        Store.CreateTab("t", 0, "h");
        Store.InsertEntry("t", 0, "a");
        Store.InsertEntry("t", 1, "b");
        Store.InsertEntry("t", 2, "c");
        Store.SetEntry("t", 1, "B");
        Store.MoveEntry("t", 2, -1);
        Assert.Equal(["a", "c", "B"], Store.ReadEntries("t")!);
        Store.DeleteEntry("t", 0);
        Assert.Equal(["c", "B"], Store.ReadEntries("t")!);
        Store.SetEntry("t", 0, "");
        Assert.Equal(["B"], Store.ReadEntries("t")!);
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
    public void ReadEntries_MissingFile_ReturnsNull()
    {
        Assert.Null(Store.ReadEntries("nope"));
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

    // H1: the window writes by entry index from when it loaded the file. If the file changed
    // on disk since, that index may point at a different entry — refuse instead of guessing.

    private string Seed(params string[] lines)
    {
        if (!File.Exists(Store.PathOf("t"))) Store.CreateTab("t", 0, "h");
        File.WriteAllText(Store.PathOf("t"), SnippetFile.JoinLines(lines));
        return File.ReadAllText(Store.PathOf("t"));
    }

    [Theory]
    [InlineData("X,A,B")]   // a line inserted above (the review's repro)
    [InlineData("B")]     // an earlier line deleted
    [InlineData("B,A")]   // reordered
    [InlineData("A,B,B")] // a duplicate added
    public void Writes_RefuseWhenTheFileChangedSinceLoad(string onDiskNow)
    {
        Seed("A", "B");
        var loaded = Store.ReadEntries("t")!;          // what the window shows: A, B
        var disk = Seed(onDiskNow.Split(','));                    // an external editor changes the file

        Assert.Throws<SnippetConflictException>(() => Store.SetEntry("t", 1, "B2", loaded));
        Assert.Throws<SnippetConflictException>(() => Store.InsertEntry("t", 1, "N", loaded));
        Assert.Throws<SnippetConflictException>(() => Store.DeleteEntry("t", 1, loaded));
        Assert.Throws<SnippetConflictException>(() => Store.MoveEntry("t", 1, -1, loaded));
        Assert.Equal(disk, File.ReadAllText(Store.PathOf("t")));   // file untouched
    }

    [Fact]
    public void Writes_TrimBlankLinesAtStartAndEnd_KeepThoseInBetween()
    {
        // e.g. the 20 empty slots an old-format file still carries at the end
        Seed("", "  ", SnippetFile.CommentPrefix + " h", "A", "", "B", "", " ", "", "");

        Store.SetEntry("t", 0, "A2");

        Assert.Equal(SnippetFile.JoinLines([SnippetFile.CommentPrefix + " h", "A2", "", "B"]),
                     File.ReadAllText(Store.PathOf("t")));
    }

    [Fact]
    public void Writes_GoThrough_WhenOnlyCommentsOrBlankLinesChanged()
    {
        Seed("A", "B");
        var loaded = Store.ReadEntries("t")!;
        Seed(SnippetFile.CommentPrefix + " note", "A", "", "B");   // entries themselves unchanged

        Store.SetEntry("t", 1, "B2", loaded);

        Assert.Equal(["A", "B2"], Store.ReadEntries("t"));
    }
}
