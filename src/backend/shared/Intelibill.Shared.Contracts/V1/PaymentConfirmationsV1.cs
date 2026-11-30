namespace Intelibill.Shared.Contracts.V1;

public static class PaymentConfirmationsV1
{
    public const string Policy = "payment-confirmation/1";
    public const string MediaType = "text/plain; charset=utf-8";
    public const string NotFound = "Billing.PaymentConfirmationNotFound";
    public const int MaxDocumentBytes = 8192 + CheckoutOrdersV1.MaxShops * (CheckoutOrdersV1.MaxShopName * 4 + 128);
    public const int MaxListBytes = 16384;
    // Fixed contract-shaped rows are below 400 UTF-8 bytes each, including maximum UTC timestamps.
    public const int PageSize = 25;
    public static string FileName(Guid id) => $"payment-confirmation-{id:D}.txt";
    public const string AttachmentIdHeader = "X-Confirmation-Id";

    public static string FileName(Guid id, string? reference) =>
        BusinessReferences.IsValid(reference, "RCT") ? $"payment-confirmation-{reference}.txt" : FileName(id);

    public static bool IsValid(PaymentConfirmationV1? value, Guid account, Guid order) =>
        value is not null && value.ConfirmationId != Guid.Empty && value.AccountId == account && value.OrderId == order &&
        value.Source is "Online" or "Manual" && value.IssuanceBasis == "Verification" &&
        value.AmountPaise is > 0 and <= CheckoutOrdersV1.MaxPaise && value.Currency == "INR" &&
        (value.RefundableAmountPaise is null || (value.RefundableAmountPaise >= 0 && value.RefundableAmountPaise <= value.AmountPaise)) &&
        EntitlementSnapshotsV1.IsInstant(value.VerifiedAt) && EntitlementSnapshotsV1.IsInstant(value.IssuedAt) &&
        value.IssuedAt >= value.VerifiedAt;
}

public sealed record PaymentConfirmationV1(Guid ConfirmationId, Guid AccountId, Guid OrderId, string Source,
    long AmountPaise, string Currency, DateTimeOffset VerifiedAt, DateTimeOffset IssuedAt, string IssuanceBasis)
{
    public string? Reference { get; init; }
    public string? PaymentReference { get; init; }
    public string? AccountReference { get; init; }
    public string? OrderReference { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? RefundableAmountPaise { get; init; }
}

/// <summary>Only known identity facts; the name is explicitly the billing account name at issuance.</summary>
public sealed record PaymentConfirmationPartyV1(string AccountNameAtIssuance, Guid AcceptedByMerchantUserId);
public sealed record PaymentConfirmationTermsV1(Guid PlanVersionId, int PlanVersion, string PlanName, string Period,
    int Capacity, int MembersPerShop, int ShopCount, string CustomerTermsVersion, string RefundPolicyVersion,
    string BillingTimeZone, string CalendarVersion, string RenewalPolicyVersion, string StartRule,
    DateTimeOffset AcceptedAt, int QuoteRevision, string SnapshotHash, CheckoutShopV1[] Shops);
public sealed record PaymentConfirmationSnapshotV1(string Policy, PaymentConfirmationV1 Receipt,
    PaymentConfirmationPartyV1 Party, PaymentConfirmationTermsV1 Terms, Guid ReceiptReference,
    string ProviderId, string ProviderAccountId, string Environment, string ConfigurationVersion,
    string? ProviderOrderReference, string? ProviderPaymentReference, DateTimeOffset EffectiveAt,
    string EffectiveTimeBasis, string FulfilmentAtIssuance);
