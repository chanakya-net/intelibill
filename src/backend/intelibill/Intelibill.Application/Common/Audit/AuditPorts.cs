namespace Intelibill.Application.Common.Audit;

public interface IAuditContext
{
    AuditActorKind ActorKind { get; }

    Guid? UserId { get; }

    Guid? ActiveShopId { get; }

    string? Role { get; }

    string? DeviceId { get; }

    string? TraceId { get; }

    AuditActor ResolveActor(AuditActor? actorOverride = null);
}

public interface IAuditRecorder
{
    void Stage(StagedAuditEvent auditEvent);
}

public interface IAuditOutboxWriter
{
    Task WriteAsync(SerializedAuditEvent auditEvent, CancellationToken cancellationToken = default);
}

public interface IAuditArchive
{
    Task AppendAsync(
        Guid shopId,
        DateOnly utcDay,
        IReadOnlyList<AuditOutboxItem> events,
        CancellationToken cancellationToken = default);
}

public interface IAuditSearchIndex
{
    Task IndexBatchAsync(
        Guid shopId,
        DateOnly utcDay,
        IReadOnlyList<AuditOutboxItem> events,
        CancellationToken cancellationToken = default);

    Task EnsureRecentTablesAsync(
        DateOnly utcToday,
        CancellationToken cancellationToken = default);
}

public interface IAuditFieldDropReporter
{
    void RecordFieldsDropped(int count);
}
