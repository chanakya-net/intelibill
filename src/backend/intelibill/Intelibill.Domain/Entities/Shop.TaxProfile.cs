using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Entities;

public sealed partial class Shop
{
#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    /// <summary>
    /// Declares the GST registration the shop issues documents under. The regime is what the owner
    /// states; the GSTIN only has to be consistent with it.
    /// </summary>
    public ErrorOr<Success> DeclareTaxProfile(
        string? legalName,
        string? stateCode,
        TaxRegime taxRegime,
        string? gstNumber,
        string? invoiceSeriesCode,
        EInvoiceStatus eInvoiceStatus,
        Guid actorUserId,
        DateTimeOffset now,
        string? creditNoteSeriesCode = null)
#pragma warning restore IB1004
    {
        var validated = ValidateTaxProfileInputs(
            (legalName,
            stateCode),
            taxRegime,
            gstNumber,
            invoiceSeriesCode,
            eInvoiceStatus,
            creditNoteSeriesCode);
        if (validated.IsError)
        {
            return validated.Errors;
        }

        var target = validated.Value;
        var previousRegime = TaxRegime;
        var previousGstNumber = GstNumber;
        var isRegistered = taxRegime is TaxRegime.Regular or TaxRegime.Composition;
        var isActivatingFromUnregistered = previousRegime == TaxRegime.Unregistered && isRegistered;
        var isMaterialChange = IsMaterialTaxProfileChange(target);

        if (target.Attestation != EInvoiceStatus)
        {
            EInvoiceAttestedAt = target.Attestation == EInvoiceStatus.NotAttested ? null : now;
            EInvoiceAttestedByUserId = target.Attestation == EInvoiceStatus.NotAttested ? null : actorUserId;
        }

        LegalName = target.LegalName;
        StateCode = target.StateCode;
        TaxRegime = taxRegime;
        GstNumber = target.Gstin;
        InvoiceSeriesCode = target.SeriesCode;
        CreditNoteSeriesCode = target.CreditNoteSeriesCode;
        EInvoiceStatus = target.Attestation;

        if (isMaterialChange)
        {
            TaxProfileRevision++;
        }

        ApplyActivationTransitions(previousRegime, previousGstNumber, isActivatingFromUnregistered, isRegistered, now);
        return Result.Success;
    }

    public void StartOfflineCutoverDrain(DateTimeOffset now)
    {
        if (OfflineCutoverDrainStartedAt is null)
        {
            OfflineCutoverDrainStartedAt = now;
        }
    }

    public bool CancelOfflineCutoverDrain()
    {
        if (OfflineCutoverDrainStartedAt is null || TaxRegime is TaxRegime.Regular or TaxRegime.Composition)
        {
            return false;
        }

        OfflineCutoverDrainStartedAt = null;
        return true;
    }

    public bool RequiresSalesGstReviewFor(int? approvedRevision) =>
        GstConversionRevision is { } requiredRevision
        && TaxRegime is TaxRegime.Regular or TaxRegime.Composition
        && (approvedRevision is null || approvedRevision.Value < requiredRevision);

    public ErrorOr<Success> ChooseCreditNoteSeries(string? code)
    {
        var normalized = InvoiceNumberFormat.NormalizeSeriesCode(code)
            ?? InvoiceNumberFormat.DefaultCreditNoteSeriesCode;
        if (!InvoiceNumberFormat.IsValidSeriesCode(normalized))
        {
            return Errors.TaxProfile.CreditNoteSeriesCodeInvalid;
        }

        if (string.Equals(normalized, InvoiceSeriesCode, StringComparison.Ordinal))
        {
            return Errors.TaxProfile.SeriesCodesMustDiffer;
        }

        if (!string.Equals(CreditNoteSeriesCode, normalized, StringComparison.Ordinal))
        {
            CreditNoteSeriesCode = normalized;
            TaxProfileRevision++;
        }

        return Result.Success;
    }

    public ErrorOr<Success> DeclareGstRegistrationDate(DateOnly? date, DateOnly today)
    {
        if (date is null)
        {
            GstRegistrationDate = null;
            return Result.Success;
        }

        if (TaxRegime is not (TaxRegime.Regular or TaxRegime.Composition))
        {
            return Errors.GstFilingProfile.RegistrationDateNotApplicable;
        }

        if (date.Value < EarliestGstRegistrationDate)
        {
            return Errors.GstFilingProfile.RegistrationDateInvalid;
        }

        if (date.Value > today)
        {
            return Errors.GstFilingProfile.RegistrationDateInFuture;
        }

        GstRegistrationDate = date;
        return Result.Success;
    }

    private ErrorOr<ValidatedTaxProfile> ValidateTaxProfileInputs(
        (string? LegalName, string? StateCode) identity,
        TaxRegime taxRegime,
        string? gstNumber,
        string? invoiceSeriesCode,
        EInvoiceStatus eInvoiceStatus,
        string? creditNoteSeriesCode)
    {
        var (legalName, stateCode) = identity;
        if (!Enum.IsDefined(taxRegime) || taxRegime == TaxRegime.NotDeclared)
        {
            return Errors.TaxProfile.TaxRegimeRequired;
        }

        var normalizedState = NormalizeOptional(stateCode);
        if (!GstStateCodes.IsKnown(normalizedState))
        {
            return Errors.TaxProfile.StateCodeInvalid;
        }

        var normalizedLegalName = NormalizeOptional(legalName);
        if (normalizedLegalName is { Length: > MaxLegalNameLength })
        {
            return Errors.TaxProfile.LegalNameTooLong;
        }

        var seriesCode = InvoiceNumberFormat.NormalizeSeriesCode(invoiceSeriesCode)
            ?? InvoiceNumberFormat.DefaultSeriesCode;
        if (!InvoiceNumberFormat.IsValidSeriesCode(seriesCode))
        {
            return Errors.TaxProfile.InvoiceSeriesCodeInvalid;
        }

        var targetCreditNoteSeries = creditNoteSeriesCode is null
            ? CreditNoteSeriesCode
            : InvoiceNumberFormat.NormalizeSeriesCode(creditNoteSeriesCode)
                ?? InvoiceNumberFormat.DefaultCreditNoteSeriesCode;
        if (creditNoteSeriesCode is not null && !InvoiceNumberFormat.IsValidSeriesCode(targetCreditNoteSeries))
        {
            return Errors.TaxProfile.CreditNoteSeriesCodeInvalid;
        }

        if (string.Equals(seriesCode, targetCreditNoteSeries, StringComparison.Ordinal))
        {
            return Errors.TaxProfile.SeriesCodesMustDiffer;
        }

        var gstinOrError = ValidateGstinForRegime(taxRegime, gstNumber, normalizedState!);
        if (gstinOrError.IsError)
        {
            return gstinOrError.Errors;
        }

        var attestation = taxRegime == TaxRegime.Regular ? eInvoiceStatus : EInvoiceStatus.NotAttested;
        if (taxRegime == TaxRegime.Regular && (!Enum.IsDefined(attestation) || attestation == EInvoiceStatus.NotAttested))
        {
            return Errors.TaxProfile.EInvoiceAttestationRequired;
        }

        return new ValidatedTaxProfile(
            normalizedLegalName,
            normalizedState!,
            taxRegime,
            gstinOrError.Value,
            seriesCode,
            targetCreditNoteSeries,
            attestation);
    }

    private static ErrorOr<string?> ValidateGstinForRegime(TaxRegime taxRegime, string? gstNumber, string normalizedState)
    {
        var gstin = Gstin.Normalize(gstNumber);
        if (taxRegime == TaxRegime.Unregistered)
        {
            return gstin is not null ? Errors.TaxProfile.GstinNotAllowedForUnregistered : (string?)null;
        }

        if (gstin is null)
        {
            return Errors.TaxProfile.GstinRequiredForRegime;
        }

        if (!Gstin.IsValid(gstin))
        {
            return Errors.TaxProfile.GstinInvalid;
        }

        if (!string.Equals(Gstin.StateCodeOf(gstin), normalizedState, StringComparison.Ordinal))
        {
            return Errors.TaxProfile.GstinStateMismatch;
        }

        return gstin;
    }

    private bool IsMaterialTaxProfileChange(ValidatedTaxProfile target) =>
        !string.Equals(LegalName, target.LegalName, StringComparison.Ordinal)
        || !string.Equals(StateCode, target.StateCode, StringComparison.Ordinal)
        || TaxRegime != target.TaxRegime
        || !string.Equals(GstNumber, target.Gstin, StringComparison.Ordinal)
        || !string.Equals(InvoiceSeriesCode, target.SeriesCode, StringComparison.Ordinal)
        || !string.Equals(CreditNoteSeriesCode, target.CreditNoteSeriesCode, StringComparison.Ordinal)
        || EInvoiceStatus != target.Attestation;

    private void ApplyActivationTransitions(
        TaxRegime previousRegime,
        string? previousGstNumber,
        bool isActivatingFromUnregistered,
        bool isRegistered,
        DateTimeOffset now)
    {
        if (TaxRegime == TaxRegime.Unregistered)
        {
            GstRegistrationDate = null;
            TaxProfileActivatedAt = null;
            GstConversionRevision = null;
            return;
        }

        if (!isRegistered)
        {
            return;
        }

        OfflineCutoverDrainStartedAt = null;
        if (isActivatingFromUnregistered)
        {
            TaxProfileActivatedAt = now;
            GstConversionRevision = TaxProfileRevision;
            return;
        }

        TaxProfileActivatedAt ??= now;

        var registrationChanged = previousRegime != TaxRegime
            || !string.Equals(previousGstNumber, GstNumber, StringComparison.Ordinal);
        if (GstConversionRevision.HasValue && registrationChanged)
        {
            GstConversionRevision = TaxProfileRevision;
        }
    }

    private sealed record ValidatedTaxProfile(
        string? LegalName,
        string StateCode,
        TaxRegime TaxRegime,
        string? Gstin,
        string SeriesCode,
        string CreditNoteSeriesCode,
        EInvoiceStatus Attestation);
}
