using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

/// <summary>
/// Raw statements without RETURNING: the account becomes visible only once its owner row exists, so
/// row-level security would refuse a returning insert of the account itself.
/// </summary>
internal sealed class BillingAccountStore(LicensingDbContext db) : IBillingAccountStore
{
    public async Task<bool> TryCreateAsync(BillingAccount account, BillingAccountMember owner,
        CancellationToken cancellationToken)
    {
        // Raw SQL reason: Account bootstrap lacks SELECT authority until its owner exists; INSERT must not add a RETURNING read.
        var inserted = await ReferenceInsert.RunAsync(db, "billing_accounts", () => db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.billing_accounts
                (id, name, created_by_merchant_user_id, creation_key, creation_request_hash, created_at)
            VALUES ({account.Id}, {account.Name}, {account.CreatedByMerchantUserId}, {account.CreationKey},
                {account.CreationRequestHash}, {account.CreatedAt})
            """,
            cancellationToken), cancellationToken, ["pk_billing_accounts", "ix_billing_accounts_created_by_merchant_user_id_creation_key"]);
        if (inserted != 1)
        {
            return false;
        }

        // Raw SQL reason: Account bootstrap lacks SELECT authority until its owner exists; INSERT must not add a RETURNING read.
        await ReferenceInsert.RunAsync(db, "billing_account_members", () => db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.billing_account_members
                (id, account_id, merchant_user_id, role, status, revision, created_at)
            VALUES ({owner.Id}, {owner.AccountId}, {owner.MerchantUserId}, {(int)owner.Role}, {(int)owner.Status},
                {owner.Revision}, {owner.CreatedAt})
            """, cancellationToken), cancellationToken);
        await BillingChangeVersions.AccountAsync(db, account.Id, cancellationToken);
        await BillingChangeVersions.ActorAsync(db, owner.MerchantUserId, cancellationToken);
        return true;
    }

    public async Task<StoredBillingAccount?> FindAsync(Guid accountId, Guid actorId, CancellationToken cancellationToken)
    {
        var rows = await (
            from a in db.Set<Intelibill.Licensing.Domain.Entities.BillingAccount>()
            .AsNoTracking()
            from m in db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
            .AsNoTracking()
            .Where(m => (m.AccountId == a.Id))
            where (((a.Id == accountId)
                && (m.MerchantUserId == actorId))
                && (m.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)((int)BillingAccountMemberStatus.Active)))
            select new AccountRow(
                a.Id,
                a.Name,
                a.CreatedByMerchantUserId,
                a.CreationRequestHash,
                a.CreatedAt,
                (int)m.Role,
                EF
            .Property<System.String>(a, "BusinessReference")))
            .ToListAsync(cancellationToken);
        return rows is [var row] ? new StoredBillingAccount(
                row.Id,
                row.Name,
                row.CreatedByMerchantUserId,
                row.CreationRequestHash,
                row.CreatedAt,
                (BillingAccountRole)row.Role,
                row.BusinessReference) : null;
    }

    public async Task<IReadOnlyList<Guid>> ListActorAccountIdsAsync(
        Guid actorId,
        Guid? after,
        int limit,
        CancellationToken cancellationToken) =>
        await db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.MerchantUserId == actorId
            && persistedRow.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)((int)BillingAccountMemberStatus
                .Active))
            && persistedRow.AccountId.CompareTo(after ?? Guid.Empty) > 0))
        .OrderBy(persistedRow => persistedRow.AccountId)
        .Take(limit)
        .Select(persistedRow => persistedRow.AccountId)
        .ToListAsync(cancellationToken);

    private sealed record AccountRow(Guid Id, string Name, Guid CreatedByMerchantUserId, byte[] CreationRequestHash,
        DateTimeOffset CreatedAt, int Role, string BusinessReference);
}
