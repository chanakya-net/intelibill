using Intelibill.Domain.Common;

namespace Intelibill.Application.Common.Audit;

public sealed record AuditMappedEvent(
    StagedAuditEvent Event,
    AuditEntityRef? SuppressGenericCaptureFor = null);

/// <summary>
/// Modular contributor to <see cref="AuditActionMap"/>. Feature slices (sales, purchasing,
/// members, etc.) register their own providers in separate files without editing a central map.
/// </summary>
public interface IAuditDomainEventMapProvider
{
    void Configure(AuditActionMapBuilder builder);
}

public sealed class AuditActionMapBuilder
{
    private readonly Dictionary<Type, Func<IDomainEvent, IReadOnlyList<AuditMappedEvent>>> _mappers = [];
    private readonly Dictionary<Type, Func<IDomainEvent, IReadOnlyList<StagedIdentityAuditEvent>>> _identityMappers = [];
    private readonly Dictionary<Type, string> _ignored = [];

    public AuditActionMapBuilder Map<TEvent>(Func<TEvent, AuditMappedEvent?> mapper)
        where TEvent : IDomainEvent
    {
        ArgumentNullException.ThrowIfNull(mapper);
        Register(typeof(TEvent), domainEvent =>
            mapper((TEvent)domainEvent) is { } mapped ? [mapped] : []);
        return this;
    }

    public AuditActionMapBuilder MapMany<TEvent>(Func<TEvent, IReadOnlyList<AuditMappedEvent>> mapper)
        where TEvent : IDomainEvent
    {
        ArgumentNullException.ThrowIfNull(mapper);
        Register(typeof(TEvent), domainEvent => mapper((TEvent)domainEvent));
        return this;
    }

    public AuditActionMapBuilder MapIdentity<TEvent>(Func<TEvent, StagedIdentityAuditEvent?> mapper)
        where TEvent : IDomainEvent
    {
        ArgumentNullException.ThrowIfNull(mapper);
        var eventType = typeof(TEvent);
        EnsureNotRegistered(eventType);
        _identityMappers[eventType] = domainEvent =>
            mapper((TEvent)domainEvent) is { } mapped ? [mapped] : [];
        return this;
    }

    public AuditActionMapBuilder Ignore<TEvent>(string reason)
        where TEvent : IDomainEvent
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var eventType = typeof(TEvent);
        EnsureNotRegistered(eventType);
        _ignored[eventType] = reason;
        return this;
    }

    public AuditActionMap Build() => new(_mappers, _identityMappers, _ignored);

    private void Register(Type eventType, Func<IDomainEvent, IReadOnlyList<AuditMappedEvent>> mapper)
    {
        EnsureNotRegistered(eventType);
        _mappers[eventType] = mapper;
    }

    private void EnsureNotRegistered(Type eventType)
    {
        if (_mappers.ContainsKey(eventType)
            || _identityMappers.ContainsKey(eventType)
            || _ignored.ContainsKey(eventType))
        {
            throw new InvalidOperationException(
                $"Audit action map already contains a registration for domain event '{eventType.FullName}'.");
        }
    }
}

/// <summary>
/// Maps collected <see cref="IDomainEvent"/> instances into named audit events using only
/// explicitly allowlisted properties (never serializing whole domain events).
/// </summary>
public sealed class AuditActionMap
{
    private readonly Dictionary<Type, Func<IDomainEvent, IReadOnlyList<AuditMappedEvent>>> _mappers;
    private readonly Dictionary<Type, Func<IDomainEvent, IReadOnlyList<StagedIdentityAuditEvent>>> _identityMappers;
    private readonly Dictionary<Type, string> _ignored;

    internal AuditActionMap(
        Dictionary<Type, Func<IDomainEvent, IReadOnlyList<AuditMappedEvent>>> mappers,
        Dictionary<Type, Func<IDomainEvent, IReadOnlyList<StagedIdentityAuditEvent>>> identityMappers,
        Dictionary<Type, string> ignored)
    {
        _mappers = new Dictionary<Type, Func<IDomainEvent, IReadOnlyList<AuditMappedEvent>>>(mappers);
        _identityMappers = new Dictionary<Type, Func<IDomainEvent, IReadOnlyList<StagedIdentityAuditEvent>>>(identityMappers);
        _ignored = new Dictionary<Type, string>(ignored);
    }

    public AuditActionMap(IEnumerable<IAuditDomainEventMapProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        var builder = new AuditActionMapBuilder();
        foreach (var provider in providers)
        {
            provider.Configure(builder);
        }

        var built = builder.Build();
        _mappers = built._mappers;
        _identityMappers = built._identityMappers;
        _ignored = built._ignored;
    }

    public IReadOnlyList<AuditMappedEvent> Map(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        if (_mappers.TryGetValue(domainEvent.GetType(), out var mapper))
        {
            return mapper(domainEvent);
        }

        return [];
    }

    public IReadOnlyList<StagedIdentityAuditEvent> MapIdentity(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        if (_identityMappers.TryGetValue(domainEvent.GetType(), out var mapper))
        {
            return mapper(domainEvent);
        }

        return [];
    }

    public bool IsMappedOrIgnored(Type eventType) =>
        _mappers.ContainsKey(eventType)
        || _identityMappers.ContainsKey(eventType)
        || _ignored.ContainsKey(eventType);

    public static AuditActionMap CreateFromProviders(params IAuditDomainEventMapProvider[] providers) =>
        new(providers);
}
