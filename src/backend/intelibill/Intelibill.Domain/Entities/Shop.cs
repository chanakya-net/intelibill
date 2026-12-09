using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Entities;

public sealed class Shop : BaseEntity
{
    public string Name { get; private set; } = string.Empty;
    public string Address { get; private set; } = string.Empty;
    public string City { get; private set; } = string.Empty;
    public string State { get; private set; } = string.Empty;
    public string Pincode { get; private set; } = string.Empty;
    public string? ContactPerson { get; private set; }
    public string? MobileNumber { get; private set; }
    public string? GstNumber { get; private set; }

    /// <summary>The name on the GST registration; the trade name (<see cref="Name"/>) when not given.</summary>
    public string? LegalName { get; private set; }

    /// <summary>The GST state code of the place of business; null until a tax profile is declared.</summary>
    public string? StateCode { get; private set; }

    /// <summary>The IANA zone the shop reads its business dates in.</summary>
    public string BusinessTimeZoneId { get; private set; } = BusinessTimeZones.DefaultId;

    public SupplierPayableBasis SupplierPayableBasis { get; private set; } = SupplierPayableBasis.ReceiptLots;
    public DateOnly? SupplierPayableBasisSince { get; private set; }
    public InventoryCostBasis InventoryCostBasis { get; private set; } = InventoryCostBasis.TaxInclusiveAsRecorded;
    public DateOnly? InventoryCostBasisSince { get; private set; }

    public ErrorOr<Success> SwitchToSupplierBills(DateOnly businessDate)
    {
        if (SupplierPayableBasis == SupplierPayableBasis.SupplierBills)
            return Errors.ShopPurchaseBasis.PayableBasisAlreadySwitched;

        SupplierPayableBasis = SupplierPayableBasis.SupplierBills;
        SupplierPayableBasisSince = businessDate;
        AddDomainEvent(new ShopPurchaseBasisChangedDomainEvent(
            Id,
            nameof(SupplierPayableBasis),
            nameof(SupplierPayableBasis.SupplierBills),
            businessDate));
        return Result.Success;
    }

    public ErrorOr<Success> ExcludeRecoverableGstFromCost(DateOnly effectiveFrom)
    {
        if (TaxRegime != TaxRegime.Regular)
            return Errors.ShopPurchaseBasis.RegularShopRequired;
        if (InventoryCostBasis == InventoryCostBasis.ExcludeRecoverableGst)
            return Errors.ShopPurchaseBasis.CostBasisAlreadySet;

        InventoryCostBasis = InventoryCostBasis.ExcludeRecoverableGst;
        InventoryCostBasisSince = effectiveFrom;
        AddDomainEvent(new ShopPurchaseBasisChangedDomainEvent(
            Id,
            nameof(InventoryCostBasis),
            nameof(InventoryCostBasis.ExcludeRecoverableGst),
            effectiveFrom));
        return Result.Success;
    }

    public TaxRegime TaxRegime { get; private set; }

    /// <summary>The series this shop numbers its documents in, unique for its registration and fiscal year.</summary>
    public string InvoiceSeriesCode { get; private set; } = InvoiceNumberFormat.DefaultSeriesCode;

    /// <summary>The series this shop numbers its GST credit notes in; must differ from <see cref="InvoiceSeriesCode"/>.</summary>
    public string CreditNoteSeriesCode { get; private set; } = InvoiceNumberFormat.DefaultCreditNoteSeriesCode;

    public EInvoiceStatus EInvoiceStatus { get; private set; }
    public DateTimeOffset? EInvoiceAttestedAt { get; private set; }
    public Guid? EInvoiceAttestedByUserId { get; private set; }
    public DateOnly? GstRegistrationDate { get; private set; }

    /// <summary>
    /// Who owns the shop's invoice series: the registration's GSTIN, or the shop itself when it has
    /// none. Two branches under one GSTIN therefore cannot both number in the same series.
    /// </summary>
    public string SellerRegistrationKey =>
        TaxRegime is TaxRegime.Regular or TaxRegime.Composition && Gstin.Normalize(GstNumber) is { } gstin
            ? gstin
            : $"shop:{Id:N}";

    private ShopGstLookupSnapshot? GstLookupSnapshot { get; set; }

    private readonly List<ShopMembership> _memberships = [];
    public IReadOnlyList<ShopMembership> Memberships => _memberships.AsReadOnly();

    public const int MaxLegalNameLength = 200;
    public static readonly DateOnly EarliestGstRegistrationDate = new(2017, 7, 1);

    private Shop() { }

    public static Shop Create(
        string name,
        string address,
        string city,
        string state,
        string pincode,
        string? contactPerson,
        string? mobileNumber,
        string? gstNumber)
    {
        return new Shop
        {
            Name = name.Trim(),
            Address = address.Trim(),
            City = city.Trim(),
            State = state.Trim(),
            Pincode = pincode.Trim(),
            ContactPerson = NormalizeOptional(contactPerson),
            MobileNumber = NormalizeOptional(mobileNumber),
            GstNumber = NormalizeOptional(gstNumber),
            BusinessTimeZoneId = BusinessTimeZones.DefaultId,
        };
    }

    /// <summary>Retains the provider evidence from shop creation separately from editable shop details.</summary>
    public void RecordGstLookup(string gstin, string provider, DateTimeOffset retrievedAt, string responseJson)
    {
        GstLookupSnapshot ??= ShopGstLookupSnapshot.Create(Id, gstin, provider, retrievedAt, responseJson);
    }

    public void Rename(string name)
    {
        Name = name.Trim();
    }

    /// <summary>
    /// Updates the shop's contact details. Once a tax profile is declared the GSTIN belongs to it:
    /// an absent GSTIN keeps the registered one, and a different one is refused here so it can
    /// only change through <see cref="DeclareTaxProfile"/>, which checks it against the regime.
    /// </summary>
    public ErrorOr<Success> UpdateDetails(
        string name,
        string address,
        string city,
        string state,
        string pincode,
        string? contactPerson,
        string? mobileNumber,
        string? gstNumber)
    {
        var gstin = NormalizeOptional(gstNumber);
        if (TaxRegime != TaxRegime.NotDeclared)
        {
            gstin = Gstin.Normalize(gstin) ?? GstNumber;
            if (!string.Equals(gstin, GstNumber, StringComparison.Ordinal))
                return Errors.TaxProfile.GstinManagedByTaxProfile;
        }

        Name = name.Trim();
        Address = address.Trim();
        City = city.Trim();
        State = state.Trim();
        Pincode = pincode.Trim();
        ContactPerson = NormalizeOptional(contactPerson);
        MobileNumber = NormalizeOptional(mobileNumber);
        GstNumber = gstin;
        return Result.Success;
    }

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
    {
        if (!Enum.IsDefined(taxRegime) || taxRegime == TaxRegime.NotDeclared)
            return Errors.TaxProfile.TaxRegimeRequired;

        var normalizedState = NormalizeOptional(stateCode);
        if (!GstStateCodes.IsKnown(normalizedState))
            return Errors.TaxProfile.StateCodeInvalid;

        var normalizedLegalName = NormalizeOptional(legalName);
        if (normalizedLegalName is { Length: > MaxLegalNameLength })
            return Errors.TaxProfile.LegalNameTooLong;

        var seriesCode = InvoiceNumberFormat.NormalizeSeriesCode(invoiceSeriesCode) ?? InvoiceNumberFormat.DefaultSeriesCode;
        if (!InvoiceNumberFormat.IsValidSeriesCode(seriesCode))
            return Errors.TaxProfile.InvoiceSeriesCodeInvalid;

        var targetCreditNoteSeries = creditNoteSeriesCode is null
            ? CreditNoteSeriesCode
            : InvoiceNumberFormat.NormalizeSeriesCode(creditNoteSeriesCode)
                ?? InvoiceNumberFormat.DefaultCreditNoteSeriesCode;
        if (creditNoteSeriesCode is not null && !InvoiceNumberFormat.IsValidSeriesCode(targetCreditNoteSeries))
            return Errors.TaxProfile.CreditNoteSeriesCodeInvalid;

        if (string.Equals(seriesCode, targetCreditNoteSeries, StringComparison.Ordinal))
            return Errors.TaxProfile.SeriesCodesMustDiffer;

        var gstin = Gstin.Normalize(gstNumber);
        if (taxRegime == TaxRegime.Unregistered)
        {
            if (gstin is not null)
                return Errors.TaxProfile.GstinNotAllowedForUnregistered;
        }
        else
        {
            if (gstin is null)
                return Errors.TaxProfile.GstinRequiredForRegime;
            if (!Gstin.IsValid(gstin))
                return Errors.TaxProfile.GstinInvalid;
            if (!string.Equals(Gstin.StateCodeOf(gstin), normalizedState, StringComparison.Ordinal))
                return Errors.TaxProfile.GstinStateMismatch;
        }

        var attestation = taxRegime == TaxRegime.Regular ? eInvoiceStatus : EInvoiceStatus.NotAttested;
        if (taxRegime == TaxRegime.Regular && (!Enum.IsDefined(attestation) || attestation == EInvoiceStatus.NotAttested))
            return Errors.TaxProfile.EInvoiceAttestationRequired;

        if (attestation != EInvoiceStatus)
        {
            EInvoiceAttestedAt = attestation == EInvoiceStatus.NotAttested ? null : now;
            EInvoiceAttestedByUserId = attestation == EInvoiceStatus.NotAttested ? null : actorUserId;
        }

        LegalName = normalizedLegalName;
        StateCode = normalizedState;
        TaxRegime = taxRegime;
        GstNumber = gstin;
        InvoiceSeriesCode = seriesCode;
        CreditNoteSeriesCode = targetCreditNoteSeries;
        EInvoiceStatus = attestation;
        if (taxRegime == TaxRegime.Unregistered)
        {
            GstRegistrationDate = null;
        }

        return Result.Success;
    }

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

        CreditNoteSeriesCode = normalized;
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

    public void AddMembership(ShopMembership membership)
    {
        membership.AttachShop(this);
        _memberships.Add(membership);
    }

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Trim();
    }
}
