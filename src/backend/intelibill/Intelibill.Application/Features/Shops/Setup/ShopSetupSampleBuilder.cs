using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.Pricing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Shops.Setup;

internal sealed record ShopSetupCandidates(ShopSetupSampleDto? Sample, bool HasUsableStock,
    string? StockReason, string? CatalogReason);

/// <summary>Evaluates a saved catalog line for a walk-in cash sale without posting a sale or taking a number.</summary>
public sealed class ShopSetupSampleBuilder(
    IShopSetupReadRepository repository,
    IExpiryPolicyFence expiryFence,
    SaleExpiryGuard expiryGuard,
    IDiscountRuleRepository discountRules,
    IBusinessClock clock)
{
    private const int PageSize = 32;
    private static readonly InstantDiscount NoDiscount = new(InstantDiscountType.None, 0m);

    internal async Task<ShopSetupCandidates> EvaluateAsync(
        Shop shop,
        ShopSetupFacts facts,
        InvoiceSellerProfile? profile,
        Guid actor,
        CancellationToken ct)
    {
        var now = clock.UtcNow;
        var date = clock.GetBusinessDay(now, shop.BusinessTimeZoneId);
        // Each request captures the rules when its first candidate reaches pricing.
        var rules = new Lazy<Task<SalePricingCalculator.RuleSnapshot>>(async () =>
            SalePricingCalculator.CaptureRules(await discountRules.GetActiveByShopAsync(shop.Id, now, ct)));
        var context = new SampleContext(shop, actor, profile, date, now, rules);
        var services = facts.HasActiveServices && profile is not null
            ? await FindServiceAsync(context, ct)
            : new ShopSetupCandidates(null, false, null, null);
        if (!facts.HasActiveGoods)
        {
            return services;
        }

        // The caller's transaction holds the licence fence, which is taken before the expiry fence.
        var locked = await expiryFence.AcquireAsync(shop.Id, false, ct);
        if (locked.IsError)
        {
            return services with { StockReason = locked.FirstError.Code };
        }

        var goods = await FindGoodsAsync(context, services.Sample is null, ct);
        return new(services.Sample ?? goods.Sample, goods.HasUsableStock, goods.StockReason,
            services.CatalogReason ?? goods.CatalogReason);
    }

    private async Task<ShopSetupCandidates> FindServiceAsync(SampleContext context, CancellationToken ct)
    {
        string? reason = null;
        for (var offset = 0; ; offset += PageSize)
        {
            var services = await repository.GetServicesAsync(context.ShopId, offset, PageSize, ct);
            foreach (var service in services)
            {
                var line = new SalePricingLineCalculationRequest(SaleLineType.Service, Guid.Empty, service.Id,
                    1m, 0m, service.Price, service.Price, service.TaxRatePercent, service.TaxIncluded, NoDiscount, false);
                var sample = await BuildAsync(
                    context,
                    line,
                    new SampleSellable(service.Name, service.Code, service.HsnCode, null, service.SupplyClass),
                    ct);
                if (sample.IsError)
                {
                    reason ??= sample.FirstError.Code;
                    continue;
                }

                if (context.Shop.RequiresSalesGstReviewFor(service.SalesGstApprovedRevision))
                {
                    reason ??= Errors.Sale.GstReviewRequired.Code;
                    continue;
                }

                return new(sample.Value, false, null, null);
            }

            if (services.Count < PageSize)
            {
                return new(null, false, null, reason);
            }
        }
    }

    private async Task<ShopSetupCandidates> FindGoodsAsync(SampleContext context, bool needSample, CancellationToken ct)
    {
        var hasUsableStock = false;
        string? stockReason = null;
        string? catalogReason = null;
        for (var offset = 0; ; offset += PageSize)
        {
            var goods = await repository.GetGoodsAsync(context.ShopId, offset, PageSize, ct);
            if (goods.Count == 0)
            {
                break;
            }

            var expiry = await expiryGuard.BeginEvaluationAsync(
                context.ShopId,
                context.Day.Date,
                goods.Select(candidate => candidate.Item.Id),
                ct);
            foreach (var candidate in goods)
            {
                var stock = ResolveQuantity(candidate, expiry.EvaluateBatch(candidate.Batch));
                if (stock.IsError)
                {
                    stockReason ??= stock.FirstError.Code;
                    continue;
                }

                hasUsableStock = true;
                if (!needSample || context.Profile is null)
                {
                    return new(null, true, null, null);
                }

                var (item, batch, _) = candidate;
                var line = new SalePricingLineCalculationRequest(batch.Id, stock.Value, batch.GetProfitCostPrice(),
                    batch.SalesPrice, batch.Mrp, batch.TaxRatePercent, batch.TaxIncluded, NoDiscount);
                var sample = await BuildAsync(
                    context,
                    line,
                    new SampleSellable(item.Name, item.Barcode, item.HsnCode, item, item.SupplyClass),
                    ct);
                if (sample.IsError)
                {
                    catalogReason ??= sample.FirstError.Code;
                    continue;
                }

                if (context.Shop.RequiresSalesGstReviewFor(item.SalesGstApprovedRevision))
                {
                    catalogReason ??= Errors.Sale.GstReviewRequired.Code;
                    continue;
                }

                return new(sample.Value, true, null, null);
            }

            if (goods.Count < PageSize)
            {
                break;
            }
        }

        return new(null, hasUsableStock, hasUsableStock ? null : stockReason ?? "ShopSetup.OpeningStockRequired", catalogReason);
    }

    private static ErrorOr<decimal> ResolveQuantity(ShopSetupGoodsCandidate candidate, SellabilityDecision decision)
    {
        var (item, batch, aggregate) = candidate;
        if (batch.UnquarantinedQuantity == 0m && batch.QuarantinedQuantity > 0m)
        {
            return Errors.Expiry.Quarantined;
        }

        if (!decision.Allowed)
        {
            return Error.Conflict(decision.ReasonCode!, "Current expiry policy blocks this lot.");
        }

        if (decision.RequiresApproval)
        {
            return Error.Conflict("Expiry.ApprovalRequired", "This lot needs an expiry warning approval.");
        }

        var catalogUnit = QuantityUnits.Resolve(item.Uom);
        if (string.IsNullOrWhiteSpace(item.Uom) || item.QuantityScale is < 0 or > QuantityUnits.MaxScale
            || item.UnitCode != catalogUnit?.Code || (catalogUnit is not null && item.QuantityScale != catalogUnit.Scale))
        {
            return Errors.ShopSetup.UnitReviewRequired;
        }

        var quantity = decimal.Round(Math.Min(decision.AvailableQuantity, 1m), item.QuantityScale, MidpointRounding.ToZero);
        if (quantity <= 0m)
        {
            return Errors.Sale.QuantityPrecisionExceeded(item.Barcode, item.Uom, item.QuantityScale);
        }

        if (aggregate is null)
        {
            return Errors.Sale.InventoryAggregateNotFound(item.Barcode);
        }

        if (aggregate < quantity)
        {
            return Errors.ShopSetup.AggregateStockInsufficient;
        }

        return quantity;
    }

    private static async Task<ErrorOr<ShopSetupSampleDto>> BuildAsync(
        SampleContext context,
        SalePricingLineCalculationRequest request,
        SampleSellable sellable,
        CancellationToken ct)
    {
        var (name, code, hsn, item, _) = sellable;
        var mode = SalesGstPolicy.From(context.Profile!.Seller.TaxRegime);
        if (mode != SalesGstMode.NoGst && !SaleLineValidator.IsValidTaxRatePercent(request.TaxRatePercent))
        {
            return Errors.Sale.InvalidTaxRatePercent;
        }

        if (mode != SalesGstMode.NoGst && !string.IsNullOrWhiteSpace(hsn) && !Domain.Common.HsnCode.IsWellFormed(hsn))
        {
            return Errors.Sale.InvalidHsnCode;
        }

        var rules = await context.DiscountRules.Value;
        ct.ThrowIfCancellationRequested();
        var priced = SalePricingCalculator.Calculate(
            new SalePricingCalculationRequest(context.ShopId, context.Now, [SalesGstPolicy.Apply(mode, request)], NoDiscount), rules);
        if (priced.IsError)
        {
            return priced.Errors;
        }

        var totals = priced.Value;
        var line = totals.Lines[0];
        var input = new SaleLineInput(context.ShopId, line.LineType, item?.Id, item is null ? null : line.InventoryBatchId,
            line.ServiceId, name, code, line.Quantity, line.CostPrice, line.SalesPrice, request.Mrp, line.TaxRatePercent,
            line.IsPriceIncludingTax, HasPriceMismatch: false, line.PreTaxAmountBeforeDiscount, line.ItemDiscountAmount,
            line.SaleDiscountAmount, line.TaxableAmount, line.TaxAmount, line.TotalAmount,
            line.ConfiguredBatchRuleId, line.ConfiguredBatchRulePercentage, HsnCode: mode == SalesGstMode.NoGst ? null : hsn);

        var configured = totals.ConfiguredSaleRule;
        var sale = Sale.Record(context.ShopId, context.Actor, "SAMPLE", "SAMPLE", "SAMPLE", [input],
            null, null, null, PaymentMethod.Cash, totals.TotalAmount, 0m, context.Now, context.Day,
            configured?.RuleId, configured?.RuleType, configured?.Percentage, configured?.ThresholdAmount);
        if (sale.IsError)
        {
            return sale.Errors;
        }

        return BuildSampleDocument(context, sellable, line, sale.Value);
    }

    private sealed record SampleSellable(string Name, string Code, string? Hsn, Item? Item, GstSupplyClass SupplyClass);

    private static ErrorOr<ShopSetupSampleDto> BuildSampleDocument(
        SampleContext context,
        SampleSellable sellable,
        SalePricingLineCalculation line,
        Sale sale)
    {
        var item = sellable.Item;
        var units = item is null ? null : new Dictionary<Guid, string> { [item.Id] = item.DocumentUnit };
        var classKey = item?.Id ?? line.ServiceId;
        var supplyClasses = classKey is { } id
            ? new Dictionary<Guid, GstSupplyClass> { [id] = sellable.SupplyClass }
            : null;
        var document = InvoiceDocumentBuilder.Build(
            new InvoiceIssueContext(
                context.Profile!,
                null,
                null,
                context.Now,
                FiscalYear.ForBusinessDate(context.Day.Date),
                units,
                context.Day.Date,
                supplyClasses),
            sale);
        if (document.IsError)
        {
            return document.Errors;
        }

        return new ShopSetupSampleDto(true, document.Value with { Number = string.Empty }, line.LineType, context.Now);
    }

    private sealed record SampleContext(Shop Shop, Guid Actor, InvoiceSellerProfile? Profile, BusinessDay Day, DateTimeOffset Now,
        Lazy<Task<SalePricingCalculator.RuleSnapshot>> DiscountRules)
    {
        public Guid ShopId => Shop.Id;
    }
}
