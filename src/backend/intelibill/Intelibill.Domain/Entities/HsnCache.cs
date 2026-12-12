using Intelibill.Domain.Common;

namespace Intelibill.Domain.Entities;

/// <summary>One HSN code a product can be classified under, with the total GST rate in percent.</summary>
public sealed record HsnSuggestion(string HsnCode, decimal GstRate);

public sealed class HsnCache : BaseEntity
{
    public const int MaxProductNameLength = 500;

    public string ProductName { get; private set; } = string.Empty;

    /// <summary>Most likely classification first.</summary>
    public List<HsnSuggestion> Suggestions { get; private set; } = [];

    public DateTime CachedAt { get; private set; }

    private HsnCache() { }

    public static HsnCache Create(string productName, IReadOnlyList<HsnSuggestion> suggestions)
    {
        return new HsnCache
        {
            ProductName = productName,
            Suggestions = [.. suggestions],
            CachedAt = DateTime.UtcNow,
        };
    }
}
