using Intelibill.Domain.Entities;

namespace Intelibill.Domain.Unit.Tests.Entities;

public class HsnCacheTests
{
    [Fact]
    public void Create_WithOnePair_StoresTheProductNameAndThePair()
    {
        var cache = HsnCache.Create("Paracetamol", [new HsnSuggestion("30049069", 5m)]);

        Assert.Equal("Paracetamol", cache.ProductName);
        var suggestion = Assert.Single(cache.Suggestions);
        Assert.Equal("30049069", suggestion.HsnCode);
        Assert.Equal(5m, suggestion.GstRate);
    }

    [Fact]
    public void Create_WithSeveralPairs_KeepsThemInTheGivenOrder()
    {
        var suggestions = new List<HsnSuggestion>
        {
            new("10063020", 5m),
            new("10063020", 0m),
            new("10063090", 0.25m)
        };

        var cache = HsnCache.Create("Basmati rice", suggestions);

        Assert.Equal(suggestions, cache.Suggestions);
    }

    [Fact]
    public void Create_CopiesThePairs_SoLaterChangesToTheSourceListDoNotReachTheEntry()
    {
        var suggestions = new List<HsnSuggestion> { new("84713010", 18m) };

        var cache = HsnCache.Create("Laptop", suggestions);
        suggestions.Add(new HsnSuggestion("84713090", 18m));

        Assert.Single(cache.Suggestions);
    }

    [Fact]
    public void Create_SetsCachedAtToNow()
    {
        var before = DateTime.UtcNow.AddSeconds(-1);

        var cache = HsnCache.Create("Paracetamol", [new HsnSuggestion("30049069", 5m)]);

        var after = DateTime.UtcNow.AddSeconds(1);
        Assert.True(cache.CachedAt >= before && cache.CachedAt <= after);
    }
}
