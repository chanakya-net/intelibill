using System.Security.Cryptography;
using System.Text;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.GstApproval;
using Intelibill.Application.Features.Shops.Setup;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.GstCataloguePreparation;

public sealed record PreviewBulkGstApplyQuery(
    Guid UserId,
    Guid ShopId,
    Guid ScanId,
    PreviewBulkGstApplyRequest Request)
{
    public SessionClaims? Session { get; init; }
}

public sealed class PreviewBulkGstApplyQueryHandler(
    ShopSetupAccess access,
    IShopRepository shops,
    IGstCataloguePreparationRepository repository)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public Task<ErrorOr<BulkGstApplyPreviewDto>> HandleAsync(
        PreviewBulkGstApplyQuery query,
        CancellationToken ct) =>
        access.ReadAsync<BulkGstApplyPreviewDto, BulkGstApplyPreviewDto>(
            query.Session,
            query.UserId,
            query.ShopId,
            async (role, token) =>
            {
                if (role != ShopRole.Owner)
                {
                    return (ErrorOr<BulkGstApplyPreviewDto>)Errors.Shop.UserIsNotOwner;
                }

                var shop = await shops.GetByIdAsync(query.ShopId, token);
                if (shop is null)
                {
                    return Errors.Shop.ShopNotFound;
                }

                var scan = await repository.GetScanByIdAsync(shop.Id, query.ScanId, token);
                if (scan is null)
                {
                    return Errors.GstCataloguePreparation.ScanNotFound;
                }

                if (ValidateProfileForApply(shop, scan, query.Request.ActivationRevision) is { } guard)
                {
                    return guard;
                }

                return await BuildPreviewAsync(shop, scan, query.Request, token);
            },
            (preview, _) => preview,
            ct);
#pragma warning restore CA1062

    internal static Error? ValidateProfileForApply(Shop shop, GstCatalogueScan scan, int activationRevision)
    {
        if (shop.TaxRegime is not (TaxRegime.Regular or TaxRegime.Composition))
        {
            return Errors.GstCataloguePreparation.ProfileNotActivated;
        }

        if (shop.TaxProfileRevision != activationRevision)
        {
            return Errors.GstApproval.ActivationRevisionMismatch;
        }

        if (!GstCataloguePreparationMappers.MatchesActiveProfile(scan, shop))
        {
            return Errors.GstCataloguePreparation.TargetProfileMismatch;
        }

        return null;
    }

    internal static string ComputeSelectionHash(
        Guid scanId,
        int activationRevision,
        GstCataloguePricePolicy policy,
        IReadOnlyList<BulkSelectionRowRef> rows)
    {
        var canonical = rows
            .OrderBy(r => r.RowId)
            .Select(
                r =>
                    $"{r.RowId:N}:{r.ExpectedRowVersion}:{r.OverrideHsnCode ?? ""}:{r.OverrideSupplyClass}:"
                    + $"{r.OverrideTaxRatePercent?.ToString(
                        "0.00",
                        System.Globalization.CultureInfo.InvariantCulture) ?? ""}");
        var payload = $"{scanId:N}|{activationRevision}|{policy}|{string.Join(";", canonical)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    private async Task<ErrorOr<BulkGstApplyPreviewDto>> BuildPreviewAsync(
        Shop shop,
        GstCatalogueScan scan,
        PreviewBulkGstApplyRequest request,
        CancellationToken ct)
    {
        var excluded = (request.ExcludedRowIds ?? []).ToHashSet();
        var (rows, staleCount, groupError) = await ResolveSelectedRowsAsync(shop.Id, scan.Id, request, excluded, ct);
        if (groupError.HasValue)
        {
            return groupError.Value;
        }

        if (rows.Count == 0 && staleCount == 0)
        {
            return Errors.GstCataloguePreparation.SelectionEmpty;
        }

        var resolvedRefs = new List<BulkSelectionRowRef>(rows.Count);
        var samples = new List<BulkPreviewSampleRowDto>();
        var breakdownMap = new Dictionary<(decimal Rate, GstSupplyClass Class), int>();
        var revalidationCount = 0;

        foreach (var (row, hsn, supplyClass, rate) in rows)
        {
            var pricing = row.CurrentSellingPrice.HasValue
                ? SalesGstPricePolicyCalculator.Resolve(row.CurrentSellingPrice.Value, rate, request.PricePolicy)
                : (SalesGstPricePolicyCalculator.EffectivePricing?)null;

            var needsRevalidation = request.PricePolicy == GstCataloguePricePolicy.AddGstToSellingPrice
                && row.CurrentSellingPrice is <= 1000m
                && pricing?.CustomerFinalPrice > 1000m;
            if (needsRevalidation)
            {
                revalidationCount++;
            }

            var key = (rate, supplyClass);
            breakdownMap[key] = breakdownMap.GetValueOrDefault(key) + 1;
            resolvedRefs.Add(new BulkSelectionRowRef(row.Id, row.RowVersion, hsn, supplyClass, rate));

            if (samples.Count < 15 || needsRevalidation)
            {
                samples.Add(new BulkPreviewSampleRowDto(
                    row.Id,
                    row.SellableKind,
                    row.SellableId,
                    row.DisplayName,
                    hsn,
                    supplyClass,
                    rate,
                    row.CurrentSellingPrice,
                    pricing?.CustomerFinalPrice,
                    needsRevalidation));
            }
        }

        var breakdown = breakdownMap
            .OrderBy(kv => kv.Key.Rate)
            .ThenBy(kv => kv.Key.Class)
            .Select(kv => new BulkPreviewRateBreakdownDto(kv.Key.Rate, kv.Key.Class, kv.Value))
            .ToList();

        var selectionHash = ComputeSelectionHash(scan.Id, request.ActivationRevision, request.PricePolicy, resolvedRefs);
        return new BulkGstApplyPreviewDto(
            scan.Id,
            request.ActivationRevision,
            request.PricePolicy,
            resolvedRefs.Count,
            staleCount,
            revalidationCount,
            selectionHash,
            breakdown,
            samples,
            resolvedRefs);
    }

    private async Task<(
        List<(GstCatalogueScanRow Row, string? Hsn, GstSupplyClass SupplyClass, decimal Rate)> Rows,
        int StaleCount,
        Error? Error)>
        ResolveSelectedRowsAsync(
            Guid shopId,
            Guid scanId,
            PreviewBulkGstApplyRequest request,
            HashSet<Guid> excluded,
            CancellationToken ct)
    {
        if (string.Equals(request.SelectionMode, "AllReady", StringComparison.OrdinalIgnoreCase))
        {
            return await ResolveAllReadyAsync(shopId, scanId, excluded, ct);
        }

        if (string.Equals(request.SelectionMode, "Group", StringComparison.OrdinalIgnoreCase))
        {
            return await ResolveGroupAsync(shopId, scanId, request, excluded, ct);
        }

        return await ResolveExplicitRowsAsync(shopId, scanId, request, excluded, ct);
    }

    private async Task<(List<(GstCatalogueScanRow, string?, GstSupplyClass, decimal)>, int, Error?)> ResolveAllReadyAsync(
        Guid shopId,
        Guid scanId,
        HashSet<Guid> excluded,
        CancellationToken ct)
    {
        var result = new List<(GstCatalogueScanRow, string?, GstSupplyClass, decimal)>();
        var readyRows = await repository.GetRowsByStatusAsync(shopId, scanId, GstCatalogueScanRowStatus.ReadyToApply, ct);
        foreach (var row in readyRows)
        {
            if (excluded.Contains(row.Id) || !row.ProposedSupplyClass.HasValue || !row.ProposedTaxRatePercent.HasValue)
            {
                continue;
            }

            result.Add((row, row.ProposedHsnCode, row.ProposedSupplyClass.Value, row.ProposedTaxRatePercent.Value));
        }

        return (result, 0, null);
    }

    private async Task<(List<(GstCatalogueScanRow, string?, GstSupplyClass, decimal)>, int, Error?)> ResolveGroupAsync(
        Guid shopId,
        Guid scanId,
        PreviewBulkGstApplyRequest request,
        HashSet<Guid> excluded,
        CancellationToken ct)
    {
        var result = new List<(GstCatalogueScanRow, string?, GstSupplyClass, decimal)>();
        if (string.IsNullOrWhiteSpace(request.GroupKey) || request.GroupOverride is null)
        {
            return (result, 0, Errors.GstCataloguePreparation.SelectionEmpty);
        }

        var groupRows = await repository.GetRowsByGroupKeyAsync(shopId, scanId, request.GroupKey.Trim(), ct);
        var eligible = groupRows
            .Where(r => !excluded.Contains(r.Id) && r.Status != GstCatalogueScanRowStatus.Applied)
            .ToList();
        if (eligible.Select(r => (r.SellableKind, r.Uom?.Trim().ToUpperInvariant(), r.GroupKey)).Distinct().Count() > 1)
        {
            return (result, 0, Errors.GstCataloguePreparation.GroupTreatmentMismatch);
        }

        foreach (var row in eligible)
        {
            result.Add((row, request.GroupOverride.HsnCode, request.GroupOverride.SupplyClass, request.GroupOverride.TaxRatePercent));
        }

        return (result, 0, null);
    }

    private async Task<(List<(GstCatalogueScanRow, string?, GstSupplyClass, decimal)>, int, Error?)> ResolveExplicitRowsAsync(
        Guid shopId,
        Guid scanId,
        PreviewBulkGstApplyRequest request,
        HashSet<Guid> excluded,
        CancellationToken ct)
    {
        var result = new List<(GstCatalogueScanRow, string?, GstSupplyClass, decimal)>();
        var refs = request.Rows ?? [];
        if (refs.Count == 0)
        {
            return (result, 0, Errors.GstCataloguePreparation.SelectionEmpty);
        }

        var loaded = (await repository.GetRowsByIdsAsync(shopId, scanId, refs.Select(r => r.RowId).ToArray(), ct))
            .ToDictionary(r => r.Id);

        if (request.GroupOverride is not null && !HasMatchingGroupConditions(refs, excluded, loaded))
        {
            return (result, 0, Errors.GstCataloguePreparation.GroupTreatmentMismatch);
        }

        var staleCount = 0;
        foreach (var rowRef in refs)
        {
            if (excluded.Contains(rowRef.RowId))
            {
                continue;
            }

            if (!loaded.TryGetValue(rowRef.RowId, out var row) || row.RowVersion != rowRef.ExpectedRowVersion)
            {
                staleCount++;
                continue;
            }

            var hsn = rowRef.OverrideHsnCode ?? request.GroupOverride?.HsnCode ?? row.ProposedHsnCode;
            var supplyClass = rowRef.OverrideSupplyClass ?? request.GroupOverride?.SupplyClass ?? row.ProposedSupplyClass;
            var rate = rowRef.OverrideTaxRatePercent ?? request.GroupOverride?.TaxRatePercent ?? row.ProposedTaxRatePercent;
            if (!supplyClass.HasValue || !rate.HasValue)
            {
                staleCount++;
                continue;
            }

            result.Add((row, hsn, supplyClass.Value, rate.Value));
        }

        return (result, staleCount, null);
    }

    private static bool HasMatchingGroupConditions(
        IReadOnlyList<BulkSelectionRowRef> refs,
        HashSet<Guid> excluded,
        Dictionary<Guid, GstCatalogueScanRow> loaded)
    {
        var explicitRows = refs
            .Where(r => !excluded.Contains(r.RowId) && loaded.ContainsKey(r.RowId))
            .Select(r => loaded[r.RowId])
            .ToList();
        return explicitRows
            .Select(r => (r.SellableKind, r.GroupKey, r.Uom?.Trim().ToUpperInvariant()))
            .Distinct()
            .Count() <= 1;
    }
}
