using AuraTxt.Core.Util;
using Xunit;

namespace AuraTxt.Core.Tests.Util;

public class HtmlTextTests
{
    [Fact]
    public void ToPlainText_BlocksAndBreaksBecomeLines_TagsDropped_EntitiesDecoded()
    {
        var html = "<h2>hel&middot;lo</h2><ul><li>greeting &amp; <b>hi</b></li><li>a<br/>b</li></ul>";
        Assert.Equal("hel·lo\ngreeting & hi\na\nb", HtmlText.ToPlainText(html));
    }

    [Fact]
    public void ToPlainText_CollapsesSpacesAndKeepsAtMostOneBlankLine()
    {
        var html = "<p>  one   two </p>\n\n\n\n<p>three</p>";
        Assert.Equal("one two\n\nthree", HtmlText.ToPlainText(html));
    }
}
