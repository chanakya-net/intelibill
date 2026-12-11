using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Text.Json;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class CheckoutOrderStore(LicensingDbContext db, Application.Subscriptions.ICapacityChangeQuoteStore changes,
    Application.Changes.IScheduledCapacityReductionStore reductions) : ICheckoutOrderStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<bool> ReductionOrderCurrentAsync(CheckoutQuoteV1 quote, DateTimeOffset now, CancellationToken ct) =>
        reductions.ReductionOrderCurrentAsync(quote, now, ct);

    public Task<bool> IsReductionOwnerAsync(Guid account, Guid order, Guid actor, CancellationToken ct) =>
        reductions.IsReductionOwnerAsync(account, order, actor, ct);

    // Raw SQL reason: Multi-array UNNEST binds corresponding rows in one atomic statement without widening the existing snapshot.
    public Task<bool> HasConflictingPaidCoverageAsync(Guid account, Guid[] shops, Guid? excludeTerm, DateTimeOffset startsAt,
        DateTimeOffset endsAt, CancellationToken ct) =>
        shops.Length == 0 ? Task.FromResult(false) : db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT FROM unnest({shops}) AS s(shop_id)
                WHERE public.shop_has_conflicting_paid_coverage({account}, s.shop_id, {excludeTerm}::uuid, {startsAt}, {endsAt})
            ) AS "Value"
            """).SingleAsync(ct);

    public async Task<bool> IncreaseStillCurrentAsync(CheckoutQuoteV1 quote, DateTimeOffset now, CancellationToken ct)
    {
        if (quote.Increase is null)
        {
            return true;
        }

        if (quote.TermId is not { } term
                || await changes.SourceAsync(
                    quote.AccountId,
                    term,
                    now,
                    ct) is not { CompleteEvidence: true, Superseded: false, Closed: false } live)
        {
            return false;
        }

        var hash = live.Hash();
        return await db.SelectScalar(
                () => ((
            from persistedRow8 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CapacityChangeQuoteRecord>()
            .AsNoTracking()
            where ((((((persistedRow8.AccountId == quote.AccountId)
                && (persistedRow8.QuoteId == quote.OrderId))
                && (persistedRow8.TermId == term))
                && (persistedRow8.SourceHash == hash))
                && (persistedRow8.SnapshotHash == quote.Increase.QuoteHash))
                && (PostgresJsonFunctions.Boolean((PostgresJsonFunctions.Text(persistedRow8.Snapshot, "suspensionDisclosed"))) != null
                && PostgresJsonFunctions.Boolean(
                    (PostgresJsonFunctions.Text(persistedRow8.Snapshot, "suspensionDisclosed"))) == live.Suspended))
            select 1)).Any())
            .SingleAsync(ct);
    }

    public Task<bool> IsIncreaseOwnerAsync(Guid account, Guid order, Guid actor, CancellationToken ct) =>
        db.SelectScalar(
            () => ((
        from q in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CapacityChangeQuoteRecord>()
        .AsNoTracking()
        from m in db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
        .AsNoTracking()
        .Where(m => (q.AccountId == m.AccountId))
        where ((((((q.AccountId == account)
            && (q.QuoteId == order))
            && (q.ActorId == actor))
            && (m.MerchantUserId == actor))
            && (m.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)(1)))
            && (m.Role == (Intelibill.Licensing.Domain.Entities.BillingAccountRole)(1)))
        select 1)).Any())
        .SingleAsync(ct);

    public async Task<StoredCheckoutQuote?> FindAsync(Guid account, Guid id, bool byOperation, CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var row = await db.Database.SqlQuery<QuoteRow>($"""
            SELECT q.business_reference, q.snapshot::text AS snapshot, q.actor_id AS actor_id, q.request_hash AS request_hash,
                   a.operation_key AS accept_key, a.accepted_at AS accepted_at
            FROM public.checkout_orders q
            LEFT JOIN public.checkout_order_acceptances a USING (account_id, order_id)
            WHERE q.account_id = {account} AND
                (({byOperation} AND q.operation_key = {id}) OR (NOT {byOperation} AND q.order_id = {id}))
            """).SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return null;
        }

        var quote = JsonSerializer.Deserialize<CheckoutQuoteV1>(row.Snapshot, Json)! with { Reference = row.BusinessReference };
        if (row.AcceptKey is { } key && row.AcceptedAt is { } acceptedAt)
        {
            quote = quote with { Acceptance = new(key, quote.Revision, quote.SnapshotHash, acceptedAt) };
        }

        return new(quote, row.ActorId, row.RequestHash);
    }

    public async Task<CheckoutSource?> SourceAsync(Guid account, Guid? term, Guid[] requested, CancellationToken ct)
    {
        if (term is { } id)
        {
            var prior = await ReadTermAsync(account, id, ct);
            var shops = await ReadTermShopsAsync(account, id, ct);
            var roster = await CountTermRosterAsync(account, id, ct);
            return prior is not null && shops.Length is > 0 and <= CheckoutOrdersV1.MaxShops
                ? new(shops, prior) { RosterComplete = roster == shops.Length } : null;
        }

        var selected = await ReadSourceShopsAsync(account, requested, ct);
        return selected.Length == requested.Length && selected.All(shop => shop.TermId is null)
            ? new(selected, null, await ReadTrialSourcesAsync(account, requested, ct)) : null;
    }

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private Task<CheckoutTrialSource[]> ReadTrialSourcesAsync(Guid account, Guid[] shops, CancellationToken ct) =>
        db.Database.SqlQuery<CheckoutTrialSource>($"""
            SELECT h.shop_id, h.term_id, coalesce(e.revision, 0) AS revision, coalesce(e.ends_at, h.ends_at) AS ends_at
            FROM public.trial_history h
            LEFT JOIN LATERAL (SELECT revision, ends_at FROM public.trial_extensions e
                WHERE e.account_id = h.account_id AND e.shop_id = h.shop_id ORDER BY revision DESC LIMIT 1) e ON true
            WHERE h.account_id = {account} AND h.shop_id = ANY({shops}) ORDER BY h.shop_id
            """).ToArrayAsync(ct);

    // A shop's active paid coverage is its effective paid link unless it was released by an early handoff.
    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private async Task<CheckoutSourceShop[]> ReadSourceShopsAsync(Guid account, Guid[] requested, CancellationToken ct) =>
        await db.Database.SqlQuery<CheckoutSourceShop>($"""
            SELECT a.shop_id AS shop_id, a.shop_name AS name, a.request_id AS request_id,
                   CASE WHEN p.term_id IS NOT NULL THEN CASE WHEN p.is_released THEN NULL::uuid ELSE p.term_id END
                       ELSE a.term_id END AS term_id,
                   a.applied_at AS applied_at, a.coverage_ends_at AS coverage_ends_at
            FROM public.current_shop_affiliations a
            LEFT JOIN LATERAL public.shop_effective_paid_link(a.account_id, a.shop_id, NULL, NULL) p ON true
            WHERE a.account_id = {account} AND a.shop_id = ANY({requested})
            ORDER BY a.shop_id LIMIT {CheckoutOrdersV1.MaxShops + 1}
            """).ToArrayAsync(ct);

    // Effective final holders of the term (including any persisted early-replacement handoffs).
    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private async Task<CheckoutSourceShop[]> ReadTermShopsAsync(Guid account, Guid term, CancellationToken ct) =>
        await db.Database.SqlQuery<CheckoutSourceShop>($"""
            SELECT a.shop_id AS shop_id, a.shop_name AS name, a.request_id AS request_id, {term} AS term_id,
                   a.applied_at AS applied_at,
                   coalesce(CASE WHEN a.term_id = {term} THEN a.coverage_ends_at END, t.ends_at) AS coverage_ends_at
            FROM public.term_effective_roster({account}, {term}, NULL) er
            JOIN public.current_shop_affiliations a ON a.account_id = {account} AND a.shop_id = er.shop_id
                AND a.request_id = er.affiliation_request_id
            JOIN public.subscription_coverage_terms t ON t.account_id = {account} AND t.term_id = {term}
            ORDER BY a.shop_id LIMIT {CheckoutOrdersV1.MaxShops + 1}
            """).ToArrayAsync(ct);

    private Task<int> CountTermRosterAsync(
        Guid account,
        Guid term,
        CancellationToken ct) => db.TermEffectiveRoster(account, term, null)
        .AsNoTracking()
        .CountAsync(ct);

    // Only the latest paid period is a renewal source: a term another fulfilment already extended is stale.
    // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
    private Task<CheckoutRenewalSource?> ReadTermAsync(Guid account, Guid term, CancellationToken ct) =>
        db.Database.SqlQuery<CheckoutRenewalSource>($"""
            SELECT t.starts_at AS starts_at, t.ends_at AS ends_at, coalesce(i.capacity,t.capacity) AS capacity,
                   coalesce(i.plan_version,f.plan_version_id) AS plan_version_id,
                   coalesce(i.members,f.member_allowance) AS member_allowance,
                   coalesce(i.gross,f.price_paise) AS price_paise, null::bigint AS switch_funding_paise, f.development_fixture,
                   rd.new_access_ends_at AS refund_access_ends_at, coalesce(rd.term_revision,0) AS refund_revision,
                   f.basis AS basis, f.billing_period AS period, f.anchor_local AS anchor_local,
                   f.period_ordinal AS ordinal, f.calendar_version AS calendar_version,
                   f.access_policy_version AS access_policy_version, coalesce((
                       SELECT max(c.revision) FROM public.scheduled_subscription_changes c
                       WHERE c.account_id = t.account_id AND c.term_id = t.term_id), 0) AS cancellation_revision,
                   coalesce(i.target_revision,0) AS capacity_revision,
                   CASE WHEN i.capacity>1 THEN 'Grouped' ELSE t.mode END AS mode, EXISTS (SELECT FROM public.payment_fulfilments r WHERE r.account_id = t.account_id
                       AND r.term_id = t.term_id AND (r.predecessor_term_id IS NOT NULL OR EXISTS (
                           SELECT FROM public.paid_fresh_starts x WHERE x.account_id = r.account_id AND x.order_id = r.order_id))) AS renewed,
                   (SELECT sr.schedule_id FROM public.scheduled_capacity_reductions sr
                       WHERE sr.account_id = t.account_id AND sr.term_id = t.term_id
                           AND sr.state IN ('Scheduled','Funded','Applying','NeedsResolution','NeedsReview') LIMIT 1) AS active_reduction_id,
                   EXISTS (SELECT FROM public.scheduled_capacity_reductions sr
                       WHERE sr.account_id = t.account_id AND sr.term_id = t.term_id
                           AND (sr.state IN ('Funded','Applying','NeedsResolution')
                               OR (sr.state = 'NeedsReview' AND NOT public.reduction_review_settled(sr.account_id, sr.schedule_id))
                               OR (sr.state = 'Scheduled' AND EXISTS (
                                   SELECT FROM public.checkout_orders q
                                   WHERE q.account_id = sr.account_id AND q.term_id = sr.term_id
                                       AND q.snapshot->'reduction'->>'scheduleId' = sr.schedule_id::text
                                       AND (EXISTS (SELECT FROM public.payment_attempts a
                                               WHERE a.account_id = q.account_id AND a.order_id = q.order_id
                                                   AND (NOT EXISTS (SELECT FROM public.payment_events e
                                                           WHERE e.attempt_id = a.attempt_id AND e.kind = 'CheckoutFailed')
                                                       OR EXISTS (SELECT FROM public.verified_payments v
                                                           WHERE v.attempt_id = a.attempt_id)))
                                           OR EXISTS (SELECT FROM public.manual_payment_receipts r
                                               WHERE r.account_id = q.account_id AND r.order_id = q.order_id)))))) AS blocks_restored_access
            FROM public.subscription_coverage_terms t
            LEFT JOIN LATERAL (SELECT capacity,target_revision,plan_version,members,gross FROM public.capacity_increases
                WHERE account_id=t.account_id AND term_id=t.term_id AND state='Applied' ORDER BY target_revision DESC LIMIT 1) i ON true
            LEFT JOIN LATERAL (SELECT new_access_ends_at, term_revision FROM public.applied_refund_decisions
                WHERE account_id=t.account_id AND term_id=t.term_id AND term_revision IS NOT NULL
                ORDER BY term_revision DESC LIMIT 1) rd ON true
            JOIN public.subscription_term_facts f USING (account_id, term_id)
            WHERE t.account_id = {account} AND t.term_id = {term} AND NOT EXISTS (SELECT FROM public.capacity_increases i
                WHERE i.account_id=t.account_id AND i.term_id=t.term_id AND i.state='Pending')
                AND NOT EXISTS (SELECT FROM public.coverage_replacement_exceptions e
                WHERE e.account_id = t.account_id AND e.term_id = t.term_id AND e.state IN ('Preparing', 'Consuming', 'Aborting'))
                AND NOT EXISTS (SELECT FROM public.payment_fulfilments s
                WHERE s.account_id = t.account_id AND s.predecessor_term_id = t.term_id)
            """).SingleOrDefaultAsync(ct);

    public async Task<bool> SaveAsync(
        CheckoutQuoteV1 q,
        CheckoutSource source,
        Guid actor,
        Guid key,
        string requestHash,
        Guid replay,
        CancellationToken ct)
    {
        if (!CheckoutOrderEvidence.IsComplete(q, source))
        {
            return false;
        }

        if (q.PlanSwitch is not null
                && source.Prior is { CapacityRevision: > 0 }
                && !await IncreaseFixturesMatchAsync(q, ct))
        {
            return false;
        }
        // Children first, header last: the deferred key on (account_id, order_id, replay_id) ties every shop row to
        // the header written with the same delegation use, which only this transaction consumed.
        var shops = source.OrderShops(q.Replacement);
        if (await SaveShopsAsync(q, shops, replay, ct) != shops.Length)
        {
            return false;
        }

        if (q.FreshStart is not null
                && !await SaveTrialSourcesAsync(q, shops, source.Trials ?? [], ct))
        {
            return false;
        }

        await ReferenceInsert.RunAsync(
                db,
                "checkout_orders",
                async () =>
        {
            var statementRow = CreateCheckoutOrderRecordForSave(q, actor, key, requestHash, replay);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            return await statementWrite.SaveChangesAsync(ct);
        },
                ct);
        await BillingChangeVersions.OrderAsync(db, q.AccountId, q.OrderId, ct);
        return true;
    }

    // A shop is written only while it is still affiliated under the request the quote read, applied by its creation.
    // Raw SQL reason: Multi-array UNNEST binds corresponding rows in one atomic statement without widening the existing snapshot.
    private Task<int> SaveShopsAsync(
        CheckoutQuoteV1 q,
        CheckoutOrderShop[] shops,
        Guid replay,
        CancellationToken ct) =>
        db.Database.ExecuteSqlAsync(
            $"""
                            INSERT INTO public.checkout_order_shops
                                (account_id, order_id, shop_id, shop_name, affiliation_request_id, replay_id, shop_reference, city)
                            SELECT a.account_id, {q.OrderId}, a.shop_id, coalesce(d.name,a.shop_name), a.request_id, {replay}, d.shop_reference, d.city
                            FROM unnest({shops
        .Select(s => s.ShopId).ToArray()}, {shops
        .Select(s => s.AffiliationRequestId).ToArray()})
                                AS s(shop_id, request_id)
                            JOIN public.current_shop_affiliations a
                                ON a.account_id = {q.AccountId} AND a.shop_id = s.shop_id AND a.request_id = s.request_id
                            LEFT JOIN public.registered_shops d ON d.shop_id = a.shop_id
                            WHERE a.applied_at <= {q.CreatedAt}
                            """,
            ct);

    // Each frozen trial must still be its shop's latest revision, and a first purchase freezes every trial shop it names.
    private async Task<bool> SaveTrialSourcesAsync(
        CheckoutQuoteV1 quote,
        CheckoutOrderShop[] shops,
        CheckoutTrialSource[] trials,
        CancellationToken ct)
    {
        // Raw SQL reason: Multi-array UNNEST binds corresponding rows in one atomic statement without widening the existing snapshot.
        var frozen = trials.Length == 0 ? 0 : await db.Database.ExecuteSqlAsync(
                $"""
                            INSERT INTO public.checkout_trial_sources (account_id, order_id, shop_id, trial_term_id, revision, ends_at)
                            SELECT h.account_id, {quote.OrderId}, h.shop_id, h.term_id, s.revision, s.ends_at
                            FROM unnest({trials
            .Select(t => t.ShopId).ToArray()}, {trials
            .Select(t => t.TermId).ToArray()},
                                {trials
            .Select(t => t.Revision).ToArray()}, {trials
            .Select(t => t.EndsAt.ToUniversalTime()).ToArray()})
                                AS s(shop_id, trial_term_id, revision, ends_at)
                            JOIN public.trial_history h
                                ON h.account_id = {quote.AccountId} AND h.shop_id = s.shop_id AND h.term_id = s.trial_term_id
                            LEFT JOIN LATERAL (SELECT revision, ends_at FROM public.trial_extensions e
                                WHERE e.account_id = h.account_id AND e.shop_id = h.shop_id ORDER BY revision DESC LIMIT 1) e ON true
                            WHERE s.revision = coalesce(e.revision, 0) AND s.ends_at = coalesce(e.ends_at, h.ends_at)
                            """,
                ct);
        if (frozen != trials.Length)
        {
            return false;
        }

        return quote.TermId is not null
                || await CountTrialShopsAsync(quote.AccountId, shops, ct) == trials.Length;
    }

    private Task<int> CountTrialShopsAsync(
        Guid account,
        CheckoutOrderShop[] shops,
        CancellationToken ct) =>
        db.Set<TrialHistoryRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && shops
        .Select(s => s.ShopId).ToArray().Contains(persistedRow.ShopId)))
        .CountAsync(ct);

    public async Task<CheckoutShopPageV1> PageAsync(Guid account, Guid? order, Guid? after, CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var rows = await (order is { } id ? db.Database.SqlQuery<CheckoutShopV1>(
                $"""
                                SELECT s.shop_id, s.shop_name AS name, q.term_id, s.city::text, s.shop_reference::text,
                                    NULL::text AS term_reference, NULL::timestamptz AS term_starts_at, NULL::timestamptz AS term_ends_at
                                FROM public.checkout_order_shops s JOIN public.checkout_orders q USING (account_id, order_id)
                                WHERE s.account_id = {account} AND s.order_id = {id}
                                    AND ({after}::uuid IS NULL OR s.shop_id > {after})
                                ORDER BY s.shop_id LIMIT {CheckoutOrdersV1.PageSize + 1}
                                """) : db.Database.SqlQuery<CheckoutShopV1>(
                $"""
                                SELECT a.shop_id, coalesce(d.name,a.shop_name) AS name, subject.term_id, d.city::text, d.shop_reference::text,
                                    t.business_reference AS term_reference, t.starts_at AS term_starts_at,
                                    CASE WHEN t.term_id IS NOT NULL THEN coalesce(p.coverage_ends_at,t.ends_at) END AS term_ends_at
                                FROM public.current_shop_affiliations a
                                LEFT JOIN public.registered_shops d ON d.shop_id = a.shop_id
                                LEFT JOIN LATERAL public.shop_effective_paid_link(a.account_id, a.shop_id, NULL, NULL) p ON true
                                CROSS JOIN LATERAL (
                                    SELECT CASE WHEN p.is_released THEN NULL::uuid ELSE coalesce(p.term_id,a.term_id) END AS term_id
                                ) subject
                                LEFT JOIN public.subscription_coverage_terms t ON t.account_id=a.account_id AND t.term_id=subject.term_id
                                WHERE a.account_id = {account} AND ({after}::uuid IS NULL OR a.shop_id > {after})
                                ORDER BY a.shop_id LIMIT {CheckoutOrdersV1.PageSize + 1}
                                """))
            .ToListAsync(ct);
        var items = rows
            .Take(CheckoutOrdersV1.PageSize).ToArray();
        return new(account, order, items, rows.Count > items.Length ? items[^1].ShopId : null);
    }

    public Task<Guid[]> ShopIdsAsync(
        Guid account,
        Guid order,
        CancellationToken ct) =>
        db.Set<CheckoutOrderShopRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && persistedRow.OrderId == order))
        .OrderBy(persistedRow => persistedRow.ShopId)
        .Select(persistedRow => persistedRow.ShopId)
        .ToArrayAsync(ct);

    public Task<StoredCheckoutAcceptance?> FindAcceptanceAsync(
        Guid account,
        Guid key,
        CancellationToken ct) =>
        db.Set<CheckoutOrderAcceptanceRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && persistedRow.OperationKey == key))
        .Select(
            persistedRow => new StoredCheckoutAcceptance(persistedRow.OrderId, persistedRow.ActorId, persistedRow.RequestHash))
        .SingleOrDefaultAsync(ct);

    public async Task<int> AcceptAsync(
        CheckoutQuoteV1 quote,
        CheckoutAcceptanceV1 acceptance,
        Guid actor,
        Guid request,
        Guid replay,
        string requestHash,
        CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        var rows = await db.Database.ExecuteSqlAsync(
                $"""
                            INSERT INTO public.checkout_order_acceptances (account_id, order_id, actor_id, membership_revision,
                                request_id, operation_key, request_hash, replay_id, quote_revision, snapshot_hash,
                                customer_terms_version, refund_policy_version, accepted_at)
                            SELECT account_id, {quote.OrderId}, merchant_user_id, revision, {request}, {acceptance.OperationKey},
                                {requestHash}, {replay}, {acceptance.QuoteRevision}, {acceptance.SnapshotHash},
                                {quote.CustomerTermsVersion}, {quote.RefundPolicyVersion}, {acceptance.AcceptedAt}
                            FROM public.billing_account_members WHERE account_id = {quote.AccountId} AND merchant_user_id = {actor}
                                AND status = 1 AND role IN (1, 2)
                            """,
                ct);
        if (rows == 1)
        {
            await BillingChangeVersions.OrderAsync(db, quote.AccountId, quote.OrderId, ct);
        }

        return rows;
    }

    private sealed record QuoteRow(
        string BusinessReference,
        string Snapshot,
        Guid ActorId,
        string RequestHash,
        Guid? AcceptKey,
        DateTimeOffset? AcceptedAt);
}
