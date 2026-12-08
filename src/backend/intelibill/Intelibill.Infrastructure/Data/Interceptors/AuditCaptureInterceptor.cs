using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Intelibill.Infrastructure.Data.Interceptors;

/// <summary>
/// Writes audit events into <c>audit_outbox</c> as part of the operation's own <c>SaveChanges</c>
/// from three sources: explicitly staged events, mapped domain events, and generic allowlisted
/// change diffs. Detaches stale entries on retry/failure and detaches saved entries after commit
/// so long-lived contexts never duplicate or accumulate outbox rows.
/// </summary>
internal sealed class AuditCaptureInterceptor(
    IAuditContext auditContext,
    AuditStagingBuffer stagingBuffer,
    AuditEventWriter eventWriter,
    TimeProvider clock,
    AuditManifest? manifest = null,
    AuditActionMap? actionMap = null) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        StageOutboxEntries(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        StageOutboxEntries(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        CompleteSave(eventData.Context);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        CompleteSave(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        HandleFailedSave(eventData.Context);
    }

    public override Task SaveChangesFailedAsync(
        DbContextErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        HandleFailedSave(eventData.Context);
        return Task.CompletedTask;
    }

    private void StageOutboxEntries(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        // Remove any Added outbox entries left behind by a previously failed save attempt.
        DetachOutboxEntries(context, addedOnly: true);

        var eventsToWrite = CollectEvents(context);
        if (eventsToWrite.Count == 0)
        {
            return;
        }

        var occurredAt = clock.GetUtcNow();
        foreach (var staged in eventsToWrite)
        {
            if (staged.ShopId == Guid.Empty)
            {
                continue;
            }

            var serialized = eventWriter.Write(staged, auditContext, occurredAt);
            var entry = AuditOutboxEntry.Create(
                serialized.EventId,
                serialized.ShopId,
                serialized.OccurredAt,
                serialized.PayloadJson);
            context.Add(entry);
        }
    }

    private List<StagedAuditEvent> CollectEvents(DbContext context)
    {
        var events = new List<StagedAuditEvent>(stagingBuffer.StagedEvents.Count + stagingBuffer.DomainEvents.Count);
        var suppressedEntities = new HashSet<AuditEntityRef>();

        if (actionMap is not null && stagingBuffer.DomainEvents.Count > 0)
        {
            foreach (var domainEvent in stagingBuffer.DomainEvents)
            {
                foreach (var mapped in actionMap.Map(domainEvent))
                {
                    events.Add(mapped.Event);
                    if (mapped.SuppressGenericCaptureFor is { } suppressed)
                    {
                        suppressedEntities.Add(suppressed);
                    }
                }
            }
        }

        if (manifest is not null)
        {
            events.AddRange(AuditEntityChangeExtractor.Extract(context, manifest, suppressedEntities));
        }

        if (stagingBuffer.StagedEvents.Count > 0)
        {
            events.AddRange(stagingBuffer.StagedEvents);
        }

        return events;
    }

    private void CompleteSave(DbContext? context)
    {
        stagingBuffer.Clear();
        if (context is not null)
        {
            DetachOutboxEntries(context, addedOnly: false);
        }
    }

    private void HandleFailedSave(DbContext? context)
    {
        if (context is not null)
        {
            DetachOutboxEntries(context, addedOnly: true);
        }

        stagingBuffer.Clear();
    }

    private static void DetachOutboxEntries(DbContext context, bool addedOnly)
    {
        var entries = context.ChangeTracker.Entries<AuditOutboxEntry>().ToArray();
        foreach (var entry in entries)
        {
            if (!addedOnly || entry.State == EntityState.Added)
            {
                entry.State = EntityState.Detached;
            }
        }
    }
}
