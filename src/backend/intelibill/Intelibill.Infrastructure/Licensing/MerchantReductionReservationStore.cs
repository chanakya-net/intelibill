using Intelibill.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Licensing;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using LicenceErrors = Intelibill.Application.Common.Errors.Errors.Licence;

namespace Intelibill.Infrastructure.Licensing;

internal sealed partial class MerchantReductionReservationStore(
    ApplicationDbContext db,
    EntitlementProjectionStore projection,
    ShopLicenceFence fence,
    TimeProvider transportClock,
    [FromKeyedServices(ShopTrialsV1.DeliverySection)] TimeProvider businessClock,
    IAuditRecorder? auditRecorder = null,
    IAuditActorScope? auditActorScope = null)
    : IReductionReservationReceiver
{
    private static readonly string EmptyHash = Convert.ToHexStringLower(SHA256.HashData([]));

    public async Task<ErrorOr<ReductionObservationResponseV1>> ObserveAsync(
        ReductionObservationRequestV1 request,
        VerifiedServiceAssertion proof,
        CancellationToken ct)
    {
        if (request.ExpiresAt <= transportClock.GetUtcNow()
                || request.ExpiresAt > proof.ExpiresAt)
        {
            return Error.Unauthorized("Reduction.Replayed");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SetLocalConfigAsync("app.entitlement_account_id", request.AccountId.ToString("D"), ct);
        var shopIds = request.Shops
            .Select(s => s.ShopId).ToArray();
        var entered = await fence.EnterObservationAsync(request.AccountId, shopIds, ct);
        if (entered.IsError)
        {
            return entered.Errors;
        }

        if (!await projection.ConsumeAsync(proof, ct))
        {
            return Error.Unauthorized("Reduction.Replayed");
        }

        var rows = await db.ReductionObserveShops(request.AccountId, shopIds)
            .AsNoTracking()
            .Select(
                persistedRow => new ObservedRow(
                (Guid)persistedRow.ShopId!,
                (Guid?)persistedRow.AffiliationId,
                (int)persistedRow.ActiveMembers!,
                persistedRow.SeatHash!,
                (bool)persistedRow.HasPendingAffiliation!)).ToDictionaryAsync(r => r.ShopId, ct);
        if (transportClock.GetUtcNow() >= proof.ExpiresAt
                || transportClock.GetUtcNow() >= request.ExpiresAt)
        {
            return Error.Unauthorized("Reduction.Replayed");
        }

        await tx.CommitAsync(ct);
        var items = request.Shops
            .Select(
                expected =>
        {
            var found = rows.TryGetValue(expected.ShopId, out var row);
            var matched = found
                    && !row!.HasPendingAffiliation
                    && row.AffiliationId == expected.AffiliationRequestId;
            return new ReductionObservedShopV1(
                    expected.ShopId,
                    found ? row!.AffiliationId ?? Guid.Empty : Guid.Empty,
                    found ? row!.ActiveMembers : 0,
                    found ? row!.SeatHash : EmptyHash,
                    matched);
        }).ToArray();
        return new ReductionObservationResponseV1(
                1,
                request.AccountId,
                request.TermId,
                request.Challenge,
                request.PageIndex,
                request.PageCount,
                EntitlementSnapshotsV1.Instant(businessClock),
                items);
    }

    public async Task<ErrorOr<Success>> ReceiveManifestAsync(
        ReductionManifestPageV1 page,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var entered = await projection.EnterAsync(page.AccountId, page.RoutingShopId, ct);
        if (entered.IsError)
        {
            return entered.Errors;
        }

        if (!await projection.ConsumeAsync(proof, ct))
        {
            return Error.Unauthorized("Reduction.Replayed");
        }

        var prior = await db.Set<ReductionManifestPageRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (((persistedRow.AccountId == page.AccountId
                && persistedRow.ScheduleId == page.ScheduleId)
                && persistedRow.Generation == page.Generation)
                && persistedRow.PageIndex == page.PageIndex))
            .Select(persistedRow => new ManifestPrior(persistedRow.EventId, persistedRow.Digest))
            .SingleOrDefaultAsync(ct);
        if (prior is not null)
        {
            if (prior.EventId != page.EventId
                    || prior.Digest != proof.Digest)
            {
                return Error.Conflict("Reduction.CommandMismatch");
            }

            if (transportClock.GetUtcNow() >= proof.ExpiresAt)
            {
                return Error.Unauthorized("Reduction.Replayed");
            }

            await tx.CommitAsync(ct);
            return Result.Success;
        }

        if (!await SaveManifestPageAsync(page, body, proof, ct))
        {
            return Error.Conflict("Reduction.CommandMismatch");
        }

        if (transportClock.GetUtcNow() >= proof.ExpiresAt)
        {
            return Error.Unauthorized("Reduction.Replayed");
        }

        await tx.CommitAsync(ct);
        return Result.Success;
    }

    public async Task<ErrorOr<Success>> ReceiveReservationAsync(
        ReductionReservationV1 c,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var entered = await projection.EnterAsync(c.AccountId, c.RoutingShopId, ct);
        if (entered.IsError)
        {
            return entered.Errors;
        }

        if (!await projection.ConsumeAsync(proof, ct))
        {
            return Error.Unauthorized("Reduction.Replayed");
        }

        var prior = await PriorReceiptAsync(c, c.Phase, ct);
        if (prior is not null)
        {
            if (prior.Digest != proof.Digest
                    || prior.EventId != c.EventId)
            {
                return Error.Conflict("Reduction.CommandMismatch");
            }

            var statementAt = transportClock.GetUtcNow();
            await db.Set<Intelibill.Infrastructure.Data.Records.EntitlementOutboxRecord>()
                .Where(
                    row => row.AccountId == c.AccountId
                    && row.ShopId == c.RoutingShopId
                    && row.EventId == prior.EventId
                    && row.Status == "DeadLetter")
                .ExecuteUpdateAsync(
                    setters => setters
                .SetProperty(row => row.Status, "Pending")
                .SetProperty(row => row.Attempts, 0)
                .SetProperty(row => row.NextAttemptAt, statementAt)
                .SetProperty(row => row.LastFailure, (System.String?)null),
                    ct);
        }
        else
        {
            var decided = await DecideAsync(c, body, proof, ct);
            if (decided.IsError)
            {
                return decided.Errors;
            }
        }

        if (transportClock.GetUtcNow() >= proof.ExpiresAt)
        {
            return Error.Unauthorized("Reduction.Replayed");
        }

        await tx.CommitAsync(ct);
        return Result.Success;
    }

    private async Task<bool> SaveManifestPageAsync(
        ReductionManifestPageV1 p,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct)
    {
        var mismatch = await db.Set<ReductionManifestPageRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (((persistedRow.AccountId == p.AccountId
                && persistedRow.ScheduleId == p.ScheduleId)
                && persistedRow.Generation == p.Generation)
                && (((((((persistedRow.OrderId != p.OrderId
                || persistedRow.TermId != p.TermId)
                || persistedRow.PageCount != p.PageCount)
                || persistedRow.TotalSourceShops != p.TotalSourceShops)
                || persistedRow.RetainedShopCount != p.RetainedShopCount)
                || persistedRow.SourceBindingDigest != p.SourceBindingDigest)
                || persistedRow.RetainedBindingDigest != p.RetainedBindingDigest))))
            .AnyAsync(ct);
        if (mismatch)
        {
            return false;
        }
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        var inserted = await db.Database.ExecuteSqlAsync(
                $"""
                                    INSERT INTO public.reduction_manifest_pages
                                        (account_id, schedule_id, generation, page_index, page_count, event_id, order_id, term_id,
                                         total_source_shops, retained_shop_count, source_binding_digest, retained_binding_digest,
                                         expires_at, digest, payload, assertion, public_key)
                                    VALUES ({p.AccountId}, {p.ScheduleId}, {p.Generation}, {p.PageIndex}, {p.PageCount}, {p.EventId},
                                        {p.OrderId}, {p.TermId}, {p.TotalSourceShops}, {p.RetainedShopCount}, {p.SourceBindingDigest},
                                        {p.RetainedBindingDigest}, {p.ExpiresAt}, {proof.Digest}, {body}, {proof.Assertion},
                                            {proof.PublicKey})
                                    ON CONFLICT DO NOTHING
                                    """,
                ct);
        if (inserted != 1)
        {
            return false;
        }
        // Raw SQL reason: Multi-array UNNEST binds corresponding rows in one atomic statement without widening the existing snapshot.
        await db.Database.ExecuteSqlAsync(
                $"""
                                    INSERT INTO public.reduction_manifest_shops
                                        (account_id, schedule_id, generation, page_index, shop_id, affiliation_request_id, retained,
                                         expected_active_members, expected_seat_hash)
                                    SELECT {p.AccountId}, {p.ScheduleId}, {p.Generation}, {p.PageIndex}, shop_id, affiliation_id, retained,
                                        active_members, seat_hash
                                    FROM unnest(
                                        {p.Shops
            .Select(s => s.ShopId).ToArray()},
                                        {p.Shops
            .Select(s => s.AffiliationRequestId).ToArray()},
                                        {p.Shops
            .Select(s => s.Retained).ToArray()},
                                        {p.Shops
            .Select(s => s.ExpectedActiveMembers).ToArray()},
                                        {p.Shops
            .Select(s => s.ExpectedSeatHash).ToArray()})
                                        AS s(shop_id, affiliation_id, retained, active_members, seat_hash)
                                    """,
                ct);
        return true;
    }

    private Task<int> CountManifestPagesAsync(ReductionReservationV1 c, CancellationToken ct)
    {
        return db.Set<ReductionManifestPageRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == c.AccountId
                && persistedRow.ScheduleId == c.ScheduleId)
                && persistedRow.Generation == c.Generation))
            .CountAsync(ct);
    }

    private async Task<ErrorOr<Success>> DecideAsync(
        ReductionReservationV1 c,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct)
    {
        var pages = await CountManifestPagesAsync(c, ct);
        if (pages < c.PageCount)
        {
            return LicenceErrors.Busy;
        }

        var manifest = await ManifestRows(c)
            .ToArrayAsync(ct);
        var live = await LiveFenceRows(c)
            .ToArrayAsync(ct);
        var sourceRevision = await SourceRevisionRows(c)
            .SingleAsync(ct);
        var fenceHash = ComputeSemanticFenceHash(live);
        var now = EntitlementSnapshotsV1.Instant(businessClock);
        var (outcome, reason, conflicts) = await EvaluateAsync(c, manifest, live, (sourceRevision, fenceHash), now, ct);
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        var inserted = await db.Database.ExecuteSqlAsync(
                $"""
                                    INSERT INTO public.reduction_reservation_receipts
                                        (account_id, term_id, schedule_id, order_id, generation, event_id, phase, expires_at,
                                         digest, fence_hash, outcome, reason, command, assertion, public_key)
                                    VALUES ({c.AccountId}, {c.TermId}, {c.ScheduleId}, {c.OrderId}, {c.Generation}, {c.EventId}, {c.Phase},
                                        {c.ExpiresAt}, {proof.Digest}, {fenceHash}, {outcome}, {reason}, {body}, {proof.Assertion},
                                            {proof.PublicKey})
                                    ON CONFLICT DO NOTHING
                                    """,
                ct);
        if (inserted != 1)
        {
            return Error.Conflict("Reduction.CommandMismatch");
        }

        if (outcome == "Applied")
        {
            // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
            await db.Database.ExecuteSqlAsync(
                    $"""
                                        INSERT INTO public.applied_shop_reductions
                                            (shop_id, account_id, predecessor_term_id, successor_term_id, affiliation_id, schedule_id,
                                             generation, applied_event, members, starts_at, paid_through)
                                        SELECT shop_id, {c.AccountId}, {c.TermId}, {c.SuccessorTermId}, affiliation_request_id,
                                            {c.ScheduleId},
                                            {c.Generation}, {c.EventId}, {c.TargetMembers}, {c.PriorPaidThrough}, {c.SuccessorEndsAt}
                                        FROM public.reduction_manifest_shops
                                        WHERE account_id = {c.AccountId} AND schedule_id = {c.ScheduleId}
                                            AND generation = {c.Generation} AND retained
                                        """,
                    ct);
        }

        var ack = CreateReceipt(c, proof, outcome, reason, conflicts);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(ack, EntitlementSnapshotsV1.Json);
        await new LeasedHttpOutbox(db).AppendAsync(
                c.EventId,
                c.AccountId,
                c.RoutingShopId,
                ReductionTransportV1.ReceiptKind,
                bytes,
                SignedServiceAssertion.Digest(bytes),
                EntitlementSnapshotsV1.Instant(transportClock),
                ct);
        if (auditRecorder is not null)
        {
            using var auditScope = auditActorScope?.UseService("licensing");
            auditRecorder.Stage(CreateReservationAudit(c, outcome, reason));
            await db.SaveChangesAsync(ct);
        }

        return Result.Success;
    }

    private async Task<(string Outcome, string? Reason, ReductionReceiptConflictV1[]? Conflicts)> EvaluateAsync(
        ReductionReservationV1 c, ManifestShopRow[] manifest, FenceShopRow[] live,
        (long SourceRevision, string? FenceHash) evidence, DateTimeOffset now, CancellationToken ct)
    {
        var (sourceRevision, fenceHash) = evidence;
        if (now < c.PriorPaidThrough || now >= c.SuccessorEndsAt)
        {
            return ("NeedsReview", "ReservationExpired", null);
        }

        if (now >= c.ExpiresAt || businessClock.GetUtcNow() >= c.ExpiresAt)
        {
            return ("NeedsResolution", "ReservationExpired", null);
        }

        if (await AlreadyAppliedAsync(c, ct) || !SourceMatches(c, manifest, live, sourceRevision))
        {
            return ("NeedsReview", "SourceChanged", null);
        }

        var liveByShop = live.ToDictionary(r => r.ShopId);
        var conflicts = manifest.Where(m => m.Retained)
            .Select(m => (Shop: m, Live: liveByShop[m.ShopId]))
            .Where(pair => pair.Live.ActiveMembers <= 0 || pair.Live.ActiveMembers > c.TargetMembers)
            .Take(CapacityReductionsV1.MaxInlineConflicts)
            .Select(pair => new ReductionReceiptConflictV1(pair.Shop.ShopId,
                pair.Live.ActiveMembers > c.TargetMembers ? "MemberCapacityExceeded" : "NoActiveMembers",
                pair.Live.ActiveMembers, c.TargetMembers))
            .ToArray();
        if (conflicts.Length > 0)
        {
            return ("NeedsResolution", "MemberCapacityExceeded", conflicts);
        }

        if (c.Phase == ReductionTransportV1.ReserveKind)
        {
            return await HasActiveConflictAsync(c, now, ct)
                ? ("NeedsResolution", "ReservationBusy", null)
                : ("Reserved", null, null);
        }

        var reserved = await PriorReceiptAsync(c, ReductionTransportV1.ReserveKind, ct);
        if (reserved is not { Outcome: "Reserved" } || reserved.Digest != c.ReservationDigest ||
            JsonSerializer.Deserialize<ReductionReservationV1>(reserved.Command, EntitlementSnapshotsV1.Json) !=
                (c with { EventId = reserved.EventId, Phase = ReductionTransportV1.ReserveKind, ReservationDigest = null }))
        {
            return ("NeedsReview", "ReservationChanged", null);
        }

        return reserved.FenceHash == fenceHash
            ? ("Applied", null, null)
            : ("NeedsResolution", "ReservationChanged", null);
    }

    private Task<bool> AlreadyAppliedAsync(
        ReductionReservationV1 c,
        CancellationToken ct) =>
        db.Set<ReductionReservationReceiptRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.AccountId == c.AccountId
            && persistedRow.TermId == c.TermId)
            && persistedRow.Outcome == "Applied"))
        .AnyAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private Task<bool> HasActiveConflictAsync(ReductionReservationV1 c, DateTimeOffset now, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.reduction_reservation_receipts r
                WHERE r.account_id = {c.AccountId} AND r.term_id = {c.TermId}
                    AND r.phase = 'ReductionReserve' AND r.outcome = 'Reserved' AND r.expires_at > {now}
                    AND NOT (r.schedule_id = {c.ScheduleId} AND r.generation = {c.Generation})
                    AND NOT EXISTS (SELECT FROM public.reduction_reservation_receipts x
                        WHERE x.account_id = r.account_id AND x.schedule_id = r.schedule_id
                            AND x.generation = r.generation AND x.phase = 'ReductionConsume'))
                OR EXISTS (SELECT FROM public.capacity_reservation_receipts r
                    WHERE r.account_id = {c.AccountId} AND r.term_id = {c.TermId}
                        AND r.phase = 'CapacityReserve' AND r.outcome = 'Reserved' AND r.expires_at > {now}
                        AND NOT EXISTS (SELECT FROM public.capacity_reservation_receipts x
                            WHERE x.account_id = r.account_id AND x.order_id = r.order_id
                                AND x.phase = 'CapacityConsume')) AS "Value"
            """).SingleAsync(ct);

    private Task<PriorReceipt?> PriorReceiptAsync(
        ReductionReservationV1 c,
        string phase,
        CancellationToken ct) =>
        db.Set<ReductionReservationReceiptRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (((persistedRow.AccountId == c.AccountId
            && persistedRow.ScheduleId == c.ScheduleId)
            && persistedRow.Generation == c.Generation)
            && persistedRow.Phase == phase))
        .Select(
            persistedRow => new PriorReceipt(
            persistedRow.EventId,
            persistedRow.Digest,
            persistedRow.FenceHash,
            persistedRow.Outcome,
            persistedRow.Command))
        .SingleOrDefaultAsync(ct);

}
