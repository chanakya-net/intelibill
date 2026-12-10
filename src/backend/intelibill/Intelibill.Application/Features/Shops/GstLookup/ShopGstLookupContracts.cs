using ErrorOr;

namespace Intelibill.Application.Features.Shops.GstLookup;

public abstract record ShopGstLookupResult;

public sealed record ShopGstLookupPending(int RetryAfterSeconds) : ShopGstLookupResult;

public sealed record ShopGstLookupPreview(
    string Gstin,
    string? LegalName,
    string? TradeName,
    string? Status,
    string? TaxpayerType,
    ShopGstLookupAddress? Address,
    bool? EInvoiceEnabled) : ShopGstLookupResult
{
    public Guid LookupId { get; init; }
}

public sealed record ShopGstLookupAddress(string? Full, string? City, string? District, string? State, string StateCode, string? Pincode);

public abstract record ExternalShopGstLookup
{
    public sealed record Pending(int RetryAfterSeconds) : ExternalShopGstLookup;

    public sealed record Found(ShopGstLookupPreview Preview, string Provider, string ResponseJson) : ExternalShopGstLookup;
}

public interface IExternalShopGstLookup
{
    Task<ErrorOr<ExternalShopGstLookup>> LookupAsync(string gstin, CancellationToken ct);
}

public sealed record ShopGstLookupDraft(
    Guid UserId,
    Guid SessionId,
    string Gstin,
    string Provider,
    DateTimeOffset RetrievedAt,
    string ResponseJson)
{
    public PartyGstLookupScope? PartyScope { get; init; }
    public Guid? SourceShopId { get; init; }
    public string? LegalName { get; init; }
}

public enum GstLookupPartyType { Customer, Supplier }

public sealed record PartyGstLookupScope(Guid ShopId, GstLookupPartyType PartyType);

public interface IShopGstLookupDrafts
{
    bool TryStore(Guid lookupId, ShopGstLookupDraft draft);
    ShopGstLookupDraft? Find(Guid lookupId, Guid userId, Guid sessionId);
    void Remove(Guid lookupId);
}
