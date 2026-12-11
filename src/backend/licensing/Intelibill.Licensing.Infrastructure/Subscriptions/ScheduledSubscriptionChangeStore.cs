using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Status;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Subscriptions;

internal sealed partial class ScheduledSubscriptionChangeStore(LicensingDbContext db, SubscriptionAccessFactsReader reader)
    : IScheduledSubscriptionChangeStore
{
    public Task<TermFactsRow?> ReadTermAsync(Guid account, Guid term, CancellationToken ct) =>
        reader.ReadTermAsync(account, term, ct);

    public Task<CancellationShop[]> ReadAssignedShopsAsync(
        Guid account,
        Guid term,
        CancellationToken ct) =>
        db.SubscriptionCancellationScope(account, term)
        .AsNoTracking()
        .OrderBy(persistedRow => persistedRow.ShopId)
        .Select(
            persistedRow => new CancellationShop(
            (Guid)persistedRow.ShopId!,
            (Guid)persistedRow.RequestId!,
            persistedRow.ShopName!,
            (DateTimeOffset)persistedRow.AppliedAt!,
            (DateTimeOffset?)persistedRow.CoverageEndsAt))
        .ToArrayAsync(ct);

    public Task<CancellationShopV1[]> ReadFrozenShopsAsync(
        Guid account,
        Guid change,
        Guid? after,
        CancellationToken ct) =>
        db.Set<ScheduledSubscriptionChangeShopRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.AccountId == account
            && persistedRow.ChangeId == change)
            && ((after == null
            || (after != null
            && persistedRow.ShopId.CompareTo(after!.Value) > 0)))))
        .OrderBy(persistedRow => persistedRow.ShopId)
        .Take(SubscriptionCancellationsV1.PageSize + 1)
        .Select(
            persistedRow => new CancellationShopV1(persistedRow.ShopId, persistedRow.ShopName))
        .ToArrayAsync(ct);

    public Task<CancellationReceipt?> FindReceiptAsync(Guid account, Guid key, CancellationToken ct) =>
        (
        from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.SubscriptionCancellationReceiptRecord>()
        .AsNoTracking()
        from c in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ScheduledSubscriptionChangeRecord>()
        .AsNoTracking()
        .Where(c => (r.AccountId == c.AccountId)
            && (r.ChangeId == c.ChangeId))
        where ((r.AccountId == account)
            && (r.OperationKey == key))
        select new CancellationReceipt(
            r.ActorId,
            r.PayloadHash,
            c.TermId,
            c.Kind,
            c.ChangeId,
            (Guid?)c.WithdrawsChangeId,
            (long)c.Revision,
            c.EffectiveAt,
            c.RecordedAt,
            c.PolicyVersion,
            (int)c.ShopCount))
        .SingleOrDefaultAsync(ct);

    public Task<bool> HasSuccessorAsync(
        Guid account,
        Guid term,
        CancellationToken ct) =>
        db.Set<PaymentFulfilmentRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && (persistedRow.PredecessorTermId != null
            && persistedRow.PredecessorTermId == term)))
        .AnyAsync(ct);

    public async Task<bool> AppendAsync(
        VerifiedBillingDelegation proof,
        CancellationSource source,
        (Guid Change, long Revision) version,
        (Guid OperationKey, string PayloadHash) operation,
        DateTimeOffset at,
        CancellationToken ct)
    {
        var (change, revision) = version;
        var (operationKey, payloadHash) = operation;
        // Header, then its shops, then the receipt that seals the accepted scope.
        var row = source.Term;
        {
            var statementRow = CreateScheduledSubscriptionChangeRecordForAppend(change, row, revision, at, source);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        if (await AppendShopsAsync(source, change, at, ct) != source.Shops.Length)
        {
            return false;
        }

        await AppendReceiptAsync(proof, row.AccountId, change, (operationKey, payloadHash), source.SourceHash, ct);
        return true;
    }

    // A shop is frozen only while it is in the term's cancellation scope, applied by the change and covered to its boundary.
    // Raw SQL reason: Multi-array UNNEST binds corresponding rows in one atomic statement without widening the existing snapshot.
    private Task<int> AppendShopsAsync(CancellationSource source, Guid change, DateTimeOffset at, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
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
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        var appended = await db.Database.ExecuteSqlAsync($"""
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
        {
            return false;
        }

        await AppendReceiptAsync(
            proof,
            withdrawal.AccountId,
            withdrawal.Change,
            (withdrawal.OperationKey, withdrawal.PayloadHash),
            withdrawal.SourceHash,
            ct);
        return true;
    }

    // The receipt names the accepting Owner or Manager at their live membership revision. Delegation authority already
    // admitted only those roles under the account lock, so a missing row is a broken invariant, not a business refusal.
    private async Task AppendReceiptAsync(
        VerifiedBillingDelegation proof,
        Guid account,
        Guid change,
        (Guid OperationKey, string PayloadHash) operation,
        string sourceHash,
        CancellationToken ct)
    {
        var (operationKey, payloadHash) = operation;
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        var written = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.subscription_cancellation_receipts
                (change_id, account_id, operation_key, actor_id, membership_revision, request_id, payload_hash, source_hash)
            SELECT {change}, {account}, {operationKey}, {proof.ActorId}, m.revision, {proof.RequestId}, {payloadHash}, {sourceHash}
            FROM public.billing_account_members m
            WHERE m.account_id = {account} AND m.merchant_user_id = {proof.ActorId} AND m.status = 1 AND m.role IN (1, 2)
            """, ct);
        if (written != 1)
        {
            throw new InvalidOperationException("Cancellation acceptance has no live Owner or Manager membership.");
        }
    }
}
