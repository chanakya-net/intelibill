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

public interface IIdentityAuditRecorder
{
    void Stage(StagedIdentityAuditEvent auditEvent);
}

public interface IAuditOutboxWriter
{
    Task WriteAsync(SerializedAuditEvent auditEvent, CancellationToken cancellationToken = default);
}

public interface IIdentityAuditOutboxWriter
{
    Task WriteAsync(SerializedIdentityAuditEvent auditEvent, CancellationToken cancellationToken = default);
}

public interface IAuditArchive
{
    Task AppendAsync(
        Guid shopId,
        DateOnly utcDay,
        IReadOnlyList<AuditOutboxItem> events,
        CancellationToken cancellationToken = default);
}

public interface IIdentityAuditArchive
{
    Task AppendAccountAsync(
        Guid userId,
        DateOnly utcDay,
        IReadOnlyList<IdentityAuditOutboxItem> events,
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

public interface IAuditFieldClassifier
{
    bool IsCredentialName(string? name);

    bool IsPersonalFieldName(string? name);
}

/// <summary>
/// Establishes an explicit actor for the current DI scope (e.g. background worker, offline
/// device submission, licensing service callback, or cross-shop/anonymous user action).
/// </summary>
public interface IAuditActorScope
{
    IDisposable UseActor(AuditActor actor);

    IDisposable UseWorker(string workerName);

    IDisposable UseDevice(Guid? userId, string? role, string deviceId);

    IDisposable UseService(string serviceName);
}
