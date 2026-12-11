using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class BillingInvitationStore
{

    public async Task<BillingMemberV1?> EditOwnNameAsync(Guid accountId, Guid actorId, string? displayName, CancellationToken ct)
    {
        var row = await (
            from persistedRow230 in db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
            .AsNoTracking()
            where (((persistedRow230.AccountId == accountId)
                && (persistedRow230.MerchantUserId == actorId))
                && (persistedRow230.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)(1)))
            select new RosterRow(
                persistedRow230.Id,
                (int)persistedRow230.Role,
                (int)persistedRow230.Revision,
                true,
                EF
            .Property<System.String>(persistedRow230, "BusinessReference"),
                (string?)null))
            .SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return null;
        }

        if (await SaveDisplayNameAsync(accountId, row.MemberId, displayName, ct) == 1)
        {
            await BillingChangeVersions.AccountAsync(db, accountId, ct);
        }

        return (row with
        {
            DisplayName = displayName
        }

        ).ToContract();
    }

    public async Task<BillingMemberV1?> FindManagerAsync(Guid recipientActorId, CancellationToken ct)
    {
        var row = await db.BillingMemberDescriptors(Guid.Empty, recipientActorId)
            .AsNoTracking()
            .Select(
                persistedRow => new RosterRow(
                (Guid)persistedRow.MemberId!,
                (int)persistedRow.Role!,
                (int)persistedRow.Revision!,
                (bool)persistedRow.IsCurrent!,
                persistedRow.Reference!,
                persistedRow.DisplayName))
            .SingleOrDefaultAsync(ct);
        return row?.ToContract();
    }

    // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
    private Task<int> SaveDisplayNameAsync(Guid accountId, Guid memberId, string? displayName, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.billing_member_display_names(member_id, account_id, display_name)
            VALUES ({memberId}, {accountId}, {displayName})
            ON CONFLICT(member_id) DO UPDATE SET display_name = excluded.display_name
            WHERE billing_member_display_names.display_name IS DISTINCT FROM excluded.display_name
            """, ct);
}
