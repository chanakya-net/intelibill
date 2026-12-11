using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Audit;

public interface IAdminAuditStore
{
    Task<IReadOnlyList<AdminAuditItem>> ReadAsync(AdminAuditFilters filters, Guid actor, CancellationToken token);
    Task DeniedAsync(Guid actor, BootstrapAuditAction action, AuditReason reason, CancellationToken token);
}

public sealed record AdminAuditPage(IReadOnlyList<AdminAuditItem> Items, string? NextCursor);

public sealed record AdminAuditItem(Guid Id, string Scope, string Action, string Outcome,
    DateTimeOffset OccurredAt, string? ActorKind, Guid? ActorId, string? ReasonCode, Guid? CorrelationId,
    AdminAuditReference? Before, AdminAuditReference? After);

public sealed record AdminAuditReference(string TargetKind, Guid? TargetId, string State,
    uint? Version, DateTimeOffset? MilestoneAt, string[]? Capabilities);
