using Npgsql;

namespace Intelibill.Integration.Tests;

/// <summary>
/// Reconciles the quarantine ledger of a whole test database. The application owns these rules (they were deferred
/// triggers until <c>MoveExpiryDispositionChecksToApplication</c>); this read proves no path lets them diverge: each
/// batch's quarantined quantity equals its open holds, no root is overdrawn, every held source line names its own
/// exact root and every root is named by its line, children keep their root's facts, and each disposition's
/// movement and loss adjustment match it.
/// </summary>
internal static class QuarantineReconciliation
{
    private const string ViolationsSql = """
        WITH held AS (
            SELECT shop_id, inventory_batch_id, sum(CASE WHEN root_change_id IS NULL THEN quantity ELSE -quantity END) AS quantity
            FROM batch_disposition_changes GROUP BY shop_id, inventory_batch_id),
        lines AS (
            SELECT ri.id, ri.shop_id, 'SaleReturn' AS kind, ri.sale_return_id AS source_id, si.inventory_batch_id, ri.quantity,
                ri.quarantine_change_id, ri.quarantined_quantity, ri.disposition_reason_code
            FROM sale_return_items ri JOIN sale_items si ON si.id = ri.sale_item_id
            UNION ALL
            SELECT cl.id, cl.shop_id, 'SaleCancellation', cl.sale_cancellation_id, cl.inventory_batch_id, cl.quantity,
                cl.quarantine_change_id, cl.quarantined_quantity, cl.disposition_reason_code
            FROM sale_cancellation_lines cl)
        SELECT 'batch quarantine differs from its open holds', b.id FROM inventory_batches b
            LEFT JOIN held h ON h.shop_id = b.shop_id AND h.inventory_batch_id = b.id
            WHERE b.quarantined_quantity <> COALESCE(h.quantity, 0)
        UNION ALL
        SELECT 'root is overdrawn', r.id FROM batch_disposition_changes r
            WHERE r.root_change_id IS NULL AND r.quantity < (SELECT COALESCE(sum(c.quantity), 0) FROM batch_disposition_changes c
                WHERE c.root_change_id = r.id AND c.shop_id = r.shop_id)
        UNION ALL
        SELECT 'source line does not name its own exact root', l.id FROM lines l
            LEFT JOIN batch_disposition_changes r ON r.id = l.quarantine_change_id AND r.shop_id = l.shop_id
            WHERE (l.quarantine_change_id IS NULL AND (l.quarantined_quantity <> 0 OR l.disposition_reason_code IS NOT NULL))
                OR (l.quarantine_change_id IS NOT NULL AND (r.id IS NULL OR r.root_change_id IS NOT NULL OR r.action <> 'Quarantine'
                    OR r.source_kind <> l.kind OR r.source_id <> l.source_id OR r.source_line_id <> l.id
                    OR r.inventory_batch_id <> l.inventory_batch_id OR r.quantity <> l.quarantined_quantity
                    OR r.quantity > l.quantity OR r.reason_code IS DISTINCT FROM l.disposition_reason_code))
        UNION ALL
        SELECT 'root is not named by its source line', r.id FROM batch_disposition_changes r
            WHERE r.root_change_id IS NULL AND NOT EXISTS (SELECT 1 FROM lines l WHERE l.quarantine_change_id = r.id)
        UNION ALL
        SELECT 'child does not retain its root', c.id FROM batch_disposition_changes c
            JOIN batch_disposition_changes r ON r.id = c.root_change_id AND r.shop_id = c.shop_id
            WHERE r.root_change_id IS NOT NULL OR r.action <> 'Quarantine' OR c.source_kind <> r.source_kind
                OR c.source_id <> r.source_id OR c.source_line_id <> r.source_line_id OR c.reason_code <> r.reason_code
                OR c.policy_json <> r.policy_json OR c.expiry_date IS DISTINCT FROM r.expiry_date
                OR c.manufacturing_date IS DISTINCT FROM r.manufacturing_date
        UNION ALL
        SELECT 'disposal lacks its own loss adjustment', c.id FROM batch_disposition_changes c
            WHERE c.action = 'Dispose' AND NOT EXISTS (SELECT 1 FROM inventory_adjustments a WHERE a.id = c.inventory_adjustment_id
                AND a.shop_id = c.shop_id AND a.inventory_batch_id = c.inventory_batch_id AND a.disposition_change_id = c.id
                AND a.quantity = c.quantity AND NOT a.is_voided)
        UNION ALL
        SELECT 'movement differs from the held goods', c.id FROM batch_disposition_changes c
            WHERE c.stock_movement_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM stock_transactions m WHERE m.id = c.stock_movement_id
                AND m.shop_id = c.shop_id AND m.inventory_batch_id = c.inventory_batch_id
                AND m.quantity = CASE WHEN c.action = 'Quarantine' THEN c.quantity ELSE -c.quantity END)
        """;

    /// <summary>Reads as the schema owner, so RLS hides no shop's rows.</summary>
    public static async Task AssertReconciledAsync(string migratorConnectionString)
    {
        await using var connection = new NpgsqlConnection(migratorConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(ViolationsSql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var violations = new List<string>();
        while (await reader.ReadAsync())
            violations.Add($"{reader.GetString(0)}: {reader.GetGuid(1)}");
        Assert.Empty(violations);
    }
}
