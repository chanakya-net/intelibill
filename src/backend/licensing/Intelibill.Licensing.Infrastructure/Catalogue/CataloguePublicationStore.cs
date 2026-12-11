using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Catalogue;

internal sealed class CataloguePublicationStore(LicensingDbContext context) : ICataloguePublicationStore
{
    public Task LockOperationAsync(Guid adminId, Guid key, CancellationToken token) =>
        CatalogueDraftStore.LockFenceAsync(context, $"catalogue:operation:{adminId:D}:{key:D}", token);

    public Task<CatalogueRetirement?> ReadRetirementAsync(Guid adminId, Guid key, CancellationToken token) =>
        context.Set<CatalogueRetirement>().AsNoTracking().SingleOrDefaultAsync(
            item => item.AdminId == adminId && item.OperationKey == key, token);

    public Task<CataloguePreparation?> ReadPreparationAsync(Guid adminId, Guid key, CancellationToken token) =>
        context.Set<CataloguePreparation>().AsNoTracking().SingleOrDefaultAsync(
            item => item.AdminId == adminId && item.OperationKey == key, token);

    public Task<CataloguePublication?> ReadPublicationAsync(Guid versionId, CancellationToken token) =>
        context.Set<CataloguePublication>().AsNoTracking().SingleOrDefaultAsync(item => item.VersionId == versionId, token);

    public async Task<TrialPolicyVersion?> LockPublishedTrialAsync(CancellationToken token)
    {
        await CatalogueDraftStore.LockFenceAsync(context, "catalogue:trial", token);
        var versions = await context
            .Set<TrialPolicyVersion>()
            .Where(row => row.Status == (CatalogueVersionStatus)2)
            .ForUpdate()
            .ToListAsync(token);
        return versions.SingleOrDefault();
    }

    public async Task<PlanVersion?> LockPublishedPlanAsync(Guid planId, CancellationToken token)
    {
        var versions = await context
            .Set<PlanVersion>()
            .Where(row => row.PlanId == planId
            && row.Status == (CatalogueVersionStatus)2)
            .ForUpdate()
            .ToListAsync(token);
        return versions.SingleOrDefault();
    }

    public Task MarkPublicCatalogueChangedAsync(bool developmentFixture, CancellationToken ct)
    {
        if (context.Database.CurrentTransaction is not null)
        {
            BillingChangeVersions.CatalogueChanged(context);
        }

        return context.Set<Intelibill.Licensing.Infrastructure.Data.Records.BillingCatalogueChangeVersionRecord>()
            .Where(row => row.DevelopmentFixture == developmentFixture)
            .ExecuteUpdateAsync(setters => setters
            .SetProperty(row => row.Stamp, row => Guid.NewGuid()), ct);
    }

    public Task FlushAsync(CancellationToken token) => context.SaveChangesAsync(token);
}
