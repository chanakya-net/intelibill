using System.Data;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Status;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Notifications;

internal sealed partial class NotificationPlanStore(
    LicensingDbContext db,
    SubscriptionAccessFactsReader factsReader,
    IClosureStore closures,
    NotificationDestinationProtector protector,
    [FromKeyedServices(SubscriptionStatusRegistration.ClockKey)] TimeProvider decisionClock) : INotificationPlanStore
{

    public async Task<IReadOnlyList<Guid>> DiscoverAccountsAsync(
        DateTimeOffset now,
        Guid? afterAccount,
        int take,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SetLocalConfigAsync(LicensingSessionSetting.NotificationPlanner, "on", ct);
        var accounts = await db.DueNotificationPlanning(now, afterAccount, take)
            .AsNoTracking()
            .Select(persistedRow => (Guid)persistedRow.AccountId!)
            .ToListAsync(ct);
        await tx.CommitAsync(ct);
        return accounts;
    }

    public async Task<AccountPlanContext?> ReadAccountPlanContextAsync(
        Guid accountId,
        DateTimeOffset now,
        int termPageSize,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await db.SetLockTimeoutAsync(LockWait.Brief, ct);
        await EnterAccountAsync(accountId, ct);

        var isAccountClosed = await closures.AccountClosedAsync(accountId, ct);
        if (isAccountClosed)
        {
            await tx.CommitAsync(ct);
            return new AccountPlanContext(accountId, true, false, [], [], []);
        }

        var isAccountSuspended = await NotificationPlanSourceQueries.IsAccountSuspendedAsync(db, accountId, now, ct);
        var members = await ReadActiveMembersAsync(accountId, ct);
        var contacts = await ReadEligibleContactsAsync(accountId, ct);
        var terms = await NotificationPlanSourceQueries.ReadEffectiveTermSourcesAsync(
            db,
            factsReader,
            accountId,
            now,
            Math.Clamp(termPageSize, 1, 100),
            filterTermIds: null,
            ct);
        await tx.CommitAsync(ct);

        return new AccountPlanContext(
            accountId,
            IsAccountClosed: false,
            isAccountSuspended,
            members,
            contacts,
            terms);
    }

    private Task<int> EnterAccountAsync(
        Guid accountId,
        CancellationToken ct) =>
        db.SetLocalConfigsAsync(
            [
            (LicensingSessionSetting.BillingAccountId, accountId.ToString("D")),
            (LicensingSessionSetting.NotificationPlanner, "on")],
            ct);

    private async Task<IReadOnlyList<BillingMemberSnapshot>> ReadActiveMembersAsync(Guid accountId, CancellationToken ct)
    {
        const int pageSize = 100;
        var results = new List<BillingMemberSnapshot>();
        Guid? afterUser = null;
        while (true)
        {
            var rows = await db.AccountNotificationBillingMembers(accountId, afterUser, pageSize)
                .AsNoTracking()
                .Select(
                    persistedRow => new MemberRow(
                    (Guid)persistedRow.Id!,
                    (Guid)persistedRow.MerchantUserId!,
                    (int)persistedRow.Role!,
                    (int)persistedRow.Revision!))
                .ToListAsync(ct);
            if (rows.Count == 0)
            {
                break;
            }

            foreach (var row in rows)
            {
                results.Add(
                        new BillingMemberSnapshot(row.Id, row.MerchantUserId, (BillingAccountRole)row.Role, row.Revision));
            }

            afterUser = rows[^1].MerchantUserId;
            if (rows.Count < pageSize)
            {
                break;
            }
        }

        return results;
    }

    private async Task<IReadOnlyList<BillingContactSnapshot>> ReadEligibleContactsAsync(Guid accountId, CancellationToken ct)
    {
        var rows = await (
            from persistedRow187 in db.Set<Intelibill.Licensing.Domain.Entities.BillingNoticeContact>()
            .AsNoTracking()
            where ((((persistedRow187.AccountId == accountId)
                && (persistedRow187.VerifiedAt != null))
                && (persistedRow187.OptedInAt != null))
                && (persistedRow187.RevokedAt == null))
            orderby persistedRow187.Id
            select new ContactRow(
                persistedRow187.Id,
                (Guid?)persistedRow187.MerchantUserId,
                persistedRow187.DestinationHash,
                persistedRow187.ProtectedDestination,
                persistedRow187.DestinationHint,
                persistedRow187.Locale,
                (int)persistedRow187.Revision))
            .ToListAsync(ct);
        var list = new List<BillingContactSnapshot>(rows.Count);
        foreach (var row in rows)
        {
            var email = protector.UnprotectContactDestination(accountId, row.Id, row.ProtectedDestination);
            if (string.IsNullOrWhiteSpace(email))
            {
                continue;
            }

            list.Add(
                    new BillingContactSnapshot(
                    row.Id,
                    row.MerchantUserId,
                    row.DestinationHash,
                    email,
                    row.DestinationHint,
                    row.Locale,
                    row.Revision));
        }

        return list;
    }

    private sealed record MemberRow(Guid Id, Guid MerchantUserId, int Role, int Revision);

    private sealed record ContactRow(
        Guid Id,
        Guid? MerchantUserId,
        byte[] DestinationHash,
        string ProtectedDestination,
        string DestinationHint,
        string Locale,
        int Revision);
}
