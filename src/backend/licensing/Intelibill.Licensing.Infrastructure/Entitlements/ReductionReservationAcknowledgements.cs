using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Text.Json;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Payments;
using Intelibill.Licensing.Infrastructure.Subscriptions;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

/// <summary>
/// Processes signed merchant receipts for renewal-boundary reduction reservations. On a matching consume receipt,
/// writes the reduced paid successor at the original anchor, links only retained shops, and publishes entitlements
/// to both retained and omitted source shops in one transaction.
/// </summary>
internal sealed partial class ReductionReservationAcknowledgements(
    LicensingDbContext db, ScheduledCapacityReductionStore reductions, ICapacityChangeQuoteStore quotes,
    EntitlementPublisher publisher, [FromKeyedServices(CheckoutOrdersV1.Policy)] TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private Task<SourceRow?> ReadSourceAsync(ReductionReceiptV1 ack, CancellationToken ct)
    {
        return (
            from s in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ScheduledCapacityReductionRecord>()
            .AsNoTracking()
            from m in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.EntitlementMessageRecord>()
            .AsNoTracking()
            .Where(
                m => ((m.AccountId == s.AccountId)
                && (m.EventId == (s.ConsumeEvent ?? s.ReserveEvent))))
            where (((((((((s.AccountId == ack.AccountId)
                && (s.ScheduleId == ack.ScheduleId))
                && (s.OrderId != null
                && s.OrderId == ack.OrderId))
                && (s.TermId == ack.TermId))
                && (s.ResolutionGeneration == ack.Generation))
                && (s.State == "Applying"))
                && (m.Kind == ack.Phase))
                && (m.ShopId == ack.RoutingShopId))
                && (m.EventId == ack.EventId))
            select new SourceRow(
                m.Payload,
                m.Digest,
                s.SourceHash,
                (bool)PostgresJsonFunctions.Boolean((PostgresJsonFunctions.Text(s.Snapshot, "suspensionDisclosed")))!,
                s.Snapshot,
                (Guid?)s.AttemptId,
                (Guid?)s.ReceiptId,
                (DateTimeOffset?)s.PaymentEffectiveAt,
                (int?)s.GraceDaysIncluded,
                s.TargetMode,
                (int)s.TargetCapacity,
                (int)s.TargetMemberAllowance,
                (long)s.AmountPaise,
                s.TargetPlanVersionId))
            .SingleOrDefaultAsync(ct);
    }

    internal async Task<bool> ApplyAsync(ReductionReceiptV1 ack, CancellationToken ct)
    {
        var row = await ReadSourceAsync(ack, ct);
        if (row is null
                || row.Digest != ack.CommandDigest)
        {
            return false;
        }

        var c = JsonSerializer.Deserialize<ReductionReservationV1>(row.Payload, EntitlementSnapshotsV1.Json)!;
        var now = EntitlementSnapshotsV1.Instant(clock);
        var source = await quotes.SourceAsync(c.AccountId, c.TermId, now, ct);
        if (ack.Outcome == "NeedsReview")
        {
            await SetReviewAsync(c, ack.Reason ?? "SourceChanged", now, ct);
        }
        else if (ack.Outcome == "NeedsResolution")
        {
            if (ack.Reason == "SourceChanged"
                    || !SourceStillMatches(source, row, c))
            {
                await SetReviewAsync(c, "SourceChanged", now, ct);
            }
            else
            {
                await SetResolutionAsync(c, ack.Reason ?? "MemberCapacityExceeded", ack.Conflicts, ct);
            }
        }
        else if (ack.Outcome == "Applied")
        {
            // Authoritative merchant consume receipt, even if acknowledgement arrives after reserve expiry.
            // A successor its retained shops or payment evidence cannot support rolls the receipt back.
            if (!await ApplySuccessorAsync(c, row, now, ct))
            {
                return false;
            }
        }
        else if (now >= c.SuccessorEndsAt)
        {
            await SetReviewAsync(c, "ReservationExpired", now, ct);
        }
        else if (now >= c.ExpiresAt)
        {
            await SetResolutionAsync(c, "ReservationExpired", null, ct);
        }
        else if (!SourceStillMatches(source, row, c))
        {
            await SetReviewAsync(c, "SourceChanged", now, ct);
        }
        else
        {
            await QueueConsumeAsync(c, row.Digest, ct);
        }

        var outboxStatus = ack.Outcome is "NeedsReview" or "NeedsResolution" ? "NeedsReview" : "Applied";
        return await db.Set<EntitlementOutboxRecord>()
            .Where(
                persistedRow => (persistedRow.EventId == ack.EventId
                && persistedRow.AccountId == ack.AccountId))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.Status, outboxStatus)
            .SetProperty(persistedRow => persistedRow.LeaseToken, (Guid?)null)
            .SetProperty(persistedRow => persistedRow.LeaseExpiresAt, (DateTimeOffset?)null)
            .SetProperty(persistedRow => persistedRow.LastFailure, (string?)null),
                ct) == 1;
    }

    private static bool SourceStillMatches(CapacityChangeSource? source, SourceRow row, ReductionReservationV1 c) =>
        source is { CompleteEvidence: true, Closed: false, Superseded: false, CancellationRevision: var rev } &&
        rev % 2 == 0 && source.Hash() == row.SourceHash && source.Suspended == row.Suspended &&
        source.EndsAt == c.PriorPaidThrough;

    private async Task QueueConsumeAsync(ReductionReservationV1 c, string digest, CancellationToken ct)
    {
        var next = c with
        {
            Phase = ReductionTransportV1.ConsumeKind,
            EventId = Guid.NewGuid(),
            ReservationDigest = digest,
        };
        await reductions.AppendMessageAsync(
                next.EventId,
                (c.AccountId, c.RoutingShopId),
                ReductionTransportV1.ConsumeKind,
                next,
                reductions.TransportNow,
                ct);
        await db.Set<ScheduledCapacityReductionRecord>()
            .Where(
                persistedRow => (((persistedRow.AccountId == c.AccountId
                && persistedRow.ScheduleId == c.ScheduleId)
                && persistedRow.ConsumeEvent == null)
                && persistedRow.State == ScheduledReductionLifecycle.Applying))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.ConsumeEvent, next.EventId),
                ct);
    }

    private async Task SetResolutionAsync(
        ReductionReservationV1 c,
        string reason,
        ReductionReceiptConflictV1[]? conflicts,
        CancellationToken ct)
    {
        string? conflictsJson = null;
        if (conflicts is { Length: > 0 })
        {
            var shops = await reductions.ScheduleShopsAsync(c.AccountId, c.ScheduleId, ct);
            var names = shops.ToDictionary(s => s.ShopId, s => s.Name);
            var named = conflicts
                .Take(CapacityReductionsV1.MaxInlineConflicts)
                .Select(
                    item => new ReductionConflictV1(
                    item.ShopId,
                    names.GetValueOrDefault(item.ShopId, item.ShopId.ToString("D")),
                    item.Reason,
                    item.ActiveMembers,
                    item.TargetAllowance)).ToArray();
            conflictsJson = JsonSerializer.Serialize(named, Json);
        }

        var from = ScheduledReductionLifecycle.From(
                ScheduledReductionLifecycle.Applying,
                ScheduledReductionLifecycle.NeedsResolution);
        await db.Set<ScheduledCapacityReductionRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == c.AccountId
                && persistedRow.ScheduleId == c.ScheduleId)
                && persistedRow.State == from))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(
                persistedRow => persistedRow.State,
                ScheduledReductionLifecycle.NeedsResolution)
            .SetProperty(persistedRow => persistedRow.Reason, reason)
            .SetProperty(persistedRow => persistedRow.Conflicts, conflictsJson),
                ct);
    }

    private async Task SetReviewAsync(
        ReductionReservationV1 c,
        string reason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var from = ScheduledReductionLifecycle.From(ScheduledReductionLifecycle.Applying, ScheduledReductionLifecycle.NeedsReview);
        await db.Set<ScheduledCapacityReductionRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == c.AccountId
                && persistedRow.ScheduleId == c.ScheduleId)
                && persistedRow.State == from))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, ScheduledReductionLifecycle.NeedsReview)
            .SetProperty(persistedRow => persistedRow.Reason, reason)
            .SetProperty(persistedRow => persistedRow.Conflicts, (string?)null),
                ct);
        await ScheduledCapacityReductionStore.RecordReviewRowAsync(db, c.AccountId, c.ScheduleId, reason, now, ct);
    }

    private async Task<bool> ApplySuccessorAsync(
        ReductionReservationV1 c,
        SourceRow row,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var snap = JsonSerializer.Deserialize<ScheduledCapacityReductionV1>(row.Snapshot, Json)!;
        await MarkScheduleAppliedAsync(c, now, ct);

        {
            var statementRow = CreatePaymentFulfilmentRecordForApplySuccessor(c, row, now);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        await ReferenceInsert.RunAsync(
                db,
                "subscription_coverage_terms",
                async () =>
        {
            var statementRow = CreateSubscriptionCoverageTermRecordForApplySuccessor(c, row);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            return await statementWrite.SaveChangesAsync(ct);
        },
                ct);
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        await db.Database.ExecuteSqlAsync(
                $"""
                            INSERT INTO public.subscription_term_facts
                                (term_id, account_id, basis, billing_period, anchor_local, time_zone, period_ordinal,
                                 calendar_version, access_policy_version, member_allowance, price_paise, currency,
                                 plan_version_id, source_reference, development_fixture, recorded_at)
                            VALUES ({c.SuccessorTermId}, {c.AccountId}, 'Paid', {snap.Period}, {snap.AnchorLocal}::timestamp,
                                {BillingCalendar.Zone}, {snap.Ordinal}, {BillingCalendar.Version}, {GracePolicy.Version},
                                {row.TargetMemberAllowance}, {row.AmountPaise}, 'INR', {row.TargetPlanVersionId},
                                {PaymentFulfilmentPolicy.Version}, {snap.DevelopmentFixture}, {now})
                            """,
                ct);
        if (!await LinkRetainedShopsAsync(c, ct))
        {
            return false;
        }

        if (row.AttemptId is { } attemptId)
        {
            var statementRow = CreatePaymentEventRecordForApplySuccessor(c, attemptId, now);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        await db.CheckDeferredConstraintsAsync(ct);
        var evidence = await PaymentFulfilmentEvidenceReader.ReadAsync(db, c.AccountId, c.OrderId, ct);
        if (evidence is null
                || !PaymentFulfilmentCompletenessPolicy.Complete(evidence))
        {
            return false;
        }

        await PublishSuccessorAsync(c, now, ct);
        return true;
    }

    private async Task MarkScheduleAppliedAsync(ReductionReservationV1 c, DateTimeOffset now, CancellationToken ct)
    {
        // Only a schedule whose consume command and successor term were queued can be applied.
        var from = ScheduledReductionLifecycle.From(ScheduledReductionLifecycle.Applying, ScheduledReductionLifecycle.Applied);
        var updated = await db.Set<ScheduledCapacityReductionRecord>()
            .Where(
                persistedRow => ((((persistedRow.AccountId == c.AccountId
                && persistedRow.ScheduleId == c.ScheduleId)
                && persistedRow.State == from)
                && persistedRow.ConsumeEvent != null)
                && persistedRow.SuccessorTermId != null))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, ScheduledReductionLifecycle.Applied)
            .SetProperty(persistedRow => persistedRow.Reason, (string?)null)
            .SetProperty(persistedRow => persistedRow.Conflicts, (string?)null)
            .SetProperty(persistedRow => persistedRow.AppliedAt, now),
                ct);
        if (updated != 1)
        {
            throw new InvalidOperationException("Reduction schedule could not transition to Applied.");
        }
    }

    private async Task<bool> LinkRetainedShopsAsync(ReductionReservationV1 c, CancellationToken ct)
    {
        var retained = await db.Set<ScheduledCapacityReductionShopRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == c.AccountId
                && persistedRow.ScheduleId == c.ScheduleId)
                && persistedRow.Retained))
            .Select(
                persistedRow => new RetainedShop(persistedRow.ShopId, persistedRow.AffiliationRequestId))
            .ToListAsync(ct);
        var scope = new PaidShopLinkScope(c.AccountId, c.OrderId, c.SuccessorTermId, c.TermId, false, null);
        return await PaidShopLinks.LockShopsAndLinkAsync(db, scope, [..retained
            .Select(s => (s.ShopId, s.AffiliationRequestId))], ct) is not null;
    }

    private async Task PublishSuccessorAsync(ReductionReservationV1 c, DateTimeOffset now, CancellationToken ct)
    {
        var allShops = await reductions.ScheduleShopsAsync(c.AccountId, c.ScheduleId, ct);
        foreach (var shop in allShops.OrderBy(s => s.ShopId))
        {
            await publisher.PublishAsync(c.AccountId, shop.ShopId, ct, evaluatedAt: now);
        }

        var retainedIds = allShops.Where(s => s.Retained).Select(s => s.ShopId).ToArray();
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.payment_fulfilment_deliveries (account_id, order_id, shop_id, shop_revision)
            SELECT account_id, {c.OrderId}, shop_id, revision FROM public.entitlement_shop_heads
            WHERE account_id = {c.AccountId} AND shop_id = ANY({retainedIds})
            """, ct);
    }

    private sealed record SourceRow(byte[] Payload, string Digest, string SourceHash, bool Suspended, string Snapshot,
        Guid? AttemptId, Guid? ReceiptId, DateTimeOffset? PaymentEffectiveAt, int? GraceDaysIncluded,
        string TargetMode, int TargetCapacity, int TargetMemberAllowance, long AmountPaise, Guid TargetPlanVersionId);

    private sealed record RetainedShop(Guid ShopId, Guid AffiliationRequestId);
}
