using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.Persistence;
using System.Data;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Catalogue;

/// <summary>
/// Catalogue tables are forced-RLS: rows are visible and writable only inside a transaction whose
/// transaction-local <c>app.catalogue_admin_id</c> names a live Licensing Manager.
/// </summary>
internal sealed class CatalogueDraftStore(LicensingDbContext context) : ICatalogueDraftStore
{
    public async Task<ErrorOr<T>> InTransactionAsync<T>(Func<CancellationToken, Task<ErrorOr<T>>> operation,
        CancellationToken token)
    {
        try
        {
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
            await context.SetLockTimeoutAsync(LockWait.Brief, token);
            var result = await operation(token);
            if (result.IsError)
            {
                return result;
            }

            await context.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return result;
        }
        catch (Exception exception) when (SqlState(exception) == PostgresErrorCodes.LockNotAvailable)
        {
            return Errors.Catalogue.Busy;
        }
        catch (Exception exception) when (SqlState(exception) == PostgresErrorCodes.UniqueViolation)
        {
            // A concurrent save created the same plan or the open trial draft first.
            return Errors.Catalogue.DraftVersionConflict;
        }
    }

    public async Task<(AdminIdentity? Actor, AdminSession? Session)> LockAuthorityAsync(
        AdminSessionCaller caller,
        CancellationToken token)
    {
        var actors = await context.Set<AdminIdentity>().Where(row => row.Id == caller.AdminId).ForShare().AsNoTracking().ToListAsync(token);
        // No-tracking ensures consecutive transactions in one request observe fresh session revocations under lock.
        var sessions = await context
            .Set<AdminSession>()
            .Where(row => row.Id == caller.SessionId
            && row.AdminId == caller.AdminId)
            .ForUpdate()
            .AsNoTracking()
            .ToListAsync(token);
        return (actors.SingleOrDefault(), sessions.SingleOrDefault());
    }

    public Task EnterCatalogueAsync(
        Guid adminId,
        CancellationToken token) =>
        context.SetLocalConfigAsync(LicensingSessionSetting.CatalogueAdminId, adminId.ToString("D"), token);

    public async Task<IReadOnlyList<(Plan Plan, PlanVersion Draft)>> ListPlanDraftsAsync(Guid? after, int take,
        CancellationToken token)
    {
        var plans = context.Set<Plan>().AsNoTracking();
        if (after is { } id)
        {
            plans = plans.Where(plan => plan.Id.CompareTo(id) > 0);
        }

        var rows = await plans
            .Join(context.Set<PlanVersion>().AsNoTracking().Where(version => version.Status == CatalogueVersionStatus.Draft),
                plan => plan.Id, version => version.PlanId, (plan, version) => new { plan, version })
            .OrderBy(row => row.plan.Id).Take(take).ToListAsync(token);
        return rows.Select(row => (row.plan, row.version)).ToArray();
    }

    public async Task<(Plan? Plan, PlanVersion? Draft)> LockPlanAsync(Guid planId, CancellationToken token)
    {
        await LockFenceAsync(context, $"catalogue:plan:{planId:D}", token);
        var plan = await context.Set<Plan>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == planId, token);
        if (plan is null)
        {
            return (null, null);
        }

        var drafts = await context
            .Set<PlanVersion>()
            .Where(row => row.PlanId == planId
            && row.Status == (CatalogueVersionStatus)1)
            .ForUpdate()
            .ToListAsync(token);
        return (plan, drafts.SingleOrDefault());
    }

    public Task<TrialPolicyVersion?> ReadTrialDraftAsync(CancellationToken token) =>
        context.Set<TrialPolicyVersion>().AsNoTracking()
            .SingleOrDefaultAsync(version => version.Status == CatalogueVersionStatus.Draft, token);

    public async Task<TrialPolicyVersion?> LockTrialDraftAsync(CancellationToken token)
    {
        await LockFenceAsync(context, "catalogue:trial", token);
        var drafts = await context
            .Set<TrialPolicyVersion>()
            .Where(row => row.Status == (CatalogueVersionStatus)1)
            .ForUpdate()
            .ToListAsync(token);
        return drafts.SingleOrDefault();
    }

    public Task<PlanVersion?> ReadPlanSourceAsync(Guid planId, Guid sourceId, CancellationToken token) =>
        context.Set<PlanVersion>().AsNoTracking().SingleOrDefaultAsync(
            version => version.PlanId == planId && version.Id == sourceId && version.Status != CatalogueVersionStatus.Draft, token);

    public Task<TrialPolicyVersion?> ReadTrialSourceAsync(Guid sourceId, CancellationToken token) =>
        context.Set<TrialPolicyVersion>().AsNoTracking().SingleOrDefaultAsync(
            version => version.Id == sourceId && version.Status != CatalogueVersionStatus.Draft, token);

    public async Task<int> NextPlanVersionNumberAsync(Guid planId, CancellationToken token) =>
        (await context.Set<PlanVersion>().Where(version => version.PlanId == planId)
            .MaxAsync(version => (int?)version.VersionNumber, token) ?? 0) + 1;

    public async Task<int> NextTrialVersionNumberAsync(CancellationToken token) =>
        (await context.Set<TrialPolicyVersion>().MaxAsync(version => (int?)version.VersionNumber, token) ?? 0) + 1;

    internal static Task LockFenceAsync(LicensingDbContext db, string resource, CancellationToken token) =>
        db.AcquireHashedAdvisoryXactLockAsync(resource, token);

    public void Add(object entity) => context.Add(entity);

    private static string? SqlState(Exception exception) =>
        (exception as PostgresException ?? exception.InnerException as PostgresException)?.SqlState;
}
