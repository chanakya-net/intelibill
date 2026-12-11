using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

/// <summary>
/// One immutable outward GST ledger line projected from an issued GST document (invoice or credit note)
/// or from an append-only cancellation row that negates an earlier line.
/// </summary>
public sealed class GstOutwardLine : BaseEntity
{
    public Guid ShopId { get; private set; }
    public string Gstin { get; private set; } = string.Empty;
    public TaxRegime SellerTaxRegime { get; private set; }
    public GstDocumentKind DocKind { get; private set; }
    public GstLedgerEntryKind EntryKind { get; private set; }
    public Guid? ReversesLineId { get; private set; }
    public InvoiceDocumentType DocType { get; private set; }
    public string DocSeries { get; private set; } = string.Empty;
    public string DocNumber { get; private set; } = string.Empty;
    public DateOnly DocDate { get; private set; }
    public int ReturnPeriod { get; private set; }
    public int FiscalYearStart { get; private set; }
    public Guid? SaleId { get; private set; }
    public Guid? SaleReturnId { get; private set; }
    public string? OriginalDocNumber { get; private set; }
    public DateOnly? OriginalDocDate { get; private set; }
    public string? BuyerGstin { get; private set; }
    public string? BuyerStateCode { get; private set; }
    public GstBuyerRegistrationType BuyerRegType { get; private set; }
    public string PlaceOfSupply { get; private set; } = string.Empty;
    public bool IsInterstate { get; private set; }
    public bool ReverseCharge { get; private set; }
    public int LineNumber { get; private set; }
    public GstSupplyClass SupplyClass { get; private set; }
    public bool NeedsClassReview { get; private set; }
    public string? HsnSac { get; private set; }
    public string Uqc { get; private set; } = string.Empty;
    public decimal Quantity { get; private set; }
    public decimal RatePercent { get; private set; }
    public decimal TaxableValue { get; private set; }
    public decimal Igst { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal SgstUtgst { get; private set; }
    public decimal Cess { get; private set; }
    public bool IsUnionTerritoryTax { get; private set; }
    public decimal InvoiceValue { get; private set; }
    public int SnapshotVersion { get; private set; }

    private GstOutwardLine() { }

    public GstReturnMonth GetReturnMonth() => new(ReturnPeriod);

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    internal static GstOutwardLine Create(
        Guid shopId,
        string gstin,
        TaxRegime sellerTaxRegime,
        GstDocumentKind docKind,
        GstLedgerEntryKind entryKind,
        Guid? reversesLineId,
        InvoiceDocumentType docType,
        string docSeries,
        string docNumber,
        DateOnly docDate,
        GstReturnMonth returnPeriod,
        int fiscalYearStart,
        Guid? saleId,
        Guid? saleReturnId,
        string? originalDocNumber,
        DateOnly? originalDocDate,
        string? buyerGstin,
        string? buyerStateCode,
        GstBuyerRegistrationType buyerRegType,
        string placeOfSupply,
        bool isInterstate,
        bool reverseCharge,
        int lineNumber,
        GstSupplyClass supplyClass,
        bool needsClassReview,
        string? hsnSac,
        string uqc,
        decimal quantity,
        decimal ratePercent,
        decimal taxableValue,
        decimal igst,
        decimal cgst,
        decimal sgstUtgst,
        decimal cess,
        bool isUnionTerritoryTax,
        decimal invoiceValue,
        int snapshotVersion) =>
#pragma warning restore IB1004
        new()
        {
            ShopId = shopId,
            Gstin = gstin,
            SellerTaxRegime = sellerTaxRegime,
            DocKind = docKind,
            EntryKind = entryKind,
            ReversesLineId = reversesLineId,
            DocType = docType,
            DocSeries = docSeries,
            DocNumber = docNumber,
            DocDate = docDate,
            ReturnPeriod = returnPeriod.Value,
            FiscalYearStart = fiscalYearStart,
            SaleId = saleId,
            SaleReturnId = saleReturnId,
            OriginalDocNumber = originalDocNumber,
            OriginalDocDate = originalDocDate,
            BuyerGstin = buyerGstin,
            BuyerStateCode = buyerStateCode,
            BuyerRegType = buyerRegType,
            PlaceOfSupply = placeOfSupply,
            IsInterstate = isInterstate,
            ReverseCharge = reverseCharge,
            LineNumber = lineNumber,
            SupplyClass = supplyClass,
            NeedsClassReview = needsClassReview,
            HsnSac = hsnSac,
            Uqc = uqc,
            Quantity = quantity,
            RatePercent = ratePercent,
            TaxableValue = taxableValue,
            Igst = igst,
            Cgst = cgst,
            SgstUtgst = sgstUtgst,
            Cess = cess,
            IsUnionTerritoryTax = isUnionTerritoryTax,
            InvoiceValue = invoiceValue,
            SnapshotVersion = snapshotVersion,
        };
}
