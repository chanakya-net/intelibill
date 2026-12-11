using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Entities;

public sealed partial class Shop : BaseEntity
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
        {
            return Errors.ShopPurchaseBasis.PayableBasisAlreadySwitched;
        }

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
        {
            return Errors.ShopPurchaseBasis.RegularShopRequired;
        }

        if (InventoryCostBasis == InventoryCostBasis.ExcludeRecoverableGst)
        {
            return Errors.ShopPurchaseBasis.CostBasisAlreadySet;
        }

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
    /// Merchant-owned monotonic revision for seller tax profile and numbering settings,
    /// completely independent from licensing <c>ShopRevision</c>.
    /// </summary>
    public int TaxProfileRevision { get; private set; }

    /// <summary>Server UTC instant when GST registration was activated on this shop.</summary>
    public DateTimeOffset? TaxProfileActivatedAt { get; private set; }

    /// <summary>
    /// Set when a shop converts from Unregistered to a GST-registered profile; null for shops that were
    /// already registered or created directly as registered.
    /// </summary>
    public int? GstConversionRevision { get; private set; }

    /// <summary>When non-null, pauses new offline ranges and permit issuance while old authority drains.</summary>
    public DateTimeOffset? OfflineCutoverDrainStartedAt { get; private set; }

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

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on these inputs would change exception behavior.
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
#pragma warning restore CA1062
#pragma warning restore IB1004

    /// <summary>Retains the provider evidence from shop creation separately from editable shop details.</summary>
    public void RecordGstLookup(string gstin, string provider, DateTimeOffset retrievedAt, string responseJson)
    {
        GstLookupSnapshot ??= ShopGstLookupSnapshot.Create(Id, gstin, provider, retrievedAt, responseJson);
    }

#pragma warning disable CA1062 // An explicit null guard on name would change exception behavior.
    public void Rename(string name)
    {
        Name = name.Trim();
    }
#pragma warning restore CA1062

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on these inputs would change exception behavior.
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
            {
                return Errors.TaxProfile.GstinManagedByTaxProfile;
            }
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
#pragma warning restore CA1062
#pragma warning restore IB1004

#pragma warning disable CA1062 // An explicit null guard on membership would change exception behavior.
    public void AddMembership(ShopMembership membership)
    {
        membership.AttachShop(this);
        _memberships.Add(membership);
    }
#pragma warning restore CA1062

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }
}
