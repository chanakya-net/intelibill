using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

public sealed record CancellationShop(
    Guid ShopId,
    Guid RequestId,
    string ShopName,
    DateTimeOffset AppliedAt,
    DateTimeOffset? CoverageEndsAt);

/// <summary>The immutable receipt of one accepted cancellation change, scheduling or withdrawing.</summary>
public sealed record CancellationReceipt(Guid ActorId, string PayloadHash, Guid TermId, string Kind, Guid ChangeId,
    Guid? WithdrawnChangeId, long Revision, DateTimeOffset EffectiveAt, DateTimeOffset RecordedAt, string PolicyVersion,
    int ShopCount)
{
    public const string ScheduleKind = "ScheduleCancellation";
    public const string WithdrawKind = "WithdrawCancellation";

    public SubscriptionCancellationOutcomeV1 Scheduled(Guid account, Guid key) =>
        new(1, account, TermId, key, new(ChangeId, Revision, EffectiveAt, PolicyVersion), ShopCount);

    public SubscriptionCancellationWithdrawalOutcomeV1 Withdrawn(Guid account, Guid key) =>
        new(1, account, TermId, key, WithdrawnChangeId!.Value, Revision, EffectiveAt, RecordedAt, ShopCount);
}

public interface IScheduledSubscriptionChangeStore
{
    Task<TermFactsRow?> ReadTermAsync(Guid account, Guid term, CancellationToken ct);
    Task<CancellationShop[]> ReadAssignedShopsAsync(Guid account, Guid term, CancellationToken ct);
    Task<CancellationShopV1[]> ReadFrozenShopsAsync(Guid account, Guid change, Guid? after, CancellationToken ct);
    Task<CancellationReceipt?> FindReceiptAsync(Guid account, Guid key, CancellationToken ct);

    /// <summary>True when any paid fulfilment names the term as its predecessor.</summary>
    Task<bool> HasSuccessorAsync(Guid account, Guid term, CancellationToken ct);

    /// <summary>
    /// Writes the scheduled change, its shops and the Owner's or Manager's acceptance receipt in the caller's
    /// transaction. False when a shop is no longer in the term's cancellation scope at that boundary; the caller must
    /// then commit nothing.
    /// </summary>
    Task<bool> AppendAsync(
        VerifiedBillingDelegation proof,
        CancellationSource source,
        (Guid Change, long Revision) version,
        (Guid OperationKey, string PayloadHash) operation,
        DateTimeOffset at,
        CancellationToken ct);

    /// <summary>
    /// Writes the withdrawal, copied from the scheduled change it directly follows, and its receipt in the caller's
    /// transaction. False when that change is no longer the previous revision or was recorded after the withdrawal;
    /// the caller must then commit nothing.
    /// </summary>
    Task<bool> AppendWithdrawalAsync(VerifiedBillingDelegation proof, CancellationWithdrawal withdrawal, CancellationToken ct);
}

public sealed record CancellationSource(TermFactsRow Term, CancellationShop[] Shops, string ShopHash, string SourceHash);

/// <summary>A withdrawal row and its receipt; the scheduled boundary, scope and policy are copied unchanged.</summary>
public sealed record CancellationWithdrawal(Guid AccountId, Guid TermId, Guid Change, long Revision,
    Domain.Entities.ScheduledSubscriptionChange Withdrawn, Guid OperationKey, string PayloadHash, string SourceHash,
    DateTimeOffset At);
