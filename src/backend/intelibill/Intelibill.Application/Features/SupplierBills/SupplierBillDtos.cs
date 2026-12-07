using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.SupplierBills;

public sealed record SupplierBillPageDto(IReadOnlyList<SupplierBillSummaryDto> Items, string? NextCursor);

public record SupplierBillSummaryDto
{
    internal SupplierBillSummaryDto(SupplierBill bill)
    {
        Id = bill.Id;
        SupplierId = bill.SupplierId;
        SupplierLegalName = bill.SupplierLegalName;
        DocumentType = bill.DocumentType;
        Source = bill.Source;
        SupplierDocumentNumber = bill.SupplierDocumentNumber;
        SupplierDocumentDate = bill.SupplierDocumentDate;
        BookingDate = bill.BookingDate;
        ReturnPeriod = bill.ReturnPeriod;
        DocumentTotal = bill.DocumentTotal;
        PayableAmount = bill.PayableAmount;
        PayableEffect = bill.PayableEffect;
        Status = bill.Status;
        ReverseCharge = bill.ReverseCharge;
    }

    public Guid Id { get; }
    public Guid SupplierId { get; }
    public string SupplierLegalName { get; }
    public SupplierBillDocumentType DocumentType { get; }
    public SupplierBillSource Source { get; }
    public string SupplierDocumentNumber { get; }
    public DateOnly SupplierDocumentDate { get; }
    public DateOnly BookingDate { get; }
    public int ReturnPeriod { get; }
    public decimal DocumentTotal { get; }
    public decimal PayableAmount { get; }
    public SupplierBillPayableEffect PayableEffect { get; }
    public SupplierBillStatus Status { get; }
    public bool ReverseCharge { get; }
}

public sealed record SupplierBillDto : SupplierBillSummaryDto
{
    internal SupplierBillDto(SupplierBill bill, bool totalMatchesEntered = true) : base(bill)
    {
        FiscalYearStart = bill.FiscalYearStart;
        OriginalBillId = bill.OriginalBillId;
        OriginalDocumentNumber = bill.OriginalDocumentNumber;
        OriginalDocumentDate = bill.OriginalDocumentDate;
        SupplierGstin = bill.SupplierGstin;
        SupplierStateCode = bill.SupplierStateCode;
        SupplierRegistrationType = bill.SupplierRegistrationType;
        RecipientGstin = bill.RecipientGstin;
        RecipientStateCode = bill.RecipientStateCode;
        RecipientTaxRegime = bill.RecipientTaxRegime;
        PlaceOfSupplyStateCode = bill.PlaceOfSupplyStateCode;
        IsInterstate = bill.IsInterstate;
        TaxableTotal = bill.TaxableTotal;
        IgstTotal = bill.IgstTotal;
        CgstTotal = bill.CgstTotal;
        SgstUtgstTotal = bill.SgstUtgstTotal;
        CessTotal = bill.CessTotal;
        RoundOff = bill.RoundOff;
        ExternalSelfInvoiceNumber = bill.ExternalSelfInvoiceNumber;
        ExternalSelfInvoiceDate = bill.ExternalSelfInvoiceDate;
        Notes = bill.Notes;
        CreatedBy = bill.CreatedBy;
        CreatedAt = bill.CreatedAt;
        VoidedAt = bill.VoidedAt;
        VoidedBy = bill.VoidedBy;
        VoidReason = bill.VoidReason;
        Lines = bill.Lines.OrderBy(line => line.LineNumber).Select(SupplierBillLineDto.From).ToArray();
        TotalMatchesEntered = totalMatchesEntered;
        ItcTimeBarred = PastOrdinaryItcDeadline(bill);
    }

    public DateOnly FiscalYearStart { get; }
    public Guid? OriginalBillId { get; }
    public string? OriginalDocumentNumber { get; }
    public DateOnly? OriginalDocumentDate { get; }
    public string? SupplierGstin { get; }
    public string? SupplierStateCode { get; }
    public SupplierRegistrationType SupplierRegistrationType { get; }
    public string? RecipientGstin { get; }
    public string RecipientStateCode { get; }
    public TaxRegime RecipientTaxRegime { get; }
    public string PlaceOfSupplyStateCode { get; }
    public bool IsInterstate { get; }
    public decimal TaxableTotal { get; }
    public decimal IgstTotal { get; }
    public decimal CgstTotal { get; }
    public decimal SgstUtgstTotal { get; }
    public decimal CessTotal { get; }
    public decimal RoundOff { get; }
    public string? ExternalSelfInvoiceNumber { get; }
    public DateOnly? ExternalSelfInvoiceDate { get; }
    public string? Notes { get; }
    public Guid CreatedBy { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset? VoidedAt { get; }
    public Guid? VoidedBy { get; }
    public string? VoidReason { get; }
    public IReadOnlyList<SupplierBillLineDto> Lines { get; }
    public bool TotalMatchesEntered { get; }
    public bool ItcTimeBarred { get; }

    private static bool PastOrdinaryItcDeadline(SupplierBill bill) =>
        bill.DocumentType is SupplierBillDocumentType.Invoice or SupplierBillDocumentType.DebitNote
        && bill.FiscalYearStart.Year < DateOnly.MaxValue.Year
        && bill.BookingDate > new DateOnly(bill.FiscalYearStart.Year + 1, 11, 30)
        && bill.Lines.Any(line => line.ItcEligibility == ItcEligibility.Eligible);
}

public sealed record SupplierBillLineDto(
    Guid Id,
    int LineNumber,
    Guid? ItemId,
    Guid? ServiceId,
    Guid? ReceiptValueId,
    string Description,
    string HsnSac,
    string Uqc,
    decimal Quantity,
    GstSupplyClass SupplyClass,
    decimal TaxableValue,
    decimal RatePercent,
    decimal CessRatePercent,
    decimal Igst,
    decimal Cgst,
    decimal SgstUtgst,
    bool IsUtgst,
    decimal Cess,
    decimal LineTotal,
    ItcEligibility ItcEligibility,
    ItcNature ItcNature,
    decimal ItcIgst,
    decimal ItcCgst,
    decimal ItcSgstUtgst,
    decimal ItcCess)
{
    internal static SupplierBillLineDto From(SupplierBillLine line) => new(
        line.Id,
        line.LineNumber,
        line.ItemId,
        line.ServiceId,
        line.ReceiptValueId,
        line.Description,
        line.HsnSac,
        line.Uqc,
        line.Quantity,
        line.SupplyClass,
        line.TaxableValue,
        line.RatePercent,
        line.CessRatePercent,
        line.Igst,
        line.Cgst,
        line.SgstUtgst,
        line.IsUtgst,
        line.Cess,
        line.LineTotal,
        line.ItcEligibility,
        line.ItcNature,
        line.ItcIgst,
        line.ItcCgst,
        line.ItcSgstUtgst,
        line.ItcCess);
}

public sealed record UnbilledReceiptLotDto(
    Guid ReceiptValueId,
    Guid InventoryBatchId,
    string BatchNumber,
    Guid ItemId,
    string Description,
    string? HsnSac,
    string Uqc,
    decimal Quantity,
    decimal TotalCost,
    DateOnly ReceiptDate,
    Guid? PurchaseOrderId,
    Guid? PurchaseOrderReceiptId);
