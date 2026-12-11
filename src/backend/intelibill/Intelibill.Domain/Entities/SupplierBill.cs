using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Domain.ValueObjects;
using GstState = Intelibill.Domain.Common.GstStateCodes.GstState;

namespace Intelibill.Domain.Entities;

/// <summary>The supplier's document and the GST facts frozen at booking.</summary>
public sealed class SupplierBill : BaseEntity
{
    public const int MaxLines = 200;
    public const int MaxNotesLength = 1000;
    public const int MaxVoidReasonLength = 255;
    public const decimal MaxAmount = 999_999_999_999.99m;

    private readonly List<SupplierBillLine> _lines = [];

    public Guid ShopId { get; private set; }
    public Guid SupplierId { get; private set; }
    public SupplierBillDocumentType DocumentType { get; private set; }
    public SupplierBillSource Source { get; private set; }
    public string SupplierDocumentNumber { get; private set; } = string.Empty;
    public string SupplierDocumentNumberKey { get; private set; } = string.Empty;
    public string SupplierDocumentIdentity { get; private set; } = string.Empty;
    public DateOnly SupplierDocumentDate { get; private set; }
    public DateOnly FiscalYearStart { get; private set; }
    public DateOnly BookingDate { get; private set; }
    public int ReturnPeriod { get; private set; }
    public Guid? OriginalBillId { get; private set; }
    public string? OriginalDocumentNumber { get; private set; }
    public DateOnly? OriginalDocumentDate { get; private set; }
    public Guid? SupplierReturnId { get; private set; }
    public string? SupplierGstin { get; private set; }
    public string SupplierLegalName { get; private set; } = string.Empty;
    public string? SupplierStateCode { get; private set; }
    public SupplierRegistrationType SupplierRegistrationType { get; private set; }
    public string? RecipientGstin { get; private set; }
    public string RecipientStateCode { get; private set; } = string.Empty;
    public TaxRegime RecipientTaxRegime { get; private set; }
    public string PlaceOfSupplyStateCode { get; private set; } = string.Empty;
    public bool IsInterstate { get; private set; }
    public bool ReverseCharge { get; private set; }
    public string? ExternalSelfInvoiceNumber { get; private set; }
    public DateOnly? ExternalSelfInvoiceDate { get; private set; }
    public decimal TaxableTotal { get; private set; }
    public decimal IgstTotal { get; private set; }
    public decimal CgstTotal { get; private set; }
    public decimal SgstUtgstTotal { get; private set; }
    public decimal CessTotal { get; private set; }
    public decimal RoundOff { get; private set; }
    public decimal DocumentTotal { get; private set; }
    public decimal PayableAmount { get; private set; }
    public SupplierBillPayableEffect PayableEffect { get; private set; }
    public SupplierBillStatus Status { get; private set; } = SupplierBillStatus.Recorded;
    public DateTimeOffset? VoidedAt { get; private set; }
    public Guid? VoidedBy { get; private set; }
    public string? VoidReason { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedBy { get; private set; }
    public uint Version { get; private set; }
    public IReadOnlyList<SupplierBillLine> Lines => _lines.AsReadOnly();

    private SupplierBill() { }

#pragma warning disable CA1062 // An explicit null guard on input and lines and supplier would change exception behavior.
    public static ErrorOr<SupplierBill> Record(
        Supplier supplier,
        SupplierBillInput input,
        IReadOnlyList<SupplierBillLineInput> lines,
        SupplierBill? originalBill,
        Guid createdBy,
        DateTimeOffset createdAt)
    {
        if (supplier.IsSystem)
        {
            return Errors.SupplierBill.SystemSupplierNotAllowed;
        }

        if (!IsValidOriginalBill(supplier, input, originalBill))
        {
            return Errors.SupplierBill.OriginalBillInvalid;
        }

        var issuer = SupplierSnapshot.For(supplier, originalBill);
        var header = ValidateHeader(issuer, input, lines, originalBill?.PlaceOfSupplyStateCode);
        if (header.IsError)
        {
            return header.Errors;
        }

        var bill = Create(issuer, input, originalBill, header.Value, createdBy, createdAt);
        var localTaxIsUtgst = !bill.IsInterstate && header.Value.IsUnionTerritoryWithoutLegislature;

        foreach (var line in lines)
        {
            var result = SupplierBillLine.Create(bill, bill._lines.Count + 1, line, localTaxIsUtgst);
            if (result.IsError)
            {
                return result.Errors;
            }

            bill._lines.Add(result.Value);
        }

        return bill.FreezeTotals(input.DocumentTotal);
    }
#pragma warning restore CA1062

    public ErrorOr<Success> Void(string reason, Guid actor, DateTimeOffset at)
    {
        if (Status is SupplierBillStatus.Voided)
        {
            return Errors.SupplierBill.AlreadyVoided;
        }

        var normalizedReason = reason?.Trim();
        if (normalizedReason is not { Length: >= 3 and <= MaxVoidReasonLength })
        {
            return Errors.SupplierBill.VoidReasonInvalid;
        }

        Status = SupplierBillStatus.Voided;
        VoidedAt = at.ToUniversalTime();
        VoidedBy = actor;
        VoidReason = normalizedReason;
        UpdatedAt = VoidedAt;
        AddDomainEvent(new SupplierBillVoidedDomainEvent(
            ShopId,
            Id,
            SupplierId,
            DocumentType,
            SupplierDocumentNumber,
            DocumentTotal,
            normalizedReason));
        return Result.Success;
    }

    private static SupplierBill Create(
        SupplierSnapshot issuer,
        SupplierBillInput input,
        SupplierBill? originalBill,
        GstState placeOfSupply,
        Guid createdBy,
        DateTimeOffset createdAt)
    {
        var documentNumber = input.SupplierDocumentNumber.Trim();
        return new SupplierBill
        {
            ShopId = issuer.ShopId,
            SupplierId = issuer.SupplierId,
            DocumentType = input.DocumentType,
            Source = input.Source,
            SupplierDocumentNumber = documentNumber,
            SupplierDocumentNumberKey = Common.SupplierDocumentNumber.Normalize(documentNumber),
            SupplierDocumentIdentity = Common.SupplierDocumentNumber.Identity(documentNumber),
            SupplierDocumentDate = input.SupplierDocumentDate,
            FiscalYearStart = GstInwardDocumentFacts.FiscalYearStart(input.SupplierDocumentDate),
            BookingDate = input.BookingDate,
            ReturnPeriod = input.ReturnMonth.Value,
            OriginalBillId = originalBill?.Id,
            OriginalDocumentNumber = originalBill?.SupplierDocumentNumber,
            OriginalDocumentDate = originalBill?.SupplierDocumentDate,
            SupplierReturnId = input.SupplierReturnId,
            SupplierGstin = issuer.Gstin,
            SupplierLegalName = issuer.LegalName,
            SupplierStateCode = issuer.StateCode,
            SupplierRegistrationType = issuer.RegistrationType,
            RecipientGstin = Gstin.Normalize(input.RecipientGstin),
            RecipientStateCode = input.RecipientStateCode.Trim(),
            RecipientTaxRegime = input.RecipientTaxRegime,
            PlaceOfSupplyStateCode = placeOfSupply.Code,
            IsInterstate = issuer.StateCode != placeOfSupply.Code,
            ReverseCharge = input.ReverseCharge,
            ExternalSelfInvoiceNumber = GstInwardDocumentFacts.TrimOptional(input.ExternalSelfInvoiceNumber),
            ExternalSelfInvoiceDate = input.ExternalSelfInvoiceDate,
            RoundOff = input.RoundOff,
            PayableEffect = input.PayableEffect,
            Notes = GstInwardDocumentFacts.TrimOptional(input.Notes),
            CreatedBy = createdBy,
            CreatedAt = createdAt.ToUniversalTime(),
        };
    }

    private ErrorOr<SupplierBill> FreezeTotals(decimal printedTotal)
    {
        TaxableTotal = _lines.Sum(line => line.TaxableValue);
        IgstTotal = _lines.Sum(line => line.Igst);
        CgstTotal = _lines.Sum(line => line.Cgst);
        SgstUtgstTotal = _lines.Sum(line => line.SgstUtgst);
        CessTotal = _lines.Sum(line => line.Cess);

        if (TaxableTotal > MaxAmount || IgstTotal > MaxAmount || CgstTotal > MaxAmount || SgstUtgstTotal > MaxAmount
            || CessTotal > MaxAmount || !GstInwardDocumentFacts.IsMoney(printedTotal)
            || _lines.Sum(line => line.LineTotal) + RoundOff != printedTotal)
        {
            return Errors.SupplierBill.TotalMismatch;
        }

        DocumentTotal = printedTotal;
        PayableAmount = DocumentType is SupplierBillDocumentType.CreditNote ? -DocumentTotal : DocumentTotal;
        AddDomainEvent(new SupplierBillBookedDomainEvent(
            ShopId,
            Id,
            SupplierId,
            DocumentType,
            Source,
            SupplierDocumentNumber,
            SupplierDocumentDate,
            BookingDate,
            ReturnPeriod,
            TaxableTotal,
            DocumentTotal,
            PayableAmount,
            _lines.Count,
            ReverseCharge));
        return this;
    }

    private static ErrorOr<GstState> ValidateHeader(
        SupplierSnapshot issuer,
        SupplierBillInput input,
        IReadOnlyList<SupplierBillLineInput> lines,
        string? originalPlaceOfSupply)
    {
        if (issuer.RegistrationType is SupplierRegistrationType.Overseas or SupplierRegistrationType.Sez)
        {
            return Errors.SupplierBill.ImportNotSupported;
        }

        if (!GstStateCodes.IsKnown(issuer.StateCode)
            || (issuer.RegistrationType is SupplierRegistrationType.Regular && !Gstin.IsValid(issuer.Gstin)))
        {
            return Errors.SupplierBill.SupplierGstProfileIncomplete;
        }

        if (!GstInwardDocumentFacts.IsDocumentNumber(input.SupplierDocumentNumber))
        {
            return Errors.SupplierBill.DocumentNumberInvalid;
        }

        if (input.SupplierDocumentDate.Year < 2 || input.SupplierDocumentDate > input.BookingDate)
        {
            return Errors.SupplierBill.DocumentDateInvalid;
        }

        if (lines.Count is < 1 or > MaxLines)
        {
            return Errors.SupplierBill.LinesInvalid;
        }

        if (!HasValidSource(input, lines))
        {
            return Errors.SupplierBill.SourceInvalid;
        }

        if (input.RoundOff is < -1m or > 1m || decimal.Round(input.RoundOff, 2) != input.RoundOff)
        {
            return Errors.SupplierBill.RoundOffInvalid;
        }

        if (!GstInwardDocumentFacts.IsRecipientProfileValid(input.RecipientTaxRegime, input.RecipientGstin, input.RecipientStateCode))
        {
            return Errors.SupplierBill.RecipientProfileInvalid;
        }

        if (!input.ReturnMonth.IsValidGstPeriod || input.ReturnMonth.Year > 9999 || input.Notes?.Trim().Length > MaxNotesLength)
        {
            return Errors.SupplierBill.MetadataInvalid;
        }

        if (!GstInwardDocumentFacts.IsSelfInvoiceValid(
                input.ReverseCharge, input.ExternalSelfInvoiceNumber, input.ExternalSelfInvoiceDate, input.BookingDate))
        {
            return Errors.SupplierBill.ExternalSelfInvoiceInvalid;
        }

        return ResolvePlaceOfSupply(input, originalPlaceOfSupply);
    }

    private static ErrorOr<GstState> ResolvePlaceOfSupply(SupplierBillInput input, string? originalPlaceOfSupply)
    {
        var statedPlaceOfSupply = GstInwardDocumentFacts.TrimOptional(input.PlaceOfSupplyStateCode);
        // A note adjusts its invoice's tax heads, so it cannot move between IGST and CGST/SGST.
        if (originalPlaceOfSupply is not null
            && statedPlaceOfSupply is not null
            && !string.Equals(statedPlaceOfSupply, originalPlaceOfSupply, StringComparison.Ordinal))
        {
            return Errors.SupplierBill.PlaceOfSupplyMismatch;
        }

        var placeOfSupply = GstStateCodes.Find(statedPlaceOfSupply ?? originalPlaceOfSupply ?? input.RecipientStateCode);
        if (placeOfSupply is null)
        {
            return Errors.SupplierBill.PlaceOfSupplyInvalid;
        }

        return placeOfSupply;
    }

    private static bool IsValidOriginalBill(Supplier supplier, SupplierBillInput input, SupplierBill? originalBill)
    {
        if (originalBill is null)
        {
            return input.Source is not SupplierBillSource.SupplierReturnCredit;
        }

        return input.DocumentType is not SupplierBillDocumentType.Invoice
            && originalBill.DocumentType is SupplierBillDocumentType.Invoice
            && originalBill.Status is SupplierBillStatus.Recorded
            && originalBill.ShopId == supplier.ShopId
            && originalBill.SupplierId == supplier.Id;
    }

    private static bool HasValidSource(SupplierBillInput input, IReadOnlyList<SupplierBillLineInput> lines)
    {
        if (!Enum.IsDefined(input.DocumentType) || !Enum.IsDefined(input.PayableEffect))
        {
            return false;
        }

        if (input.Source is SupplierBillSource.SupplierReturnCredit)
        {
            return input.SupplierReturnId.HasValue
                && input.DocumentType is SupplierBillDocumentType.CreditNote
                && input.PayableEffect is SupplierBillPayableEffect.Posted or SupplierBillPayableEffect.CarriedByReturnCredit;
        }

        if (input.SupplierReturnId.HasValue || input.PayableEffect is SupplierBillPayableEffect.CarriedByReturnCredit)
        {
            return false;
        }

        return input.Source switch
        {
            SupplierBillSource.Standalone => lines.All(line => line.ReceiptValueId is null),
            SupplierBillSource.ReceiptLots => input.DocumentType is SupplierBillDocumentType.Invoice
                && lines.Any(line => line.ReceiptValueId.HasValue),
            _ => false,
        };
    }

    private sealed record SupplierSnapshot(
        Guid ShopId,
        Guid SupplierId,
        string? Gstin,
        string LegalName,
        string? StateCode,
        SupplierRegistrationType RegistrationType)
    {
        public static SupplierSnapshot For(Supplier supplier, SupplierBill? original) =>
            original is null
                ? new SupplierSnapshot(
                    supplier.ShopId,
                    supplier.Id,
                    supplier.Gstin,
                    supplier.LegalName ?? supplier.Name,
                    supplier.StateCode,
                    supplier.RegistrationType)
                : new SupplierSnapshot(
                    original.ShopId,
                    original.SupplierId,
                    original.SupplierGstin,
                    original.SupplierLegalName,
                    original.SupplierStateCode,
                    original.SupplierRegistrationType);
    }
}
