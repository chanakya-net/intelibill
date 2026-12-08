namespace Intelibill.Api.Filters.Audit;

public enum AuditReadScope
{
    Shop,
    Account,
}

/// <summary>
/// Marks an HTTP action whose successful response (<c>FileResult</c> download or report GET)
/// must be audited before the response is served. Recording fails closed with HTTP 503 if the
/// outbox insert fails.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class AuditedReadAttribute : Attribute
{
    public AuditedReadAttribute(string action, string entityType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityType);

        Action = action;
        EntityType = entityType;
    }

    public string Action { get; }

    public string EntityType { get; }

    public AuditReadScope Scope { get; init; } = AuditReadScope.Shop;

    public string? EntityIdRouteKey { get; init; }

    public string? ExportKind { get; init; }

    public string? ReportKind { get; init; }
}

/// <summary>
/// Explicitly excludes an HTTP action returning a <c>FileResult</c> from read auditing.
/// Requires a documented reason.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class NotAuditedReadAttribute : Attribute
{
    public NotAuditedReadAttribute(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason.Trim();
    }

    public string Reason { get; }
}
