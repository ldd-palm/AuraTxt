using AuraTxt.Core.Adapters;
using AuraTxt.Core.Models;
using AuraTxt.Core.Services;
using Xunit;

namespace AuraTxt.Core.Tests.Adapters;

public class AdapterRegistryTests
{
    [Theory]
    [InlineData("openai_compatible", "openai_compatible")]
    [InlineData("generic",           "openai_compatible")]
    [InlineData("NIM",               "openai_compatible")]
    [InlineData("gemini_native",     "gemini_native")]
    [InlineData("Gemini",            "gemini_native")]
    public void Normalise_MapsAliasesToCanonicalNames(string input, string expected)
        => Assert.Equal(expected, AdapterRegistry.Normalise(input));

    [Theory]
    [InlineData("typo")]
    [InlineData("")]
    public void UnknownType_FailsTheSameWayEverywhere(string type)
    {
        Assert.Throws<ArgumentException>(() => AdapterRegistry.Normalise(type));
        Assert.Throws<ArgumentException>(() => AdapterRegistry.Get(type));
        ProfileService.EnsureScaffold();
        Assert.Throws<ArgumentException>(() =>
            ProfileService.Resolve(new ModelEntry { TargetModel = "gpt-4o" }, type));
    }
}
