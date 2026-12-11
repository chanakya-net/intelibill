using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.Persistence;
using System.Data;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Status;

/// <summary>
/// Transaction-local status scope. Settings are set with <c>is_local</c>, so commit or rollback clears them
/// before the pooled connection is reused. Storage failures become an explicit unavailable outcome.
/// </summary>
internal sealed partial class SubscriptionStatusStore(LicensingDbContext db, ILogger<SubscriptionStatusStore> logger)
    : ISubscriptionStatusStore
{

    public Task UseShopAsync(
        Guid shop,
        CancellationToken ct) => db.SetLocalConfigAsync(LicensingSessionSetting.StatusShopId, shop.ToString("D"), ct);

    public Task UseAccountAsync(
        Guid account,
        CancellationToken ct) =>
        db.SetLocalConfigAsync(LicensingSessionSetting.BillingAccountId, account.ToString("D"), ct);

    public async Task<bool> HoldsCommercialRoleAsync(Guid account, Guid actor, CancellationToken ct)
    {
        var roles = await db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.MerchantUserId == actor)
                && persistedRow.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)((int)BillingAccountMemberStatus
                    .Active)))
            .ForShare()
            .Select(persistedRow => (int)persistedRow.Role)
            .ToListAsync(ct);
        return roles is [(int)BillingAccountRole.Owner or (int)BillingAccountRole.Manager];
    }

    public async Task<ErrorOr<T>> InProviderTransactionAsync<T>(Func<CancellationToken, Task<ErrorOr<T>>> operation,
        CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            await db.SetLockTimeoutAsync(LockWait.Brief, ct);
            var result = await operation(ct);
            if (!result.IsError)
            {
                await transaction.CommitAsync(ct);
            }

            return result;
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or InvalidOperationException
        { InnerException: NpgsqlException })
        {
            ct.ThrowIfCancellationRequested();
            LogUnavailable(logger, exception.GetType().Name);
            return Errors.Status.Unavailable;
        }
    }

    public async Task<(AdminIdentity? Actor, AdminSession? Session)> LockProviderAsync(AdminSessionCaller caller,
        CancellationToken ct)
    {
        var actor = await LockProviderIdentityAsync(caller.AdminId, ct);
        var session = await AdminAuthorityLocks.LockSessionAsync(db, caller, ct);
        return (actor, session);
    }

    public async Task<(AdminIdentity? Actor, AdminSession? Session)> LockProviderForReadAsync(AdminSessionCaller caller,
        CancellationToken ct)
    {
        var actor = await LockProviderIdentityAsync(caller.AdminId, ct);
        var sessions = await db
            .Set<AdminSession>()
            .Where(row => row.Id == caller.SessionId
            && row.AdminId == caller.AdminId)
            .ForShare()
            .AsNoTracking()
            .ToListAsync(ct);
        return (actor, sessions.SingleOrDefault());
    }

    private async Task<AdminIdentity?> LockProviderIdentityAsync(Guid adminId, CancellationToken ct)
    {
        var actors = await db.Set<AdminIdentity>().Where(row => row.Id == adminId).ForShare().AsNoTracking().ToListAsync(ct);
        return actors.SingleOrDefault();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Provider status read failed (StorageUnavailable); cause={Cause}.")]
    private static partial void LogUnavailable(ILogger logger, string cause);
}
