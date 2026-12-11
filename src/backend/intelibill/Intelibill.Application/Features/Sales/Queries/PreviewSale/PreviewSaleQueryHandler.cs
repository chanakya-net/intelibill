using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Posting;
using Intelibill.Domain.Interfaces;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Common.Time;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.Pricing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Sales.Queries.PreviewSale;

public sealed class PreviewSaleQueryHandler(
    IUserRepository userRepository,
    IShopRepository shopRepository,
    ISaleLineValidator saleLineValidator,
    ISalePricingCalculator pricingCalculator,
    SaleExpiryGuard expiryGuard,
    IBusinessClock businessClock,
    IExpiryPolicyFence expiryFence, IUnitOfWork unitOfWork)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<SalePreviewDto>> Handle(
        PreviewSaleQuery query,
        CancellationToken cancellationToken)
    {
        if (query.Items is null || query.Items.Count == 0)
        {
            return Errors.Sale.ItemsRequired;
        }

        var user = await userRepository.GetByIdAsync(query.ActorUserId, cancellationToken);
        if (user is null)
        {
            return Errors.User.NotFound;
        }

        var shop = await shopRepository.GetByIdAsync(query.ShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var membership = await shopRepository.GetMembershipAsync(query.ActorUserId, query.ShopId, cancellationToken);
        if (membership is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        var mode = SalesGstPolicy.From(shop.TaxRegime);
        var recordSaleItems = MapToRecordSaleItems(query);

        return await PostingTransaction.RunAsync<SalePreviewDto>(
            unitOfWork,
            ct => LockExpiryAndPriceAsync(query, shop, mode, recordSaleItems, ct),
            cancellationToken);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<SalePreviewDto>> LockExpiryAndPriceAsync(
        PreviewSaleQuery query,
        Domain.Entities.Shop shop,
        SalesGstMode mode,
        List<RecordSaleItemCommand> recordSaleItems,
        CancellationToken ct)
    {
        var locked = await expiryFence.AcquireAsync(query.ShopId, false, ct);
        if (locked.IsError)
        {
            return locked.Errors;
        }

        var evaluatedAt = businessClock.UtcNow;
        var businessDate = businessClock.GetBusinessDate(evaluatedAt, shop.BusinessTimeZoneId);
        var validationWarnings = new List<string>();
        var validationOrError = await saleLineValidator.ValidateLinesAsync(
            query.ShopId,
            recordSaleItems,
            validationWarnings,
            ct,
            mode: mode);

        if (validationOrError.IsError)
        {
            return validationOrError.Errors;
        }

        var validatedLines = validationOrError.Value.Lines;
        var hsnCheck = SaleLineHsn.CheckClientAgrees(validatedLines, mode);
        if (hsnCheck.IsError)
        {
            return hsnCheck.Errors;
        }

        var pricingRequest = RecordSaleLineMapping.BuildPricingRequest(
            query.ShopId, evaluatedAt, validatedLines, query.SaleDiscount, mode);

        var pricingOrError = await pricingCalculator.CalculateAsync(pricingRequest, ct);
        if (pricingOrError.IsError)
        {
            return pricingOrError.Errors;
        }

        var pricing = pricingOrError.Value;

        var warnings = BuildWarnings(validatedLines, validationWarnings, shop);
        var lineDtos = BuildLineDtos(validatedLines, pricing, shop);

        return BuildPreviewDto(
            pricing,
            lineDtos,
            warnings,
            await expiryGuard.EvaluateAsync(query.ShopId, businessDate, validatedLines, ct),
            shop.TaxProfileRevision,
            mode);
    }

    private static List<RecordSaleItemCommand> MapToRecordSaleItems(PreviewSaleQuery query)
    {
        return query.Items
            .Select(i => new RecordSaleItemCommand(
                i.Barcode,
                i.BatchNumber,
                i.ItemName,
                i.Quantity,
                i.CostPrice,
                i.SalesPrice,
                i.Mrp,
                i.TaxRatePercent,
                i.IsPriceIncludingTax,
                i.InventoryBatchId,
                i.ItemDiscount,
                i.ClientLineKey,
                i.HsnCode,
                i.LineType,
                i.ServiceId))
            .ToList();
    }

    private static List<SalePreviewLineDto> BuildLineDtos(
        IReadOnlyList<ValidatedSaleLine> validatedLines,
        SalePricingCalculationResult pricing,
        Domain.Entities.Shop shop)
    {
        var lineDtos = new List<SalePreviewLineDto>(validatedLines.Count);
        for (var i = 0; i < validatedLines.Count; i++)
        {
            var validated = validatedLines[i];
            var calculated = pricing.Lines[i];

            lineDtos.Add(MapLineDto(validated, calculated, shop));
        }

        return lineDtos;
    }

    private static SalePreviewLineDto MapLineDto(
        ValidatedSaleLine validated,
        SalePricingLineCalculation calculated,
        Domain.Entities.Shop shop)
    {
        var approvedRevision = validated.LineType == SaleLineType.Service
            ? validated.Service?.SalesGstApprovedRevision
            : validated.Item?.SalesGstApprovedRevision;
        var requiresGstReview = shop.RequiresSalesGstReviewFor(approvedRevision);
        return new SalePreviewLineDto(
            calculated.LineType,
            validated.Item?.Id,
            validated.Service?.Id,
            validated.Item?.Barcode ?? validated.Service?.Code ?? string.Empty,
            validated.Item?.Name ?? validated.Service?.Name ?? validated.Command.ItemName,
            validated.Batch?.Id,
            validated.Batch?.BatchNumber,
            validated.Command.Quantity,
            calculated.CostPrice,
            calculated.SalesPrice,
            validated.LineType == SaleLineType.Goods ? validated.Batch!.Mrp : validated.Command.Mrp,
            calculated.TaxRatePercent,
            calculated.IsPriceIncludingTax,
            calculated.PreTaxAmountBeforeDiscount,
            calculated.ItemDiscountAmount,
            calculated.SaleDiscountAmount,
            calculated.TaxableAmount,
            calculated.TaxAmount,
            calculated.TotalAmount,
            calculated.MaxAllowedItemDiscountFlat,
            calculated.MaxAllowedItemDiscountPercent,
            calculated.ConfiguredBatchRuleId,
            calculated.ConfiguredBatchRulePercentage,
            validated.HasPriceMismatch,
            validated.Command.ClientLineKey,
            SaleEconomicsCalculator.Calculate(
                calculated.TaxableAmount,
                SaleEconomicsCalculator.RecordedCost(calculated.Quantity, calculated.CostPrice)),
            requiresGstReview);
    }

    private static SalePreviewDto BuildPreviewDto(
        SalePricingCalculationResult pricing,
        List<SalePreviewLineDto> lineDtos,
        List<SalePreviewWarningDto> warnings,
        IReadOnlyList<SaleExpiryLineDecision> expiryDecisions,
        int taxProfileRevision,
        SalesGstMode salesGstMode)
    {
        return new SalePreviewDto(
            pricing.TotalAmount,
            pricing.TotalTaxableAmount,
            pricing.TotalTaxAmount,
            pricing.TotalDiscountAmount,
            pricing.SaleLevelEligibleSubtotal,
            pricing.ConfiguredSaleRule is null
                ? null
                : new SalePreviewConfiguredSaleRuleDto(
                    pricing.ConfiguredSaleRule.RuleId,
                    pricing.ConfiguredSaleRule.RuleType.ToString(),
                    pricing.ConfiguredSaleRule.Percentage,
                    pricing.ConfiguredSaleRule.ThresholdAmount),
            lineDtos,
            pricing.Infos.Select(i => new SalePreviewInfoDto(i.Code, i.Message)).ToList(),
            warnings,
            expiryDecisions,
            taxProfileRevision,
            salesGstMode);
    }

    private static List<SalePreviewWarningDto> BuildWarnings(
        IReadOnlyList<ValidatedSaleLine> lines,
        IReadOnlyCollection<string> validationWarnings,
        Domain.Entities.Shop shop)
    {
        var warnings = new List<SalePreviewWarningDto>();
        var warningMessages = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var approvedRevision = line.LineType == SaleLineType.Service
                ? line.Service?.SalesGstApprovedRevision
                : line.Item?.SalesGstApprovedRevision;
            if (shop.RequiresSalesGstReviewFor(approvedRevision))
            {
                warnings.Add(new SalePreviewWarningDto(
                    "sale_preview.warning.gst_review_required",
                    "This item needs GST review in Shop Setup before billing.",
                    "warning",
                    line.Batch?.Id,
                    line.Command.ClientLineKey));
            }
            if (line.HasPriceMismatch)
            {
                var mismatchMessage = line.LineType == SaleLineType.Service
                    ? "Client line pricing is stale compared to latest service pricing."
                    : "Client line pricing is stale compared to latest batch pricing.";
                warningMessages.Add(mismatchMessage);
                warnings.Add(new SalePreviewWarningDto(
                    "sale_preview.warning.client_price_mismatch",
                    mismatchMessage,
                    "warning",
                    line.Batch?.Id,
                    line.Command.ClientLineKey));
            }

            if (!string.Equals(
                line.Command.ItemName.Trim(),
                line.Item?.Name ?? line.Service?.Name ?? line.Command.ItemName,
                StringComparison.OrdinalIgnoreCase))
            {
                const string nameMismatchMessage = "Client line item name differs from current item name.";
                warningMessages.Add(nameMismatchMessage);
                warnings.Add(new SalePreviewWarningDto(
                    "sale_preview.warning.client_item_name_mismatch",
                    nameMismatchMessage,
                    "warning",
                    line.Batch?.Id,
                    line.Command.ClientLineKey));
            }
        }

        foreach (var validationWarning in validationWarnings)
        {
            if (warningMessages.Contains(validationWarning))
            {
                continue;
            }

            warnings.Add(new SalePreviewWarningDto(
                "sale_preview.warning.validation",
                validationWarning,
                "warning",
                null,
                null));
        }

        return warnings;
    }
}
