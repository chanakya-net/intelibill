using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Text.Json;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Grants;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

/// <summary>
/// Owns the exception and approval workflows. Every update names the state it leaves, so an exception moves only
/// AwaitingConsents -> ReadyForReview -> Preparing -> Consuming -> Applied (Preparing -> Aborting; any open state ->
/// Refused or Blocked) and an approval only Preparing -> Consuming -> Applied (Preparing -> Aborting -> Aborted;
/// Refused); consent, revoke, consume and abort events are written once, while still null.
/// </summary>
internal sealed partial class CoverageExceptionAcknowledgements(
    LicensingDbContext db,
    ICapacityChangeQuoteStore terms,
    ComplimentaryGrantStore grants,
    EntitlementPublisher publisher,
    [FromKeyedServices(CheckoutOrdersV1.Policy)] TimeProvider businessClock,
    TimeProvider deliveryClock)
{

    internal async Task<bool> ApplyConsentAsync(CoverageReplacementExceptionConsentV1 c, CancellationToken ct)
    {
        var now = EntitlementSnapshotsV1.Instant(businessClock);
        var row = await db.Set<CoverageReplacementExceptionRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (((((((((persistedRow.AccountId == c.AccountId
                && persistedRow.ExceptionId == c.ExceptionId)
                && persistedRow.TermId == c.TermId)
                && persistedRow.ProposalRevision == c.ProposalRevision)
                && persistedRow.TermsDigest == c.TermsDigest)
                && persistedRow.MemberAllowance == c.MemberAllowance)
                && persistedRow.RequestedEarlyStartAt == c.RequestedEarlyStartAt)
                && persistedRow.PaidCutoverAt == c.PaidCutoverAt)
                && persistedRow.NormalRenewalAt == c.NormalRenewalAt)
                && persistedRow.OverlapDisposition == c.OverlapDisposition))
            .Select(
                persistedRow => new ExceptionConsentRow(
                persistedRow.ExceptionId,
                persistedRow.AccountId,
                persistedRow.TermId,
                (long)persistedRow.ProposalRevision,
                persistedRow.TermsDigest,
                persistedRow.OutgoingShopId,
                persistedRow.OutgoingAffiliationId,
                persistedRow.IncomingShopId,
                persistedRow.IncomingAffiliationId,
                (int)persistedRow.MemberAllowance,
                persistedRow.RequestedEarlyStartAt,
                persistedRow.PaidCutoverAt,
                persistedRow.NormalRenewalAt,
                persistedRow.OverlapDisposition,
                persistedRow.CreatedAt,
                persistedRow.ExpiresAt,
                persistedRow.SourceHash,
                persistedRow.State,
                (Guid?)persistedRow.OutgoingConsentEvent,
                (Guid?)persistedRow.OutgoingRevokeEvent,
                (Guid?)persistedRow.IncomingConsentEvent,
                (Guid?)persistedRow.IncomingRevokeEvent))
            .SingleOrDefaultAsync(ct);
        if (row is null
                || c.RecordedAt < row.CreatedAt
                || c.RecordedAt > now
                || (c.Kind != "Revoked"
                && (c.RecordedAt >= row.ExpiresAt
                || c.RecordedAt >= row.PaidCutoverAt)))
        {
            return false;
        }

        var isOutgoing = c.Leg == CoverageReplacementExceptionsV1.OutgoingLeg;
        var expectedShop = isOutgoing ? row.OutgoingShopId : row.IncomingShopId;
        var expectedAff = isOutgoing ? row.OutgoingAffiliationId : row.IncomingAffiliationId;
        if (c.ShopId != expectedShop
                || c.AffiliationRequestId != expectedAff)
        {
            return false;
        }

        if (row.State is "Applied" or "Refused" or "Blocked" or "Consuming" or "Aborting")
        {
            return true;
        }

        return c.Kind == "Revoked" ? await ApplyRevocationAsync(
            row,
            c,
            isOutgoing,
            now,
            ct) : await ApplyAcceptanceAsync(row, c, isOutgoing, now, ct);
    }

    private async Task<bool> ApplyRevocationAsync(
        ExceptionConsentRow row,
        CoverageReplacementExceptionConsentV1 c,
        bool isOutgoing,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (row.State == "Preparing")
        {
            return await AbortPreparingForRevocationAsync(row, c, isOutgoing, now, ct);
        }

        var updated = isOutgoing ? await db.Set<CoverageReplacementExceptionRecord>()
            .Where(
                persistedRow => (((persistedRow.AccountId == row.AccountId
                && persistedRow.ExceptionId == row.ExceptionId)
                && persistedRow.OutgoingRevokeEvent == null)
                && new[] { "AwaitingConsents", "ReadyForReview" }.Contains(persistedRow.State)))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.OutgoingRevokeEvent, c.EventId)
            .SetProperty(persistedRow => persistedRow.State, "Blocked")
            .SetProperty(persistedRow => persistedRow.Reason, "ConsentRevoked"),
                ct) : await db.Set<CoverageReplacementExceptionRecord>()
            .Where(
                persistedRow => (((persistedRow.AccountId == row.AccountId
                && persistedRow.ExceptionId == row.ExceptionId)
                && persistedRow.IncomingRevokeEvent == null)
                && new[] { "AwaitingConsents", "ReadyForReview" }.Contains(persistedRow.State)))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.IncomingRevokeEvent, c.EventId)
            .SetProperty(persistedRow => persistedRow.State, "Blocked")
            .SetProperty(persistedRow => persistedRow.Reason, "ConsentRevoked"),
                ct);
        return updated == 1;
    }

    private async Task<bool> AbortPreparingForRevocationAsync(
        ExceptionConsentRow row,
        CoverageReplacementExceptionConsentV1 c,
        bool isOutgoing,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var prep = await (
            from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionApprovalRecord>()
            .AsNoTracking()
            from m in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.EntitlementMessageRecord>()
            .AsNoTracking()
            .Where(m => ((m.AccountId == a.AccountId)
                && (m.EventId == a.PrepareEvent)))
            where (((a.AccountId == row.AccountId)
                && (a.ExceptionId == row.ExceptionId))
                && (a.State == "Preparing"))
            select new PrepareMsg(a.ApprovalId, m.Payload))
            .SingleOrDefaultAsync(ct);
        if (prep is null)
        {
            return true;
        }

        var cmd = JsonSerializer.Deserialize<CoverageExceptionCommandV1>(prep.Payload, EntitlementSnapshotsV1.Json)!;
        var abortEventId = await QueueCommandAsync(
                cmd with
                {
                    EventId = Guid.NewGuid(),
                    Phase = CoverageReplacementExceptionsV1.AbortKind,
                    PrepareDigest = null,
                    ExpectedMerchantPermitDigest = null,
                },
                ct);
        await db.Set<CoverageReplacementExceptionApprovalRecord>()
            .Where(
                persistedRow => ((persistedRow.AccountId == row.AccountId
                && persistedRow.ApprovalId == prep.ApprovalId)
                && persistedRow.State == "Preparing"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, "Aborting")
            .SetProperty(persistedRow => persistedRow.OutcomeReason, "ConsentRevoked")
            .SetProperty(persistedRow => persistedRow.AbortEvent, abortEventId),
                ct);
        var updated = isOutgoing ? await db.Set<CoverageReplacementExceptionRecord>()
            .Where(
                persistedRow => (((persistedRow.AccountId == row.AccountId
                && persistedRow.ExceptionId == row.ExceptionId)
                && persistedRow.State == "Preparing")
                && persistedRow.OutgoingRevokeEvent == null))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.OutgoingRevokeEvent, c.EventId)
            .SetProperty(persistedRow => persistedRow.State, "Aborting")
            .SetProperty(persistedRow => persistedRow.Reason, "ConsentRevoked"),
                ct) : await db.Set<CoverageReplacementExceptionRecord>()
            .Where(
                persistedRow => (((persistedRow.AccountId == row.AccountId
                && persistedRow.ExceptionId == row.ExceptionId)
                && persistedRow.State == "Preparing")
                && persistedRow.IncomingRevokeEvent == null))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.IncomingRevokeEvent, c.EventId)
            .SetProperty(persistedRow => persistedRow.State, "Aborting")
            .SetProperty(persistedRow => persistedRow.Reason, "ConsentRevoked"),
                ct);
        return updated == 1
                && now <= row.NormalRenewalAt;
    }

    private async Task<bool> ApplyAcceptanceAsync(
        ExceptionConsentRow row,
        CoverageReplacementExceptionConsentV1 c,
        bool isOutgoing,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (row.State is not ("AwaitingConsents" or "ReadyForReview"))
        {
            return false;
        }

        if (!isOutgoing
                && c.ActiveMembers > row.MemberAllowance)
        {
            return false;
        }

        if (isOutgoing ? row.OutgoingConsentEvent is not null
                || row.OutgoingRevokeEvent is not null : row.IncomingConsentEvent is not null
                || row.IncomingRevokeEvent is not null)
        {
            return false;
        }

        var bothConsented = isOutgoing ? row.IncomingConsentEvent is not null : row.OutgoingConsentEvent is not null;
        var nextState = "AwaitingConsents";
        string? blockReason = null;
        if (bothConsented)
        {
            var source = await terms.SourceAsync(row.AccountId, row.TermId, now, ct);
            var stale = await db.CoverageExceptionStale(row.ExceptionId, now)
                .AsNoTracking()
                .Select(persistedRow => (bool)persistedRow.Value!)
                .SingleAsync(ct);
            var valid = !stale
                    && source is { Closed: false, Superseded: false, Suspended: false }
                    && source.Hash() == row.SourceHash;
            nextState = valid ? "ReadyForReview" : "Blocked";
            blockReason = valid ? null : "SourceChanged";
        }

        var updated = isOutgoing ? await db.Set<CoverageReplacementExceptionRecord>()
            .Where(
                persistedRow => (((persistedRow.AccountId == row.AccountId
                && persistedRow.ExceptionId == row.ExceptionId)
                && persistedRow.OutgoingConsentEvent == null)
                && persistedRow.State == "AwaitingConsents"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.OutgoingConsentEvent, c.EventId)
            .SetProperty(persistedRow => persistedRow.OutgoingActorId, c.ActorId)
            .SetProperty(persistedRow => persistedRow.OutgoingAuthorityVersion, c.AuthorityVersion)
            .SetProperty(persistedRow => persistedRow.OutgoingActiveMembers, c.ActiveMembers)
            .SetProperty(persistedRow => persistedRow.OutgoingSeatHash, c.SeatHash)
            .SetProperty(persistedRow => persistedRow.OutgoingConsentedAt, c.RecordedAt)
            .SetProperty(persistedRow => persistedRow.State, nextState)
            .SetProperty(persistedRow => persistedRow.Reason, blockReason),
                ct) : await db.Set<CoverageReplacementExceptionRecord>()
            .Where(
                persistedRow => (((persistedRow.AccountId == row.AccountId
                && persistedRow.ExceptionId == row.ExceptionId)
                && persistedRow.IncomingConsentEvent == null)
                && persistedRow.State == "AwaitingConsents"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.IncomingConsentEvent, c.EventId)
            .SetProperty(persistedRow => persistedRow.IncomingActorId, c.ActorId)
            .SetProperty(persistedRow => persistedRow.IncomingAuthorityVersion, c.AuthorityVersion)
            .SetProperty(persistedRow => persistedRow.IncomingActiveMembers, c.ActiveMembers)
            .SetProperty(persistedRow => persistedRow.IncomingSeatHash, c.SeatHash)
            .SetProperty(persistedRow => persistedRow.IncomingConsentedAt, c.RecordedAt)
            .SetProperty(persistedRow => persistedRow.State, nextState)
            .SetProperty(persistedRow => persistedRow.Reason, blockReason),
                ct);
        return updated == 1;
    }

    private async Task<Guid> QueueCommandAsync(CoverageExceptionCommandV1 command, CancellationToken ct)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(command, EntitlementSnapshotsV1.Json);
        await new LeasedHttpOutbox(db).AppendAsync(command.EventId, command.AccountId, command.OutgoingShopId,
            command.Phase, payload, SignedServiceAssertion.Digest(payload),
            EntitlementSnapshotsV1.Instant(deliveryClock), ct);
        return command.EventId;
    }

    private sealed record ExceptionConsentRow(
        Guid ExceptionId, Guid AccountId, Guid TermId, long ProposalRevision, string TermsDigest,
        Guid OutgoingShopId, Guid OutgoingAffiliationId, Guid IncomingShopId, Guid IncomingAffiliationId,
        int MemberAllowance, DateTimeOffset RequestedEarlyStartAt, DateTimeOffset PaidCutoverAt,
        DateTimeOffset NormalRenewalAt, string OverlapDisposition, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
        string SourceHash, string State, Guid? OutgoingConsentEvent, Guid? OutgoingRevokeEvent,
        Guid? IncomingConsentEvent, Guid? IncomingRevokeEvent);

    private sealed record PrepareMsg(Guid ApprovalId, byte[] Payload);
}
