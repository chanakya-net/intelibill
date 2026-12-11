using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// The owner's and the account's views of a closure proposal: an owner sees a live proposal only for a shop it still
/// names under the same affiliation, and both see which shops' owners have recorded their notice.
/// </summary>
public sealed class ClosureProposalViews(IClosureStore store, ApplicationClock clock)
{
    public async Task<ErrorOr<OwnerClosureProposalV1>> ReadOwnerProposalAsync(Guid account, Guid shop, Guid affiliation,
        Guid? id, CancellationToken ct)
    {
        var now = clock.Time.GetUtcNow();
        var proposal = await store.ProposalAsync(account, id, now, ct);
        var target = proposal?.Targets.SingleOrDefault(row => row.ShopId == shop && row.AffiliationRequestId == affiliation);
        if (proposal is null || target is null || proposal.ExpiresAt <= now || await store.AccountClosedAsync(account, ct))
        {
            return Errors.Closure.ProposalUnavailable;
        }

        if ((await store.TargetsAsync(account, shop, ct)).SingleOrDefault() != target)
        {
            return Errors.Closure.ReviewChanged;
        }

        var notices = await store.ReadNoticesAsync(account, proposal.Id, ct);
        return new OwnerClosureProposalV1(proposal.Id, account, proposal.ScopeDigest, proposal.ExpiresAt, proposal.Targets.Length,
            target, notices.Contains(shop));
    }

#pragma warning disable CA1062 // An explicit null guard on item would change exception behavior.
    public async Task<AccountClosureProposalV1> ViewAsync(SavedClosureProposal item, CancellationToken ct)
    {
        var notices = await store.ReadNoticesAsync(item.AccountId, item.Id, ct);
        return new(item.Id, item.AccountId, item.OperationKey, item.ScopeDigest, item.ExpiresAt, ShopClosuresV1.FinancialTreatment,
            [.. item.Targets.Select(target => new ClosureProposalShopV1(target.ShopId, target.ShopName, notices.Contains(target.ShopId)))]);
    }
#pragma warning restore CA1062
}
