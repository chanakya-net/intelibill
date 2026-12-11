using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Text.Json;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Subscriptions;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

internal sealed partial class CapacityReservationAcknowledgements(LicensingDbContext db, CapacityIncreaseStore increases,
    ICapacityChangeQuoteStore quotes, EntitlementPublisher publisher,
    [FromKeyedServices(CheckoutOrdersV1.Policy)] TimeProvider clock)
{

    private Task<SourceCommand?> ReadSourceCommandAsync(CapacityReceiptV1 ack, CancellationToken ct)
    {
        return (
            from i in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CapacityIncreaseRecord>()
            .AsNoTracking()
            from q in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CapacityChangeQuoteRecord>()
            .AsNoTracking()
            .Where(q => ((q.AccountId == i.AccountId)
                && (q.QuoteId == i.OrderId)))
            from m in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.EntitlementMessageRecord>()
            .AsNoTracking()
            .Where(
                m => ((m.AccountId == i.AccountId)
                && (m.EventId == (i.ConsumeEvent ?? i.ReserveEvent))))
            where ((((((((i.AccountId == ack.AccountId)
                && (i.OrderId == ack.OrderId))
                && (i.TermId == ack.TermId))
                && (i.TargetRevision == ack.TargetRevision))
                && (i.State == "Pending"))
                && (m.Kind == ack.Phase))
                && (m.ShopId == ack.RoutingShopId))
                && (m.EventId == ack.EventId))
            select new SourceCommand(
                m.Payload,
                m.Digest,
                PostgresJsonFunctions.Text(q.Snapshot, "sourceHash")!,
                (bool)PostgresJsonFunctions.Boolean((PostgresJsonFunctions.Text(q.Snapshot, "suspensionDisclosed")))!))
            .SingleOrDefaultAsync(ct);
    }

    internal async Task<bool> ApplyAsync(CapacityReceiptV1 ack, CancellationToken ct)
    {
        var row = await ReadSourceCommandAsync(ack, ct);
        if (row is null
                || row.Digest != ack.CommandDigest)
        {
            return false;
        }

        var c = JsonSerializer.Deserialize<CapacityReservationV1>(row.Payload, EntitlementSnapshotsV1.Json)!;
        var now = EntitlementSnapshotsV1.Instant(clock);
        var source = await quotes.SourceAsync(c.AccountId, c.TermId, now, ct);
        if (ack.Outcome == "NeedsReview")
        {
            await SetDecisionAsync(c, "NeedsReview", ack.Reason, ct);
        }
        else if (ack.Outcome == "Applied")
        {
            // The merchant's exact consume receipt is authoritative, even when acknowledgement arrives after expiry.
            await SetDecisionAsync(c, "Applied", null, ct);
            if (source is not null)
            {
                foreach (var shop in source.Shops)
                {
                    await publisher.PublishAsync(c.AccountId, shop.ShopId, ct);
                }
            }
        }
        else if (source is not { CompleteEvidence: true, Closed: false, Superseded: false }
                || source.Hash() != row.SourceHash
                || source.Suspended != row.Suspended
                || now >= c.ExpiresAt)
        {
            await SetDecisionAsync(
                    c,
                    "NeedsReview",
                    now >= c.ExpiresAt ? "ReservationExpired" : "SourceChanged",
                    ct);
        }
        else
        {
            await QueueConsumptionAsync(c, row.Digest, ct);
        }

        return await db.Set<EntitlementOutboxRecord>()
            .Where(
                persistedRow => (persistedRow.EventId == ack.EventId
                && persistedRow.AccountId == ack.AccountId))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(
                persistedRow => persistedRow.Status,
                (ack.Outcome == "NeedsReview" ? "NeedsReview" : "Applied"))
            .SetProperty(persistedRow => persistedRow.LeaseToken, (Guid?)null)
            .SetProperty(persistedRow => persistedRow.LeaseExpiresAt, (DateTimeOffset?)null)
            .SetProperty(persistedRow => persistedRow.LastFailure, (string?)null),
                ct) == 1;
    }

    private async Task QueueConsumptionAsync(CapacityReservationV1 c, string digest, CancellationToken ct)
    {
        var next = c with
        {
            Phase = CapacityReservationV1.Consume,
            EventId = Guid.NewGuid(),
            ReservationDigest = digest
        };
        await increases.AppendAsync(next, ct);
        await db.Set<CapacityIncreaseRecord>()
            .Where(
                persistedRow => (((persistedRow.AccountId == c.AccountId
                && persistedRow.OrderId == c.OrderId)
                && persistedRow.ConsumeEvent == null)
                && persistedRow.State == "Pending"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.ConsumeEvent, next.EventId),
                ct);
    }

    // Only a pending increase is decided, once; it is applied only after its consume command was queued.
    private async Task SetDecisionAsync(CapacityReservationV1 c, string state, string? reason, CancellationToken ct)
    {
        var decided = await db.Set<CapacityIncreaseRecord>()
            .Where(
                persistedRow => (((persistedRow.AccountId == c.AccountId
                && persistedRow.OrderId == c.OrderId)
                && persistedRow.State == "Pending")
                && ((state != "Applied"
                || persistedRow.ConsumeEvent != null))))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, state)
            .SetProperty(persistedRow => persistedRow.Reason, reason),
                ct);
        if (decided != 1
                && state == "Applied")
        {
            throw new InvalidOperationException("Capacity increase could not transition to Applied.");
        }

        if (reason is not null)
        {
            await RecordReviewAsync(c, reason, ct);
        }
    }

    private sealed record SourceCommand(byte[] Payload, string Digest, string SourceHash, bool Suspended);
}
