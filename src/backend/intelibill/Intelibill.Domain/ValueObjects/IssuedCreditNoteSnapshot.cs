using Intelibill.Domain.Enums;

namespace Intelibill.Domain.ValueObjects;

/// <summary>
/// The statutory GST credit note frozen at issue when a sale return reverses supply/tax on a Regular
/// seller's invoice. All amounts are positive; <c>GstOutwardProjection</c> applies the ledger sign.
/// </summary>
public sealed record IssuedCreditNoteSnapshot(
    int Version,
    DocumentNature Nature,
    DateTimeOffset IssuedAt,
    DateOnly BusinessDate,
    int FiscalYearStart,
    string SeriesCode,
    string Number,
    InvoiceSeller Seller,
    InvoiceBuyer Buyer,
    string PlaceOfSupplyStateCode,
    string PlaceOfSupplyStateName,
    bool IsInterstate,
    bool ReverseCharge,
    OriginalInvoiceReference Original,
    CreditNoteReason Reason,
    IReadOnlyList<CreditNoteDocumentLine> Lines,
    CreditNoteTotals Totals,
    string TaxCalculation)
{
    public const int CurrentVersion = 1;
}

public sealed record OriginalInvoiceReference(
    string Number,
    DateOnly BusinessDate,
    InvoiceDocumentType DocumentType,
    int FiscalYearStart,
    decimal InvoiceTotal);

public sealed record CreditNoteDocumentLine(
    int LineNumber,
    int OriginalLineNumber,
    Guid SaleItemId,
    string Description,
    string? HsnOrSac,
    string Uom,
    decimal Quantity,
    decimal TaxableValue,
    decimal TaxRatePercent,
    GstSupplyClass SupplyClass,
    IReadOnlyList<InvoiceTaxComponent> TaxComponents,
    decimal LineTotal);

public sealed record CreditNoteTotals(
    decimal TaxableValue,
    decimal ExemptValue,
    IReadOnlyList<InvoiceTaxComponent> Components,
    decimal TotalTax,
    decimal NoteValue);
