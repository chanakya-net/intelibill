using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

public sealed class Gstr2bLine : BaseEntity
{
    private Gstr2bLine() { }

    public Guid ShopId { get; private set; }
    public Guid ImportId { get; private set; }
    public string RecipientGstin { get; private set; } = string.Empty;
    public int ReturnPeriodValue { get; private set; }
    public GstReturnMonth ReturnPeriod => new(ReturnPeriodValue);
    public Gstr2bSection Section { get; private set; }
    public Gstr2bDocumentKind DocumentKind { get; private set; }
    public string? SupplierGstin { get; private set; }
    public string? SupplierTradeName { get; private set; }
    public string? SupplierFilingPeriod { get; private set; }
    public DateOnly? SupplierFiledOn { get; private set; }
    public string DocumentNumber { get; private set; } = string.Empty;
    public DateOnly DocumentDate { get; private set; }
    public string? MatchKey { get; private set; }
    public string? OriginalDocumentNumber { get; private set; }
    public DateOnly? OriginalDocumentDate { get; private set; }
    public decimal DocumentValue { get; private set; }
    public string? PlaceOfSupplyStateCode { get; private set; }
    public bool ReverseCharge { get; private set; }
    public Gstr2bItcAvailability ItcAvailability { get; private set; }
    public string? ItcUnavailableReason { get; private set; }
    public decimal TaxableValue { get; private set; }
    public decimal Igst { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Cess { get; private set; }
    public string? SourceType { get; private set; }
    public string? Irn { get; private set; }
    public Gstr2bAmounts Amounts => new(TaxableValue, Igst, Cgst, Sgst, Cess);

#pragma warning disable CA1062 // An explicit null guard on data and import would change exception behavior.
    public static Gstr2bLine Create(Gstr2bImport import, Gstr2bDocumentData data) =>
        new()
        {
            ShopId = import.ShopId,
            ImportId = import.Id,
            RecipientGstin = import.RecipientGstin,
            ReturnPeriodValue = import.ReturnPeriod.Value,
            Section = data.Section,
            DocumentKind = data.DocumentKind,
            SupplierGstin = data.SupplierGstin,
            SupplierTradeName = data.SupplierTradeName,
            SupplierFilingPeriod = data.SupplierFilingPeriod,
            SupplierFiledOn = data.SupplierFiledOn,
            DocumentNumber = data.DocumentNumber,
            DocumentDate = data.DocumentDate,
            MatchKey = MatchKeyFor(data),
            OriginalDocumentNumber = data.OriginalDocumentNumber,
            OriginalDocumentDate = data.OriginalDocumentDate,
            DocumentValue = data.DocumentValue,
            PlaceOfSupplyStateCode = data.PlaceOfSupplyStateCode,
            ReverseCharge = data.ReverseCharge,
            ItcAvailability = data.ItcAvailability,
            ItcUnavailableReason = data.ItcUnavailableReason,
            TaxableValue = data.Amounts.TaxableValue,
            Igst = data.Amounts.Igst,
            Cgst = data.Amounts.Cgst,
            Sgst = data.Amounts.Sgst,
            Cess = data.Amounts.Cess,
            SourceType = data.SourceType,
            Irn = data.Irn,
            CreatedAt = import.ImportedAt,
        };
#pragma warning restore CA1062

    private static string? MatchKeyFor(Gstr2bDocumentData data) =>
        data is
        {
            SupplierGstin: { } gstin,
            Section: Gstr2bSection.B2b or Gstr2bSection.B2ba or Gstr2bSection.Cdnr or Gstr2bSection.Cdnra,
        }
            ? Gstr2bDocumentKey.Create(gstin, data.DocumentKind, data.DocumentNumber, data.DocumentDate).ToString()
            : null;
}
