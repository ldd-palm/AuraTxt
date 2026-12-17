using AuraTxt.Core.Models;
using AuraTxt.Core.Services;
using AuraTxt.Core.Util;
using Xunit;

namespace AuraTxt.Core.Tests.Util;

public class StripPatternTests
{
    [Theory]
    [InlineData("<think>...</think>")]
    [InlineData("<|begin|>...<|end|>")]
    public void Valid(string pattern) => Assert.Null(StripPattern.Error(pattern));

    [Theory]
    [InlineData("...")]            // both tags empty — used to hang TagStripFilter.Feed
    [InlineData("<think>...")]     // empty close
    [InlineData("...</think>")]    // empty open
    [InlineData("<think></think>")] // no separator
    public void Invalid(string pattern) => Assert.NotNull(StripPattern.Error(pattern));

    [Fact]
    public void Filter_RejectsAnEmptyTagInsteadOfLoopingForever()
        => Assert.Throws<ArgumentException>(() => new TagStripFilter(["..."]));

    [Fact]
    public void Loader_DropsInvalidPatterns_AndReportsThem()
    {
        var p = new ProfileFile { Id = "x", StripPatterns = ["<think>...</think>", "...", "<a>..."] };
        var issues = new List<string>();

        ProfileService.DropInvalidStripPatterns(p, issues);

        Assert.Equal(["<think>...</think>"], p.StripPatterns);
        Assert.Equal(2, issues.Count);
        Assert.All(issues, i => Assert.Contains("\"x\"", i));
    }
}
