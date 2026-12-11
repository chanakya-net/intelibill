using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Documents;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Unit.Tests;

internal sealed class PassThroughDelegation : IBillingDelegationAccess
{
    public Task<ErrorOr<BillingAccountAccessV1>> AuthorizeAsync(VerifiedBillingDelegation delegation, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<ErrorOr<T>> ExecuteAsync<T>(VerifiedBillingDelegation delegation,
        Func<IBillingDelegationScope, CancellationToken, Task<ErrorOr<T>>> operation, CancellationToken ct) =>
        operation(new StubScope(delegation.ActorId), ct);
    public Task<ErrorOr<T>> ExecutePairAsync<T>(VerifiedBillingDelegation delegation,
        Func<CancellationToken, Task<Guid?>> counterparty,
        Func<IBillingDelegationScope, CancellationToken, Task<ErrorOr<T>>> operation, CancellationToken ct) =>
        throw new NotSupportedException();
    internal sealed class StubScope(Guid actor) : IBillingDelegationScope
    {
        public Guid ActorId => actor;
        public Task UseAccountAsync(Guid accountId, CancellationToken ct) => Task.CompletedTask;
    }
}

internal sealed class FakeDocumentStore(StoredBillingDocumentContent? stored) : IBillingDocumentStore
{
    /// <summary>How many times any document was read, so a refusal can prove it read nothing.</summary>
    public int Reads { get; private set; }

    public Task<BillingDocumentVersionView[]> ListAsync(Guid account, Guid order, int? beforeVersion, int limit,
        CancellationToken ct)
    {
        Reads++;
        return Task.FromResult(Array.Empty<BillingDocumentVersionView>());
    }
    public Task<BillingDocumentVersionView?> FindVersionAsync(Guid account, Guid order, Guid version, CancellationToken ct) =>
        Task.FromResult<BillingDocumentVersionView?>(null);
    public Task<BillingDocumentVersionView?> FindLatestAsync(Guid account, Guid order, CancellationToken ct) =>
        Task.FromResult<BillingDocumentVersionView?>(null);
    public Task<StoredBillingDocumentContent?> FindContentAsync(
        Guid account,
        Guid order,
        Guid version,
        CancellationToken ct)
    {
        Reads++;
        return Task.FromResult(stored);
    }
    public Task<StoredBillingDocument?> FindOperationAsync(Guid account, Guid key, CancellationToken ct) =>
        Task.FromResult<StoredBillingDocument?>(null);
    public Task<int> CountConfirmationsAsync(Guid account, Guid order, CancellationToken ct) => Task.FromResult(0);
    public Task<bool> InsertAsync(StoredBillingDocument document, Guid session, byte[] content, CancellationToken ct) =>
        Task.FromResult(false);
}

internal sealed class UnusedOrderStore : ICheckoutOrderStore
{
    public Task<CoverageReplacementOrderV1?> ReplacementAsync(
        Guid account,
        Guid term,
        (int Capacity, int Allowance) package,
        DateTimeOffset boundary,
        DateTimeOffset now,
        CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> IncreaseStillCurrentAsync(CheckoutQuoteV1 quote, DateTimeOffset now, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<CheckoutSource?> BindPlanSwitchAsync(Guid account, Guid term, CheckoutSource source, DateTimeOffset at,
        CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<bool> CanPurchasePlanSwitchAsync(CheckoutQuoteV1 quote, Guid actor, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<bool> IsIncreaseOwnerAsync(Guid account, Guid order, Guid actor, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<bool> ReductionOrderCurrentAsync(CheckoutQuoteV1 quote, DateTimeOffset now, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<bool> IsReductionOwnerAsync(Guid account, Guid order, Guid actor, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<bool> HasConflictingPaidCoverageAsync(Guid account, Guid[] shops, Guid? excludeTerm,
        DateTimeOffset startsAt, DateTimeOffset endsAt, CancellationToken ct) => throw new NotSupportedException();
    public Task<StoredCheckoutQuote?> FindAsync(Guid account, Guid id, bool byOperation, CancellationToken ct) =>
        Task.FromResult<StoredCheckoutQuote?>(null);
    public Task<CheckoutSource?> SourceAsync(Guid account, Guid? term, Guid[] requested, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<bool> SaveAsync(
        CheckoutQuoteV1 quote,
        CheckoutSource source,
        (Guid Actor, Guid Key, string RequestHash, Guid Replay) operation,
        CancellationToken ct) => throw new NotSupportedException();
    public Task<CheckoutShopPageV1> PageAsync(Guid account, Guid? order, Guid? after, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<ReviewSourceShop[]> ReviewShopsAsync(Guid account, Guid order, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<ReviewCancellationWithdrawal[]> WithdrawnRevisionsAsync(Guid account, Guid term, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<Guid[]> ShopIdsAsync(Guid account, Guid order, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<StoredCheckoutAcceptance?> FindAcceptanceAsync(Guid account, Guid key, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<int> AcceptAsync(
        CheckoutQuoteV1 quote,
        CheckoutAcceptanceV1 acceptance,
        (Guid Actor, Guid Request, Guid Replay) delegation,
        string requestHash,
        CancellationToken ct) => throw new NotSupportedException();
}

