using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

public sealed class SupplierReturn : BaseEntity
{
    public Guid ShopId { get; private set; }
    public Guid SupplierId { get; private set; }
    public string ReturnNumber { get; private set; } = string.Empty;
    public string Reason { get; private set; } = string.Empty;
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset ShippedAt { get; private set; }
    public DateOnly BusinessDate { get; private set; }
    public string BusinessTimeZoneId { get; private set; } = string.Empty;
    public string ShopName { get; private set; } = string.Empty;
    public string SupplierName { get; private set; } = string.Empty;
    public SupplierReturnStatus Status { get; private set; }
    public uint Version { get; private set; }
    public ICollection<SupplierReturnLine> Lines { get; private set; } = [];
    public SupplierReturnCredit? Credit { get; private set; }
    public IssuedPurchaseDebitNoteSnapshot? DebitNoteDocument { get; private set; }

    public ErrorOr<Success> AttachDebitNote(IssuedPurchaseDebitNoteSnapshot note)
    {
        if (DebitNoteDocument is not null)
        {
            return Errors.SupplierReturn.DebitNoteAlreadyIssued;
        }

        DebitNoteDocument = note;
        return Result.Success;
    }

    private SupplierReturn() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public static ErrorOr<SupplierReturn> Create(
        Guid shopId,
        Guid supplierId,
        string number,
        string reason,
        Guid actor,
        DateTimeOffset instant,
        DateOnly date,
        string zone,
        string shopName,
        string supplierName)
#pragma warning restore IB1004
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 3 or > 255)
        {
            return Error.Validation("SupplierReturn.ReasonInvalid", "Reason must be 3 to 255 characters.");
        }

        var trimmedReason = reason.Trim();
        var document = new SupplierReturn
        {
            ShopId = shopId,
            SupplierId = supplierId,
            ReturnNumber = number,
            Reason = trimmedReason,
            CreatedBy = actor,
            ShippedAt = instant.ToUniversalTime(),
            BusinessDate = date,
            BusinessTimeZoneId = zone,
            ShopName = shopName,
            SupplierName = supplierName,
            Status = SupplierReturnStatus.PendingSupplierCredit,
        };
        document.AddDomainEvent(new SupplierReturnRecordedDomainEvent(
            document.ShopId,
            document.Id,
            document.SupplierId,
            document.ReturnNumber,
            document.BusinessDate,
            document.Reason));
        return document;
    }
#pragma warning disable CA1062 // An explicit null guard on line would change exception behavior.
    public ErrorOr<Success> AddLine(SupplierReturnLine line)
    {
        if (line.ShopId != ShopId || line.SupplierReturnId != Id || Lines.Any(l => l.ReceiptValueId == line.ReceiptValueId))
        {
            return Error.Validation("SupplierReturn.DuplicateLine", "Each receipt lot must appear exactly once in its own shop.");
        }

        Lines.Add(line);
        return Result.Success;
    }
#pragma warning restore CA1062
    public ErrorOr<Success> AcceptCredit(SupplierReturnCredit? credit = null)
    {
        if (Status == SupplierReturnStatus.CreditAccepted)
        {
            return Errors.SupplierReturn.CreditAlreadyAccepted;
        }

        if (credit is not null && (credit.SupplierReturnId != Id || credit.ShopId != ShopId))
        {
            return Error.Validation("SupplierReturn.CreditInvalid", "Credit must belong to this shipment.");
        }

        Credit = credit;
        Status = SupplierReturnStatus.CreditAccepted;
        var acceptedAmount = credit?.Lines.Sum(line => line.AcceptedAmount) ?? 0m;
        var creditLineCount = credit?.Lines.Count ?? 0;
        AddDomainEvent(new SupplierReturnCreditAcceptedDomainEvent(
            ShopId,
            Id,
            SupplierId,
            ReturnNumber,
            credit?.Id,
            acceptedAmount,
            creditLineCount));
        return Result.Success;
    }
}
