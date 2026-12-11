using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Common.Posting;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

internal sealed record OfflineInvoiceAuthority(
    OfflineSaleIssuingContext Issuing,
    PostingPeriodLease? Period,
    IReadOnlyList<SaleExpiryDecision> Expiry,
    OfflineSaleTillSettler.TillPreparation Till);

internal static class OfflineInvoiceBuilder
{
    internal static ErrorOr<List<SaleItem>> BuildSaleItems(
        Guid shopId,
        IReadOnlyList<ValidatedSaleLine> vLines,
        Dictionary<string, OfflineSaleSyncLineCommand> lineByKey)
    {
        var saleItems = new List<SaleItem>(vLines.Count);
        foreach (var v in vLines)
        {
            if (!lineByKey.TryGetValue(v.Command.ClientLineKey!, out var line))
            {
                return Errors.General.Unexpected("Line mapping failed.");
            }

            if (v.LineType == SaleLineType.Service)
            {
                saleItems.Add(CreateServiceItem(shopId, v, line));
            }
            else
            {
                saleItems.Add(CreateGoodsItem(shopId, v, line));
            }
        }

        return saleItems;
    }

    private static SaleItem CreateServiceItem(Guid shopId, ValidatedSaleLine v, OfflineSaleSyncLineCommand line) =>
        SaleItem.CreateService(
            shopId,
            v.Service!.Id,
            lineName: line.ItemName,
            lineCode: line.Barcode,
            line.Quantity,
            costPrice: 0m,
            line.SalesPrice,
            mrp: 0m,
            line.TaxRatePercent,
            line.IsPriceIncludingTax,
            hasPriceMismatch: false,
            preTaxAmountBeforeDiscount: line.PreTaxAmountBeforeDiscount,
            itemDiscountAmount: 0m,
            saleDiscountAmount: line.SaleDiscountAmount,
            taxableAmount: line.TaxableAmount,
            taxAmount: line.TaxAmount,
            totalAmount: line.TotalAmount,
            hsnCode: line.HsnCode);

    private static SaleItem CreateGoodsItem(Guid shopId, ValidatedSaleLine v, OfflineSaleSyncLineCommand line) =>
        SaleItem.CreateGoods(
            shopId,
            v.Item!.Id,
            v.Batch!.Id,
            lineName: line.ItemName,
            lineCode: line.Barcode,
            line.Quantity,
            line.CostPrice,
            line.SalesPrice,
            line.Mrp,
            line.TaxRatePercent,
            line.IsPriceIncludingTax,
            v.HasPriceMismatch,
            preTaxAmountBeforeDiscount: line.PreTaxAmountBeforeDiscount,
            itemDiscountAmount: line.ItemDiscountAmount,
            saleDiscountAmount: line.SaleDiscountAmount,
            taxableAmount: line.TaxableAmount,
            taxAmount: line.TaxAmount,
            totalAmount: line.TotalAmount,
            configuredBatchRuleId: line.ConfiguredBatchRuleId,
            configuredBatchRulePercentage: line.ConfiguredBatchRulePercentage,
            itemDiscountOverrideType: line.ItemDiscountOverrideType,
            itemDiscountOverrideValue: line.ItemDiscountOverrideValue,
            hsnCode: line.HsnCode);

    internal static Sale CreateSale(
        OfflineSalePostingRequest request,
        string invoiceNumber,
        BusinessDay businessDay,
        Customer? resolvedCust,
        List<SaleItem> saleItems,
        List<string> warnings)
    {
        var sale = request.Sale;
        var deviceId = request.DeviceId;
        var clientSaleId = request.ClientSaleId;
        return Sale.Create(
            request.ShopId,
            request.AttributedUserId,
            OfflineSaleSyncIdempotencyHasher.ComputeKey(deviceId, clientSaleId),
            request.PayloadHash,
            invoiceNumber,
            resolvedCust?.Id ?? sale.CustomerId,
            sale.CustomerName ?? resolvedCust?.Name,
            sale.CustomerPhone ?? resolvedCust?.PhoneNumber,
            sale.PaymentMethod,
            sale.SoldAt,
            businessDay,
            sale.PaidAmount,
            sale.DueAmount,
            sale.TotalAmount,
            sale.TotalTaxAmount,
            saleItems,
            sale.SubtotalBeforeDiscount,
            sale.TotalBeforeDiscount,
            sale.TotalDiscountAmount,
            sale.ConfiguredSaleRuleId,
            sale.ConfiguredSaleRuleType,
            sale.ConfiguredSaleRulePercentage,
            sale.ConfiguredSaleRuleThresholdAmount,
            sale.SaleDiscountOverrideType,
            sale.SaleDiscountOverrideValue,
            SaleSource.Offline,
            clientSaleId,
            deviceId,
            request.Now,
            warnings);
    }

    internal static List<OfflineStockConsumption> PlanStockConsumption(
        OfflineSalePostingRequest request,
        IReadOnlyList<ValidatedSaleLine> vLines,
        List<string> warnings,
        List<ReconciliationIssue> pendingIssues) =>
        OfflineSaleSyncHelpers.BuildStockConsumptionPlan(
            request.ShopId,
            request.RecordedByUserId,
            request.ClientSaleId,
            request.DeviceId,
            vLines,
            warnings,
            pendingIssues);

    internal static ErrorOr<CustomerLedgerEntry?> CreateDueEntry(Sale saleEntity, Guid recordedBy)
    {
        if (saleEntity.DueAmount <= 0 || !saleEntity.CustomerId.HasValue)
        {
            return (CustomerLedgerEntry?)null;
        }

        var ledger = CustomerLedgerEntry.Create(
            saleEntity.ShopId,
            saleEntity.CustomerId.Value,
            saleEntity.Id,
            CustomerLedgerEntryType.SaleDue,
            saleEntity.DueAmount,
            saleEntity.BusinessDate,
            $"Due recorded from sale {saleEntity.InvoiceNumber}",
            recordedBy);

        return ledger.IsError ? ledger.Errors : ledger.Value;
    }

    /// <summary>
    /// Issues the sale's document under the profile its lease froze (the shop's current one, with the turnover band
    /// in force on the sale's business date, for ranges reserved before profiles were frozen). The device has already
    /// handed the invoice over, so a profile that cannot issue it does not stop the sale: it posts without a document
    /// and a review case records why.
    /// </summary>
    internal static void AttachDocument(
        OfflineSalePostingRequest request,
        OfflineInvoiceAuthority authority,
        Sale saleEntity,
        Customer? customer,
        IReadOnlyList<ValidatedSaleLine> validatedLines,
        List<ReconciliationIssue> pendingIssues)
    {
        var issuing = authority.Issuing;
        var gstReporting = authority.Period?.Gst ?? GstReporting.Natural(saleEntity.BusinessDate);
        var lease = request.Lease;
        ErrorOr<InvoiceSellerProfile> profile;
        if (lease?.SellerProfile is { } frozen)
        {
            profile = frozen;
        }
        else
        {
            profile = InvoiceSellerProfileCapture.Capture(issuing.Shop, issuing.TurnoverBand)
                .Then(current => current with { SeriesCode = string.Empty });
        }

        var fiscalYear = lease is null ? FiscalYear.ForBusinessDate(saleEntity.BusinessDate) : new FiscalYear(lease.FiscalYearStart);
        var document = profile.Then(p => request.Sale.FrozenReceipt is { } receipt
            ? receipt.BuildDocument(p, lease, fiscalYear, saleEntity)
            : InvoiceDocumentBuilder.Build(new InvoiceIssueContext(
                p,
                customer,
                PlaceOfSupplyStateCode: null,
                saleEntity.SoldAt,
                fiscalYear,
                ValidatedSaleLines.DocumentUnitsOf(validatedLines),
                saleEntity.BusinessDate,
                ValidatedSaleLines.SupplyClassesOf(validatedLines)), saleEntity));

        if (!document.IsError)
        {
            saleEntity.AttachInvoiceDocument(document.Value, gstReporting.For(document.Value.Buyer.IsRegistered));
            return;
        }

        pendingIssues.Add(ReconciliationIssue.Create(
            request.ShopId,
            null,
            request.ClientSaleId,
            request.DeviceId,
            ReconciliationIssueType.DocumentReview,
            document.FirstError.Code,
            $"Posted without a GST document: {document.FirstError.Description}",
            request.RecordedByUserId));
    }
}
