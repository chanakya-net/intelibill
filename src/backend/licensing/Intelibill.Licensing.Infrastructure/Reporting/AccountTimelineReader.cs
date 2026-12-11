using Intelibill.Licensing.Application.Reporting;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Intelibill.Licensing.Infrastructure.Reporting;

internal sealed partial class AccessReportingReader
{
    /// <summary>The fenced page and the fence count come from the same transaction snapshot.</summary>
    public async Task<TimelineRead> ReadTimelineAsync(TimelineQuery query, CancellationToken ct)
    {
        // Raw SQL reason: Dynamic SQL: fixed internal statement text preserves the existing PostgreSQL protocol; no request SQL
        // is accepted.
        var rows = await db.Database.SqlQueryRaw<TimelineRow>(AccountTimelineSources.Page, Parameters(query, true))
            .ToListAsync(ct);
        // Raw SQL reason: Dynamic SQL: fixed internal statement text preserves the existing PostgreSQL protocol; no request SQL
        // is accepted.
        var count = await db.Database.SqlQueryRaw<long>(AccountTimelineSources.FenceCount, Parameters(query, false))
            .SingleAsync(ct);
        return new(rows, count, await ReadDecisionReceiptsAsync(query, rows.Take(query.Take - 1), ct));
    }

    private static object[] Parameters(TimelineQuery query, bool page)
    {
        var parameters = new List<NpgsqlParameter>
        {
            new("account", NpgsqlDbType.Uuid) { Value = query.Account },
            new("shop", NpgsqlDbType.Uuid) { Value = (object?)query.Shop ?? DBNull.Value },
            new("families", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = query.Families },
            new("finance", query.Partitions.Contains(ReportingPartitions.Finance)),
            new("commercial", query.Partitions.Contains(ReportingPartitions.Commercial)),
            new("coverage_review", query.Partitions.Contains(ReportingPartitions.CoverageReview)),
            new("fence_at", NpgsqlDbType.TimestampTz) { Value = Instant(query.Fence?.At) },
            new("fence_key", NpgsqlDbType.Text) { Value = (object?)query.Fence?.Key ?? DBNull.Value },
        };
        if (page)
        {
            parameters.Add(new("after_at", NpgsqlDbType.TimestampTz) { Value = Instant(query.After?.At) });
            parameters.Add(new("after_key", NpgsqlDbType.Text) { Value = (object?)query.After?.Key ?? DBNull.Value });
            parameters.Add(new("take", NpgsqlDbType.Integer) { Value = query.Take });
        }
        return [.. parameters];
    }

    private static object Instant(DateTimeOffset? value) => value is { } at ? at.ToUniversalTime() : DBNull.Value;
}
