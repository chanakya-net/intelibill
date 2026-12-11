using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class ClosureStore
{
    public async Task<ProviderClosureV1[]> ReadProviderClosuresAsync(Guid account, CancellationToken ct)
    {
        // Raw SQL reason: Dynamic SQL: fixed internal statement text preserves the existing PostgreSQL protocol; no request SQL
        // is accepted.
        var rows = await db.Database.SqlQueryRaw<ProviderClosureRow>(ProviderClosureHistorySql, account).ToArrayAsync(ct);
        return rows.GroupBy(row => (row.ClosureId, row.Scope, row.SavedAt, row.FinancialTreatment)).Select(group =>
            new ProviderClosureV1(group.Key.ClosureId, group.Key.Scope, group.Key.SavedAt, group.Key.FinancialTreatment,
                [.. group.Select(ToShop)])).ToArray();
    }

    private static ProviderClosureShopV1 ToShop(ProviderClosureRow row) =>
        new(row.ShopId, row.ShopName, row.ClosurePropagation, row.ClosureRevision, row.AppliedClosureRevision,
            row.ClosureAcknowledgedAt, row.ReopeningId is { } id
                ? new(id, row.ReopenedAt!.Value, row.ReopeningPropagation!) : null);

    // Keep the retained snapshot range bounded by the decision that changed its meaning.
    // An Applied receipt may advance only the account head. Require the receipt's exact shop revision.
    private const string ProviderClosureHistorySql = """
        SELECT c.id AS closure_id, CASE WHEN c.shop_id IS NULL THEN 'Account' ELSE 'Shop' END AS scope,
            c.recorded_at AS saved_at, c.financial_treatment, t.shop_id, t.shop_name,
        """ + ClosureReceiptSql.States + " " + ClosureReceiptSql.Sources + """

        WHERE c.account_id = {0}
        ORDER BY c.recorded_at DESC, c.id, t.shop_id
        """;

    private sealed record ProviderClosureRow(Guid ClosureId, string Scope, DateTimeOffset SavedAt, string FinancialTreatment,
        Guid ShopId, string ShopName, string ClosurePropagation, long? ClosureRevision, long? AppliedClosureRevision,
        DateTimeOffset? ClosureAcknowledgedAt, Guid? ReopeningId, DateTimeOffset? ReopenedAt, string? ReopeningPropagation,
        DateTimeOffset? ReopeningAcknowledgedAt);
}
