using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

/// <summary>An immutable inward GST fact or the append-only reversal of an earlier fact.</summary>
public sealed class GstInwardLine : BaseEntity
{
    public Guid ShopId { get; internal init; }
    public string? RecipientGstin { get; internal init; }
    public string RecipientStateCode { get; internal init; } = string.Empty;
    public TaxRegime RecipientTaxRegime { get; internal init; }
    public GstInwardDocSource DocSource { get; internal init; }
    public SupplierBillDocumentType DocKind { get; internal init; }
    public GstProjectionEntryKind EntryKind { get; internal init; } = GstProjectionEntryKind.Original;
    public Guid? SupplierBillId { get; internal init; }
    public Guid? SupplierBillLineId { get; internal init; }
    public Guid? ExpenseId { get; internal init; }
    public Guid? ReversesLineId { get; internal init; }
    public Guid? SupplierId { get; internal init; }
    public string? SupplierGstin { get; internal init; }
    public string SupplierLegalName { get; internal init; } = string.Empty;
    public string? SupplierStateCode { get; internal init; }
    public SupplierRegistrationType SupplierRegType { get; internal init; }
    public string DocNumber { get; internal init; } = string.Empty;
    public string DocNumberKey { get; internal init; } = string.Empty;
    public DateOnly DocDate { get; internal init; }
    public string? OriginalDocNumber { get; internal init; }
    public DateOnly? OriginalDocDate { get; internal init; }
    public DateOnly BookingDate { get; internal init; }
    public int ReturnPeriod { get; internal init; }
    public DateOnly FiscalYearStart { get; internal init; }
    public string PlaceOfSupply { get; internal init; } = string.Empty;
    public bool IsInterstate { get; internal init; }
    public bool IsUtgst { get; internal init; }
    public bool ReverseCharge { get; internal init; }
    public string? ExternalSelfInvoiceNumber { get; internal init; }
    public DateOnly? ExternalSelfInvoiceDate { get; internal init; }
    public string ImportType { get; private set; } = "NONE";
    public GstSupplyClass SupplyClass { get; internal init; }
    public string? HsnSac { get; internal init; }
    public string? Uqc { get; internal init; }
    public decimal? Quantity { get; internal init; }
    public decimal RatePercent { get; internal init; }
    public decimal CessRatePercent { get; internal init; }
    public decimal TaxableValue { get; internal init; }
    public decimal Igst { get; internal init; }
    public decimal Cgst { get; internal init; }
    public decimal SgstUtgst { get; internal init; }
    public decimal Cess { get; internal init; }
    public decimal DocumentValue { get; internal init; }
    public ItcEligibility ItcEligibility { get; internal init; }
    public ItcNature ItcNature { get; internal init; }
    public decimal ItcIgst { get; internal init; }
    public decimal ItcCgst { get; internal init; }
    public decimal ItcSgstUtgst { get; internal init; }
    public decimal ItcCess { get; internal init; }
    public Guid CreatedBy { get; internal init; }

    private GstInwardLine() { }

    internal GstInwardLine(DateTimeOffset createdAt) => CreatedAt = createdAt.ToUniversalTime();

    public GstReturnMonth GetReturnMonth() => new(ReturnPeriod);
}
