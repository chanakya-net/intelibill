using Intelibill.Domain.Common;
using ErrorOr;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

public sealed partial class Sale : BaseEntity
{
    private readonly List<SaleItem> _items = [];
    private readonly List<GstOutwardLine> _gstOutwardLines = [];

    public Guid ShopId { get; private set; }
    public Guid ActorUserId { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    public string RequestHash { get; private set; } = string.Empty;
    public string[] Warnings { get; private set; } = [];
    public string InvoiceNumber { get; private set; } = string.Empty;
    public SaleSource Source { get; private set; }
    public string? ClientSaleId { get; private set; }
    public string? DeviceId { get; private set; }
    public DateTimeOffset? SyncedAt { get; private set; }
    public Guid? CustomerId { get; private set; }
    public string? CustomerName { get; private set; }
    public string? CustomerPhone { get; private set; }
    public PaymentMethod PaymentMethod { get; private set; }
    public Guid? TillSessionId { get; private set; }
    public string? TillOverrideReason { get; private set; }
    public IReadOnlyList<TenderLine>? TenderLines { get; private set; }
    public DateTimeOffset SoldAt { get; private set; }

    /// <summary>The date the sale belongs to in the shop's zone when it was posted; reports read this, not <see cref="SoldAt"/>.</summary>
    public DateOnly BusinessDate { get; private set; }

    /// <summary>The zone <see cref="BusinessDate"/> was read in.</summary>
    public string BusinessTimeZoneId { get; private set; } = BusinessTimeZones.DefaultId;
    public decimal PaidAmount { get; private set; }
    public decimal DueAmount { get; private set; }
    public decimal SubtotalBeforeDiscount { get; private set; }
    public decimal TotalBeforeDiscount { get; private set; }
    public decimal TotalDiscountAmount { get; private set; }
    public decimal TotalAmount { get; private set; }
    public decimal TotalTaxAmount { get; private set; }
    public Guid? ConfiguredSaleRuleId { get; private set; }
    public DiscountRuleType? ConfiguredSaleRuleType { get; private set; }
    public decimal? ConfiguredSaleRulePercentage { get; private set; }
    public decimal? ConfiguredSaleRuleThresholdAmount { get; private set; }
    public InstantDiscountType SaleDiscountOverrideType { get; private set; }
    public decimal SaleDiscountOverrideValue { get; private set; }
    public decimal CreditNoteAppliedAmount { get; private set; }

    /// <summary>The document the sale was issued as; null only for an offline sale posted without one it could build.</summary>
    public IssuedInvoiceSnapshot? InvoiceDocument { get; private set; }

    public IReadOnlyList<SaleItem> Items => _items.AsReadOnly();
    public IReadOnlyList<GstOutwardLine> GstOutwardLines => _gstOutwardLines.AsReadOnly();

    private Sale() { }

    internal static Sale Create(
        Guid shopId,
        Guid actorUserId,
        string idempotencyKey,
        string requestHash,
        string invoiceNumber,
        Guid? customerId,
        string? customerName,
        string? customerPhone,
        PaymentMethod paymentMethod,
        DateTimeOffset soldAt,
        BusinessDay businessDay,
        decimal paidAmount,
        decimal dueAmount,
        decimal totalAmount,
        decimal totalTaxAmount,
        IReadOnlyList<SaleItem> items,
        decimal? subtotalBeforeDiscount = null,
        decimal? totalBeforeDiscount = null,
        decimal totalDiscountAmount = 0m,
        Guid? configuredSaleRuleId = null,
        DiscountRuleType? configuredSaleRuleType = null,
        decimal? configuredSaleRulePercentage = null,
        decimal? configuredSaleRuleThresholdAmount = null,
        InstantDiscountType saleDiscountOverrideType = InstantDiscountType.None,
        decimal saleDiscountOverrideValue = 0m,
        SaleSource source = SaleSource.Online,
        string? clientSaleId = null,
        string? deviceId = null,
        DateTimeOffset? syncedAt = null,
        IReadOnlyList<string>? warnings = null,
        decimal creditNoteAppliedAmount = 0m)
    {
        var effectiveSubtotalBeforeDiscount =
            subtotalBeforeDiscount
                ?? decimal.Round(
                    items.Sum(i => i.PreTaxAmountBeforeDiscount),
                    2,
                    MidpointRounding.AwayFromZero);
        var effectiveTotalBeforeDiscount =
            totalBeforeDiscount
                ?? decimal.Round(
                    items.Sum(i => i.GrossAmountBeforeDiscount()),
                    2,
                    MidpointRounding.AwayFromZero);

        var sale = new Sale
        {
            ShopId = shopId,
            ActorUserId = actorUserId,
            IdempotencyKey = idempotencyKey,
            RequestHash = requestHash,
            Warnings = warnings?.ToArray() ?? [],
            InvoiceNumber = invoiceNumber,
            Source = source,
            ClientSaleId = NormalizeOptional(clientSaleId),
            DeviceId = NormalizeOptional(deviceId),
            SyncedAt = syncedAt,
            CustomerId = customerId,
            CustomerName = NormalizeOptional(customerName),
            CustomerPhone = NormalizeOptional(customerPhone),
            PaymentMethod = paymentMethod,
            SoldAt = soldAt,
            BusinessDate = businessDay.Date,
            BusinessTimeZoneId = businessDay.TimeZoneId,
            PaidAmount = paidAmount,
            DueAmount = dueAmount,
            SubtotalBeforeDiscount = effectiveSubtotalBeforeDiscount,
            TotalBeforeDiscount = effectiveTotalBeforeDiscount,
            TotalDiscountAmount = totalDiscountAmount,
            TotalAmount = totalAmount,
            TotalTaxAmount = totalTaxAmount,
            ConfiguredSaleRuleId = configuredSaleRuleId,
            ConfiguredSaleRuleType = configuredSaleRuleType,
            ConfiguredSaleRulePercentage = configuredSaleRulePercentage,
            ConfiguredSaleRuleThresholdAmount = configuredSaleRuleThresholdAmount,
            SaleDiscountOverrideType = saleDiscountOverrideType,
            SaleDiscountOverrideValue = saleDiscountOverrideValue,
            CreditNoteAppliedAmount = creditNoteAppliedAmount,
        };
        sale._items.AddRange(items);
        sale.RaiseRecordedEvent();
        return sale;
    }

    /// <summary>Records the issued document and projects its GST outward ledger lines once, atomically with the sale.</summary>
    public void AttachInvoiceDocument(IssuedInvoiceSnapshot document, GstReturnMonth returnPeriod)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (InvoiceDocument is not null)
        {
            throw new InvalidOperationException("An issued document cannot be replaced.");
        }

        if (!string.Equals(document.Number, InvoiceNumber, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The document number must be the sale's invoice number.");
        }

        var lines = GstOutwardProjection.ForInvoice(ShopId, Id, document, returnPeriod);
        InvoiceDocument = document;
        _gstOutwardLines.AddRange(lines);
    }

    /// <summary>Freezes actual tender evidence once; historical sales remain unattributed.</summary>
    public ErrorOr<Success> AttachTillSettlement(Guid sessionId, string? overrideReason, IReadOnlyList<TenderLine> lines)
    {
        if (TillSessionId.HasValue)
        {
            throw new InvalidOperationException("Sale till evidence cannot be replaced.");
        }

        if (sessionId == Guid.Empty)
        {
            return Error.Validation("Till.SessionRequired", "A session is required.");
        }

        if (overrideReason?.Trim().Length > 500)
        {
            return Error.Validation("Till.OverrideReasonRequired", "Override reason is too long.");
        }

        var valid = SaleTenderPolicy.Validate(PaymentMethod, PaidAmount, lines);
        if (valid.IsError)
        {
            return valid.Errors;
        }

        TillSessionId = sessionId;
        TillOverrideReason = string.IsNullOrWhiteSpace(overrideReason) ? null : overrideReason.Trim();
        TenderLines = Array.AsReadOnly(lines.Select(line => line with
        {
            ExternalReference = string.IsNullOrWhiteSpace(line.ExternalReference) ? null : line.ExternalReference.Trim()
        }).ToArray());
        return Result.Success;
    }

    private Sale WithItems(IReadOnlyCollection<SaleItem> items)
    {
        _items.AddRange(items);
        return this;
    }

    private void RaiseRecordedEvent()
    {
        if (Source == SaleSource.Offline)
        {
            AddDomainEvent(new OfflineInvoicePostedDomainEvent(
                ShopId,
                Id,
                InvoiceNumber,
                DeviceId,
                ClientSaleId,
                TotalAmount,
                TotalTaxAmount,
                PaidAmount,
                DueAmount,
                PaymentMethod,
                _items.Count,
                BusinessDate));
            return;
        }

        AddDomainEvent(new SaleRecordedDomainEvent(
            ShopId,
            Id,
            InvoiceNumber,
            TotalAmount,
            TotalTaxAmount,
            PaidAmount,
            DueAmount,
            CreditNoteAppliedAmount,
            PaymentMethod,
            _items.Count,
            BusinessDate));
    }
}
