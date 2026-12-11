using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.GstApproval;
using Intelibill.Application.Features.Shops.Setup;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.GstCataloguePreparation;

public sealed record ExecuteBulkGstApplyCommand(
    Guid UserId,
    Guid ShopId,
    Guid ScanId,
    ExecuteBulkGstApplyRequest Request)
{
    public SessionClaims? Session { get; init; }
}

public sealed record GetBulkGstApplyQuery(
    Guid UserId,
    Guid ShopId,
    Guid BulkApplyId)
{
    public SessionClaims? Session { get; init; }
}

public sealed class ExecuteBulkGstApplyCommandHandler(
    ShopSetupAccess access,
    IGstCataloguePreparationRepository repository,
    SingleSellableGstApprovalService approvalService,
    IItemRepository itemRepository,
    IInventoryBatchRepository batchRepository,
    IServiceRepository serviceRepository,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    IShopUpdatesNotifier updates)
{
    private const int BatchUnitSize = 20;

#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<BulkGstApplyResultDto>> HandleAsync(
        ExecuteBulkGstApplyCommand command,
        CancellationToken ct)
    {
        var operationKey = command.Request.OperationKey?.Trim();
        if (string.IsNullOrWhiteSpace(operationKey))
        {
            return Errors.GstCataloguePreparation.OperationKeyRequired;
        }

        if (command.Request.Rows is null || command.Request.Rows.Count == 0)
        {
            return Errors.GstCataloguePreparation.SelectionEmpty;
        }

        var deduplicatedRows = command.Request.Rows
            .GroupBy(r => r.RowId)
            .Select(g => g.First())
            .ToList();
        var now = clock.GetUtcNow();
        var requestHash = PreviewBulkGstApplyQueryHandler.ComputeSelectionHash(
            command.ScanId,
            command.Request.ActivationRevision,
            command.Request.PricePolicy,
            deduplicatedRows);

        var init = await InitializeOrReplayBulkApplyAsync(command, operationKey, requestHash, deduplicatedRows.Count, ct);
        if (init.IsError)
        {
            return init.Errors;
        }

        if (init.Value.AlreadyFinished is { } finished)
        {
            return finished;
        }

        var bulkApplyId = init.Value.BulkApplyId;
        var outcomes = init.Value.ExistingOutcomes;
        var completedIds = outcomes.Select(o => o.RowId).ToHashSet();
        var pendingRefs = deduplicatedRows.Where(r => !completedIds.Contains(r.RowId)).ToList();
        var chunks = pendingRefs.Chunk(BatchUnitSize).ToList();

        for (var i = 0; i < chunks.Count; i++)
        {
            foreach (var rowRef in chunks[i])
            {
                var outcome = await ApplySingleRowAsync(command, rowRef, now, ct);
                if (outcome.IsError)
                {
                    return outcome.Errors;
                }

                outcomes.Add(outcome.Value);
            }

            if (i < chunks.Count - 1)
            {
                var progress = await SaveBulkProgressAsync(command, bulkApplyId, outcomes, isFinal: false, now, ct);
                if (progress.IsError)
                {
                    return progress.Errors;
                }
            }
        }

        var completed = await SaveBulkProgressAsync(command, bulkApplyId, outcomes, isFinal: true, now, ct);
        if (!completed.IsError)
        {
            await updates.NotifyShopUpdateAsync("ShopTaxProfileChanged", command.ShopId, [], now, CancellationToken.None);
        }

        return completed;
    }
#pragma warning restore CA1062

    private Task<ErrorOr<(Guid BulkApplyId, List<BulkApplyRowOutcomeDto> ExistingOutcomes, BulkGstApplyResultDto? AlreadyFinished)>>
        InitializeOrReplayBulkApplyAsync(
            ExecuteBulkGstApplyCommand command,
            string operationKey,
            string requestHash,
            int totalCount,
            CancellationToken ct)
    {
        return access.WriteAsync<(Guid, List<BulkApplyRowOutcomeDto>, BulkGstApplyResultDto?)>(
            command.Session,
            command.UserId,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            async (shop, lease, token) =>
            {
                if (ShopSetupAccess.Denial(lease.CurrentDecision(), allowSetup: true) is { } denied)
                {
                    return denied;
                }

                var existing = await repository.FindBulkApplyByOperationKeyAsync(shop.Id, operationKey, token);
                if (existing is not null)
                {
                    if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
                    {
                        return Errors.GstCataloguePreparation.BulkApplyOperationConflict;
                    }

                    var existingOutcomes = DeserializeOutcomes(existing.ResultsJson);
                    if (existing.Status != GstCatalogueBulkApplyStatus.Running)
                    {
                        return (existing.Id, existingOutcomes, (BulkGstApplyResultDto?)ToResultDto(existing, existingOutcomes));
                    }

                    // Prevent concurrent double-execution while another request is actively applying the same key.
                    var lastTouch = existing.UpdatedAt ?? existing.CreatedAt;
                    if (clock.GetUtcNow() - lastTouch < TimeSpan.FromSeconds(60))
                    {
                        return Errors.GstCataloguePreparation.BulkApplyOperationConflict;
                    }

                    return (existing.Id, existingOutcomes, (BulkGstApplyResultDto?)null);
                }

                var scan = await repository.GetScanByIdAsync(shop.Id, command.ScanId, token);
                if (scan is null)
                {
                    return Errors.GstCataloguePreparation.ScanNotFound;
                }

                if (PreviewBulkGstApplyQueryHandler.ValidateProfileForApply(shop, scan, command.Request.ActivationRevision) is { } guard)
                {
                    return guard;
                }

                var created = GstCatalogueBulkApply.Create(
                    shop.Id,
                    scan.Id,
                    operationKey,
                    requestHash,
                    command.Request.ActivationRevision,
                    command.Request.PricePolicy,
                    command.UserId,
                    totalCount);
                await repository.AddBulkApplyAsync(created, token);
                return (created.Id, new List<BulkApplyRowOutcomeDto>(), (BulkGstApplyResultDto?)null);
            },
            ct);
    }

    private Task<ErrorOr<BulkApplyRowOutcomeDto>> ApplySingleRowAsync(
        ExecuteBulkGstApplyCommand command,
        BulkSelectionRowRef rowRef,
        DateTimeOffset now,
        CancellationToken ct)
    {
        return access.WriteAsync<BulkApplyRowOutcomeDto>(
            command.Session,
            command.UserId,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            (shop, lease, token) => ApproveCurrentRowAsync(command, rowRef, now, shop, lease, token),
            ct);
    }

    private async Task<ErrorOr<BulkApplyRowOutcomeDto>> ApproveCurrentRowAsync(
        ExecuteBulkGstApplyCommand command,
        BulkSelectionRowRef rowRef,
        DateTimeOffset now,
        Shop shop,
        ShopLicenceLease lease,
        CancellationToken token)
    {
        if (ShopSetupAccess.Denial(lease.CurrentDecision(), allowSetup: true) is { } denied)
        {
            return denied;
        }

        var rows = await repository.GetRowsByIdsAsync(shop.Id, command.ScanId, [rowRef.RowId], token);
        var row = rows.Count > 0 ? rows[0] : null;
        if (row is null)
        {
            return StaleOutcome(rowRef.RowId, GstCatalogueSellableKind.Item, Guid.Empty, string.Empty, "RowNotFound");
        }

        if (CheckCurrentRow(shop, command, row, rowRef) is { } outcome)
        {
            return outcome;
        }

        var staged = await StageRowApprovalAsync(shop, command, row, rowRef, now, token);
        if (staged.IsError)
        {
            var isStale = staged.FirstError.Code == Errors.GstApproval.SellableVersionConflict.Code
                || staged.FirstError.Code == Errors.GstApproval.ActivationRevisionMismatch.Code;
            return new BulkApplyRowOutcomeDto(
                row.Id,
                row.SellableKind,
                row.SellableId,
                row.DisplayName,
                isStale ? "Stale" : "Failed",
                staged.FirstError.Code,
                null);
        }

        row.MarkApplied(now);
        try
        {
            await unitOfWork.SaveChangesAsync(token);
        }
        catch (Exception ex) when (unitOfWork.IsConcurrencyConflict(ex))
        {
            return StaleOutcome(
                row.Id,
                row.SellableKind,
                row.SellableId,
                row.DisplayName,
                Errors.GstApproval.SellableVersionConflict.Code);
        }

        var dto = staged.Value.ToDto();
        return new BulkApplyRowOutcomeDto(
            row.Id,
            row.SellableKind,
            row.SellableId,
            row.DisplayName,
            "Applied",
            null,
            dto.ApprovedRevision);
    }

    private static BulkApplyRowOutcomeDto? CheckCurrentRow(
        Shop shop,
        ExecuteBulkGstApplyCommand command,
        GstCatalogueScanRow row,
        BulkSelectionRowRef rowRef)
    {
        if (shop.TaxProfileRevision != command.Request.ActivationRevision)
        {
            return StaleOutcome(
                row.Id,
                row.SellableKind,
                row.SellableId,
                row.DisplayName,
                Errors.GstApproval.ActivationRevisionMismatch.Code);
        }

        if (row.RowVersion != rowRef.ExpectedRowVersion)
        {
            return StaleOutcome(
                row.Id,
                row.SellableKind,
                row.SellableId,
                row.DisplayName,
                Errors.GstCataloguePreparation.SelectionVersionConflict.Code);
        }

        if (row.Status == GstCatalogueScanRowStatus.Applied)
        {
            return new BulkApplyRowOutcomeDto(
                row.Id,
                row.SellableKind,
                row.SellableId,
                row.DisplayName,
                "Applied",
                null,
                shop.GstConversionRevision ?? shop.TaxProfileRevision);
        }

        return null;
    }

    private async Task<ErrorOr<StagedSellableApproval>> StageRowApprovalAsync(
        Shop shop,
        ExecuteBulkGstApplyCommand command,
        GstCatalogueScanRow row,
        BulkSelectionRowRef rowRef,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var hsn = rowRef.OverrideHsnCode ?? row.ProposedHsnCode;
        var supplyClass = rowRef.OverrideSupplyClass ?? row.ProposedSupplyClass ?? GstSupplyClass.Taxable;
        var rate = rowRef.OverrideTaxRatePercent ?? row.ProposedTaxRatePercent ?? 0m;

        if (row.SellableKind == GstCatalogueSellableKind.Item)
        {
            var item = await itemRepository.GetByIdAsync(row.SellableId, ct);
            if (item is null || item.ShopId != shop.Id || item.Version != row.InputVersion)
            {
                return Errors.GstApproval.SellableVersionConflict;
            }

            var lots = (await batchRepository.GetByItemAsync(shop.Id, item.Id, ct))
                .Where(b => !b.IsVoided)
                .ToList();
            if (!string.Equals(GstCatalogueEvidenceEvaluator.ComputeLotsVersionHash(lots), row.LotsVersionHash, StringComparison.Ordinal))
            {
                return Errors.GstApproval.SellableVersionConflict;
            }

            var lotOverrides = lots.Select(l => new ApproveLotGstOverride(l.Id, l.Version)).ToList();
            return await approvalService.StageItemApprovalAsync(
                shop,
                command.UserId,
                new ApproveItemGstRequest(
                    item.Id,
                    item.Version,
                    command.Request.ActivationRevision,
                    hsn,
                    supplyClass,
                    rate,
                    command.Request.PricePolicy,
                    lotOverrides),
                now,
                ct);
        }

        var service = await serviceRepository.GetByIdAsync(row.SellableId, ct);
        if (service is null || service.ShopId != shop.Id || service.Version != row.InputVersion)
        {
            return Errors.GstApproval.SellableVersionConflict;
        }

        return await approvalService.StageServiceApprovalAsync(
            shop,
            command.UserId,
            new ApproveServiceGstRequest(
                service.Id,
                service.Version,
                command.Request.ActivationRevision,
                hsn,
                supplyClass,
                rate,
                command.Request.PricePolicy),
            now,
            ct);
    }

    private Task<ErrorOr<BulkGstApplyResultDto>> SaveBulkProgressAsync(
        ExecuteBulkGstApplyCommand command,
        Guid bulkApplyId,
        List<BulkApplyRowOutcomeDto> outcomes,
        bool isFinal,
        DateTimeOffset now,
        CancellationToken ct)
    {
        return access.WriteAsync<BulkGstApplyResultDto>(
            command.Session,
            command.UserId,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            async (shop, lease, token) =>
            {
                if (ShopSetupAccess.Denial(lease.CurrentDecision(), allowSetup: true) is { } denied)
                {
                    return denied;
                }

                var apply = await repository.GetBulkApplyByIdAsync(shop.Id, bulkApplyId, token);
                if (apply is null)
                {
                    return Errors.GstCataloguePreparation.BulkApplyNotFound;
                }

                var applied = outcomes.Count(o => o.Outcome == "Applied");
                var stale = outcomes.Count(o => o.Outcome == "Stale");
                var failed = outcomes.Count(o => o.Outcome == "Failed");
                var json = JsonSerializer.Serialize(outcomes);
                if (isFinal)
                {
                    apply.Complete(applied, stale, failed, json, now);
                }
                else
                {
                    apply.UpdateProgress(applied, stale, failed, json);
                }

                var scan = await repository.GetScanByIdAsync(shop.Id, command.ScanId, token);
                if (scan is not null)
                {
                    var counts = await repository.CountStatusesAsync(shop.Id, scan.Id, token);
                    scan.RefreshCounts(counts.Total, counts.Scanned, counts.Ready, counts.NeedsReview, counts.Applied, counts.Failed);
                }

                return ToResultDto(apply, outcomes);
            },
            ct);
    }

    private static BulkApplyRowOutcomeDto StaleOutcome(
        Guid rowId,
        GstCatalogueSellableKind kind,
        Guid sellableId,
        string displayName,
        string reasonCode) =>
        new(rowId, kind, sellableId, displayName, "Stale", reasonCode, null);

    internal static List<BulkApplyRowOutcomeDto> DeserializeOutcomes(string json) =>
        JsonSerializer.Deserialize<List<BulkApplyRowOutcomeDto>>(json) ?? [];

    internal static BulkGstApplyResultDto ToResultDto(GstCatalogueBulkApply apply, IReadOnlyList<BulkApplyRowOutcomeDto> outcomes) =>
        new(
            apply.Id,
            apply.ScanId,
            apply.OperationKey,
            apply.ActivationRevision,
            apply.PricePolicy,
            apply.Status,
            apply.TotalCount,
            apply.AppliedCount,
            apply.StaleCount,
            apply.FailedCount,
            apply.CreatedAt,
            apply.CompletedAt,
            outcomes);
}

public sealed class GetBulkGstApplyQueryHandler(
    ShopSetupAccess access,
    IGstCataloguePreparationRepository repository)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public Task<ErrorOr<BulkGstApplyResultDto>> HandleAsync(GetBulkGstApplyQuery query, CancellationToken ct) =>
        access.ReadAsync<BulkGstApplyResultDto, BulkGstApplyResultDto>(
            query.Session,
            query.UserId,
            query.ShopId,
            async (role, token) =>
            {
                if (role != ShopRole.Owner)
                {
                    return (ErrorOr<BulkGstApplyResultDto>)Errors.Shop.UserIsNotOwner;
                }

                var apply = await repository.GetBulkApplyByIdAsync(query.ShopId, query.BulkApplyId, token);
                if (apply is null)
                {
                    return Errors.GstCataloguePreparation.BulkApplyNotFound;
                }

                var outcomes = ExecuteBulkGstApplyCommandHandler.DeserializeOutcomes(apply.ResultsJson);
                return ExecuteBulkGstApplyCommandHandler.ToResultDto(apply, outcomes);
            },
            (result, _) => result,
            ct);
#pragma warning restore CA1062
}
