using System.Text.Json.Serialization;

namespace Intelibill.Shared.Contracts.V1;

public static class BillingLookupsV1
{
    public const string History = "billing.checkout.history";
    public const int PageSize = 25;
    public const int MaxRequestBytes = 8192;
    public const int MaxPageBytes = 32768;
    public static string Path(Guid account) => $"{MerchantBillingDelegationV1.AccountsPath}/{account:D}/lookups/orders";

#pragma warning disable CA1062 // An explicit null guard on page would change exception behavior.
    public static bool ValidHistory(BillingLookupPageV1 page, Guid account) =>
        page.AccountId == account && page.Items is { Length: <= PageSize } items &&
        items.All(row => row is not null && row.Id != Guid.Empty && row.Name is { Length: > 0 and <= 80 } &&
            BusinessReferences.IsValid(row.Reference, "ORD") && row.AmountPaise is > 0 and <= CheckoutOrdersV1.MaxPaise &&
            row.Currency == "INR" && row.CreatedAt is { } at && EntitlementSnapshotsV1.IsInstant(at) &&
            row.State is "Quoted" or "Accepted" or "AwaitingPayment" or "Failed" or "PendingVerification" or "Verified" or "Expired") &&
        items.DistinctBy(row => row.Id).Count() == items.Length &&
        (page.NextCursor is null || page.NextCursor.Length is > 0 and <= 4096 && items.Length == PageSize);
#pragma warning restore CA1062
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BillingLookupRequestV1(
    [property: JsonPropertyName("query")] string? Query = null,
    [property: JsonPropertyName("after")] string? After = null,
    [property: JsonPropertyName("purpose")] string? Purpose = null,
    [property: JsonPropertyName("amountPaise")] long? AmountPaise = null,
    [property: JsonPropertyName("billingDate")] DateOnly? BillingDate = null,
    [property: JsonPropertyName("state")] string? State = null)
{
    public bool IsValid() => (Query is null || Query.Length <= 100 && !Query.Any(char.IsControl)) &&
        (After is null || After.Length is > 0 and <= 4096) && (AmountPaise is null or >= 0 and <= CheckoutOrdersV1.MaxPaise) &&
        (State is null or "Quoted" or "Accepted" or "AwaitingPayment" or "Failed" or "PendingVerification" or "Verified" or "Expired");
}

public sealed record MerchantOrderLookupV1(
    [property: JsonPropertyName("sessionId")] Guid SessionId,
    [property: JsonPropertyName("request")] BillingLookupRequestV1 Request);

public sealed record BillingLookupItemV1(Guid Id, string Name, string? Reference, long? AmountPaise = null,
    string? Currency = null, DateTimeOffset? CreatedAt = null, string? State = null);

public sealed record BillingLookupPageV1(Guid? AccountId, BillingLookupItemV1[] Items, string? NextCursor);
