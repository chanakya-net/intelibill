using Intelibill.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using System.Data;
using System.Globalization;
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

namespace Intelibill.Infrastructure.Licensing;

internal sealed partial class MerchantCoverageExceptionReceiver(
    ApplicationDbContext db,
    EntitlementProjectionStore projection,
    ShopLicenceFence fence,
    TimeProvider transportClock,
    [FromKeyedServices(ShopTrialsV1.DeliverySection)] TimeProvider businessClock,
    IAuditRecorder? auditRecorder = null,
    IAuditActorScope? auditActorScope = null)
    : ICoverageExceptionReceiver
{

    public async Task<ErrorOr<Success>> ReceiveAsync(
        CoverageExceptionCommandV1 c,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await db.SetLockTimeoutAsync(LockWait.Brief, ct);
        await db.SetLocalConfigsAsync(
                [
                ("app.active_shop_id", c.OutgoingShopId.ToString("D")),
                ("app.entitlement_account_id", c.AccountId.ToString("D"))],
                ct);
        var entered = await fence.EnterDualProjectionAsync(c.AccountId, c.OutgoingShopId, c.IncomingShopId, ct);
        if (entered.IsError)
        {
            return entered.Errors;
        }

        if (!await projection.ConsumeAsync(proof, ct))
        {
            return Error.Unauthorized("Coverage.ExceptionReplayed");
        }

        var prior = await PriorAsync(c.ExceptionId, c.Generation, c.Phase, ct);
        if (prior is not null)
        {
            if (prior.EventId != c.EventId
                    || prior.Digest != proof.Digest)
            {
                return Error.Conflict("Coverage.ExceptionCommandMismatch");
            }

            var statementAt = transportClock.GetUtcNow();
            await db.Set<Intelibill.Infrastructure.Data.Records.EntitlementOutboxRecord>()
                .Where(
                    row => row.AccountId == c.AccountId
                    && row.ShopId == c.OutgoingShopId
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
        else if (!await DecideAsync(c, body, proof, ct))
        {
            return Error.Conflict("Coverage.ExceptionCommandMismatch");
        }

        if (transportClock.GetUtcNow() >= proof.ExpiresAt)
        {
            return Error.Unauthorized("Coverage.ExceptionReplayed");
        }

        await tx.CommitAsync(ct);
        return Result.Success;
    }

    private async Task<bool> DecideAsync(
        CoverageExceptionCommandV1 c,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct)
    {
        var now = EntitlementSnapshotsV1.Instant(businessClock);
        var inspect = await InspectFenceAsync(c, now, ct);
        if (inspect is null)
        {
            return false;
        }

        var (outcome, reason) = await EvaluateAsync(c, inspect, now, ct);
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        var inserted = await db.Database.ExecuteSqlAsync(
                $"""
                            INSERT INTO public.merchant_coverage_exception_decisions (
                                event_id, exception_id, approval_id, generation, phase, account_id, term_id,
                                outgoing_shop_id, outgoing_affiliation_id, incoming_shop_id, incoming_affiliation_id,
                                requested_early_start_at, paid_cutover_at, normal_renewal_at, overlap_disposition,
                                member_allowance, expires_at, digest, permit_count, max_permit_valid_until,
                                permit_digest, fence_hash, outcome, reason, command, assertion, public_key, recorded_at)
                            VALUES ({c.EventId}, {c.ExceptionId}, {c.ApprovalId}, {c.Generation}, {c.Phase}, {c.AccountId}, {c.TermId},
                                {c.OutgoingShopId}, {c.OutgoingAffiliationId}, {c.IncomingShopId}, {c.IncomingAffiliationId},
                                {c.RequestedEarlyStartAt}, {c.PaidCutoverAt}, {c.NormalRenewalAt}, {c.OverlapDisposition},
                                {c.MemberAllowance}, {c.ExpiresAt}, {proof.Digest}, {inspect.OutgoingPermitCount},
                                {inspect.MaxPermitValidUntil}::timestamptz, {inspect.PermitDigest}, {inspect.FenceHash},
                                {outcome}, {reason}::text, {body}, {proof.Assertion}, {proof.PublicKey}, {now})
                            ON CONFLICT DO NOTHING
                            """,
                ct);
        if (inserted != 1)
        {
            return false;
        }

        if (outcome == "Consumed")
        {
            {
                var statementRow = CreateMerchantCoverageExceptionCutoffRecordForDecide(c, now);
                await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
                {
                    statementWrite.Add(statementRow);
                    await statementWrite.SaveChangesAsync(ct);
                }
            }
        }

        var bytes = SerializeReceipt(c, proof, inspect, (outcome, reason), now);
        await new LeasedHttpOutbox(db).AppendAsync(
                c.EventId,
                c.AccountId,
                c.OutgoingShopId,
                CoverageReplacementExceptionsV1.ReceiptKind,
                bytes,
                SignedServiceAssertion.Digest(bytes),
                EntitlementSnapshotsV1.Instant(transportClock),
                ct);
        if (auditRecorder is not null)
        {
            using var auditScope = auditActorScope?.UseService("licensing");
            auditRecorder.Stage(DecisionAudit(c, outcome, reason));
            await db.SaveChangesAsync(ct);
        }

        return true;
    }

    private static StagedAuditEvent DecisionAudit(CoverageExceptionCommandV1 c, string outcome, string? reason) =>
        new StagedAuditEvent(
        c.OutgoingShopId,
        AuditActions.LicenceCoverageExceptionDecided,
        AuditCategory.Fact,
        new AuditEntityRef("CoverageException", c.ExceptionId.ToString("D")),
        Summary: new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["eventId"] = c.EventId.ToString("D"),
            ["accountId"] = c.AccountId.ToString("D"),
            ["incomingShopId"] = c.IncomingShopId.ToString("D"),
            ["generation"] = c.Generation.ToString(CultureInfo.InvariantCulture),
            ["phase"] = c.Phase,
            ["outcome"] = outcome,
            ["reason"] = reason,
        });

    private static byte[] SerializeReceipt(
        CoverageExceptionCommandV1 c,
        VerifiedServiceAssertion proof,
        FenceInspection inspect,
        (string Outcome, string? Reason) decision,
        DateTimeOffset now)
    {
        var receipt = new CoverageExceptionReceiptV1(
                CoverageReplacementExceptionsV1.SchemaVersion,
                c.EventId,
                c.Phase,
                c.ExceptionId,
                c.ApprovalId,
                c.Generation,
                c.AccountId,
                c.TermId,
                c.OutgoingShopId,
                proof.Digest,
                decision.Outcome,
                decision.Reason,
                inspect.OutgoingPermitCount,
                inspect.MaxPermitValidUntil,
                inspect.PermitDigest,
                now);
        return JsonSerializer.SerializeToUtf8Bytes(receipt, EntitlementSnapshotsV1.Json);
    }

    private async Task<(string Outcome, string? Reason)> EvaluateAsync(
        CoverageExceptionCommandV1 c,
        FenceInspection f,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var alreadyConsumed = await db.Set<MerchantCoverageExceptionDecisionRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (persistedRow.ExceptionId == c.ExceptionId
                && persistedRow.Outcome == "Consumed"))
            .AnyAsync(ct);
        if (c.Phase == CoverageReplacementExceptionsV1.AbortKind)
        {
            return alreadyConsumed ? ("Refused", "AlreadyConsumed") : ("Aborted", null);
        }

        if (alreadyConsumed)
        {
            return ("Refused", "AlreadyConsumed");
        }

        if (now >= c.PaidCutoverAt)
        {
            return ("Refused", "PaidCutoverElapsed");
        }

        if (now >= c.ExpiresAt
                || now >= c.NormalRenewalAt
                || businessClock.GetUtcNow() >= c.ExpiresAt)
        {
            return ("Refused", "CommandExpired");
        }

        if (FenceRefusalReason(c, f) is { } reason)
        {
            return ("Refused", reason);
        }

        if (c.Phase == CoverageReplacementExceptionsV1.PrepareKind)
        {
            var busy = await HasConflictingPreparedAsync(c, now, ct);
            return busy ? ("Refused", "ExceptionBusy") : ("Prepared", null);
        }

        var aborted = await PriorAsync(c.ExceptionId, c.Generation, CoverageReplacementExceptionsV1.AbortKind, ct);
        if (aborted is not null)
        {
            return ("Refused", "AlreadyAborted");
        }

        var prepared = await PriorAsync(c.ExceptionId, c.Generation, CoverageReplacementExceptionsV1.PrepareKind, ct);
        if (prepared is not { Outcome: "Prepared" }
                || prepared.Digest != c.PrepareDigest
                || prepared.PermitDigest != c.ExpectedMerchantPermitDigest)
        {
            return ("Refused", "PrepareMissingOrChanged");
        }

        if (prepared.PermitDigest != f.PermitDigest)
        {
            return ("Refused", "PermitEvidenceChanged");
        }

        if (prepared.FenceHash != f.FenceHash)
        {
            return ("Refused", "FenceChanged");
        }

        var original = JsonSerializer.Deserialize<CoverageExceptionCommandV1>(prepared.Command, EntitlementSnapshotsV1.Json);
        var expected = c with
        {
            EventId = prepared.EventId,
            Phase = CoverageReplacementExceptionsV1.PrepareKind,
            PrepareDigest = null,
            ExpectedMerchantPermitDigest = null,
        };
        return original == expected ? ("Consumed", null) : ("Refused", "PrepareMissingOrChanged");
    }

    private static string? FenceRefusalReason(CoverageExceptionCommandV1 c, FenceInspection f)
    {
        if (!f.OutgoingBound
                || !f.IncomingBound)
        {
            return "AffiliationChanged";
        }

        if (!f.OutgoingConsentValid)
        {
            return "OutgoingConsentInvalid";
        }

        if (!f.IncomingConsentValid)
        {
            return "IncomingConsentInvalid";
        }

        if (f.IncomingActiveMembers < 1
                || f.IncomingActiveMembers > c.MemberAllowance)
        {
            return "MemberCapacityExceeded";
        }

        if (f.MaxPermitValidUntil is { } maxEnd)
        {
            if (maxEnd > c.PaidCutoverAt)
            {
                return "PermitExceedsCutover";
            }

            if (c.ExpectedObservedPermitDeadline is null
                    || maxEnd > c.ExpectedObservedPermitDeadline)
            {
                return "UnseenPermitEvidence";
            }
        }

        return null;
    }

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private Task<bool> HasConflictingPreparedAsync(CoverageExceptionCommandV1 c, DateTimeOffset now, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT FROM public.merchant_coverage_exception_decisions d
                WHERE d.account_id = {c.AccountId} AND d.phase = 'CoverageExceptionPrepare'
                    AND d.outcome = 'Prepared' AND d.expires_at > {now}
                    AND (d.term_id = {c.TermId} OR d.outgoing_shop_id IN ({c.OutgoingShopId}, {c.IncomingShopId})
                        OR d.incoming_shop_id IN ({c.OutgoingShopId}, {c.IncomingShopId}))
                    AND NOT (d.exception_id = {c.ExceptionId} AND d.generation = {c.Generation})
                    AND NOT EXISTS (SELECT FROM public.merchant_coverage_exception_decisions x
                        WHERE x.exception_id = d.exception_id AND x.generation = d.generation
                            AND x.phase IN ('CoverageExceptionConsume', 'CoverageExceptionAbort'))
            ) AS "Value"
            """).SingleAsync(ct);

    private Task<FenceInspection?> InspectFenceAsync(
        CoverageExceptionCommandV1 c,
        DateTimeOffset now,
        CancellationToken ct) =>
        db.ExceptionFenceInspect(
            c.AccountId,
            c.TermId,
            c.ExceptionId,
            c.ProposalRevision,
            c.TermsDigest,
            c.OutgoingShopId,
            c.OutgoingAffiliationId,
            c.IncomingShopId,
            c.IncomingAffiliationId,
            c.ExpectedOutgoingConsentEvent,
            c.ExpectedIncomingConsentEvent,
            c.MemberAllowance,
            now)
        .AsNoTracking()
        .Select(
            persistedRow => new FenceInspection(
            (bool)persistedRow.OutgoingBound!,
            (bool)persistedRow.IncomingBound!,
            (bool)persistedRow.OutgoingConsentValid!,
            (bool)persistedRow.IncomingConsentValid!,
            (int)persistedRow.IncomingActiveMembers!,
            (int)persistedRow.OutgoingPermitCount!,
            (DateTimeOffset?)persistedRow.MaxPermitValidUntil,
            persistedRow.PermitDigest!,
            persistedRow.FenceHash!))
        .SingleOrDefaultAsync(ct);

    private Task<PriorDecision?> PriorAsync(
        Guid exceptionId,
        long generation,
        string phase,
        CancellationToken ct) =>
        db.Set<MerchantCoverageExceptionDecisionRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.ExceptionId == exceptionId
            && persistedRow.Generation == generation)
            && persistedRow.Phase == phase))
        .Select(
            persistedRow => new PriorDecision(
            persistedRow.EventId,
            persistedRow.Digest,
            persistedRow.PermitDigest,
            persistedRow.FenceHash,
            persistedRow.Outcome,
            persistedRow.Command))
        .SingleOrDefaultAsync(ct);

    private sealed record FenceInspection(bool OutgoingBound, bool IncomingBound, bool OutgoingConsentValid,
        bool IncomingConsentValid, int IncomingActiveMembers, int OutgoingPermitCount,
        DateTimeOffset? MaxPermitValidUntil, string PermitDigest, string FenceHash);

    private sealed record PriorDecision(Guid EventId, string Digest, string PermitDigest, string FenceHash,
        string Outcome, byte[] Command);
}
