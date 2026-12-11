using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Entities;

public sealed class PurchaseReceiptReversal : BaseEntity
{
    public Guid ShopId { get; private set; }
    public Guid ReceiptValueId { get; private set; }
    public Guid? PurchaseOrderReceiptId { get; private set; }
    public Guid CreatedBy { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public DateTimeOffset ReversedAt { get; private set; }
    public DateOnly BusinessDate { get; private set; }
    public string BusinessTimeZoneId { get; private set; } = string.Empty;
    public decimal Quantity { get; private set; }
    public decimal EffectiveAmount { get; private set; }
    public Guid StockTransactionId { get; private set; }
    public Guid? SupplierLedgerEntryId { get; private set; }
    public string Reference { get; private set; } = string.Empty;
    public SupplierPayableBasis PayableBasis { get; private set; } = SupplierPayableBasis.ReceiptLots;

    private PurchaseReceiptReversal() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public static ErrorOr<PurchaseReceiptReversal> Create(
        Guid shopId,
        Guid receiptId,
        Guid? groupId,
        Guid actor,
        string reason,
        DateTimeOffset instant,
        DateOnly date,
        string zone,
        decimal quantity,
        decimal amount,
        Guid movementId,
        Guid? ledgerId,
        string reference,
        SupplierPayableBasis basis = SupplierPayableBasis.ReceiptLots)
#pragma warning restore IB1004
    {
        var requiresLedger = amount > 0m && basis == SupplierPayableBasis.ReceiptLots;
        if (reason?.Trim() is not { Length: >= 3 and <= 255 } normalized
            || quantity <= 0m || amount < 0m || amount > PurchaseReceiptValue.MaxTotalCost
            || decimal.Round(amount, 2) != amount || requiresLedger != ledgerId.HasValue)
        {
            return Errors.PurchaseReceiptReversal.Invalid;
        }

        var reversal = new PurchaseReceiptReversal
        {
            ShopId = shopId,
            ReceiptValueId = receiptId,
            PurchaseOrderReceiptId = groupId,
            CreatedBy = actor,
            Reason = normalized,
            ReversedAt = instant.ToUniversalTime(),
            BusinessDate = date,
            BusinessTimeZoneId = zone,
            Quantity = quantity,
            EffectiveAmount = amount,
            StockTransactionId = movementId,
            SupplierLedgerEntryId = ledgerId,
            Reference = reference,
            PayableBasis = basis,
        };
        reversal.AddDomainEvent(new PurchaseReceiptReversedDomainEvent(
            reversal.ShopId,
            reversal.Id,
            reversal.ReceiptValueId,
            reversal.Reference,
            reversal.Quantity,
            reversal.EffectiveAmount,
            reversal.BusinessDate,
            reversal.Reason));
        return reversal;
    }
}
