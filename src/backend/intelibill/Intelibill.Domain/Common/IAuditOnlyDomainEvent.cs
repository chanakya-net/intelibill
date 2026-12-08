namespace Intelibill.Domain.Common;

/// <summary>
/// Marker interface for domain events that are captured into the transactional audit outbox
/// during <c>SaveChanges</c> and must not be published to the post-commit message bus.
/// </summary>
public interface IAuditOnlyDomainEvent : IDomainEvent;
