using Intelibill.Domain.Common;
using Intelibill.Domain.ValueObjects;
using System.Globalization;

namespace Intelibill.Domain.Entities;

public sealed class InvoiceLease : BaseEntity
{
    public Guid ShopId { get; private set; }
    public Guid InvoiceSequenceId { get; private set; }
    public int FiscalYearStart { get; private set; }
    public string DeviceId { get; private set; } = string.Empty;
    public string Prefix { get; private set; } = string.Empty;
    public int RangeStart { get; private set; }
    public int RangeEnd { get; private set; }
    public int NextNumber { get; private set; }
    public int NumberPadding { get; private set; }
    public DateTimeOffset ReservedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>Who reserved the range and from which sign-in; null for leases reserved before this was recorded.</summary>
    public Guid? ReservedByUserId { get; private set; }

    public Guid? ReservedBySessionId { get; private set; }

    /// <summary>
    /// The seller identity in force when the range was reserved; the documents of the range's
    /// sales are issued under it. Null for ranges reserved before documents were recorded.
    /// </summary>
    public InvoiceSellerProfile? SellerProfile { get; private set; }

    /// <summary>Merchant tax-profile revision frozen when this range was reserved; null for legacy leases.</summary>
    public int? TaxProfileRevision { get; private set; }

    /// <summary>Conversion revision active when this range was reserved; null for non-converted or legacy leases.</summary>
    public int? GstConversionRevision { get; private set; }

    public InvoiceSequence InvoiceSequence { get; private set; } = null!;

    private InvoiceLease() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on deviceId and prefix would change exception behavior.
    public static InvoiceLease Create(
        Guid shopId,
        Guid invoiceSequenceId,
        string deviceId,
        int fiscalYearStart,
        string prefix,
        int rangeStart,
        int rangeEnd,
        int numberPadding,
        DateTimeOffset reservedAt,
        DateTimeOffset expiresAt,
        Guid? reservedByUserId = null,
        Guid? reservedBySessionId = null,
        InvoiceSellerProfile? sellerProfile = null,
        int? taxProfileRevision = null,
        int? gstConversionRevision = null)
    {
        return new InvoiceLease
        {
            ShopId = shopId,
            InvoiceSequenceId = invoiceSequenceId,
            DeviceId = deviceId.Trim(),
            FiscalYearStart = fiscalYearStart,
            Prefix = prefix.Trim(),
            RangeStart = rangeStart,
            RangeEnd = rangeEnd,
            NextNumber = rangeStart,
            NumberPadding = numberPadding,
            ReservedAt = reservedAt,
            ExpiresAt = expiresAt,
            ReservedByUserId = reservedByUserId,
            ReservedBySessionId = reservedBySessionId,
            SellerProfile = sellerProfile,
            TaxProfileRevision = taxProfileRevision,
            GstConversionRevision = gstConversionRevision,
        };
    }
#pragma warning restore CA1062
#pragma warning restore IB1004

    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

    public int RemainingCount => RangeEnd >= NextNumber ? RangeEnd - NextNumber + 1 : 0;

    public string FormatInvoiceNumber(int number) =>
        $"{Prefix}{number.ToString($"D{NumberPadding}", CultureInfo.InvariantCulture)}";

    public void UpdateNextNumber(int nextNumber)
    {
        NextNumber = nextNumber;
    }
}
