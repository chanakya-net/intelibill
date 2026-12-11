using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstLedger;

public sealed record BackfillGstOutwardLinesCommand(Guid ShopId, Guid UserId)
{
    public SessionClaims? Session { get; init; }
}

public sealed record GstOutwardBackfillResult(
    int SalesProjected,
    int LinesWritten,
    bool MoreRemaining);

public sealed class BackfillGstOutwardLinesCommandHandler(
    IUnitOfWork unitOfWork,
    IShopRepository shopRepository,
    ILiveSessionAuthority liveSessionAuthority,
    ITenantWriteScope tenantWriteScope,
    IShopLicenceFence licenceFence,
    IGstOutwardLineRepository gstOutwardLineRepository)
{
    private const int BatchSize = 1_000;

#pragma warning disable CA1062 // An explicit null guard on command would change exception behavior.
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<GstOutwardBackfillResult>> HandleAsync(
        BackfillGstOutwardLinesCommand command,
        CancellationToken cancellationToken)
    {
        if (!await IsLiveSessionAsync(command, cancellationToken))
        {
            return Errors.Auth.SessionInvalidated;
        }

        await unitOfWork.BeginTransactionAsync(cancellationToken);
        var committed = false;
        try
        {
            var accessError = await AuthorizeAndEnterFenceAsync(command, cancellationToken);
            if (accessError is { } denied)
            {
                return denied;
            }

            var batch = await ProjectNextBatchAsync(command.ShopId, cancellationToken);
            if (batch.Lines.Count > 0)
            {
                gstOutwardLineRepository.AddRange(batch.Lines);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            await unitOfWork.CommitTransactionAsync(cancellationToken);
            committed = true;
            return new GstOutwardBackfillResult(batch.SalesProjected, batch.Lines.Count, batch.MoreRemaining);
        }
        catch (Exception ex) when (unitOfWork.IsWriteFailure(ex))
        {
            return Errors.GstLedger.BackfillConflict;
        }
        finally
        {
            if (!committed)
            {
                await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                unitOfWork.ClearChanges();
            }
        }
    }
#pragma warning restore CA1062

    private Task<bool> IsLiveSessionAsync(
        BackfillGstOutwardLinesCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Session is not { ActiveShopId: { } activeShopId } session
            || activeShopId != command.ShopId
            || session.UserId != command.UserId)
        {
            return Task.FromResult(false);
        }

        return liveSessionAuthority.IsValidAsync(session, cancellationToken);
    }

    private async Task<Error?> AuthorizeAndEnterFenceAsync(
        BackfillGstOutwardLinesCommand command,
        CancellationToken cancellationToken)
    {
        var role = await shopRepository.GetActiveRoleAsync(command.UserId, command.ShopId, cancellationToken);
        if (role is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (role != ShopRole.Owner)
        {
            return Errors.Shop.AccessDenied;
        }

        await tenantWriteScope.EnterAsync(command.ShopId, cancellationToken);
        var lease = await licenceFence.EnterAsync(
            command.ShopId,
            LicenceAction.OperationalCapacity,
            cancellationToken);
        if (lease.IsError)
        {
            return lease.FirstError;
        }

        return lease.Value.CurrentDecision().EnforcedDenial();
    }

    private async Task<BackfillBatch> ProjectNextBatchAsync(
        Guid shopId,
        CancellationToken cancellationToken)
    {
        var candidateIds = await gstOutwardLineRepository.ListUnprojectedSaleIdsAsync(
            shopId,
            afterSaleId: null,
            take: BatchSize + 1,
            cancellationToken);
        if (candidateIds.Count == 0)
        {
            return new BackfillBatch(0, [], false);
        }

        var moreRemaining = candidateIds.Count > BatchSize;
        var batchIds = moreRemaining ? candidateIds.Take(BatchSize).ToArray() : candidateIds;
        var snapshots = await gstOutwardLineRepository.GetSaleSnapshotsAsync(shopId, batchIds, cancellationToken);
        var lines = new List<GstOutwardLine>();
        var salesProjected = 0;

        foreach (var snapshot in snapshots)
        {
            var projected = GstOutwardProjection.ForInvoice(
                shopId,
                snapshot.SaleId,
                snapshot.Document,
                GstReturnMonth.Of(snapshot.Document.BusinessDate));
            if (projected.Count == 0)
            {
                continue;
            }

            salesProjected++;
            lines.AddRange(projected);
        }

        return new BackfillBatch(salesProjected, lines, moreRemaining);
    }

    private sealed record BackfillBatch(
        int SalesProjected,
        List<GstOutwardLine> Lines,
        bool MoreRemaining);
}
