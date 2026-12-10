using ErrorOr;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Audit;

public sealed class ReadAdminAuditQueryHandler(IAdminAuditStore store)
{
    public const string IdentityScope = "provider-identity";
    public const int MaxPageSize = 100;

    /// <summary>
    /// A named <paramref name="scope"/> other than exactly the provider identity audit is refused and the refusal is
    /// audited, before any filter is read.
    /// </summary>
    public async Task<ErrorOr<AdminAuditPage>> ReadAsync(Guid actor, IReadOnlyList<string?>? scope, string? action,
        string? fromUtc, string? toUtc, string? pageSize, string? cursor, CancellationToken token)
    {
        if (scope is not null && (scope.Count != 1 || scope[0] != IdentityScope))
        {
            await store.DeniedAsync(actor, BootstrapAuditAction.AuditReadDenied, AuditReason.ScopeUnavailable, token);
            return AdminAuditErrors.ScopeUnavailable;
        }

        var filters = AdminAuditFilters.Parse(action, fromUtc, toUtc, pageSize, cursor);
        return filters is null
            ? AdminAuditErrors.InvalidFilter
            : await ReadPageAsync(actor, filters, token);
    }

    private async Task<ErrorOr<AdminAuditPage>> ReadPageAsync(
        Guid actor, AdminAuditFilters filters, CancellationToken token)
    {
        var rows = await store.ReadAsync(filters, actor, token);
        var items = rows.Take(filters.PageSize).ToArray();
        var cursor = rows.Count > filters.PageSize
            ? filters.EncodeCursor(items[^1].OccurredAt, items[^1].Id) : null;
        return new AdminAuditPage(items, cursor);
    }
}
