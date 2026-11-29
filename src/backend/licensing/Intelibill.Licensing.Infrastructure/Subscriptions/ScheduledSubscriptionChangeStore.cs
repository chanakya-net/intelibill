using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Status;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Subscriptions;

internal sealed class ScheduledSubscriptionChangeStore(LicensingDbContext db, SubscriptionAccessFactsReader reader)
    : IScheduledSubscriptionChangeStore
{
    public Task<TermFactsRow?> ReadTermAsync(Guid account, Guid term, CancellationToken ct) =>
        reader.ReadTermAsync(account, term, ct);

    public Task<CancellationShop[]> ReadAssignedShopsAsync(Guid account, Guid term, CancellationToken ct) =>
        db.Database.SqlQuery<CancellationShop>($"""
            SELECT shop_id, request_id, shop_name, applied_at, coverage_ends_at
            FROM public.subscription_cancellation_scope({account}, {term})
            ORDER BY shop_id
            """).ToArrayAsync(ct);

    public Task<CancellationShopV1[]> ReadFrozenShopsAsync(Guid account, Guid change, Guid? after, CancellationToken ct) =>
        db.Database.SqlQuery<CancellationShopV1>($"""
            SELECT shop_id, shop_name FROM public.scheduled_subscription_change_shops
            WHERE account_id = {account} AND change_id = {change} AND ({after}::uuid IS NULL OR shop_id > {after}::uuid)
            ORDER BY shop_id LIMIT {SubscriptionCancellationsV1.PageSize + 1}
            """).ToArrayAsync(ct);

    public Task<CancellationReceipt?> FindReceiptAsync(Guid account, Guid key, CancellationToken ct) =>
        db.Database.SqlQuery<CancellationReceipt>($"""
            SELECT r.actor_id, r.payload_hash, c.term_id, c.kind, c.change_id, c.withdraws_change_id AS withdrawn_change_id,
                c.revision, c.effective_at, c.recorded_at, c.policy_version, c.shop_count
            FROM public.subscription_cancellation_receipts r JOIN public.scheduled_subscription_changes c USING (account_id, change_id)
            WHERE r.account_id = {account} AND r.operation_key = {key}
            """).SingleOrDefaultAsync(ct);

    public Task<bool> HasSuccessorAsync(Guid account, Guid term, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.payment_fulfilments f
                WHERE f.account_id = {account} AND f.predecessor_term_id = {term}) AS "Value"
            """).SingleAsync(ct);

    public async Task<bool> AppendAsync(VerifiedBillingDelegation proof, CancellationSource source, Guid change, long revision,
        Guid operationKey, string payloadHash, DateTimeOffset at, CancellationToken ct)
    {
        // Header, then its shops, then the receipt that seals the accepted scope.
        var row = source.Term;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.scheduled_subscription_changes
                (change_id, account_id, term_id, revision, kind, effective_at, recorded_at, policy_version, shop_count, shop_hash)
            VALUES ({change}, {row.AccountId}, {row.TermId}, {revision}, {CancellationReceipt.ScheduleKind}, {row.EndsAt}, {at},
                {SubscriptionCancellationsV1.Policy}, {source.Shops.Length}, {source.ShopHash})
            """, ct);
        if (await AppendShopsAsync(source, change, at, ct) != source.Shops.Length)
            return false;
        await AppendReceiptAsync(proof, row.AccountId, change, operationKey, payloadHash, source.SourceHash, ct);
        return true;
    }

    // A shop is frozen only while it is in the term's cancellation scope, applied by the change and covered to its boundary.
    private Task<int> AppendShopsAsync(CancellationSource source, Guid change, DateTimeOffset at, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.scheduled_subscription_change_shops (account_id, change_id, shop_id, request_id, shop_name)
            SELECT {source.Term.AccountId}, {change}, a.shop_id, a.request_id, a.shop_name
            FROM unnest({source.Shops.Select(s => s.ShopId).ToArray()}::uuid[],
                {source.Shops.Select(s => s.RequestId).ToArray()}::uuid[],
                {source.Shops.Select(s => s.ShopName).ToArray()}::text[]) AS shops(shop_id, request_id, shop_name)
            JOIN public.subscription_cancellation_scope({source.Term.AccountId}, {source.Term.TermId}) a
                ON a.shop_id = shops.shop_id AND a.request_id = shops.request_id AND a.shop_name = shops.shop_name
            WHERE a.applied_at <= {at} AND a.coverage_ends_at = {source.Term.EndsAt}
            """, ct);

    public async Task<bool> AppendWithdrawalAsync(VerifiedBillingDelegation proof, CancellationWithdrawal withdrawal,
        CancellationToken ct)
    {
        // The boundary, policy and frozen scope are copied from the scheduled change this revision directly follows.
        var appended = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.scheduled_subscription_changes (change_id, account_id, term_id, revision, kind, effective_at,
                recorded_at, policy_version, shop_count, shop_hash, withdraws_change_id)
            SELECT {withdrawal.Change}, s.account_id, s.term_id, {withdrawal.Revision}, {CancellationReceipt.WithdrawKind},
                s.effective_at, {withdrawal.At}, s.policy_version, s.shop_count, s.shop_hash, s.change_id
            FROM public.scheduled_subscription_changes s
            WHERE s.account_id = {withdrawal.AccountId} AND s.term_id = {withdrawal.TermId}
                AND s.change_id = {withdrawal.Withdrawn.ChangeId} AND s.kind = {CancellationReceipt.ScheduleKind}
                AND s.revision = {withdrawal.Revision - 1} AND s.recorded_at <= {withdrawal.At}
            """, ct);
        if (appended != 1)
            return false;
        await AppendReceiptAsync(proof, withdrawal.AccountId, withdrawal.Change, withdrawal.OperationKey,
            withdrawal.PayloadHash, withdrawal.SourceHash, ct);
        return true;
    }

    // The receipt names the accepting Owner or Manager at their live membership revision. Delegation authority already
    // admitted only those roles under the account lock, so a missing row is a broken invariant, not a business refusal.
    private async Task AppendReceiptAsync(VerifiedBillingDelegation proof, Guid account, Guid change, Guid operationKey,
        string payloadHash, string sourceHash, CancellationToken ct)
    {
        var written = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.subscription_cancellation_receipts
                (change_id, account_id, operation_key, actor_id, membership_revision, request_id, payload_hash, source_hash)
            SELECT {change}, {account}, {operationKey}, {proof.ActorId}, m.revision, {proof.RequestId}, {payloadHash}, {sourceHash}
            FROM public.billing_account_members m
            WHERE m.account_id = {account} AND m.merchant_user_id = {proof.ActorId} AND m.status = 1 AND m.role IN (1, 2)
            """, ct);
        if (written != 1)
            throw new InvalidOperationException("Cancellation acceptance has no live Owner or Manager membership.");
    }
}
