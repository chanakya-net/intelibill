using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Entities;

public sealed class CreditNote : BaseEntity
{
    public Guid ShopId { get; private set; }
    public Guid SaleReturnId { get; private set; }
    public string Code { get; private set; } = null!;
    public decimal OriginalAmount { get; private set; }
    public decimal AvailableBalance { get; private set; }
    public string Reason { get; private set; } = null!;
    public DateTimeOffset? ExpiresAt { get; private set; }
    public bool IsVoided { get; private set; }
    public DateTimeOffset? VoidedAt { get; private set; }
    public string? VoidReason { get; private set; }
    public Guid? LinkedCustomerId { get; private set; }

    private readonly List<CreditNoteRedemption> _redemptions = [];
    public IReadOnlyList<CreditNoteRedemption> Redemptions => _redemptions.AsReadOnly();

    private CreditNote() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public static ErrorOr<CreditNote> Issue(
        Guid shopId,
        Guid saleReturnId,
        decimal amount,
        string reason,
        string? code,
        DateTimeOffset? expiresAt,
        Guid? linkedCustomerId = null)
#pragma warning restore IB1004
    {
        if (amount <= 0)
        {
            return Error.Validation("CreditNote.AmountMustBePositive", "Credit note amount must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return Error.Validation("CreditNote.CodeRequired", "Credit note code is required.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Error.Validation("CreditNote.ReasonRequired", "Reason is required.");
        }

        var note = new CreditNote
        {
            ShopId = shopId,
            SaleReturnId = saleReturnId,
            Code = code.Trim(),
            OriginalAmount = amount,
            AvailableBalance = amount,
            Reason = reason.Trim(),
            ExpiresAt = expiresAt,
            LinkedCustomerId = linkedCustomerId,
            IsVoided = false,
        };
        note.AddDomainEvent(new CreditNoteIssuedDomainEvent(
            note.ShopId,
            note.Id,
            note.SaleReturnId,
            note.Code,
            note.OriginalAmount,
            note.Reason,
            note.ExpiresAt));
        return note;
    }

    public ErrorOr<CreditNoteRedemption> Redeem(Guid shopId, Guid saleId, decimal amount)
    {
        if (shopId != ShopId)
        {
            return Error.Conflict("CreditNote.WrongShop", "Redemption must be made by the shop that owns this credit note.");
        }

        if (IsVoided)
        {
            return Error.Conflict("CreditNote.VoidedCannotRedeem", "Cannot redeem a voided credit note.");
        }

        if (IsExpired())
        {
            return Error.Conflict("CreditNote.ExpiredCannotRedeem", "Cannot redeem an expired credit note.");
        }

        if (amount <= 0)
        {
            return Error.Validation("CreditNote.RedemptionAmountMustBePositive", "Redemption amount must be greater than zero.");
        }

        if (amount > AvailableBalance)
        {
            return Error.Conflict(
                "CreditNote.InsufficientBalance",
                $"Redemption amount {amount} exceeds available balance {AvailableBalance}.");
        }

        var result = CreditNoteRedemption.Create(Id, shopId, saleId, amount);
        if (result.IsError)
        {
            return result.Errors;
        }

        var redemption = result.Value;
        _redemptions.Add(redemption);
        AvailableBalance -= amount;
        AddDomainEvent(new CreditNoteRedeemedDomainEvent(
            ShopId,
            Id,
            redemption.Id,
            saleId,
            Code,
            amount,
            AvailableBalance));

        return redemption;
    }

    public ErrorOr<Success> Void(string reason, DateTimeOffset now)
    {
        if (IsVoided)
        {
            return Error.Conflict("CreditNote.AlreadyVoided", "Credit note is already voided.");
        }

        if (HasBeenRedeemed)
        {
            return Error.Conflict("CreditNote.CannotVoidAfterRedemption", "Cannot void a credit note after it has been redeemed.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Error.Validation("CreditNote.VoidReasonRequired", "Void reason is required.");
        }

        IsVoided = true;
        VoidedAt = now.ToUniversalTime();
        VoidReason = reason.Trim();
        AddDomainEvent(new CreditNoteVoidedDomainEvent(
            ShopId,
            Id,
            SaleReturnId,
            Code,
            OriginalAmount,
            AvailableBalance,
            VoidReason));
        return Result.Success;
    }

    /// <summary>
    /// Any redemption lowers the balance, so the balance answers even when the loaded redemption
    /// list is older than the row: a locking read that waited sees the row as the lock holder left
    /// it, but rows it joined are read as of the moment the statement began. This holds only while
    /// nothing gives balance back to a note; a flow that restores balance (say, cancelling the sale
    /// that redeemed it) must keep a redemption record this check can still see.
    /// </summary>
    public bool HasBeenRedeemed => _redemptions.Count > 0 || AvailableBalance < OriginalAmount;

    public CreditNoteStatus Status
    {
        get
        {
            if (IsVoided)
            {
                return CreditNoteStatus.Voided;
            }

            if (AvailableBalance == 0)
            {
                return CreditNoteStatus.FullyRedeemed;
            }

            if (IsExpired())
            {
                return CreditNoteStatus.Expired;
            }

            return CreditNoteStatus.Active;
        }
    }

    private bool IsExpired() => ExpiresAt.HasValue && ExpiresAt.Value < DateTimeOffset.UtcNow;
}
