namespace Intelibill.Licensing.Application.Audit;

/// <summary>
/// An administrator's page of the provider identity audit. <paramref name="Scope"/> holds every <c>scope</c> value the
/// request named (null when it named none); the filters are still unparsed text.
/// </summary>
public sealed record ReadAdminAuditQuery(Guid Actor, IReadOnlyList<string?>? Scope, string? Action, string? FromUtc,
    string? ToUtc, string? PageSize, string? Cursor)
{
    /// <summary>The actor and the page cursor are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadAdminAuditQuery);
}
