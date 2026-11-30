using System.Text.Json.Serialization;

namespace Intelibill.Shared.Contracts.V1;

public static class ReopeningRequestsV1
{
    public const string Discover = "billing.reopening.targets";
    public const string Consent = "billing.reopening.consent";
    public static string Path(Guid shop) => $"{MerchantBillingDelegationV1.InternalPrefix}/shops/{shop:D}/reopening-requests";
}

public sealed record ReopeningConsentInputV1(
    [property: JsonPropertyName("operationKey")] Guid OperationKey,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("confirmed")] bool Confirmed);

public sealed record ReopeningOwnerRequestV1(
    [property: JsonPropertyName("accountId")] Guid AccountId,
    [property: JsonPropertyName("affiliationId")] Guid AffiliationId,
    [property: JsonPropertyName("input")] ReopeningConsentInputV1? Input,
    [property: JsonPropertyName("owner")] ReopeningAuthorityV1? Owner = null);

public sealed record ReopeningAuthorityV1(
    [property: JsonPropertyName("membershipId")] Guid MembershipId,
    [property: JsonPropertyName("version")] long Version);

public sealed record ReopeningChoiceV1(Guid ClosureId, string Scope, DateTimeOffset ClosedAt, string ShopName);
public sealed record ReopeningConsentV1(string Reference, string DisplayName, DateTimeOffset ConsentedAt);
