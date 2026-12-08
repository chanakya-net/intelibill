namespace Intelibill.Application.Common.Audit;

/// <summary>
/// Scoped per-request staging buffer for explicit audit events. Cleared on successful save,
/// failed save, rollback, or change-tracker clear so retries never duplicate or leak events.
/// </summary>
public sealed class AuditStagingBuffer : IAuditRecorder
{
    private readonly List<StagedAuditEvent> _stagedEvents = [];

    public IReadOnlyList<StagedAuditEvent> StagedEvents => _stagedEvents;

    public bool HasEvents => _stagedEvents.Count > 0;

    public void Stage(StagedAuditEvent auditEvent)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        _stagedEvents.Add(auditEvent);
    }

    public void Clear() => _stagedEvents.Clear();
}
