using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Entities;

/// <summary>One prepare, file or posting-reopen acknowledgement recorded on a <see cref="GstReturnPeriod"/>. Immutable.</summary>
public sealed class GstReturnPeriodEvent : BaseEntity
{
    public Guid ShopId { get; private set; }
    public Guid GstReturnPeriodId { get; private set; }
    public GstReturnEventAction Action { get; private set; }
    public string? Hash { get; private set; }
    public string? Arn { get; private set; }
    public string? Reason { get; private set; }
    public Guid ActorUserId { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }

    private GstReturnPeriodEvent() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    internal static GstReturnPeriodEvent Record(
        GstReturnPeriod period,
        GstReturnEventAction action,
        string? hash,
        string? arn,
        string? reason,
        Guid actorUserId,
        DateTimeOffset occurredAt) =>
#pragma warning restore IB1004
        new()
        {
            ShopId = period.ShopId,
            GstReturnPeriodId = period.Id,
            Action = action,
            Hash = hash,
            Arn = arn,
            Reason = reason,
            ActorUserId = actorUserId,
            OccurredAt = occurredAt,
        };
}
