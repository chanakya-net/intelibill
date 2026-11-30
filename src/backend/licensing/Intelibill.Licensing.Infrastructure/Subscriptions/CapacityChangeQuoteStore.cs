using System.Text.Json;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Restrictions;
using Intelibill.Licensing.Infrastructure.Status;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Subscriptions;

/// <summary>
/// SQL-owned capacity-change quote evidence. Every read runs inside the delegation transaction, so row-level security
/// limits it to the delegated account and the live owner; the term facts come from fulfilment, never the catalogue.
/// </summary>
internal sealed class CapacityChangeQuoteStore(LicensingDbContext db, SubscriptionAccessFactsReader reader) : ICapacityChangeQuoteStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<(CapacityChangeQuoteV1 Quote, PaymentProviderPin Pin, long Revision)?> PayableAsync(Guid account,
        Guid term, Guid quote, Guid actor, CancellationToken ct)
    {
        var row = await db.Database.SqlQuery<PayableRow>($"""
            SELECT snapshot::text, provider_id, provider_account_id, provider_environment, provider_configuration_version,
                routing_revision FROM public.capacity_change_quotes
            WHERE account_id = {account} AND term_id = {term} AND quote_id = {quote} AND actor_id = {actor}
                AND outcome = 'Payable' AND EXISTS (SELECT FROM public.billing_account_members m
                    WHERE m.account_id={account} AND m.merchant_user_id={actor} AND m.status=1 AND m.role=1)
            """).SingleOrDefaultAsync(ct);
        return row is null ? null : (JsonSerializer.Deserialize<CapacityChangeQuoteV1>(row.Snapshot, Json)!,
            new(row.ProviderId, row.ProviderAccountId, row.ProviderEnvironment, row.ProviderConfigurationVersion), row.RoutingRevision);
    }

    private sealed record PayableRow(string Snapshot, string ProviderId, string ProviderAccountId,
        string ProviderEnvironment, string ProviderConfigurationVersion, long RoutingRevision);

    public async Task<StoredCapacityChangeQuote?> FindAsync(Guid account, Guid operationKey, CancellationToken ct)
    {
        var row = await db.Database.SqlQuery<QuoteRow>($"""
            SELECT snapshot::text AS snapshot, actor_id, request_hash, business_reference AS reference
            FROM public.capacity_change_quotes WHERE account_id = {account} AND operation_key = {operationKey}
            """).SingleOrDefaultAsync(ct);
        return row is null ? null
            : new(JsonSerializer.Deserialize<CapacityChangeQuoteV1>(row.Snapshot, Json)! with { Reference = row.Reference },
                row.ActorId, row.RequestHash);
    }

    public async Task<CapacityChangeSource?> SourceAsync(Guid account, Guid term, DateTimeOffset now, CancellationToken ct)
    {
        var row = await reader.ReadTermAsync(account, term, ct);
        if (row is null)
            return null;

        var facts = SubscriptionStatusProjection.ToFacts(row);
        var trial = row.Trial;
        var expectedBasis = trial is null ? SubscriptionBasis.Paid : SubscriptionBasis.Trial;
        var complete = facts.Evidence == TermEvidenceState.Complete && facts.Basis == expectedBasis;
        var superseded = await SupersededAsync(account, term, ct);
        var shops = await ShopsAsync(account, term, ct);
        var ids = shops.Select(s => s.ShopId).ToArray();
        return new(row.TermId, row.StartsAt.ToUniversalTime(), (trial?.ExtendedEndsAt ?? row.EndsAt).ToUniversalTime(),
            row.Capacity, row.Basis, row.BillingPeriod, row.AnchorLocal, row.PeriodOrdinal, row.CalendarVersion,
            trial?.MemberCap ?? row.MemberAllowance, row.PricePaise, row.Currency, row.PlanVersionId,
            trial?.DevelopmentFixture ?? row.DevelopmentFixture == true, trial is not null, superseded,
            row.Cancellation?.Version ?? 0, await SuspendedAsync(account, ids, now, ct), await ClosedAsync(account, ids, ct),
            shops, complete, trial?.ComputationVersion ?? row.AccessPolicyVersion);
    }

    private Task<bool> SupersededAsync(Guid account, Guid term, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.payment_fulfilments f
                    WHERE f.account_id = {account} AND f.predecessor_term_id = {term})
                OR EXISTS (SELECT FROM public.payment_trial_conversions c
                    WHERE c.account_id = {account} AND c.trial_term_id = {term})
                OR EXISTS (SELECT FROM public.applied_refund_decisions rd
                    WHERE rd.account_id = {account} AND rd.term_id = {term} AND rd.treatment <> 'Preserve') AS "Value"
            """).SingleAsync(ct);

    // Effective paid holders of the term (applying any persisted slot handoffs), or a trial's shop.
    private Task<CapacityChangeSourceShop[]> ShopsAsync(Guid account, Guid term, CancellationToken ct) =>
        db.Database.SqlQuery<CapacityChangeSourceShop>($"""
            SELECT shop_id, name, request_id FROM (
                SELECT a.shop_id AS shop_id, a.shop_name AS name, a.request_id AS request_id
                FROM public.term_effective_roster({account}, {term}, NULL) er
                JOIN public.current_shop_affiliations a ON a.account_id = {account} AND a.shop_id = er.shop_id
                    AND a.request_id = er.affiliation_request_id
                UNION
                SELECT a.shop_id, a.shop_name, a.request_id FROM public.trial_history h
                JOIN public.current_shop_affiliations a ON a.account_id = h.account_id AND a.shop_id = h.shop_id
                WHERE h.account_id = {account} AND h.term_id = {term}
            ) covered ORDER BY shop_id LIMIT {CheckoutOrdersV1.MaxShops + 1}
            """).ToArrayAsync(ct);

    private Task<bool> SuspendedAsync(Guid account, Guid[] shops, DateTimeOffset now, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.active_operational_restrictions r WHERE r.account_id = {account}
                AND r.effective_at <= {now} AND (r.shop_id IS NULL OR r.shop_id = ANY({shops}))) AS "Value"
            """).SingleAsync(ct);

    private async Task<bool> ClosedAsync(Guid account, Guid[] shops, CancellationToken ct) =>
        await ClosureStore.AccountClosedAsync(db, account, ct) || await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.active_operational_closure_targets c
                WHERE c.account_id = {account} AND c.shop_id = ANY({shops})) AS "Value"
            """).SingleAsync(ct);

    public async Task<bool> SaveAsync(CapacityChangeQuoteV1 q, CapacityChangeSource source, PaymentProviderPin? pin,
        long? routingRevision, Guid actor, Guid key, string requestHash, Guid replay, CancellationToken ct)
    {
        if (!CapacityChangeQuoteEvidence.IsComplete(q, source))
            return false;
        // Children first, header last: the deferred key on (account_id, quote_id, replay_id) ties every shop row to the
        // header written with the same delegation use, which only this transaction consumed.
        if (await SaveShopsAsync(q, source.Shops, replay, ct) != source.Shops.Length)
            return false;
        await ReferenceInsert.RunAsync(db, "capacity_change_quotes", () => db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.capacity_change_quotes (account_id, quote_id, term_id, actor_id, operation_key, request_hash,
                replay_id, outcome, reason, source_plan_version_id, target_plan_version_id, prior_capacity, target_capacity,
                prior_member_allowance, target_member_allowance, shop_count, shop_hash, source_hash, purchased_gross_paise,
                target_gross_paise, difference_paise, amount_paise, interval_starts_at, paid_through, total_seconds,
                remaining_seconds, proration_version, provider_id, provider_account_id, provider_environment,
                provider_configuration_version, routing_revision, created_at, expires_at, snapshot_hash, snapshot)
            VALUES ({q.AccountId}, {q.QuoteId}, {q.TermId}, {actor}, {key}, {requestHash}, {replay}, {q.Outcome}, {q.Reason},
                {q.SourcePlanVersionId}, {q.TargetPlanVersionId}, {q.PriorCapacity}, {q.TargetCapacity},
                {q.PriorMemberAllowance}, {q.TargetMemberAllowance}, {q.ShopCount}, {q.ShopHash}, {q.SourceHash},
                {q.PurchasedGrossPaise}, {q.TargetGrossPaise}, {q.DifferencePaise}, {q.AmountPaise}, {q.IntervalStartsAt},
                {q.PaidThrough}, {q.TotalSeconds}, {q.RemainingSeconds}, {q.ProrationVersion}, {pin?.ProviderId},
                {pin?.ProviderAccountId}, {pin?.Environment}, {pin?.ConfigurationVersion}, {routingRevision},
                {q.CreatedAt}, {q.ExpiresAt}, {q.SnapshotHash}, {JsonSerializer.Serialize(q, Json)}::jsonb)
            """, ct), ct);
        return true;
    }

    // A shop is written only while it is still affiliated under the request and name the source read.
    private Task<int> SaveShopsAsync(CapacityChangeQuoteV1 q, CapacityChangeSourceShop[] shops, Guid replay,
        CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.capacity_change_quote_shops (account_id, quote_id, shop_id, shop_name, affiliation_request_id, replay_id)
            SELECT a.account_id, {q.QuoteId}, a.shop_id, a.shop_name, a.request_id, {replay}
            FROM unnest({shops.Select(s => s.ShopId).ToArray()}, {shops.Select(s => s.Name).ToArray()},
                {shops.Select(s => s.RequestId).ToArray()}) AS s(shop_id, shop_name, request_id)
            JOIN public.current_shop_affiliations a ON a.account_id = {q.AccountId} AND a.shop_id = s.shop_id
                AND a.request_id = s.request_id AND a.shop_name = s.shop_name
            """, ct);

    public async Task<CapacityChangeShopPageV1?> PageAsync(Guid account, Guid term, Guid quote, Guid? after, CancellationToken ct)
    {
        var exists = await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.capacity_change_quotes
                WHERE account_id = {account} AND term_id = {term} AND quote_id = {quote}) AS "Value"
            """).SingleAsync(ct);
        if (!exists)
            return null;
        var rows = await db.Database.SqlQuery<CapacityChangeShopV1>($"""
            SELECT shop_id AS shop_id, shop_name AS name FROM public.capacity_change_quote_shops
            WHERE account_id = {account} AND quote_id = {quote} AND ({after}::uuid IS NULL OR shop_id > {after})
            ORDER BY shop_id LIMIT {CapacityChangeQuotesV1.PageSize + 1}
            """).ToListAsync(ct);
        var items = rows.Take(CapacityChangeQuotesV1.PageSize).ToArray();
        return new(account, quote, items, rows.Count > items.Length ? items[^1].ShopId : null);
    }

    private sealed record QuoteRow(string Snapshot, Guid ActorId, string RequestHash, string Reference);
}
