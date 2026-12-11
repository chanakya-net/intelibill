using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Inventory.Services;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Errors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.Shops.GstApproval;

/// <summary>
/// Single transactional owner-scoped approval service shared by manual single-sellable review (PR 7)
/// and bulk catalogue migration (PR 9). Always runs inside the caller's locked owner transaction.
/// </summary>
public sealed class SingleSellableGstApprovalService(
    IItemRepository itemRepository,
    IInventoryBatchRepository batchRepository,
    IServiceRepository serviceRepository,
    IBatchRetailTermsReviser retailTermsReviser,
    IGstFilingProfileReader filingProfileReader,
    IBusinessClock businessClock)
{
#pragma warning disable CA1062 // An explicit null guard on request and shop would change exception behavior.
    public async Task<ErrorOr<StagedSellableApproval>> StageItemApprovalAsync(
        Shop shop,
        Guid actorUserId,
        ApproveItemGstRequest request,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var guard = await ValidateShopAndTaxSettingsAsync(
            shop,
            request.ExpectedActivationRevision,
            request.HsnCode,
            request.SupplyClass,
            request.DefaultTaxRatePercent,
            ct);
        if (guard.IsError)
        {
            return guard.Errors;
        }

        var (normalizedHsn, minHsnDigits) = guard.Value;
        var item = await itemRepository.LockForEditAsync(shop.Id, request.ItemId, ct);
        if (item is null || item.ShopId != shop.Id)
        {
            return Errors.Item.ItemNotFound;
        }

        if (item.Version != request.ExpectedItemVersion)
        {
            return Errors.GstApproval.SellableVersionConflict;
        }

        var batches = (await batchRepository.GetByItemAsync(shop.Id, item.Id, ct))
            .Where(b => !b.IsVoided)
            .OrderBy(b => b.Id)
            .ToList();

        var overrideMap = BuildOverrideMap(request.LotOverrides, batches);
        if (overrideMap.IsError)
        {
            return overrideMap.Errors;
        }

        var defaultPricing = SalesGstPricePolicyCalculator.Resolve(0m, request.DefaultTaxRatePercent, request.PricePolicy);
        var stagedLots = new List<StagedLotApproval>(batches.Count);
        foreach (var batch in batches)
        {
            var lotResult = await ApplyLotApprovalAsync(
                shop,
                batch,
                (request, overrideMap.Value),
                minHsnDigits,
                actorUserId,
                ct);
            if (lotResult.IsError)
            {
                return lotResult.Errors;
            }

            stagedLots.Add(lotResult.Value);
        }

        item.UpdateTaxDefaults(
            normalizedHsn,
            request.DefaultTaxRatePercent,
            defaultPricing.TaxIncluded,
            request.SupplyClass);
        item.ApproveSalesGst(shop.GstConversionRevision ?? shop.TaxProfileRevision, actorUserId, now);
        itemRepository.Update(item);

        return StagedSellableApproval.ForItem(item, stagedLots);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on request and shop would change exception behavior.
    public async Task<ErrorOr<StagedSellableApproval>> StageServiceApprovalAsync(
        Shop shop,
        Guid actorUserId,
        ApproveServiceGstRequest request,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var guard = await ValidateShopAndTaxSettingsAsync(
            shop,
            request.ExpectedActivationRevision,
            request.HsnCode,
            request.SupplyClass,
            request.TaxRatePercent,
            ct);
        if (guard.IsError)
        {
            return guard.Errors;
        }

        if (request.Price is < 0m)
        {
            return Errors.GstApproval.InvalidSellingPrice;
        }

        var service = await serviceRepository.GetByIdAsync(request.ServiceId, ct);
        if (service is null || service.ShopId != shop.Id)
        {
            return Errors.Service.NotFound;
        }

        if (service.Version != request.ExpectedServiceVersion)
        {
            return Errors.GstApproval.SellableVersionConflict;
        }

        var pricing = SalesGstPricePolicyCalculator.Resolve(
            service.Price,
            request.TaxRatePercent,
            request.PricePolicy,
            request.Price);

        service.Update(
            service.Name,
            service.Description,
            pricing.SalesPrice,
            guard.Value.NormalizedHsn,
            request.TaxRatePercent,
            pricing.TaxIncluded,
            actorUserId,
            request.SupplyClass);
        service.ApproveSalesGst(shop.GstConversionRevision ?? shop.TaxProfileRevision, actorUserId, now);
        serviceRepository.Update(service);

        return StagedSellableApproval.ForService(service, pricing.CustomerFinalPrice);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<(string? NormalizedHsn, int? MinHsnDigits)>> ValidateShopAndTaxSettingsAsync(
        Shop shop,
        int expectedActivationRevision,
        string? hsnCode,
        GstSupplyClass supplyClass,
        decimal taxRatePercent,
        CancellationToken ct)
    {
        if (shop.TaxRegime is not (TaxRegime.Regular or TaxRegime.Composition))
        {
            return Errors.GstApproval.ConversionNotActive;
        }

        if (shop.TaxProfileRevision != expectedActivationRevision)
        {
            return Errors.GstApproval.ActivationRevisionMismatch;
        }

        var minHsnDigits = await GstGapRules.ResolveMinimumHsnDigitsAsync(shop, filingProfileReader, businessClock, ct);
        var validation = ValidateTaxRule(shop.TaxRegime, hsnCode, supplyClass, taxRatePercent, minHsnDigits);
        if (validation.IsError)
        {
            return validation.Errors;
        }

        return (validation.Value, minHsnDigits);
    }

    public static ErrorOr<string?> ValidateTaxRule(
        TaxRegime regime,
        string? hsnCode,
        GstSupplyClass supplyClass,
        decimal taxRatePercent,
        int? minHsnDigits)
    {
        if (!SaleLineValidator.IsValidTaxRatePercent(taxRatePercent))
        {
            return Errors.GstApproval.InvalidTaxRate;
        }

        if (!Enum.IsDefined(supplyClass))
        {
            return Errors.GstApproval.SupplyClassRequiredForZeroRate;
        }

        if (regime == TaxRegime.Composition && taxRatePercent > 0m)
        {
            return Errors.GstApproval.TaxRateNotAllowedForComposition;
        }

        var normalizedHsn = HsnCode.Normalize(hsnCode);
        if (!string.IsNullOrWhiteSpace(hsnCode) && normalizedHsn is null)
        {
            return Errors.GstApproval.InvalidHsnCode;
        }

        if (supplyClass != GstSupplyClass.Taxable && taxRatePercent > 0m)
        {
            return Errors.GstApproval.SupplyClassRequiresZeroRate;
        }

        if (regime == TaxRegime.Regular)
        {
            if (supplyClass == GstSupplyClass.Taxable && taxRatePercent == 0m)
            {
                return Errors.GstApproval.SupplyClassRequiredForZeroRate;
            }

            if (supplyClass != GstSupplyClass.NonGst && minHsnDigits.HasValue)
            {
                if (normalizedHsn is null || !HsnCode.HasAtLeastDigits(normalizedHsn, minHsnDigits.Value))
                {
                    return Errors.GstApproval.HsnInsufficientDigits(minHsnDigits.Value);
                }
            }
        }

        return normalizedHsn;
    }

    private static ErrorOr<Dictionary<Guid, ApproveLotGstOverride>> BuildOverrideMap(
        IReadOnlyList<ApproveLotGstOverride>? overrides,
        IReadOnlyList<InventoryBatch> batches)
    {
        var map = new Dictionary<Guid, ApproveLotGstOverride>();
        if (overrides is null || overrides.Count == 0)
        {
            return map;
        }

        var byId = batches.ToDictionary(b => b.Id);
        foreach (var lotOverride in overrides)
        {
            if (!byId.TryGetValue(lotOverride.BatchId, out var batch))
            {
                return Errors.GstApproval.LotNotFound;
            }

            if (batch.Version != lotOverride.ExpectedBatchVersion)
            {
                return Errors.GstApproval.SellableVersionConflict;
            }

            if (lotOverride.SalesPrice is < 0m)
            {
                return Errors.GstApproval.InvalidSellingPrice;
            }

            map[lotOverride.BatchId] = lotOverride;
        }

        return map;
    }

    private async Task<ErrorOr<StagedLotApproval>> ApplyLotApprovalAsync(
        Shop shop,
        InventoryBatch batch,
        (ApproveItemGstRequest Request, Dictionary<Guid, ApproveLotGstOverride> Overrides) approval,
        int? minHsnDigits,
        Guid actorUserId,
        CancellationToken ct)
    {
        var (request, overrides) = approval;

        overrides.TryGetValue(batch.Id, out var lotOverride);
        var rate = lotOverride?.TaxRatePercent ?? request.DefaultTaxRatePercent;
        var policy = lotOverride?.PricePolicy ?? request.PricePolicy;

        var rateCheck = ValidateTaxRule(shop.TaxRegime, request.HsnCode, request.SupplyClass, rate, minHsnDigits);
        if (rateCheck.IsError)
        {
            return rateCheck.Errors;
        }

        var pricing = SalesGstPricePolicyCalculator.Resolve(batch.SalesPrice, rate, policy, lotOverride?.SalesPrice);
        var revised = await retailTermsReviser.ReviseAsync(
            batch,
            new BatchRetailTerms(
                batch.BatchNumber,
                batch.Mrp,
                pricing.SalesPrice,
                rate,
                pricing.TaxIncluded,
                batch.ExpiryDate,
                batch.ManufacturingDate),
            reason: "GST conversion approval",
            actorUserId,
            ct);
        if (revised.IsError)
        {
            return revised.Errors;
        }

        return new StagedLotApproval(batch, pricing.CustomerFinalPrice);
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    internal static async Task<bool> CanAutoApproveNewSellableAsync(
        Shop shop,
        string? hsnCode,
        GstSupplyClass supplyClass,
        decimal taxRatePercent,
        IGstFilingProfileReader? filingProfileReader,
        IBusinessClock? businessClock,
        CancellationToken ct)
#pragma warning restore IB1004
    {
        if (shop.GstConversionRevision is null || SalesGstPolicy.From(shop.TaxRegime) == SalesGstMode.NoGst)
        {
            return false;
        }

        var minHsnDigits = filingProfileReader is not null && businessClock is not null
            ? await GstGapRules.ResolveMinimumHsnDigitsAsync(shop, filingProfileReader, businessClock, ct)
            : shop.TaxRegime == TaxRegime.Regular ? (shop.EInvoiceStatus == EInvoiceStatus.Exempt ? 6 : 4) : (int?)null;

        return !ValidateTaxRule(shop.TaxRegime, hsnCode, supplyClass, taxRatePercent, minHsnDigits).IsError;
    }
}

public sealed record StagedLotApproval(InventoryBatch Batch, decimal CustomerFinalPrice);

public sealed class StagedSellableApproval
{
    private readonly Item? _item;
    private readonly Service? _service;
    private readonly IReadOnlyList<StagedLotApproval> _lots;
    private readonly decimal? _serviceFinalPrice;

    private StagedSellableApproval(Item? item, Service? service, IReadOnlyList<StagedLotApproval> lots, decimal? serviceFinalPrice)
    {
        _item = item;
        _service = service;
        _lots = lots;
        _serviceFinalPrice = serviceFinalPrice;
    }

    public static StagedSellableApproval ForItem(Item item, IReadOnlyList<StagedLotApproval> lots) =>
        new(item, null, lots, null);

    public static StagedSellableApproval ForService(Service service, decimal finalPrice) =>
        new(null, service, [], finalPrice);

    public ApproveSellableResultDto ToDto()
    {
        if (_item is not null)
        {
            var lotDtos = _lots
                .Select(l => new ApprovedLotResultDto(
                    l.Batch.Id,
                    l.Batch.BatchNumber,
                    l.Batch.Version,
                    l.Batch.SalesPrice,
                    l.Batch.TaxRatePercent,
                    l.Batch.TaxIncluded,
                    l.CustomerFinalPrice))
                .ToList();
            decimal? representativePrice = lotDtos.Count > 0 ? lotDtos[0].CustomerFinalPrice : null;
            return new ApproveSellableResultDto(
                GstCatalogueSellableKind.Item,
                _item.Id,
                _item.Version,
                _item.SalesGstApprovedRevision!.Value,
                _item.HsnCode,
                _item.SupplyClass,
                _item.DefaultTaxRatePercent,
                _item.DefaultTaxIncluded,
                representativePrice,
                lotDtos);
        }

        return new ApproveSellableResultDto(
            GstCatalogueSellableKind.Service,
            _service!.Id,
            _service.Version,
            _service.SalesGstApprovedRevision!.Value,
            _service.HsnCode,
            _service.SupplyClass,
            _service.TaxRatePercent,
            _service.TaxIncluded,
            _serviceFinalPrice,
            []);
    }
}
