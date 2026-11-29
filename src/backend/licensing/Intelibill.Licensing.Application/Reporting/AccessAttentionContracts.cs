using ErrorOr;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Provider access and delivery attention queue, version 1. Surfaces ending exceptions, pending capacity changes,
/// stale entitlement acknowledgements, dead-lettered integration jobs and open reviewed recoveries filtered by live
/// provider authority. Exposes no merchant financial or transaction payloads.
/// </summary>
public sealed record AccessAttentionV1(
    int SchemaVersion,
    string Scope,
    DateTimeOffset EvaluatedAt,
    string[] AllowedKinds,
    AccessAttentionSelectionV1 Selection,
    AccessAttentionCountsV1 Counts,
    AccessAttentionItemV1[] Items,
    string? NextCursor);

public sealed record AccessAttentionSelectionV1(
    Guid? AccountId,
    string? Kind,
    Guid? ItemId,
    int? EndingWithinMinutes,
    int? AckAgeMinutes);

public sealed record AccessAttentionCountsV1(
    int Total,
    int EndingException,
    int PendingCapacity,
    int StaleAcknowledgement,
    int DeliveryDeadLetter,
    int ReviewedRecovery);

public sealed record AccessAttentionItemV1(
    string ItemKind,
    string SubKind,
    Guid ItemId,
    Guid? AccountId,
    Guid? ShopId,
    Guid? AffiliationId,
    Guid? TermId,
    int AffectedShopCount,
    DateTimeOffset SourceAt,
    DateTimeOffset? ExpiresAt,
    string Status,
    string? Detail,
    string? ActorGuidance,
    AccessAttentionFreshnessV1? Freshness,
    AccessAttentionDeliveryV1? Delivery,
    AccessAttentionPermitV1? Permit,
    AccessAttentionRecoveryV1? Recovery,
    AccessAttentionActionV1 Action);

/// <summary>Distinguishes saved licensing revisions from signed merchant-service acknowledgements.</summary>
public sealed record AccessAttentionFreshnessV1(
    string SavedState,
    long? SavedAccountRevision,
    long? SavedShopRevision,
    DateTimeOffset? SavedAt,
    long? AppliedAccountRevision,
    long? AppliedShopRevision,
    DateTimeOffset? MerchantAppliedAt);

/// <summary>Outbox delivery and failure metadata; never infers failure time from next_attempt_at.</summary>
public sealed record AccessAttentionDeliveryV1(
    Guid EventId,
    string MessageKind,
    string OutboxStatus,
    string? FailureCode,
    int Attempts,
    long? Generation);

/// <summary>Merchant-observed offline device permission state; renders unavailable observations explicitly.</summary>
public sealed record AccessAttentionPermitV1(
    string ObservationState,
    int Devices,
    int OutstandingPermits,
    DateTimeOffset? KnownPermitEnd,
    DateTimeOffset? LastContactAt,
    DateTimeOffset? LastSynchronizedAt,
    DateTimeOffset? LastPermitIssuedAt,
    DateTimeOffset? AuthorityVerifiedAt,
    long? AccountRevision,
    long? ShopRevision,
    string DisconnectedQueues);

/// <summary>Opaque reviewed administrator recovery evidence; contains no PII, digests or reset secrets.</summary>
public sealed record AccessAttentionRecoveryV1(
    string Reason,
    string Verification,
    DateTimeOffset StartedAt,
    DateTimeOffset ExpiresAt);

/// <summary>Typed local workflow target; carries no raw URLs and grants no authority.</summary>
public sealed record AccessAttentionActionV1(
    string Kind,
    Guid? AccountId,
    Guid? ShopId,
    Guid? TermId,
    Guid? ExceptionId,
    Guid? TransferId,
    Guid? CaseId,
    Guid? RecoveryId,
    string? Focus);

public static class AccessAttentionKinds
{
    public const string EndingException = "EndingException";
    public const string PendingCapacity = "PendingCapacity";
    public const string StaleAcknowledgement = "StaleAcknowledgement";
    public const string DeliveryDeadLetter = "DeliveryDeadLetter";
    public const string ReviewedRecovery = "ReviewedRecovery";

    public static readonly string[] All =
    [
        EndingException,
        PendingCapacity,
        StaleAcknowledgement,
        DeliveryDeadLetter,
        ReviewedRecovery,
    ];

    private static readonly (string Kind, AdminCapability Readers)[] Visibility =
    [
        (EndingException, AdminCapability.LicensingManager),
        (PendingCapacity, AdminCapability.Billing | AdminCapability.LicensingManager),
        (
            StaleAcknowledgement,
            AdminCapability.Support
                | AdminCapability.Billing
                | AdminCapability.LicensingManager
                | AdminCapability.SecurityAdministrator
        ),
        (
            DeliveryDeadLetter,
            AdminCapability.Support
                | AdminCapability.Billing
                | AdminCapability.LicensingManager
                | AdminCapability.SecurityAdministrator
        ),
        (ReviewedRecovery, AdminCapability.PlatformOwner),
    ];

    public static string[] AllowedFor(AdminCapability capabilities) =>
    [
        .. Visibility
            .Where(entry => (capabilities & entry.Readers) != 0)
            .Select(entry => entry.Kind),
    ];
}

public static class AccessAttentionActionKinds
{
    public const string ManageComplimentaryGrant = "ManageComplimentaryGrant";
    public const string ManageTrialExtension = "ManageTrialExtension";
    public const string ReviewCoverageException = "ReviewCoverageException";
    public const string ReviewCoverageTransfer = "ReviewCoverageTransfer";
    public const string InspectCapacity = "InspectCapacity";
    public const string ReviewUnmatchedMoney = "ReviewUnmatchedMoney";
    public const string InspectRestriction = "InspectRestriction";
    public const string InspectShopTimeline = "InspectShopTimeline";
    public const string ReviewAdminRecovery = "ReviewAdminRecovery";
}

/// <summary>Raw query string values validated strictly after live provider authorization.</summary>
public sealed record AccessAttentionRequest(
    string? AccountId,
    string? Kind,
    string? ItemId,
    string? EndingWithinMinutes,
    string? AckAgeMinutes,
    string? Limit,
    string? After);

/// <summary>Normalized filter passed into the restricted SQL entry point for one repeatable-read page.</summary>
public sealed record AccessAttentionFilter(
    Guid Admin,
    Guid Session,
    Guid? Account,
    string? Kind,
    Guid? ItemId,
    DateTimeOffset EvaluatedAt,
    int? EndingWithinMinutes,
    int? AckAgeMinutes);

public sealed record AccessAttentionKey(
    DateTimeOffset SourceAt,
    string ItemKind,
    string SubKind,
    Guid ItemId,
    Guid ShopId,
    Guid AffiliationId);

public sealed record AccessAttentionRow(
    string ItemKind,
    string SubKind,
    Guid ItemId,
    Guid? AccountId,
    Guid? ShopId,
    Guid? AffiliationId,
    Guid? TermId,
    Guid? ExceptionId,
    Guid? TransferId,
    Guid? CaseId,
    Guid? RecoveryId,
    int AffectedShopCount,
    DateTimeOffset SourceAt,
    DateTimeOffset? ExpiresAt,
    string Status,
    string? Detail,
    string? ActorGuidance,
    string? SavedState,
    long? SavedAccountRevision,
    long? SavedShopRevision,
    DateTimeOffset? SavedAt,
    long? AppliedAccountRevision,
    long? AppliedShopRevision,
    DateTimeOffset? MerchantAppliedAt,
    Guid? EventId,
    string? MessageKind,
    string? OutboxStatus,
    string? FailureCode,
    int? Attempts,
    long? Generation,
    string? DeviceObservationState,
    int? ObservedDevices,
    int? OutstandingPermits,
    DateTimeOffset? KnownPermitEnd,
    DateTimeOffset? LastContactAt,
    DateTimeOffset? LastSynchronizedAt,
    DateTimeOffset? LastPermitIssuedAt,
    DateTimeOffset? AuthorityVerifiedAt,
    long? PermitAccountRevision,
    long? PermitShopRevision,
    string? DisconnectedQueues,
    string? RecoveryReason,
    string? RecoveryVerification,
    string ActionKind,
    Guid? ActionShopId,
    string? ActionFocus);

public sealed record AccessAttentionCountRow(
    string ItemKind,
    int Count);

public sealed record AccessAttentionSelectionRead(
    string Fence,
    IReadOnlyList<AccessAttentionCountRow> Counts);

/// <summary>
/// Reads only through the restricted <c>access_attention_facts</c> entry point inside the caller's repeatable-read
/// transaction. Any SQL privilege refusal maps to <c>Admin.SessionEnded</c>.
/// </summary>
public interface IAccessAttentionReader
{
    Task<ErrorOr<AccessAttentionSelectionRead>> ReadSelectionAsync(
        AccessAttentionFilter filter,
        CancellationToken ct);

    Task<ErrorOr<IReadOnlyList<AccessAttentionRow>>> ReadPageAsync(
        AccessAttentionFilter filter,
        AccessAttentionKey? after,
        int take,
        CancellationToken ct);
}

public static class AccessAttentionErrors
{
    public static Error InvalidFilter => Error.Validation(
        "Reporting.InvalidAccessAttentionFilter",
        "Choose a supported access attention filter, valid identifiers and bounded duration windows.");
}
