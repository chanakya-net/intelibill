using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using GstState = Intelibill.Domain.Common.GstStateCodes.GstState;

namespace Intelibill.Domain.Entities;

/// <summary>The GST facts frozen against a single recorded expense.</summary>
public sealed class ExpenseGstDetail : BaseEntity
{
    private const decimal MaxExpenseAmount = 99_999_999.99m;

    public Guid ExpenseId { get; private set; }
    public Guid ShopId { get; private set; }
    public Guid? SupplierId { get; private set; }
    public string SupplierName { get; private set; } = string.Empty;
    public string? SupplierGstin { get; private set; }
    public string? SupplierStateCode { get; private set; }
    public SupplierRegistrationType SupplierRegistrationType { get; private set; }
    public string BillNumber { get; private set; } = string.Empty;
    public string BillNumberKey { get; private set; } = string.Empty;
    public DateOnly BillDate { get; private set; }
    public DateOnly FiscalYearStart { get; private set; }
    public DateOnly BookingDate { get; private set; }
    public int ReturnPeriod { get; private set; }
    public string HsnSac { get; private set; } = string.Empty;
    public TaxRegime RecipientTaxRegime { get; private set; }
    public string? RecipientGstin { get; private set; }
    public string RecipientStateCode { get; private set; } = string.Empty;
    public string PlaceOfSupplyStateCode { get; private set; } = string.Empty;
    public bool IsInterstate { get; private set; }
    public bool IsUtgst { get; private set; }
    public bool ReverseCharge { get; private set; }
    public string? ExternalSelfInvoiceNumber { get; private set; }
    public DateOnly? ExternalSelfInvoiceDate { get; private set; }
    public GstSupplyClass SupplyClass { get; private set; }
    public decimal TaxableValue { get; private set; }
    public decimal RatePercent { get; private set; }
    public decimal CessRatePercent { get; private set; }
    public decimal Igst { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal SgstUtgst { get; private set; }
    public decimal Cess { get; private set; }
    public ItcEligibility ItcEligibility { get; private set; }
    public ItcNature ItcNature { get; private set; }
    public decimal DocumentValue { get; private set; }
    public Guid CreatedBy { get; private set; }

    private ExpenseGstDetail() { }

#pragma warning disable CA1062 // An explicit null guard on expense and input would change exception behavior.
    public static ErrorOr<ExpenseGstDetail> Record(
        Expense expense,
        ExpenseGstInput input,
        GstReturnMonth returnMonth,
        DateTimeOffset createdAt)
    {
        if (expense.Treatment is not (ExpenseTreatment.Operating or ExpenseTreatment.CapitalOrOtherExcluded))
        {
            return Errors.Expense.GstNotAllowedForTreatment;
        }

        if (expense.Amount is <= 0m or > MaxExpenseAmount)
        {
            return Errors.Expense.GstAmountOutOfRange;
        }

        var supplier = ValidateInput(expense, input, returnMonth);
        if (supplier.IsError)
        {
            return supplier.Errors;
        }

        var placeOfSupply = GstStateCodes.Find(
            GstInwardDocumentFacts.TrimOptional(input.PlaceOfSupplyStateCode) ?? input.RecipientStateCode);
        if (placeOfSupply is null)
        {
            return Errors.SupplierBill.PlaceOfSupplyInvalid;
        }

        var isInterstate = supplier.Value.StateCode != placeOfSupply.Code;
        var taxValidation = ValidateTax(expense, input, isInterstate);
        if (taxValidation.IsError)
        {
            return taxValidation.Errors;
        }

        return Create(expense, input, supplier.Value, placeOfSupply, returnMonth, createdAt);
    }
#pragma warning restore CA1062

    private static ExpenseGstDetail Create(
        Expense expense,
        ExpenseGstInput input,
        SupplierGstProfile supplier,
        GstState placeOfSupply,
        GstReturnMonth returnMonth,
        DateTimeOffset createdAt)
    {
        return new ExpenseGstDetail
        {
            ExpenseId = expense.Id,
            ShopId = expense.ShopId,
            SupplierId = input.SupplierId,
            SupplierName = input.SupplierName.Trim(),
            SupplierGstin = supplier.Gstin,
            SupplierStateCode = supplier.StateCode,
            SupplierRegistrationType = supplier.RegistrationType,
            BillNumber = input.BillNumber.Trim(),
            BillNumberKey = SupplierDocumentNumber.Normalize(input.BillNumber),
            BillDate = input.BillDate,
            FiscalYearStart = GstInwardDocumentFacts.FiscalYearStart(input.BillDate),
            BookingDate = expense.ExpenseDate,
            ReturnPeriod = returnMonth.Value,
            HsnSac = input.HsnSac.Trim(),
            RecipientGstin = Gstin.Normalize(input.RecipientGstin),
            RecipientStateCode = input.RecipientStateCode.Trim(),
            RecipientTaxRegime = input.RecipientTaxRegime,
            PlaceOfSupplyStateCode = placeOfSupply.Code,
            IsInterstate = supplier.StateCode != placeOfSupply.Code,
            IsUtgst = supplier.StateCode == placeOfSupply.Code && placeOfSupply.IsUnionTerritoryWithoutLegislature,
            ReverseCharge = input.ReverseCharge,
            ExternalSelfInvoiceNumber = GstInwardDocumentFacts.TrimOptional(input.ExternalSelfInvoiceNumber),
            ExternalSelfInvoiceDate = input.ExternalSelfInvoiceDate,
            SupplyClass = input.SupplyClass,
            TaxableValue = input.TaxableValue,
            RatePercent = input.RatePercent,
            CessRatePercent = input.CessRatePercent,
            Igst = input.Tax.Igst,
            Cgst = input.Tax.Cgst,
            SgstUtgst = input.Tax.SgstUtgst,
            Cess = input.Tax.Cess,
            ItcEligibility = GstInwardDocumentFacts.ResolveItcEligibility(
                input.RecipientTaxRegime, input.SupplierRegistrationType, input.ReverseCharge, input.ItcEligibility),
            ItcNature = input.ItcNature,
            DocumentValue = expense.Amount,
            CreatedBy = expense.ActorUserId,
            CreatedAt = createdAt.ToUniversalTime(),
        };
    }

    private static ErrorOr<SupplierGstProfile> ValidateInput(Expense expense, ExpenseGstInput input, GstReturnMonth returnMonth)
    {
        if (input.SupplierRegistrationType is SupplierRegistrationType.Overseas or SupplierRegistrationType.Sez)
        {
            return Errors.SupplierBill.ImportNotSupported;
        }

        if (input.SupplierName?.Trim() is not { Length: >= 1 and <= SupplierGstProfile.LegalNameMaxLength }
            || !GstInwardDocumentFacts.IsDocumentNumber(input.BillNumber)
            || input.BillDate.Year < 2
            || input.BillDate > expense.ExpenseDate
            || !returnMonth.IsValidGstPeriod
            || returnMonth.Year > 9999
            || !HsnCode.IsWellFormed(input.HsnSac)
            || (input.ItcNature is ItcNature.InputServices && !IsServiceCode(input.HsnSac))
            || !GstInwardDocumentFacts.IsRecipientProfileValid(input.RecipientTaxRegime, input.RecipientGstin, input.RecipientStateCode)
            || !Enum.IsDefined(input.SupplyClass)
            || !Enum.IsDefined(input.ItcEligibility)
            || !Enum.IsDefined(input.ItcNature))
        {
            return Errors.Expense.GstDetailInvalid;
        }

        if (!GstInwardDocumentFacts.IsSelfInvoiceValid(
                input.ReverseCharge, input.ExternalSelfInvoiceNumber, input.ExternalSelfInvoiceDate, expense.ExpenseDate))
        {
            return Errors.SupplierBill.ExternalSelfInvoiceInvalid;
        }

        return SupplierGstProfile.Create(
            input.SupplierRegistrationType, input.SupplierGstin, input.SupplierStateCode, pan: null, legalName: input.SupplierName);
    }

    private static ErrorOr<Success> ValidateTax(Expense expense, ExpenseGstInput input, bool isInterstate)
    {
        if (!GstInwardDocumentFacts.IsRateValid(input.RatePercent, input.CessRatePercent))
        {
            return Errors.SupplierBill.RateInvalid;
        }

        if (!GstInwardDocumentFacts.IsMoney(input.TaxableValue)
            || !GstInwardDocumentFacts.HasValidTaxComponents(
                input.SupplyClass, isInterstate, input.RatePercent, input.CessRatePercent, input.Tax))
        {
            return Errors.SupplierBill.TaxComponentsInvalid;
        }

        if (!GstInwardDocumentFacts.IsSupplierTaxAllowed(input.SupplierRegistrationType, input.ReverseCharge)
            && (input.Tax.Total != 0m || input.RatePercent != 0m || input.CessRatePercent != 0m))
        {
            return Errors.SupplierBill.TaxNotAllowedForSupplier;
        }

        if (!GstInwardDocumentFacts.IsTaxWithinTolerance(input.TaxableValue, input.RatePercent, input.CessRatePercent, input.Tax))
        {
            return Errors.SupplierBill.TaxOverrideOutOfTolerance;
        }

        var amount = input.TaxableValue + (input.ReverseCharge ? 0m : input.Tax.Total);
        if (!GstInwardDocumentFacts.IsMoney(expense.Amount) || expense.Amount != amount)
        {
            return Errors.Expense.GstAmountMismatch;
        }

        return Result.Success;
    }

    private static bool IsServiceCode(string value)
    {
        var normalized = value.Trim();
        return normalized.Length == 6 && normalized.StartsWith("99", StringComparison.Ordinal);
    }
}
