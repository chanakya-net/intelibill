using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Exports.Jobs.Queries.GetExportJob;

public sealed record GetExportJobQuery(Guid ShopId, Guid ActorUserId, Guid JobId);

public sealed class GetExportJobQueryHandler(
    IShopRepository shopRepository,
    IExportJobRepository exportJobRepository,
    TimeProvider clock)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<ExportJobDto>> HandleAsync(
        GetExportJobQuery query,
        CancellationToken cancellationToken)
    {
        var role = await shopRepository.GetActiveRoleAsync(
            query.ActorUserId,
            query.ShopId,
            cancellationToken);
        if (role is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Export.UserIsNotOwnerOrManager;
        }

        var job = await exportJobRepository.GetByIdForShopAsync(
            query.ShopId,
            query.JobId,
            cancellationToken);
        if (job is null)
        {
            return Errors.ExportJob.NotFound;
        }

        if (job.Kind == ExportJobKind.AuditSearch && role != ShopRole.Owner)
        {
            return Errors.Audit.OwnerOnly;
        }

        return ExportJobMapper.ToDto(job, clock.GetUtcNow());
    }
#pragma warning restore CA1062
}
