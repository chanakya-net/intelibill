using Intelibill.Shared.Web.Persistence;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

#pragma warning disable CA1506 // Keep the existing scoped dependencies and transaction boundary.
internal sealed partial class CoverageTransferStore
#pragma warning restore CA1506
{

    internal async Task<string?> ApplicationBlockerAsync(
        TransferCommandV1 c,
        Guid[] events,
        DateTimeOffset approvedAt,
        CancellationToken ct)
    {
        // Approval made the schedule durable before expiry. Use its decision instant only for the proposal
        // expiry predicate. All membership, roster, consent and term rows are read live under both locks.
        var proposal = await ProposalAsync(c.TransferId, approvedAt, ct);
        if (proposal?.TermsDigest != c.TermsDigest)
        {
            return "ProposalChanged";
        }

        if (proposal.Blocker is not null)
        {
            return proposal.Blocker;
        }

        var rows = await ConsentsAsync(c.TransferId, ct);
        if (!Purposes
            .Select(p => Current(p, rows)?.EventId).SequenceEqual(events
            .Select(e => (Guid?)e))
                || Purposes.Any(p => Status(p, rows).Status != CoverageTransfersV1.Accepted))
        {
            return "ConsentChanged";
        }

        var now = EntitlementSnapshotsV1.Instant(clock);
        if (now >= c.PaidThroughAt
                && c.Treatment == CoverageTransfersV1.ReviewedAllocation)
        {
            return "AllocationElapsed";
        }

        var live = await terms.SourceAsync(c.SourceAccountId, c.TermId, now, ct);
        if (live is not { Basis: "Paid", CompleteEvidence: true, Closed: false, Suspended: false, Superseded: false }
                || live.MemberAllowance != c.MemberAllowance
                || !live.Shops.Any(s => s.RequestId == c.AffiliationId))
        {
            return "SourceChanged";
        }

        await SetAccountAsync(c.DestinationAccountId, ct);
        var restricted = await db.SelectScalar(
                () => ((((
            from persistedRow208 in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalRestrictionsView>()
            .AsNoTracking()
            where (((persistedRow208.AccountId != null
                && persistedRow208.AccountId == c.DestinationAccountId)
                && (((persistedRow208.ShopId == null)
                || (persistedRow208.ShopId != null
                && persistedRow208.ShopId == c.ShopId))))
                && (persistedRow208.EffectiveAt <= now))
            select 1)).Any()
                || ((
            from persistedRow209 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalClosureRecord>()
            .AsNoTracking()
            where ((persistedRow209.AccountId == c.DestinationAccountId)
                && (persistedRow209.ShopId == null))
            select 1)).Any())
                || ((
            from persistedRow210 in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalClosureTargetsView>()
            .AsNoTracking()
            where ((persistedRow210.AccountId != null
                && persistedRow210.AccountId == c.DestinationAccountId)
                && (((persistedRow210.ShopId == null)
                || (persistedRow210.ShopId != null
                && persistedRow210.ShopId == c.ShopId))))
            select 1)).Any()))
            .SingleAsync(ct);
        await SetAccountAsync(c.SourceAccountId, ct);
        return restricted ? "DestinationRestricted" : null;
    }
}
