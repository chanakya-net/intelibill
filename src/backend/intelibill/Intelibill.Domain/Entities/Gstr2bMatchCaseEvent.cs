using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

public sealed class Gstr2bMatchCaseEvent : BaseEntity
{
    private Gstr2bMatchCaseEvent() { }

    public Guid ShopId { get; private set; }
    public string RecipientGstin { get; private set; } = string.Empty;
    public int ReturnPeriodValue { get; private set; }
    public GstReturnMonth ReturnPeriod => new(ReturnPeriodValue);
    public Guid CaseId { get; private set; }
    public Gstr2bCaseAction Action { get; private set; }
    public Gstr2bCaseStatus FromStatus { get; private set; }
    public Gstr2bCaseStatus ToStatus { get; private set; }
    public Guid ActorUserId { get; private set; }
    public string? Reason { get; private set; }
    public Guid? LinkedSupplierBillId { get; private set; }
    public Guid? LinkedGstr2bLineId { get; private set; }
    public string? OperationKey { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }

#pragma warning disable CA1062 // An explicit null guard on matchCase would change exception behavior.
    public static Gstr2bMatchCaseEvent Record(
        Gstr2bMatchCase matchCase,
        (Gstr2bCaseAction Action, Gstr2bCaseStatus FromStatus) transition,
        (Guid Actor, string? Reason) decision,
        Guid? linkedBillId,
        string? operationKey,
        DateTimeOffset at)
    {
        var (action, fromStatus) = transition;
        var (actor, reason) = decision;
        return new()
        {
            ShopId = matchCase.ShopId,
            RecipientGstin = matchCase.RecipientGstin,
            ReturnPeriodValue = matchCase.ReturnPeriod.Value,
            CaseId = matchCase.Id,
            Action = action,
            FromStatus = fromStatus,
            ToStatus = matchCase.Status,
            ActorUserId = actor,
            Reason = reason,
            LinkedSupplierBillId = linkedBillId,
            LinkedGstr2bLineId = matchCase.LinkedGstr2bLineId,
            OperationKey = operationKey,
            OccurredAt = at,
            CreatedAt = at,
        };
    }
#pragma warning restore CA1062
}
