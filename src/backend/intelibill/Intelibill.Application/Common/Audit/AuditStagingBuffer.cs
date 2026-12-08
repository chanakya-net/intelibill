using Intelibill.Domain.Common;

namespace Intelibill.Application.Common.Audit;

/// <summary>
/// Scoped per-request staging buffer for explicit audit events and domain events collected
/// prior to <c>SaveChanges</c>. Cleared on successful save, failed save, rollback, or
/// change-tracker clear so retries never duplicate or leak events.
/// </summary>
public sealed class AuditStagingBuffer : IAuditRecorder, IIdentityAuditRecorder
{
    private readonly List<StagedAuditEvent> _stagedEvents = [];
    private readonly List<StagedIdentityAuditEvent> _stagedIdentityEvents = [];
    private readonly List<IDomainEvent> _domainEvents = [];

    public IReadOnlyList<StagedAuditEvent> StagedEvents => _stagedEvents;

    public IReadOnlyList<StagedIdentityAuditEvent> StagedIdentityEvents => _stagedIdentityEvents;

    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents;

    public bool HasEvents => _stagedEvents.Count > 0 || _stagedIdentityEvents.Count > 0 || _domainEvents.Count > 0;

    public void Stage(StagedAuditEvent auditEvent)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        _stagedEvents.Add(auditEvent);
    }

    public void Stage(StagedIdentityAuditEvent auditEvent)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        _stagedIdentityEvents.Add(auditEvent);
    }

    public void SetDomainEvents(IReadOnlyList<IDomainEvent> domainEvents)
    {
        ArgumentNullException.ThrowIfNull(domainEvents);
        _domainEvents.Clear();
        _domainEvents.AddRange(domainEvents);
    }

    public void Clear()
    {
        _stagedEvents.Clear();
        _stagedIdentityEvents.Clear();
        _domainEvents.Clear();
    }
}
