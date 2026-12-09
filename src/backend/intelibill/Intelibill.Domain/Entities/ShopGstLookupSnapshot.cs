namespace Intelibill.Domain.Entities;

public sealed class ShopGstLookupSnapshot
{
    public Guid ShopId { get; private set; }
    public string Gstin { get; private set; } = string.Empty;
    public string Provider { get; private set; } = string.Empty;
    public DateTimeOffset RetrievedAt { get; private set; }
    public string ResponseJson { get; private set; } = string.Empty;

    private ShopGstLookupSnapshot()
    {
    }

    internal static ShopGstLookupSnapshot Create(
        Guid shopId,
        string gstin,
        string provider,
        DateTimeOffset retrievedAt,
        string responseJson) =>
        new()
        {
            ShopId = shopId,
            Gstin = gstin,
            Provider = provider,
            RetrievedAt = retrievedAt,
            ResponseJson = responseJson,
        };
}
