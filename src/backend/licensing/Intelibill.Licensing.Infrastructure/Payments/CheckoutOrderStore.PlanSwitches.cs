using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class CheckoutOrderStore
{
    public async Task<CheckoutSource?> BindPlanSwitchAsync(Guid account, Guid term, CheckoutSource source, DateTimeOffset at,
        CancellationToken ct)
    {
        if (source.Prior is not { PlanVersionId: not null } prior || !await SwitchChangesClearAsync(account, term, at, ct))
        {
            return null;
        }

        var funding = await PlanSwitchFunding.ReadAsync(db, account, term, null, ct);
        return funding is null ? null : source with { Prior = prior with { SwitchFundingPaise = funding.AmountPaise } };
    }

    private Task<bool> SwitchChangesClearAsync(
        Guid account,
        Guid term,
        DateTimeOffset at,
        CancellationToken ct)
    {
        var exceptions = ActiveExceptions(account, term, at);
        return db.SelectScalar(
            () => (((((!((
        from persistedRow60 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementRecord>()
        .AsNoTracking()
        where ((((persistedRow60.AccountId == account)
            && (persistedRow60.TermId == term))
            && (persistedRow60.State == "AwaitingConsent"
            || persistedRow60.State == "Scheduled"))
            && (persistedRow60.ExpiresAt > at))
        select 1)).Any()
            && !exceptions.Any())
            && !((
        from persistedRow62 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageSlotAssignmentRecord>()
        .AsNoTracking()
        where ((((persistedRow62.AccountId == account)
            && (persistedRow62.TermId == term))
            && (persistedRow62.State == "AwaitingConsent"))
            && (persistedRow62.ExpiresAt > at))
        select 1)).Any())
            && !((
        from b in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageTransferBindingRecord>()
        .AsNoTracking()
        where (((b.SourceAccountId == account)
            && (b.SourceTermId == term))
            && (b.PaidThroughAt > at))
        select 1)).Any())
            && !((
        from p in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageTransferProposalRecord>()
        .AsNoTracking()
        where ((((p.SourceAccountId == account)
            && (p.SourceTermId == term))
            && (p.State == "Open"))
            && (((p.ExpiresAt > at)
            || ((
            from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageTransferApprovalRecord>()
        .AsNoTracking()
            where (a.TransferId == p.TransferId)
            select 1)).Any())))
        select 1)).Any())
            && !((
        from persistedRow66 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CapacityIncreaseRecord>()
        .AsNoTracking()
        where (((persistedRow66.AccountId == account)
            && (persistedRow66.TermId == term))
            && (persistedRow66.State == "Pending"
            || persistedRow66.State == "NeedsReview"))
        select 1)).Any()))
        .SingleAsync(ct);
    }

    private IQueryable<int> ActiveExceptions(Guid account, Guid term, DateTimeOffset at) =>
        from exception in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionRecord>()
        .AsNoTracking()
        where (((exception.AccountId == account)
            && (exception.TermId == term))
            && (((exception.State == "Preparing"
            || exception.State == "Consuming"
            || exception.State == "Aborting")
            || (((exception.State == "AwaitingConsents"
            || exception.State == "ReadyForReview")
            && (exception.ExpiresAt > at))))))
        select 1;

    // All funding orders are visible to the billing member creating the quote. The frozen capacity revision binds these
    // immutable purchases at acceptance and fulfilment, when a payment worker can read only its own checkout order.
    private Task<bool> IncreaseFixturesMatchAsync(CheckoutQuoteV1 quote, CancellationToken ct) =>
        db.SelectScalar(
            () => !((
        from i in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CapacityIncreaseRecord>()
        .AsNoTracking()
        where ((((i.AccountId == quote.AccountId)
            && (i.TermId == quote.TermId))
            && (i.State == "Applied"))
            && !((
            from q in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CheckoutOrderRecord>()
        .AsNoTracking()
            where (((q.AccountId == i.AccountId)
            && (q.OrderId == i.OrderId))
            && (PostgresJsonFunctions.Boolean((PostgresJsonFunctions.Text(q.Snapshot, "developmentFixture"))) != null
            && PostgresJsonFunctions.Boolean((PostgresJsonFunctions.Text(q.Snapshot, "developmentFixture"))) == quote.DevelopmentFixture))
            select 1)).Any())
        select 1)).Any())
        .SingleAsync(ct);

    // Replays can refer to a superseded term. Its purchased package still determines whether checkout requires an owner.
    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public Task<bool> CanPurchasePlanSwitchAsync(CheckoutQuoteV1 quote, Guid actor, CancellationToken ct) =>
        quote.PlanSwitch is null ? Task.FromResult(true) : db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.billing_account_members WHERE account_id = {quote.AccountId}
                    AND merchant_user_id = {actor} AND status = 1 AND role = 1)
                OR EXISTS (SELECT FROM public.subscription_coverage_terms t
                    JOIN public.subscription_term_facts f USING (account_id, term_id)
                    LEFT JOIN LATERAL (SELECT capacity, members FROM public.capacity_increases
                        WHERE account_id = t.account_id AND term_id = t.term_id AND state = 'Applied'
                        ORDER BY target_revision DESC LIMIT 1) i ON true
                    WHERE t.account_id = {quote.AccountId} AND t.term_id = {quote.TermId}
                        AND coalesce(i.capacity,t.capacity) = {quote.Capacity}
                        AND coalesce(i.members,f.member_allowance) = {quote.MembersPerShop}) AS "Value"
            """).SingleAsync(ct);
}
