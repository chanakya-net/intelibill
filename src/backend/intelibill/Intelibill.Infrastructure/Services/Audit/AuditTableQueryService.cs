using System.Globalization;
using System.Text;
using Azure;
using Azure.Data.Tables;
using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Audit;

public static class AuditTableQueryFilter
{
    public static string BuildRowKeyLowerBound(DateTimeOffset toUtc)
    {
        var invertedTicks = DateTime.MaxValue.Ticks - toUtc.UtcDateTime.Ticks;
        return string.Create(CultureInfo.InvariantCulture, $"{invertedTicks:D19}_");
    }

    public static string BuildRowKeyUpperBound(DateTimeOffset fromUtc)
    {
        var invertedTicks = DateTime.MaxValue.Ticks - fromUtc.UtcDateTime.Ticks;
        return string.Create(CultureInfo.InvariantCulture, $"{invertedTicks:D19}_~");
    }

#pragma warning disable CA1062 // An explicit null guard on filter would change exception behavior.
    public static string BuildODataFilter(
        Guid shopId,
        AuditEventFilter filter,
        string? afterRowKey)
    {
        var builder = new StringBuilder(256);
        builder.Append("PartitionKey eq '");
        builder.Append(AuditTableFormat.BuildPartitionKey(shopId));
        builder.Append('\'');

        if (!string.IsNullOrWhiteSpace(afterRowKey))
        {
            builder.Append(" and RowKey gt '");
            builder.Append(EscapeODataString(afterRowKey.Trim()));
            builder.Append('\'');
        }
        else
        {
            builder.Append(" and RowKey ge '");
            builder.Append(BuildRowKeyLowerBound(filter.To));
            builder.Append('\'');
        }

        builder.Append(" and RowKey le '");
        builder.Append(BuildRowKeyUpperBound(filter.From));
        builder.Append('\'');

        AppendOptionalEquals(builder, "Action", filter.Action);
        AppendOptionalEquals(builder, "EntityType", filter.EntityType);
        AppendOptionalEquals(builder, "EntityId", filter.EntityId);

        if (filter.ActorUserId.HasValue)
        {
            AppendOptionalEquals(builder, "ActorUserId", filter.ActorUserId.Value.ToString("D"));
        }

        return builder.ToString();
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on value would change exception behavior.
    public static string EscapeODataString(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal);
#pragma warning restore CA1062

    private static void AppendOptionalEquals(StringBuilder builder, string column, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        builder.Append(" and ");
        builder.Append(column);
        builder.Append(" eq '");
        builder.Append(EscapeODataString(value.Trim()));
        builder.Append('\'');
    }
}

internal sealed class AuditTableQueryService : IAuditTableQueryService
{
    private const int MaxTablePageSize = 1000;
    private static readonly string[] SelectColumns = ["RowKey", "OccurredAt", "Event"];

    private readonly TableServiceClient _serviceClient;
    private readonly string _tableNamePrefix;

    public AuditTableQueryService(IOptions<AuditOptions> options)
        : this(CreateServiceClient(options.Value), options.Value.TableNamePrefix)
    {
    }

    internal AuditTableQueryService(TableServiceClient serviceClient, string tableNamePrefix)
    {
        _serviceClient = serviceClient;
        _tableNamePrefix = tableNamePrefix;
    }

    public async Task<AuditTableDayPage> QueryDayAsync(
        Guid shopId,
        DateOnly utcDay,
        AuditEventFilter filter,
        string? afterRowKey,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
        {
            return new AuditTableDayPage([], HasMoreInDay: false);
        }

        var tableName = AuditTableFormat.TableName(_tableNamePrefix, utcDay);
        var tableClient = _serviceClient.GetTableClient(tableName);
        var odataFilter = AuditTableQueryFilter.BuildODataFilter(shopId, filter, afterRowKey);
        var pageSize = Math.Min(limit + 1, MaxTablePageSize);

        var rows = new List<AuditTableRow>(limit);
        var hasMoreInDay = false;

        try
        {
            var results = tableClient.QueryAsync<TableEntity>(
                filter: odataFilter,
                maxPerPage: pageSize,
                select: SelectColumns,
                cancellationToken: cancellationToken);

            await foreach (var entity in results.WithCancellation(cancellationToken))
            {
                if (rows.Count >= limit)
                {
                    hasMoreInDay = true;
                    break;
                }

                var payload = entity.GetString("Event");
                if (string.IsNullOrWhiteSpace(payload))
                {
                    continue;
                }

                var occurredAt = entity.GetDateTimeOffset("OccurredAt") ?? DateTimeOffset.MinValue;
                rows.Add(new AuditTableRow(entity.RowKey, occurredAt.ToUniversalTime(), payload));
            }
        }
        catch (RequestFailedException ex) when (IsTableNotFound(ex))
        {
            return new AuditTableDayPage([], HasMoreInDay: false);
        }

        return new AuditTableDayPage(rows, hasMoreInDay);
    }

    private static bool IsTableNotFound(RequestFailedException ex) =>
        ex.Status == 404
        || string.Equals(ex.ErrorCode, "TableNotFound", StringComparison.OrdinalIgnoreCase);

    private static TableServiceClient CreateServiceClient(AuditOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return new TableServiceClient(options.ConnectionString);
        }

        if (string.IsNullOrWhiteSpace(options.TableServiceUri))
        {
            throw new InvalidOperationException("Audit:TableServiceUri must be configured for Azure audit table queries.");
        }

        var credential = AzureCredentials.Create(options.ManagedIdentityClientId);
        return new TableServiceClient(new Uri(options.TableServiceUri), credential);
    }
}

internal sealed class DisabledAuditTableQueryService : IAuditTableQueryService
{
    public Task<AuditTableDayPage> QueryDayAsync(
        Guid shopId,
        DateOnly utcDay,
        AuditEventFilter filter,
        string? afterRowKey,
        int limit,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new AuditTableDayPage([], HasMoreInDay: false));
}
