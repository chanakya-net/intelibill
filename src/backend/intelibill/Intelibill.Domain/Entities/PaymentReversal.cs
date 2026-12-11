using Intelibill.Domain.ValueObjects;
using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Entities;

/// <summary>
/// The one reversal of a <see cref="PaymentReceipt"/>: the whole amount is owed again, every
/// allocation of the receipt stops counting, and the original receipt stays unchanged.
/// </summary>
public sealed class PaymentReversal : BaseEntity
{
    public const int MinReasonLength = 3;
    public const int MaxReasonLength = 255;

    public TillSettlementEvidence? SettlementEvidence { get; private set; }
    public Guid ShopId { get; private set; }
    public Guid ReceiptId { get; private set; }
    public decimal Amount { get; private set; }
    public string Reason { get; private set; } = string.Empty;

    /// <summary>The ledger entry that puts the amount back on the account.</summary>
    public Guid LedgerEntryId { get; private set; }

    public DateOnly BusinessDate { get; private set; }
    public Guid ReversedBy { get; private set; }

    private PaymentReversal() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on receipt would change exception behavior.
    public static ErrorOr<PaymentReversal> Create(
        PaymentReceipt receipt,
        string? reason,
        Guid ledgerEntryId,
        DateOnly businessDate,
        Guid reversedBy,
        TillSettlementEvidence? settlementEvidence = null,
        IReadOnlyList<PaymentAllocation>? releasedAllocations = null)
    {
        var trimmed = reason?.Trim() ?? string.Empty;
        if (trimmed.Length is < MinReasonLength or > MaxReasonLength)
        {
            return Error.Validation(
                "Payment.ReversalReasonInvalid",
                $"A reversal reason of {MinReasonLength} to {MaxReasonLength} characters is required.");
        }

        var reversal = new PaymentReversal
        {
            ShopId = receipt.ShopId,
            ReceiptId = receipt.Id,
            Amount = receipt.Amount,
            Reason = trimmed,
            LedgerEntryId = ledgerEntryId,
            BusinessDate = businessDate,
            ReversedBy = reversedBy,
            SettlementEvidence = settlementEvidence,
        };
        reversal.AddDomainEvent(new PaymentReceiptReversedDomainEvent(
            reversal.ShopId,
            reversal.ReceiptId,
            reversal.Id,
            receipt.PartyType,
            receipt.PartyId,
            reversal.Amount,
            reversal.Reason,
            reversal.BusinessDate));

        if (releasedAllocations is { Count: > 0 })
        {
            foreach (var allocation in releasedAllocations)
            {
                reversal.AddDomainEvent(new PaymentAllocationReleasedDomainEvent(
                    allocation.ShopId,
                    allocation.Id,
                    allocation.ReceiptId,
                    reversal.Id,
                    allocation.TargetType,
                    allocation.TargetId,
                    allocation.Amount,
                    reversal.Reason));
            }
        }

        return reversal;
    }
#pragma warning restore CA1062
#pragma warning restore IB1004
}
