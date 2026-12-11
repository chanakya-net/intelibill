using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Entities;

/// <summary>
/// One posted payment: money collected from a customer or paid to a supplier, with how it moved
/// and the ledger entry that carries it into the account balance.
/// </summary>
/// <remarks>
/// Immutable once posted. Which invoices or purchase receipts it settled lives in
/// <see cref="PaymentAllocation"/> rows; a mistake is corrected by one <see cref="PaymentReversal"/>,
/// never by editing or deleting the receipt.
/// </remarks>
public sealed class PaymentReceipt : BaseEntity
{
    public const int MaxExternalReferenceLength = 80;
    public const int MaxNotesLength = 500;

    public Guid ShopId { get; private set; }
    public PaymentPartyType PartyType { get; private set; }
    public Guid PartyId { get; private set; }
    public decimal Amount { get; private set; }
    public ReceiptTenderMethod Method { get; private set; }
    public Guid? BankAccountId { get; private set; }
    public string? ExternalReference { get; private set; }
    public DateOnly BusinessDate { get; private set; }
    public DateTimeOffset ReceivedAt { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>The customer (<c>PAYMENT_RECEIVED</c>) or supplier (<c>PAYMENT_MADE</c>) ledger entry.</summary>
    public Guid LedgerEntryId { get; private set; }

    /// <summary>The expense a supplier payment also recorded, if any.</summary>
    public Guid? ExpenseId { get; private set; }

    public Guid CreatedBy { get; private set; }

    private PaymentReceipt() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public static ErrorOr<PaymentReceipt> Record(
        Guid shopId,
        PaymentPartyType partyType,
        Guid partyId,
        decimal amount,
        ReceiptTenderMethod method,
        Guid? bankAccountId,
        string? externalReference,
        DateOnly businessDate,
        DateTimeOffset receivedAt,
        string? notes,
        Guid ledgerEntryId,
        Guid? expenseId,
        Guid createdBy)
#pragma warning restore IB1004
    {
        if (amount <= 0m || decimal.Round(amount, 2) != amount)
        {
            return Error.Validation("Payment.AmountInvalid", "Payment amount must be greater than zero with at most two decimals.");
        }

        if (!Enum.IsDefined(partyType))
        {
            return Error.Validation("Payment.PartyTypeInvalid", "Payment party type is not supported.");
        }

        if (!Enum.IsDefined(method))
        {
            return Error.Validation("Payment.MethodInvalid", "Payment method is not supported.");
        }

        var reference = Normalize(externalReference);
        if (reference is { Length: > MaxExternalReferenceLength })
        {
            return Error.Validation(
                "Payment.ReferenceTooLong",
                $"Payment reference must not exceed {MaxExternalReferenceLength} characters.");
        }

        var trimmedNotes = Normalize(notes);
        if (trimmedNotes is { Length: > MaxNotesLength })
        {
            return Error.Validation("Payment.NotesTooLong", $"Payment notes must not exceed {MaxNotesLength} characters.");
        }

        if (expenseId.HasValue && partyType != PaymentPartyType.Supplier)
        {
            return Error.Validation("Payment.ExpenseNotAllowed", "Only a supplier payment can carry an expense.");
        }

        var receipt = new PaymentReceipt
        {
            ShopId = shopId,
            PartyType = partyType,
            PartyId = partyId,
            Amount = amount,
            Method = method,
            BankAccountId = bankAccountId,
            ExternalReference = reference,
            BusinessDate = businessDate,
            ReceivedAt = receivedAt.ToUniversalTime(),
            Notes = trimmedNotes,
            LedgerEntryId = ledgerEntryId,
            ExpenseId = expenseId,
            CreatedBy = createdBy,
        };
        receipt.AddDomainEvent(new PaymentReceiptRecordedDomainEvent(
            receipt.ShopId,
            receipt.Id,
            receipt.PartyType,
            receipt.PartyId,
            receipt.Amount,
            receipt.Method,
            receipt.BusinessDate,
            receipt.BankAccountId));
        return receipt;
    }

    /// <summary>The allocation target type this receipt's party can settle.</summary>
    public PaymentAllocationTargetType AllocationTargetType =>
        PartyType == PaymentPartyType.Customer
            ? PaymentAllocationTargetType.CustomerInvoice
            : PaymentAllocationTargetType.SupplierReceipt;

    public bool CanSettle(PaymentAllocationTargetType targetType) => PartyType switch
    {
        PaymentPartyType.Customer => targetType == PaymentAllocationTargetType.CustomerInvoice,
        PaymentPartyType.Supplier => targetType is PaymentAllocationTargetType.SupplierReceipt or PaymentAllocationTargetType.SupplierBill,
        _ => false,
    };

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
