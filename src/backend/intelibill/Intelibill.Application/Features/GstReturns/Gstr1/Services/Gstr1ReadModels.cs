using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

public sealed record Gstr1OutwardRow(
    Guid Id,
    string Gstin,
    GstDocumentKind DocKind,
    GstLedgerEntryKind EntryKind,
    Guid? ReversesLineId,
    InvoiceDocumentType DocType,
    string DocSeries,
    string DocNumber,
    DateOnly DocDate,
    int ReturnPeriod,
    int FiscalYearStart,
    Guid? SaleId,
    Guid? SaleReturnId,
    string? OriginalDocNumber,
    DateOnly? OriginalDocDate,
    string? BuyerGstin,
    string? BuyerStateCode,
    GstBuyerRegistrationType BuyerRegType,
    string PlaceOfSupply,
    bool IsInterstate,
    bool ReverseCharge,
    int LineNumber,
    GstSupplyClass SupplyClass,
    bool NeedsClassReview,
    string? HsnSac,
    string Uqc,
    decimal Quantity,
    decimal RatePercent,
    decimal TaxableValue,
    decimal Igst,
    decimal Cgst,
    decimal SgstUtgst,
    decimal Cess,
    bool IsUnionTerritoryTax,
    decimal InvoiceValue);

public sealed record Gstr1ExpiredLeaseFact(
    string Series,
    string Prefix,
    int FiscalYearStart,
    int Padding,
    int RangeStart,
    int RangeEnd,
    int UsedCount);

public sealed record Gstr1OriginalInvoiceInfo(
    decimal InvoiceValue,
    DateOnly InvoiceDate,
    bool IsInterstate);

public sealed record Gstr1ChecklistFacts(
    int SnapshotlessSaleCount,
    IReadOnlyList<string> SnapshotlessSaleSamples,
    int UnprojectedSalesCount,
    IReadOnlyList<string> UnprojectedSaleSamples,
    int RefusedSupplyCount,
    IReadOnlyList<string> RefusedSupplySamples,
    bool PreviousPeriodNotFiled,
    IReadOnlySet<int> FiledIffMonths,
    IReadOnlyDictionary<string, Gstr1OriginalInvoiceInfo> OriginalInvoicesByNumber,
    IReadOnlyDictionary<Guid, string> CustomerNamesBySaleId,
    IReadOnlyDictionary<Guid, string> CustomerNamesByReturnId);

public sealed record Gstr1SourceInput(
    GstReturnPeriodKey Key,
    GstFilingFrequency FilingFrequency,
    DateOnly Today,
    int MinimumHsnDigits,
    IReadOnlyList<Gstr1OutwardRow> Rows,
    IReadOnlyList<Gstr1ExpiredLeaseFact> ExpiredLeases,
    Gstr1ChecklistFacts ChecklistFacts);
