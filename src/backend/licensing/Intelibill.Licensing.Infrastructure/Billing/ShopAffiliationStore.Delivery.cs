using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Infrastructure.Restrictions;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class ShopAffiliationStore
{
    public async Task<ErrorOr<ShopAffiliationAcknowledgementV1>> ApplyAsync(ShopAffiliationDecisionV1 decision, string digest,
        Guid replayId, DateTimeOffset expiresAt, CancellationToken ct)
    {
        try
        {
            return await ApplyInTransactionAsync(decision, digest, replayId, expiresAt, ct);
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException)
        {
            ct.ThrowIfCancellationRequested();
            return Errors.Billing.DelegationUnavailable;
        }
    }

    private async Task<ErrorOr<ShopAffiliationAcknowledgementV1>> ApplyInTransactionAsync(
        ShopAffiliationDecisionV1 decision,
        string digest,
        Guid replayId,
        DateTimeOffset expiresAt,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SetLocalConfigAsync(LicensingSessionSetting.BillingAccountId, decision.AccountId.ToString("D"), ct);
        var request = await ReadDecisionRequestAsync(decision, ct);
        if (request is null
                || request.TermId != decision.TermId
                || decision.AcceptedAt < request.CreatedAt
                || decision.AcceptedAt >= request.ExpiresAt
                || decision.AcceptedAt > Now)
        {
            return Errors.Billing.AffiliationConflict;
        }

        await BillingAccountLock.TakeAsync(db, decision.AccountId, ct);
        var authorized = await LockRequesterAsync(decision.AccountId, request, ct);
        if (Now >= expiresAt
                || !await ConsumeDeliveryAsync(decision.AccountId, replayId, expiresAt, ct)
                || Now >= expiresAt)
        {
            return Errors.Billing.DelegationReplayed;
        }

        var result = await ApplyOnceAsync(decision, digest, authorized, ct);
        if (result.IsError)
        {
            return result.Errors;
        }

        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<ErrorOr<ShopAffiliationAcknowledgementV1>> ApplyOnceAsync(
        ShopAffiliationDecisionV1 decision,
        string digest,
        bool authorized,
        CancellationToken ct)
    {
        var receipt = await db.Set<ShopAffiliationInboxRecord>()
            .AsNoTracking()
            .Where(persistedRow => persistedRow.EventId == decision.EventId)
            .Select(persistedRow => new DeliveryReceipt(persistedRow.Digest, persistedRow.Status))
            .SingleOrDefaultAsync(ct);
        if (receipt is not null)
        {
            return receipt.Digest == digest ? new ShopAffiliationAcknowledgementV1(
                decision.EventId,
                receipt.Status) : Errors.Billing.AffiliationConflict;
        }

        var now = Now;
        var eligible = authorized
                && !await ClosureStore.AccountClosedAsync(db, decision.AccountId, ct)
                && (decision.TermId is not { } term
                || await CanAssignAsync(decision.AccountId, term, now, ct, decision.RequestId));
        var applied = eligible
                && await InsertAffiliationAsync(decision, now, ct);
        var status = applied ? "Applied" : "NeedsReview";
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        var inserted = await db.Database.ExecuteSqlAsync(
                $"""
                                    INSERT INTO public.shop_affiliation_inbox (event_id, account_id, shop_id, request_id, digest, status)
                                    VALUES ({decision.EventId}, {decision.AccountId}, {decision.ShopId}, {decision.RequestId}, {digest}, {status})
                                    ON CONFLICT DO NOTHING
                                    """,
                ct);
        if (inserted != 1)
        {
            return Errors.Billing.AffiliationConflict;
        }

        if (applied)
        {
            await publisher.PublishAsync(decision.AccountId, decision.ShopId, ct);
        }

        await BillingChangeVersions.AccountAsync(db, decision.AccountId, ct);
        return new ShopAffiliationAcknowledgementV1(decision.EventId, status);
    }

    // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
    private async Task<bool> InsertAffiliationAsync(ShopAffiliationDecisionV1 decision, DateTimeOffset now, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.shop_affiliations (request_id, account_id, shop_id, term_id, event_id, actor_id, membership_id,
                authority_version, shop_name, owner_name, accepted_at, applied_at, coverage_ends_at)
            VALUES ({decision.RequestId}, {decision.AccountId}, {decision.ShopId}, {decision.TermId}, {decision.EventId},
                {decision.ActorId}, {decision.MembershipId}, {decision.AuthorityVersion}, {decision.ShopName}, {decision.OwnerName},
                {decision.AcceptedAt}, {now}, (SELECT coalesce(r.reviewed_refund_paid_through,t.ends_at)
                    FROM public.subscription_coverage_terms t JOIN public.shop_affiliation_requests r USING (account_id,term_id)
                    WHERE r.request_id = {decision.RequestId} AND t.term_id = {decision.TermId}))
            ON CONFLICT DO NOTHING
            """, ct) == 1;

    private Task<DecisionRequest?> ReadDecisionRequestAsync(
        ShopAffiliationDecisionV1 item,
        CancellationToken ct) =>
        db.Set<ShopAffiliationRequestRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.AccountId == item.AccountId
            && persistedRow.RequestId == item.RequestId)
            && persistedRow.ShopId == item.ShopId))
        .Select(
            persistedRow => new DecisionRequest(
            persistedRow.RequesterId,
            (int)persistedRow.RequesterRevision,
            (Guid?)persistedRow.TermId,
            persistedRow.CreatedAt,
            persistedRow.ExpiresAt))
        .SingleOrDefaultAsync(ct);

    private async Task<bool> LockRequesterAsync(Guid account, DecisionRequest request, CancellationToken ct)
    {
        await db.SetLocalConfigAsync(LicensingSessionSetting.BillingActorId, request.RequesterId.ToString("D"), ct);
        return (await (
            from persistedRow229 in db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
            .AsNoTracking()
            where ((((persistedRow229.AccountId == account)
                && (persistedRow229.MerchantUserId == request.RequesterId))
                && (persistedRow229.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)(1)))
                && (persistedRow229.Role == (Intelibill.Licensing.Domain.Entities.BillingAccountRole)(1)
                || persistedRow229.Role == (Intelibill.Licensing.Domain.Entities.BillingAccountRole)(2)))
            select (int)persistedRow229.Revision)
            .ForShare()
            .ToListAsync(ct)) is [var revision]
                && revision == request.RequesterRevision;
    }

    // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
    private async Task<bool> ConsumeDeliveryAsync(Guid account, Guid replayId, DateTimeOffset expiresAt, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.shop_affiliation_delivery_uses (replay_id, account_id, expires_at)
            VALUES ({replayId}, {account}, {expiresAt}) ON CONFLICT DO NOTHING
            """, ct) == 1;

    private sealed record DeliveryReceipt(string Digest, string Status);
    private sealed record DecisionRequest(Guid RequesterId, int RequesterRevision, Guid? TermId,
        DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);
}
