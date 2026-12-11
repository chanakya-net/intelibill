namespace Intelibill.Domain.Entities;

public sealed class PartyGstLookupSnapshot
{
    public Guid Id { get; private set; }
    public Guid ShopId { get; private set; }
    public Guid? CustomerId { get; private set; }
    public Guid? SupplierId { get; private set; }
    public string Gstin { get; private set; } = string.Empty;
    public string Provider { get; private set; } = string.Empty;
    public DateTimeOffset RetrievedAt { get; private set; }
    public string ResponseJson { get; private set; } = string.Empty;

    private PartyGstLookupSnapshot()
    {
    }

    private PartyGstLookupSnapshot(
        Guid lookupId,
        Guid shopId,
        string gstin,
        string provider,
        DateTimeOffset retrievedAt,
        string responseJson)
    {
        Id = lookupId;
        ShopId = shopId;
        Gstin = gstin;
        Provider = provider;
        RetrievedAt = retrievedAt;
        ResponseJson = responseJson;
    }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public static PartyGstLookupSnapshot ForCustomer(
        Guid lookupId,
        Guid shopId,
        Guid customerId,
        string gstin,
        string provider,
        DateTimeOffset retrievedAt,
        string responseJson) =>
#pragma warning restore IB1004
        new(lookupId, shopId, gstin, provider, retrievedAt, responseJson) { CustomerId = customerId };

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public static PartyGstLookupSnapshot ForSupplier(
        Guid lookupId,
        Guid shopId,
        Guid supplierId,
        string gstin,
        string provider,
        DateTimeOffset retrievedAt,
        string responseJson) =>
#pragma warning restore IB1004
        new(lookupId, shopId, gstin, provider, retrievedAt, responseJson) { SupplierId = supplierId };
}
