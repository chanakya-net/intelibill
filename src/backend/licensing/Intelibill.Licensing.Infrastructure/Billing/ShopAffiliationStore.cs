using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Entitlements;
using ErrorOr;
using Intelibill.Licensing.Infrastructure.Restrictions;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class ShopAffiliationStore(
    LicensingDbContext db,
    TimeProvider clock,
    IEntitlementPublisher publisher) : IShopAffiliationStore
{

    public async Task<ErrorOr<ShopAffiliationRequestV1>> RequestAsync(
        Guid account,
        Guid actor,
        RequestShopAffiliationV1 request,
        CancellationToken ct)
    {
        var prior = await db.Set<ShopAffiliationRequestRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.RequesterId == actor)
                && persistedRow.OperationKey == request.OperationKey))
            .Select(persistedRow => persistedRow.RequestId)
            .SingleOrDefaultAsync(ct);
        if (prior != Guid.Empty)
        {
            var existing = await ReadAsync(account, prior, ct);
            return existing?.ShopId == request.ShopId
                    && existing.Term?.TermId == request.TermId ? existing : Errors.Billing.OperationPayloadMismatch;
        }

        var now = Now;
        if (await ClosureStore.AccountClosedAsync(db, account, ct)
                || request.TermId is { } term
                && !await CanAssignAsync(account, term, now, ct))
        {
            return Errors.Billing.AffiliationConflict;
        }

        var id = Guid.NewGuid();
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        var inserted = await db.Database.ExecuteSqlAsync(
                $"""
                                    INSERT INTO public.shop_affiliation_requests
                                        (request_id, account_id, account_name, shop_id, requester_id, requester_revision,
                                         operation_key, term_id, created_at, expires_at, reviewed_refund_paid_through)
                                    SELECT {id}, a.id, a.name, {request.ShopId}, m.merchant_user_id, m.revision,
                                        {request.OperationKey}, {request.TermId}, {now}, {now.AddDays(7)},
                                        (SELECT new_paid_through FROM public.refund_boundary({account}, {request.TermId}))
                                    FROM public.billing_accounts a JOIN public.billing_account_members m ON a.id = m.account_id
                                    WHERE a.id = {account} AND m.merchant_user_id = {actor} AND m.status = 1
                                    """,
                ct);
        if (inserted != 1
                || await ReadAsync(account, id, ct) is not { } created)
        {
            return Errors.Billing.AccountAccessDenied;
        }

        await BillingChangeVersions.AccountAsync(db, account, ct);
        return created;
    }

    public async Task<ErrorOr<AccountAffiliationsV1>> ListAsync(Guid account, CancellationToken ct)
    {
        var name = await db.Set<Intelibill.Licensing.Domain.Entities.BillingAccount>()
            .AsNoTracking()
            .Where(persistedRow => persistedRow.Id == account)
            .Select(persistedRow => persistedRow.Name)
            .SingleOrDefaultAsync(ct);
        if (name is null)
        {
            return Errors.Billing.AccountAccessDenied;
        }

        var now = Now;
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var terms = await db.Database.SqlQuery<SubscriptionCoverageV1>(
                $"""
                                    SELECT t.term_id, CASE WHEN i.capacity>1 THEN 'Grouped' ELSE t.mode END AS mode,
                                        coalesce(i.capacity,t.capacity) AS capacity,
                                        t.starts_at AS starts_at, coalesce(rd.new_paid_through,t.ends_at) AS ends_at,
                                        t.business_reference AS reference, pv.name::text AS plan_name,
                                        (t.starts_at <= {now} AND public.capacity_slot_available(t.account_id,t.term_id,t.capacity)
                                            AND NOT EXISTS (SELECT FROM public.payment_fulfilments p WHERE p.account_id=t.account_id AND p.term_id=t.term_id)
                                            AND NOT EXISTS (SELECT FROM public.complimentary_grants g WHERE g.account_id=t.account_id AND g.term_id=t.term_id)
                                        ) AS is_eligible
                                    FROM public.subscription_coverage_terms t
                                    LEFT JOIN public.subscription_term_facts f USING(account_id,term_id)
                                    LEFT JOIN public.plan_versions pv ON pv.id = f.plan_version_id
                                    LEFT JOIN LATERAL (SELECT capacity FROM public.capacity_increases WHERE account_id=t.account_id AND term_id=t.term_id
                                        AND state='Applied' ORDER BY target_revision DESC LIMIT 1) i ON true
                                    LEFT JOIN LATERAL public.refund_boundary(t.account_id,t.term_id) rd ON true
                                    WHERE t.account_id = {account} AND {now} < coalesce(rd.new_paid_through,t.ends_at)
                                        AND NOT EXISTS (SELECT FROM public.trial_history h WHERE h.term_id = t.term_id)
                                        AND NOT EXISTS (SELECT FROM public.scheduled_subscription_changes c
                                            WHERE c.account_id = t.account_id AND c.term_id = t.term_id AND c.kind = 'ScheduleCancellation'
                                                AND NOT EXISTS (SELECT FROM public.scheduled_subscription_changes w WHERE w.withdraws_change_id = c.change_id))
                                    ORDER BY starts_at, term_id LIMIT {ShopAffiliationsV1.PageSize}
                                    """)
            .ToArrayAsync(ct);
        var requests = await Requests(account)
            .OrderByDescending(row => row.CreatedAt)
            .ThenBy(row => row.RequestId)
            .Take(ShopAffiliationsV1.PageSize)
            .ToArrayAsync(ct);
        return new AccountAffiliationsV1(account, name, [..requests
            .Select(row => row.View())], terms);
    }

    public async Task<ErrorOr<ShopAffiliationRequestV1>> ReadForOwnerAsync(
        Guid account,
        Guid shop,
        Guid request,
        CancellationToken ct)
    {
        await db.SetLocalConfigsAsync(
                [
                (LicensingSessionSetting.AffiliationShopId, shop.ToString("D")),
                (LicensingSessionSetting.AffiliationRequestId, request.ToString("D"))],
                ct);
        return await ReadAsync(account, request, ct) is { } detail
                && detail.ShopId == shop ? detail : Errors.Billing.AffiliationMissing;
    }

    private DateTimeOffset Now => BillingAccountRules.StorageInstant(clock.GetUtcNow());

    // A term that a payment, a trial or a complimentary grant created belongs to the shops it names; only a
    // current term with a free slot is selectable. Delivery calls this under the billing-account lock.
    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private Task<bool> CanAssignAsync(Guid account, Guid term, DateTimeOffset now, CancellationToken ct, Guid? request = null) =>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT FROM public.subscription_coverage_terms t
                LEFT JOIN LATERAL public.refund_boundary(t.account_id,t.term_id) rd ON true
                WHERE ({request}::uuid IS NULL OR EXISTS (SELECT FROM public.shop_affiliation_requests r
                    WHERE r.request_id = {request} AND r.account_id = t.account_id AND r.term_id = t.term_id
                        AND r.reviewed_refund_paid_through IS NOT DISTINCT FROM rd.new_paid_through))
                  AND t.account_id = {account} AND t.term_id = {term}
                  AND NOT EXISTS (SELECT FROM public.payment_fulfilments f WHERE f.account_id=t.account_id AND f.term_id=t.term_id)
                  AND NOT EXISTS (SELECT FROM public.trial_history h WHERE h.term_id = t.term_id)
                  AND NOT EXISTS (SELECT FROM public.complimentary_grants g WHERE g.account_id=t.account_id AND g.term_id=t.term_id)
                AND NOT EXISTS (SELECT FROM public.scheduled_subscription_changes c
                    WHERE c.account_id = t.account_id AND c.term_id = t.term_id AND c.kind = 'ScheduleCancellation'
                        AND NOT EXISTS (SELECT FROM public.scheduled_subscription_changes w WHERE w.withdraws_change_id = c.change_id))
                  AND t.starts_at <= {now} AND {now} < coalesce(rd.new_paid_through,t.ends_at) AND public.capacity_slot_available(t.account_id,t.term_id,t.capacity)
            ) AS "Value"
            """).SingleAsync(ct);

    private async Task<ShopAffiliationRequestV1?> ReadAsync(Guid account, Guid request, CancellationToken ct) =>
        (await Requests(account).SingleOrDefaultAsync(row => row.RequestId == request, ct))?.View();

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private IQueryable<RequestRow> Requests(Guid account) => db.Database.SqlQuery<RequestRow>($"""
        SELECT r.request_id AS request_id, r.account_id AS account_id, r.account_name AS account_name,
            r.shop_id AS shop_id, r.term_id AS term_id, CASE WHEN adj.capacity>1 THEN 'Grouped' ELSE t.mode END AS mode,
            coalesce(adj.capacity,t.capacity) AS capacity,
            t.starts_at, coalesce(a.coverage_ends_at, r.reviewed_refund_paid_through, t.ends_at) AS ends_at,
            r.expires_at, r.created_at, t.business_reference AS term_reference, pv.name::text AS plan_name,
            CASE WHEN moved.transfer_id IS NOT NULL THEN 'Transferred'
                WHEN received.transfer_id IS NOT NULL THEN CASE public.coverage_transfer_participant_state(received.transfer_id)
                    WHEN 'Applied' THEN 'Applied' WHEN 'NeedsReview' THEN 'NeedsReview' ELSE 'Accepted' END
                ELSE COALESCE(i.status, 'AwaitingConsent') END AS status,
            coalesce(a.shop_name,received.shop_name) AS shop_name, a.owner_name AS owner_name, coalesce(a.applied_at,received.cutover_at) AS applied_at
        FROM public.shop_affiliation_requests r
        LEFT JOIN public.subscription_coverage_terms t ON r.account_id = t.account_id AND r.term_id = t.term_id
        LEFT JOIN public.subscription_term_facts f ON f.account_id = t.account_id AND f.term_id = t.term_id
        LEFT JOIN public.plan_versions pv ON pv.id = f.plan_version_id
        LEFT JOIN LATERAL (SELECT capacity FROM public.capacity_increases WHERE account_id=t.account_id AND term_id=t.term_id
            AND state='Applied' ORDER BY target_revision DESC LIMIT 1) adj ON true
        LEFT JOIN public.shop_affiliations a ON r.request_id = a.request_id
        LEFT JOIN public.coverage_transfer_bindings moved ON moved.predecessor_id = r.request_id AND moved.source_account_id=r.account_id
        LEFT JOIN public.coverage_transfer_bindings received ON received.transfer_id = r.request_id AND received.destination_account_id=r.account_id
        LEFT JOIN public.shop_affiliation_inbox i ON r.request_id = i.request_id
        WHERE r.account_id = {account}
        """);

    private sealed record RequestRow(Guid RequestId, Guid AccountId, string AccountName, Guid ShopId, Guid? TermId,
        string? Mode, int? Capacity, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, DateTimeOffset ExpiresAt,
        DateTimeOffset CreatedAt, string Status, string? ShopName, string? OwnerName, DateTimeOffset? AppliedAt,
        string? TermReference, string? PlanName)
    {
        internal ShopAffiliationRequestV1 View() => new(RequestId, AccountId, AccountName, ShopId,
            TermId is { } id ? new(id, Mode!, Capacity!.Value, StartsAt!.Value, EndsAt!.Value, TermReference, PlanName) : null,
            ExpiresAt, Status, ShopName, OwnerName, AppliedAt);
    }
}
