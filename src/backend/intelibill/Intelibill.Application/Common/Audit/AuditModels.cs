namespace Intelibill.Application.Common.Audit;

public enum AuditActorKind
{
    User,
    Device,
    Service,
    System,
}

public enum AuditCategory
{
    Change,
    Fact,
    Read,
    Access,
    Settings,
}

public sealed record AuditActor(
    AuditActorKind Kind,
    Guid? UserId,
    string? Role,
    string? DeviceId);

public sealed record AuditEntityRef(
    string Type,
    string Id);

public sealed record AuditFieldChange(
    string Field,
    string? From,
    string? To,
    bool ChangedOnly = false);

public sealed record StagedAuditEvent(
    Guid ShopId,
    string Action,
    AuditCategory Category,
    AuditEntityRef Entity,
    IReadOnlyList<AuditFieldChange>? Changes = null,
    IReadOnlyDictionary<string, string?>? Summary = null,
    IReadOnlyDictionary<string, string?>? Context = null,
    AuditActor? ActorOverride = null);

public sealed record SerializedAuditEvent(
    Guid EventId,
    Guid ShopId,
    DateTimeOffset OccurredAt,
    string PayloadJson,
    int DroppedFieldCount);

public sealed record AuditOutboxItem(
    long Id,
    Guid EventId,
    Guid ShopId,
    DateTimeOffset OccurredAt,
    string Payload);

public sealed record StagedIdentityAuditEvent(
    Guid UserId,
    string Action,
    AuditCategory Category,
    AuditEntityRef Entity,
    IReadOnlyDictionary<string, string?>? Summary = null,
    IReadOnlyDictionary<string, string?>? Context = null,
    AuditActor? ActorOverride = null);

public sealed record SerializedIdentityAuditEvent(
    Guid EventId,
    Guid UserId,
    DateTimeOffset OccurredAt,
    string PayloadJson,
    int DroppedFieldCount);

public sealed record IdentityAuditOutboxItem(
    long Id,
    Guid EventId,
    Guid UserId,
    DateTimeOffset OccurredAt,
    string Payload);
