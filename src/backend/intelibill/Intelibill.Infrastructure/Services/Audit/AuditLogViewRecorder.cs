using System.Collections.Concurrent;
using Intelibill.Application.Common.Audit;
using Microsoft.Extensions.Logging;

namespace Intelibill.Infrastructure.Services.Audit;

/// <summary>
/// Thread-safe in-process throttle ensuring <see cref="AuditActions.AuditLogViewed"/> is recorded
/// at most once per owner per shop per hour.
/// </summary>
internal sealed class AuditLogViewThrottle
{
    public static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private const int PruneThreshold = 1024;

    private readonly ConcurrentDictionary<(Guid ShopId, Guid UserId), DateTimeOffset> _lastRecorded = new();
    private readonly Lock _gate = new();

    public bool TryAcquire(Guid shopId, Guid userId, DateTimeOffset now)
    {
        var key = (shopId, userId);
        lock (_gate)
        {
            if (_lastRecorded.TryGetValue(key, out var previous) && (now - previous) < Window)
            {
                return false;
            }

            _lastRecorded[key] = now;
            if (_lastRecorded.Count > PruneThreshold)
            {
                PruneExpiredLocked(now);
            }

            return true;
        }
    }

    public void Release(Guid shopId, Guid userId, DateTimeOffset acquiredAt)
    {
        var key = (shopId, userId);
        lock (_gate)
        {
            if (_lastRecorded.TryGetValue(key, out var current) && current == acquiredAt)
            {
                _lastRecorded.TryRemove(key, out _);
            }
        }
    }

    private void PruneExpiredLocked(DateTimeOffset now)
    {
        foreach (var (key, recordedAt) in _lastRecorded)
        {
            if ((now - recordedAt) >= Window)
            {
                _lastRecorded.TryRemove(key, out _);
            }
        }
    }
}

internal sealed partial class AuditLogViewRecorder(
    AuditLogViewThrottle throttle,
    IAuditContext auditContext,
    AuditEventWriter eventWriter,
    IAuditOutboxWriter outboxWriter,
    ILogger<AuditLogViewRecorder> logger) : IAuditLogViewRecorder
{
    public async Task TryRecordViewAsync(
        Guid shopId,
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (!throttle.TryAcquire(shopId, userId, now))
        {
            return;
        }

        try
        {
            var staged = new StagedAuditEvent(
                shopId,
                AuditActions.AuditLogViewed,
                AuditCategory.Read,
                new AuditEntityRef("AuditLog", shopId.ToString("D")));

            var serialized = eventWriter.Write(staged, auditContext, now);
            await outboxWriter.WriteAsync(serialized, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throttle.Release(shopId, userId, now);
            LogViewRecordFailed(logger, shopId, ex.GetType().Name);
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Failed to record AuditLog.Viewed event for shop {ShopId} ({Cause}).")]
    private static partial void LogViewRecordFailed(ILogger logger, Guid shopId, string cause);
}
