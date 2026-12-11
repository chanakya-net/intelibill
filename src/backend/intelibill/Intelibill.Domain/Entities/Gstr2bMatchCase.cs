using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

public sealed class Gstr2bMatchCase : BaseEntity
{
    public const int MaxReasonLength = 500;
    public const int EvidenceHashLength = 64;

    private Gstr2bMatchCase() { }

    public Guid ShopId { get; private set; }
    public string RecipientGstin { get; private set; } = string.Empty;
    public int ReturnPeriodValue { get; private set; }
    public GstReturnMonth ReturnPeriod => new(ReturnPeriodValue);
    public string MatchKey { get; private set; } = string.Empty;
    public Gstr2bMatchOutcome OpenedOutcome { get; private set; }
    public Gstr2bMatchOutcome CurrentOutcome { get; private set; }
    public Guid? Gstr2bLineId { get; private set; }
    public Guid? SupplierBillId { get; private set; }
    public string? SupplierGstin { get; private set; }
    public bool IsCurrent { get; private set; }
    public string? EvidenceHash { get; private set; }
    public Gstr2bCaseStatus Status { get; private set; }
    public Gstr2bCaseAction? Resolution { get; private set; }
    public string? ResolutionReason { get; private set; }
    public Guid? LinkedSupplierBillId { get; private set; }
    public Guid? LinkedGstr2bLineId { get; private set; }
    public string? LinkedEvidenceHash { get; private set; }
    public Gstr2bIneligibilityReason? IneligibilityReason { get; private set; }
    public GstReturnMonth? DeferredToPeriod { get; private set; }
    public bool SupplierFlagged { get; private set; }
    public Guid OpenedBy { get; private set; }
    public Guid? ResolvedBy { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }
    public uint Version { get; private set; }

    public Gstr2bPeriodKey Key => new(ShopId, RecipientGstin, ReturnPeriod);

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on key would change exception behavior.
    public static Gstr2bMatchCase Open(
        Gstr2bPeriodKey key,
        string matchKey,
        Gstr2bMatchOutcome outcome,
        Guid? lineId,
        Guid? billId,
        string? supplierGstin,
        Guid actor,
        DateTimeOffset at) =>
        new()
        {
            ShopId = key.ShopId,
            RecipientGstin = key.RecipientGstin,
            ReturnPeriodValue = key.ReturnPeriod.Value,
            MatchKey = matchKey,
            OpenedOutcome = outcome,
            CurrentOutcome = outcome,
            Gstr2bLineId = lineId,
            SupplierBillId = billId,
            SupplierGstin = supplierGstin,
            Status = Gstr2bCaseStatus.Open,
            IsCurrent = true,
            OpenedBy = actor,
            CreatedAt = at,
        };
#pragma warning restore CA1062
#pragma warning restore IB1004

    public ErrorOr<Success> LinkToBill(Guid lineId, Guid billId, string evidenceHash, string reason, Guid actor, DateTimeOffset at) =>
        ConfirmPair(Gstr2bCaseAction.LinkToBill, (lineId, billId), evidenceHash, reason, actor, at);

    public ErrorOr<Success> RecordBookedBill(
        Guid lineId,
        Guid billId,
        string evidenceHash,
        string reason,
        Guid actor,
        DateTimeOffset at) =>
        ConfirmPair(Gstr2bCaseAction.BookNewBill, (lineId, billId), evidenceHash, reason, actor, at);

    private ErrorOr<Success> ConfirmPair(
        Gstr2bCaseAction action,
        (Guid LineId, Guid BillId) pair,
        string evidenceHash,
        string reason,
        Guid actor,
        DateTimeOffset at)
    {
        var (lineId, billId) = pair;
        var validation = ValidateOpenAction(reason);
        if (validation.IsError)
        {
            return validation.Errors;
        }

        if (lineId == Guid.Empty || billId == Guid.Empty || evidenceHash is not { Length: EvidenceHashLength })
        {
            return Errors.Gstr2bCase.ActionNotAllowed;
        }

        LinkedGstr2bLineId = lineId;
        LinkedSupplierBillId = billId;
        LinkedEvidenceHash = evidenceHash;
        Resolve(action, validation.Value, actor, at);
        return Result.Success;
    }

    public ErrorOr<Success> MarkIneligible(Gstr2bIneligibilityReason reason, string text, Guid actor, DateTimeOffset at)
    {
        var validation = ValidateOpenAction(text);
        if (validation.IsError)
        {
            return validation.Errors;
        }

        if (!Enum.IsDefined(reason))
        {
            return Errors.Gstr2bCase.IneligibilityReasonRequired;
        }

        IneligibilityReason = reason;
        Resolve(Gstr2bCaseAction.MarkIneligible, validation.Value, actor, at);
        return Result.Success;
    }

    public ErrorOr<Success> Defer(GstReturnMonth next, string reason, Guid actor, DateTimeOffset at)
    {
        var validation = ValidateOpenAction(reason);
        if (validation.IsError)
        {
            return validation.Errors;
        }

        if (!next.IsValidGstPeriod || next <= ReturnPeriod)
        {
            return Errors.Gstr2bCase.ActionNotAllowed;
        }

        DeferredToPeriod = next;
        Resolve(Gstr2bCaseAction.Defer, validation.Value, actor, at);
        return Result.Success;
    }

    public ErrorOr<Success> FlagSupplier(string reason, Guid actor, DateTimeOffset at)
    {
        var validation = ValidateOpenAction(reason);
        if (validation.IsError)
        {
            return validation.Errors;
        }

        if (SupplierFlagged || actor == Guid.Empty)
        {
            return Errors.Gstr2bCase.ActionNotAllowed;
        }

        SupplierFlagged = true;
        UpdatedAt = at;
        AddDomainEvent(new Gstr2bMatchCaseSupplierFlaggedDomainEvent(
            ShopId,
            Id,
            RecipientGstin,
            ReturnPeriodValue,
            CurrentOutcome,
            SupplierGstin,
            validation.Value));
        return Result.Success;
    }

    public ErrorOr<Success> AutoResolve(Gstr2bMatchOutcome now, Guid actor, DateTimeOffset at)
    {
        if (Status is not Gstr2bCaseStatus.Open)
        {
            return Errors.Gstr2bCase.CaseAlreadyResolved;
        }

        if (now is not Gstr2bMatchOutcome.Matched)
        {
            return Errors.Gstr2bCase.ActionNotAllowed;
        }

        CurrentOutcome = now;
        Resolve(Gstr2bCaseAction.AutoResolved, null, actor, at);
        return Result.Success;
    }

    public ErrorOr<Success> Reopen(Gstr2bMatchOutcome now, DateTimeOffset at)
    {
        if (Status is not Gstr2bCaseStatus.Resolved)
        {
            return Errors.Gstr2bCase.ActionNotAllowed;
        }

        var priorResolution = Resolution;
        Status = Gstr2bCaseStatus.Open;
        CurrentOutcome = now;
        Resolution = null;
        ResolutionReason = null;
        LinkedGstr2bLineId = null;
        LinkedSupplierBillId = null;
        LinkedEvidenceHash = null;
        DeferredToPeriod = null;
        IneligibilityReason = null;
        ResolvedAt = null;
        ResolvedBy = null;
        UpdatedAt = at;
        AddDomainEvent(new Gstr2bMatchCaseReopenedDomainEvent(
            ShopId,
            Id,
            RecipientGstin,
            ReturnPeriodValue,
            priorResolution,
            now));
        return Result.Success;
    }

    public void Refresh(Guid? lineId, Guid? billId, Gstr2bMatchOutcome outcome)
    {
        Gstr2bLineId = lineId;
        SupplierBillId = billId;
        CurrentOutcome = outcome;
    }

    public void SetCurrent(bool value) => IsCurrent = value;

    public void SetEvidenceHash(string hash) => EvidenceHash = hash;

    public void RefreshLinkedLine(Guid lineId, string evidenceHash)
    {
        LinkedGstr2bLineId = lineId;
        LinkedEvidenceHash = evidenceHash;
    }

    private ErrorOr<string> ValidateOpenAction(string reason)
    {
        if (Status is not Gstr2bCaseStatus.Open)
        {
            return Errors.Gstr2bCase.CaseAlreadyResolved;
        }

        if (!IsCurrent)
        {
            return Errors.Gstr2bCase.ActionNotAllowed;
        }

        var text = reason?.Trim();
        if (text is not { Length: > 0 and <= MaxReasonLength })
        {
            return Errors.Gstr2bCase.ReasonRequired;
        }

        return text;
    }

    private void Resolve(Gstr2bCaseAction action, string? reason, Guid actor, DateTimeOffset at)
    {
        Status = Gstr2bCaseStatus.Resolved;
        Resolution = action;
        ResolutionReason = reason;
        ResolvedBy = actor;
        ResolvedAt = at;
        UpdatedAt = at;
        AddDomainEvent(new Gstr2bMatchCaseResolvedDomainEvent(
            ShopId,
            Id,
            RecipientGstin,
            ReturnPeriodValue,
            action,
            CurrentOutcome,
            LinkedSupplierBillId,
            IneligibilityReason,
            DeferredToPeriod?.Value,
            reason));
    }
}
