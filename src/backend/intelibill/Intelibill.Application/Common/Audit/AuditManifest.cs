namespace Intelibill.Application.Common.Audit;

public enum AuditEntityCaptureMode
{
    GenericChangeCapture,
    ExplicitOrDomainEvent,
    NotAudited,
}

public sealed record AuditFieldSpec(
    string PropertyName,
    string? AuditFieldName = null,
    bool IsPersonal = false)
{
    public string EffectiveFieldName => AuditFieldName ?? PropertyName;
}

public sealed record AuditEntityPolicy(
    Type EntityType,
    AuditEntityCaptureMode CaptureMode,
    string EntityTypeName,
    AuditCategory Category,
    string? CreatedAction,
    string? UpdatedAction,
    string? DeactivatedAction,
    string? DeactivationProperty,
    bool DeleteAsDeactivated,
    string ShopIdProperty,
    string IdProperty,
    string? SecondaryIdProperty,
    IReadOnlyList<AuditFieldSpec> Fields,
    string? Reason);

/// <summary>
/// Modular contributor to <see cref="AuditManifest"/>. Registering area providers lets parallel
/// feature slices extend or customize audit classifications in separate files without conflicts.
/// </summary>
public interface IAuditManifestProvider
{
    void Configure(AuditManifestBuilder builder);
}

public sealed class AuditManifestBuilder
{
    private readonly Dictionary<Type, AuditEntityPolicy> _policies = [];

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public AuditManifestBuilder GenericCapture<TEntity>(
        string entityTypeName,
        AuditCategory category,
        string? createdAction,
        string? updatedAction,
        IReadOnlyList<AuditFieldSpec> fields,
        string? deactivatedAction = null,
        string? deactivationProperty = null,
        bool deleteAsDeactivated = false,
        string shopIdProperty = "ShopId",
        string idProperty = "Id",
        string? secondaryIdProperty = null)
#pragma warning restore IB1004
        where TEntity : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityTypeName);
        ArgumentNullException.ThrowIfNull(fields);

        AddPolicy(new AuditEntityPolicy(
            typeof(TEntity),
            AuditEntityCaptureMode.GenericChangeCapture,
            entityTypeName,
            category,
            createdAction,
            updatedAction,
            deactivatedAction,
            deactivationProperty,
            deleteAsDeactivated,
            shopIdProperty,
            idProperty,
            secondaryIdProperty,
            fields,
            Reason: null));

        return this;
    }

    public AuditManifestBuilder ExplicitOrDomainEvent<TEntity>(
        string entityTypeName,
        string reason)
        where TEntity : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityTypeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        AddPolicy(new AuditEntityPolicy(
            typeof(TEntity),
            AuditEntityCaptureMode.ExplicitOrDomainEvent,
            entityTypeName,
            AuditCategory.Fact,
            CreatedAction: null,
            UpdatedAction: null,
            DeactivatedAction: null,
            DeactivationProperty: null,
            DeleteAsDeactivated: false,
            ShopIdProperty: "ShopId",
            IdProperty: "Id",
            SecondaryIdProperty: null,
            Fields: [],
            Reason: reason));

        return this;
    }

    public AuditManifestBuilder NotAudited<TEntity>(string reason)
        where TEntity : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        AddPolicy(new AuditEntityPolicy(
            typeof(TEntity),
            AuditEntityCaptureMode.NotAudited,
            typeof(TEntity).Name,
            AuditCategory.Fact,
            CreatedAction: null,
            UpdatedAction: null,
            DeactivatedAction: null,
            DeactivationProperty: null,
            DeleteAsDeactivated: false,
            ShopIdProperty: "ShopId",
            IdProperty: "Id",
            SecondaryIdProperty: null,
            Fields: [],
            Reason: reason));

        return this;
    }

    public AuditManifest Build() => new(_policies);

    private void AddPolicy(AuditEntityPolicy policy)
    {
        if (!_policies.TryAdd(policy.EntityType, policy))
        {
            throw new InvalidOperationException(
                $"Audit manifest already contains a policy for entity type '{policy.EntityType.FullName}'.");
        }
    }
}

/// <summary>
/// Authoritative audit classification for every EF-mapped entity type in the merchant database.
/// </summary>
public sealed class AuditManifest
{
    private readonly Dictionary<Type, AuditEntityPolicy> _policies;

    internal AuditManifest(Dictionary<Type, AuditEntityPolicy> policies)
    {
        _policies = [with(policies)];
    }

    public AuditManifest(IEnumerable<IAuditManifestProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        var builder = new AuditManifestBuilder();
        foreach (var provider in providers)
        {
            provider.Configure(builder);
        }

        _policies = builder.Build()._policies;
    }

    public IReadOnlyCollection<AuditEntityPolicy> Policies => _policies.Values;

    public bool TryGetPolicy(Type entityType, out AuditEntityPolicy policy) =>
        _policies.TryGetValue(entityType, out policy!);

    public static AuditManifest CreateFromProviders(params IAuditManifestProvider[] providers) =>
        new(providers);
}
