using System.Globalization;
using System.Text;
using System.Text.Json;
using Azure;
using Azure.Data.Tables;
using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Audit;

public static class AuditTableFormat
{
    public const int MaxBatchEntities = 100;
    public const int MaxBatchBytes = 3 * 1024 * 1024;
    private const int PerEntityFramingOverheadBytes = 1024;

    public static string TableName(string prefix, DateOnly utcDay) =>
        string.Create(CultureInfo.InvariantCulture, $"{prefix}{utcDay:yyyyMMdd}");

    public static string BuildPartitionKey(Guid shopId) => shopId.ToString("N");

    public static string BuildRowKey(DateTimeOffset occurredAt, Guid eventId)
    {
        var invertedTicks = DateTime.MaxValue.Ticks - occurredAt.UtcDateTime.Ticks;
        return string.Create(CultureInfo.InvariantCulture, $"{invertedTicks:D19}_{eventId:N}");
    }

#pragma warning disable CA1062 // An explicit null guard on item would change exception behavior.
    public static TableEntity ToTableEntity(AuditOutboxItem item)
    {
        var entity = new TableEntity(
            BuildPartitionKey(item.ShopId),
            BuildRowKey(item.OccurredAt, item.EventId))
        {
            ["OccurredAt"] = item.OccurredAt.ToUniversalTime(),
            ["Event"] = item.Payload,
        };

        PopulateIndexedFields(entity, item.Payload);
        return entity;
    }
#pragma warning restore CA1062

    public static IReadOnlyList<IReadOnlyList<TableEntity>> PartitionBatches(
        IReadOnlyList<TableEntity> entities,
        int maxCount = MaxBatchEntities,
        int maxBytes = MaxBatchBytes)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        if (entities.Count == 0)
        {
            return [];
        }

        var batches = new List<IReadOnlyList<TableEntity>>();
        var current = new List<TableEntity>(Math.Min(entities.Count, maxCount));
        var currentBytes = 0;

        foreach (var entity in entities)
        {
            var entityBytes = EstimateEntityBodyBytes(entity);
            if (current.Count > 0 && (current.Count >= maxCount || currentBytes + entityBytes > maxBytes))
            {
                batches.Add(current);
                current = [with(maxCount)];
                currentBytes = 0;
            }

            current.Add(entity);
            currentBytes += entityBytes;
        }

        if (current.Count > 0)
        {
            batches.Add(current);
        }

        return batches;
    }

#pragma warning disable CA1062 // An explicit null guard on entity would change exception behavior.
    public static int EstimateEntityBodyBytes(TableEntity entity)
    {
        var total = PerEntityFramingOverheadBytes;
        foreach (var (key, value) in entity)
        {
            total += Encoding.UTF8.GetByteCount(key) + 16;
            if (value is string text)
            {
                // Account for JSON escaping inside the OData batch body (quotes/backslashes expand).
                total += EstimateJsonEscapedUtf8Bytes(text);
            }
            else if (value is not null)
            {
                total += 48;
            }
        }

        return total;
    }
#pragma warning restore CA1062

    private static int EstimateJsonEscapedUtf8Bytes(string text)
    {
        var bytes = Encoding.UTF8.GetByteCount(text);
        var extra = 0;
        foreach (var ch in text)
        {
            if (ch is '"' or '\\' or '<' or '>' or '&' or '+' or '\'')
            {
                extra += 5;
            }
        }

        return bytes + extra;
    }

    private static void PopulateIndexedFields(TableEntity entity, string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            SetString(entity, "Action", TryGetString(root, "action"));
            SetString(entity, "Category", TryGetString(root, "category"));
            SetString(entity, "TraceId", TryGetString(root, "traceId"));

            if (root.TryGetProperty("entity", out var entityObj) && entityObj.ValueKind == JsonValueKind.Object)
            {
                SetString(entity, "EntityType", TryGetString(entityObj, "type"));
                SetString(entity, "EntityId", TryGetString(entityObj, "id"));
            }

            if (root.TryGetProperty("actor", out var actorObj) && actorObj.ValueKind == JsonValueKind.Object)
            {
                SetString(entity, "ActorKind", TryGetString(actorObj, "kind"));
                SetString(entity, "ActorUserId", TryGetString(actorObj, "userId"));
                SetString(entity, "ActorRole", TryGetString(actorObj, "role"));
            }
        }
        catch (JsonException)
        {
            // Keep the raw Event payload even if parsing fails.
        }
    }

    private static string? TryGetString(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static void SetString(TableEntity entity, string key, string? value)
    {
        if (value is not null)
        {
            entity[key] = value;
        }
    }
}

internal sealed class AuditTableIndex : IAuditSearchIndex
{
    private const int MaxAttempts = 3;
    private const int LeadDaysForAutoCreate = 3;
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromMilliseconds(200),
        TimeSpan.FromMilliseconds(600),
    ];

    private readonly TableServiceClient _serviceClient;
    private readonly string _tableNamePrefix;
    private readonly bool _createIfNotExists;
    private readonly TimeProvider _clock;
    private readonly TimeSpan[] _retryDelays;

    public AuditTableIndex(IOptions<AuditOptions> options, TimeProvider clock)
        : this(
            CreateServiceClient(options.Value),
            options.Value.TableNamePrefix,
            options.Value.CreateIfNotExists,
            clock,
            RetryDelays)
    {
    }

    internal AuditTableIndex(
        TableServiceClient serviceClient,
        string tableNamePrefix,
        bool createIfNotExists,
        TimeProvider clock,
        TimeSpan[]? retryDelays = null)
    {
        _serviceClient = serviceClient;
        _tableNamePrefix = tableNamePrefix;
        _createIfNotExists = createIfNotExists;
        _clock = clock;
        _retryDelays = retryDelays ?? RetryDelays;
    }

    public async Task EnsureRecentTablesAsync(DateOnly utcToday, CancellationToken cancellationToken = default)
    {
        if (!_createIfNotExists)
        {
            return;
        }

        for (var offset = 0; offset <= LeadDaysForAutoCreate; offset++)
        {
            var tableName = AuditTableFormat.TableName(_tableNamePrefix, utcToday.AddDays(offset));
            await _serviceClient.CreateTableIfNotExistsAsync(tableName, cancellationToken);
        }
    }

    public async Task IndexBatchAsync(
        Guid shopId,
        DateOnly utcDay,
        IReadOnlyList<AuditOutboxItem> events,
        CancellationToken cancellationToken = default)
    {
        if (events.Count == 0)
        {
            return;
        }

        var tableName = AuditTableFormat.TableName(_tableNamePrefix, utcDay);
        if (_createIfNotExists)
        {
            await _serviceClient.CreateTableIfNotExistsAsync(tableName, cancellationToken);
        }

        var tableClient = _serviceClient.GetTableClient(tableName);
        var entities = events.Select(AuditTableFormat.ToTableEntity).ToArray();
        var batches = AuditTableFormat.PartitionBatches(entities);

        foreach (var batch in batches)
        {
            await InsertBatchWithRetriesAsync(tableClient, batch, cancellationToken);
        }
    }

    private async Task InsertBatchWithRetriesAsync(
        TableClient tableClient,
        IReadOnlyList<TableEntity> batch,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                await SubmitBatchOrFallbackOnConflictAsync(tableClient, batch, cancellationToken);
                return;
            }
            catch (RequestFailedException) when (attempt < MaxAttempts)
            {
                var delayIndex = Math.Min(attempt - 1, _retryDelays.Length - 1);
                if (delayIndex >= 0)
                {
                    await DelayAsync(_retryDelays[delayIndex], cancellationToken);
                }
            }
        }
    }

    private static async Task SubmitBatchOrFallbackOnConflictAsync(
        TableClient tableClient,
        IReadOnlyList<TableEntity> batch,
        CancellationToken cancellationToken)
    {
        if (batch.Count == 1)
        {
            await AddSingleIdempotentAsync(tableClient, batch[0], cancellationToken);
            return;
        }

        var actions = batch
            .Select(entity => new TableTransactionAction(TableTransactionActionType.Add, entity))
            .ToArray();

        try
        {
            await tableClient.SubmitTransactionAsync(actions, cancellationToken);
        }
        catch (RequestFailedException ex) when (ex.Status == 409)
        {
            // One or more entities already exist (e.g., retry after a crash before outbox delete).
            // Fall back to plain AddEntity per item so 409 is treated as done without needing update rights.
            foreach (var entity in batch)
            {
                await AddSingleIdempotentAsync(tableClient, entity, cancellationToken);
            }
        }
    }

    private static async Task AddSingleIdempotentAsync(
        TableClient tableClient,
        TableEntity entity,
        CancellationToken cancellationToken)
    {
        try
        {
            await tableClient.AddEntityAsync(entity, cancellationToken);
        }
        catch (RequestFailedException ex) when (ex.Status == 409)
        {
            // EntityAlreadyExists: RowKey carries event_id, so this event is already indexed.
        }
    }

    private async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        if (delay <= TimeSpan.Zero)
        {
            return;
        }

        await Task.Delay(delay, _clock, cancellationToken);
    }

    private static TableServiceClient CreateServiceClient(AuditOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return new TableServiceClient(options.ConnectionString);
        }

        if (string.IsNullOrWhiteSpace(options.TableServiceUri))
        {
            throw new InvalidOperationException("Audit:TableServiceUri must be configured for Azure audit table index.");
        }

        var credential = AzureCredentials.Create(options.ManagedIdentityClientId);
        return new TableServiceClient(new Uri(options.TableServiceUri), credential);
    }
}
