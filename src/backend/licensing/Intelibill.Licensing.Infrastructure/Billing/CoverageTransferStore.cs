using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Billing;

/// <summary>
/// SQL-owned transfer proposals. A request freezes the named shop, both accounts, the treatment and digests of each
/// side's independent subscription and permit evidence; it writes no coverage, affiliation, grant or payment fact.
/// </summary>
internal sealed partial class CoverageTransferStore(
    LicensingDbContext db,
    ICapacityChangeQuoteStore terms,
    TimeProvider deliveryClock,
    [FromKeyedServices(CheckoutOrdersV1.Policy)] TimeProvider clock) : ICoverageTransferStore, ICoverageTransferReviewStore
{
    public async Task<ErrorOr<CoverageTransferPreviewV1>> PreviewAsync(Guid source, Guid term, Guid actor,
        PreviewCoverageTransferV1 query, CancellationToken ct)
    {
        var now = EntitlementSnapshotsV1.Instant(clock);
        var facts = await ReadSourceAsync((source, term), actor, query.DestinationAccountId, query.ShopId, now, ct);
        if (facts.IsError)
        {
            return facts.Errors;
        }

        var f = facts.Value;
        if (query.CutoverAt is { } cutover && (cutover <= now || cutover >= f.PaidThroughAt))
        {
            return Errors.Coverage.TransferInvalid;
        }

        return new CoverageTransferPreviewV1(source, query.DestinationAccountId, term, f.Shop.ShopId, f.Shop.Name,
            f.Shop.RequestId, f.PaidThroughAt, f.Owner.Revision, f.PreviewDigest, query.Treatment, query.CutoverAt,
            f.Permits.OutstandingCount, f.Permits.ValidUntil, f.Permits.LastContactAt, now, true,
            CoverageTransfersV1.DisconnectedQueuesNotice, Expiry(now, query.CutoverAt, f.PaidThroughAt));
    }

    public async Task<ErrorOr<CoverageTransferV1>> RequestAsync(
        Guid source,
        Guid term,
        Guid actor,
        RequestCoverageTransferV1 command,
        CancellationToken ct)
    {
        var now = EntitlementSnapshotsV1.Instant(clock);
        var reason = CoverageTransfersV1.NormalizeReason(command.Reason)!;
        var hash = CheckoutOrdersV1.Digest("coverage-transfer-request/1", source, term, command with { Reason = reason });
        if (await LookupRequestAsync(source, actor, command.OperationKey, ct) is { } prior)
        {
            if (!prior.Matches(await OwnerAsync(source, actor, ct)))
            {
                return Errors.Coverage.TransferAuthorityChanged;
            }

            return prior.Hash == hash ? await ViewAsync(prior.Id, source, actor, now, ct) : Errors.Billing.OperationPayloadMismatch;
        }

        var facts = await ReadSourceAsync((source, term), actor, command.DestinationAccountId, command.ShopId, now, ct);
        if (facts.IsError)
        {
            return facts.Errors;
        }

        var f = facts.Value;
        if (HasSourceChanged(f, command))
        {
            return Errors.Coverage.TransferChanged;
        }

        if (command.CutoverAt is { } cutover
                && (cutover <= now
                || cutover >= f.PaidThroughAt))
        {
            return Errors.Coverage.TransferInvalid;
        }

        var expires = Expiry(now, command.CutoverAt, f.PaidThroughAt);
        if (expires <= now)
        {
            return Errors.Coverage.TransferChanged;
        }

        await RetireObsoleteAsync(source, command.ShopId, now, ct);
        var id = Guid.NewGuid();
        var revision = await NextRevisionAsync(source, command.ShopId, ct);
        var digest = CoverageTransfersV1.TermsDigest(
                id,
                revision,
                source,
                command.DestinationAccountId,
                command.ShopId,
                f.Shop.RequestId,
                term,
                command.Treatment,
                command.CutoverAt,
                f.PaidThroughAt,
                f.PreviewDigest,
                f.PermitDigest,
                expires);
        var inserted = await InsertAsync(
                (id, revision),
                (source, term, actor),
                (command, reason, hash, digest),
                f,
                (now, expires),
                ct);
        if (inserted != 1)
        {
            return Errors.Coverage.TransferConflict;
        }

        await db.CoverageTransferFreezeEvidence(id)
            .SingleAsync(ct);
        return await ViewAsync(id, source, actor, now, ct);
    }

    public async Task<ErrorOr<CoverageTransferV1>> RecoverAsync(Guid source, Guid term, Guid actor, Guid key, CancellationToken ct)
    {
        if (await LookupRequestAsync(source, actor, key, ct) is not { } prior || prior.TermId != term)
        {
            return Errors.Coverage.TransferNotFound;
        }

        return prior.Matches(await OwnerAsync(source, actor, ct))
            ? await ViewAsync(prior.Id, source, actor, EntitlementSnapshotsV1.Instant(clock), ct)
            : Errors.Coverage.TransferAuthorityChanged;
    }

    // Seven days, never past the proposed cutover or the source's paid-through boundary. Half-open: gone at the instant.
    private static DateTimeOffset Expiry(DateTimeOffset now, DateTimeOffset? cutover, DateTimeOffset paidThrough)
    {
        var expires = now.AddDays(CoverageTransfersV1.ProposalLifetimeDays);
        if (cutover is { } c && c < expires)
        {
            expires = c;
        }

        return paidThrough < expires ? paidThrough : expires;
    }

    private async Task<ErrorOr<SourceFacts>> ReadSourceAsync(
        (Guid Source, Guid Term) sourceTerm,
        Guid actor,
        Guid destination,
        Guid shopId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var (source, term) = sourceTerm;
        if (await OwnerAsync(source, actor, ct) is not { } owner)
        {
            return Errors.Coverage.TransferPurposeDenied;
        }

        var exists = await db.CoverageTransferAccountExists(destination)
            .AsNoTracking()
            .Select(persistedRow => (bool)persistedRow.Value!)
            .SingleAsync(ct);
        if (!exists)
        {
            return Errors.Coverage.TransferInvalid;
        }

        var live = await terms.SourceAsync(source, term, now, ct);
        if (live is not { Basis: "Paid", Suspended: false, Closed: false, Superseded: false }
                || now >= live.EndsAt)
        {
            return Errors.Coverage.TransferNotFound;
        }

        if (live.Shops.SingleOrDefault(s => s.ShopId == shopId) is not { } shop)
        {
            return Errors.Coverage.TransferChanged;
        }
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var row = await db.Database.SqlQuery<Frozen>(
                $"""
                            SELECT public.term_effective_paid_through({source}, {term}) AS paid_through_at,
                                public.coverage_transfer_evidence_digest({source}, {destination}) AS evidence_digest,
                                public.transfer_funding_digest({source}, {term}, {shop.ShopId}, {shop.RequestId}) AS funding_digest,
                                public.coverage_transfer_permit_digest({source}, {shop.ShopId}, {shop.RequestId}, {now}) AS permit_digest,
                                (SELECT name FROM public.billing_accounts WHERE id = {source}) AS source_name
                            """)
            .SingleAsync(ct);
        if (row.PaidThroughAt is not { } paidThrough
                || paidThrough <= now
                || row.SourceName is null
                || row.FundingDigest is null)
        {
            return Errors.Coverage.TransferNotFound;
        }
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var permits = await db.Database.SqlQuery<PermitObservation>(
                $"""
                            SELECT max(valid_until) FILTER (WHERE valid_until > {now}) AS valid_until, max(observed_at) AS last_contact_at,
                                (count(*) FILTER (WHERE valid_until > {now}))::int AS outstanding_count
                            FROM public.offline_device_observations
                            WHERE account_id = {source} AND shop_id = {shop.ShopId} AND affiliation_request_id = {shop.RequestId}
                            """)
            .SingleAsync(ct);
        return new SourceFacts(
                owner,
                shop,
                paidThrough,
                row.EvidenceDigest,
                row.FundingDigest,
                row.PermitDigest,
                row.SourceName,
                permits);
    }

    // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
    private Task<int> InsertAsync(
        (Guid Id, long Revision) proposal,
        (Guid Source, Guid Term, Guid Actor) origin,
        (RequestCoverageTransferV1 C, string Reason, string Hash, string Digest) submission,
        SourceFacts f,
        (DateTimeOffset Now, DateTimeOffset Expires) validity,
        CancellationToken ct)
    {
        var (id, revision) = proposal;
        var (source, term, actor) = origin;
        var (c, reason, hash, digest) = submission;
        var (now, expires) = validity;
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.coverage_transfer_proposals (
                transfer_id, proposal_revision, source_account_id, source_account_name, destination_account_id,
                source_term_id, shop_id, shop_name, source_affiliation_id, treatment, cutover_at, source_paid_through_at,
                observed_permit_count, observed_permit_deadline, last_contact_at, observed_at, permit_digest,
                evidence_digest, funding_digest, terms_digest, request_reason, requester_id, requester_member_id, requester_revision,
                operation_key, request_hash, created_at, expires_at, state)
            VALUES ({id}, {revision}, {source}, {f.SourceName}, {c.DestinationAccountId}, {term}, {f.Shop.ShopId},
                {f.Shop.Name}, {f.Shop.RequestId}, {c.Treatment}, {c.CutoverAt}::timestamptz, {f.PaidThroughAt},
                {f.Permits.OutstandingCount}, {f.Permits.ValidUntil}::timestamptz, {f.Permits.LastContactAt}::timestamptz,
                {now}, {f.PermitDigest}, {f.EvidenceDigest}, {f.FundingDigest},
                    {digest}, {reason}, {actor}, {f.Owner.Id}, {f.Owner.Revision},
                {c.OperationKey}, {hash}, {now}, {expires}, 'Open')
            ON CONFLICT DO NOTHING
            """, ct);
    }

    // An expired or stale open proposal must not hold the named shop's single open slot forever.
    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private Task<int> RetireObsoleteAsync(Guid source, Guid shop, DateTimeOffset now, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            UPDATE public.coverage_transfer_proposals p
            SET state = 'Retired', retired_reason = public.coverage_transfer_blocker(p.transfer_id, {now}), retired_at = {now}
            WHERE p.source_account_id = {source} AND p.shop_id = {shop} AND p.state = 'Open'
                AND NOT EXISTS (SELECT FROM public.coverage_transfer_approvals a WHERE a.transfer_id=p.transfer_id
                    AND NOT EXISTS (SELECT FROM public.coverage_transfer_progress e WHERE e.transfer_id=a.transfer_id
                        AND e.state IN ('NeedsReview','PendingActivation')))
                AND public.coverage_transfer_blocker(p.transfer_id, {now}) IS NOT NULL
            """, ct);

    private Task<long> NextRevisionAsync(Guid source, Guid shop, CancellationToken ct) =>
        db.SelectScalar(
            () => (((
        from persistedRow202 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageTransferProposalRecord>()
        .AsNoTracking()
        where ((persistedRow202.SourceAccountId == source)
            && (persistedRow202.ShopId == shop))
        select (long?)persistedRow202.ProposalRevision).Max() ?? 0) + 1))
        .SingleAsync(ct);

    private Task<PriorRequest?> LookupRequestAsync(
        Guid source,
        Guid actor,
        Guid key,
        CancellationToken ct) =>
        db.Set<CoverageTransferProposalRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.SourceAccountId == source
            && persistedRow.RequesterId == actor)
            && persistedRow.OperationKey == key))
        .Select(
            persistedRow => new PriorRequest(
            persistedRow.TransferId,
            persistedRow.RequestHash,
            persistedRow.SourceTermId,
            persistedRow.RequesterMemberId,
            (long)persistedRow.RequesterRevision))
        .SingleOrDefaultAsync(ct);

    private Task<LiveOwner?> OwnerAsync(
        Guid account,
        Guid actor,
        CancellationToken ct) =>
        db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
        .AsNoTracking()
        .Where(
            persistedRow => (((persistedRow.AccountId == account
            && persistedRow.MerchantUserId == actor)
            && persistedRow.Role == (Intelibill.Licensing.Domain.Entities.BillingAccountRole)(1))
            && persistedRow.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)(1)))
        .Select(persistedRow => new LiveOwner(persistedRow.Id, (long)persistedRow.Revision))
        .SingleOrDefaultAsync(ct);

    private sealed record LiveOwner(Guid Id, long Revision);
    private sealed record PriorRequest(Guid Id, string Hash, Guid TermId, Guid RequesterMemberId, long RequesterRevision)
    {
        internal bool Matches(LiveOwner? owner) => owner?.Id == RequesterMemberId && owner.Revision == RequesterRevision;
    }
    private sealed record Frozen(
        DateTimeOffset? PaidThroughAt,
        string EvidenceDigest,
        string? FundingDigest,
        string PermitDigest,
        string? SourceName);
    private sealed record PermitObservation(DateTimeOffset? ValidUntil, DateTimeOffset? LastContactAt, int OutstandingCount);
    private static bool HasSourceChanged(SourceFacts f, RequestCoverageTransferV1 command) =>
        f.Shop.RequestId != command.ExpectedSourceAffiliationId
        || f.PaidThroughAt != command.ExpectedSourcePaidThroughAt
        || f.Owner.Revision != command.ExpectedSourceOwnerRevision
        || f.PreviewDigest != command.ExpectedEvidenceDigest;

    private sealed record SourceFacts(LiveOwner Owner, CapacityChangeSourceShop Shop, DateTimeOffset PaidThroughAt,
        string EvidenceDigest, string FundingDigest, string PermitDigest, string SourceName, PermitObservation Permits)
    {
        public string PreviewDigest => CheckoutOrdersV1.Digest("coverage-transfer-allocation/1", EvidenceDigest, FundingDigest);
    }
}
