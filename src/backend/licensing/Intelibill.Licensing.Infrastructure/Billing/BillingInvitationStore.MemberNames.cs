using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class BillingInvitationStore
{
    public async Task<BillingMemberV1?> EditOwnNameAsync(Guid accountId, Guid actorId, string? displayName, CancellationToken ct)
    {
        var row = await db.Database.SqlQuery<RosterRow>($"""
            SELECT id AS member_id, role, revision, true AS is_current, business_reference AS reference, NULL::text AS display_name
            FROM public.billing_account_members
            WHERE account_id = {accountId} AND merchant_user_id = {actorId} AND status = 1
            """).SingleOrDefaultAsync(ct);
        if (row is null)
            return null;

        if (await SaveDisplayNameAsync(accountId, row.MemberId, displayName, ct) == 1)
            await BillingChangeVersions.AccountAsync(db, accountId, ct);
        return (row with { DisplayName = displayName }).ToContract();
    }

    public async Task<BillingMemberV1?> FindManagerAsync(Guid recipientActorId, CancellationToken ct)
    {
        var row = await db.Database.SqlQuery<RosterRow>($"""
            SELECT member_id, role, revision, is_current, reference, display_name
            FROM public.billing_member_descriptors({Guid.Empty}, {recipientActorId})
            """).SingleOrDefaultAsync(ct);
        return row?.ToContract();
    }

    private Task<int> SaveDisplayNameAsync(Guid accountId, Guid memberId, string? displayName, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.billing_member_display_names(member_id, account_id, display_name)
            VALUES ({memberId}, {accountId}, {displayName})
            ON CONFLICT(member_id) DO UPDATE SET display_name = excluded.display_name
            WHERE billing_member_display_names.display_name IS DISTINCT FROM excluded.display_name
            """, ct);
}
