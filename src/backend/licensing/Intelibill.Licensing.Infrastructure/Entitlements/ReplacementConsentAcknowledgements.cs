using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

/// <summary>
/// A replacement moves AwaitingConsent -> Scheduled -> Applied, or to Blocked before it applies. The consent and
/// revoke events are written once; a revocation after Applied only records its event.
/// </summary>
internal sealed class ReplacementConsentAcknowledgements(LicensingDbContext db, ICapacityChangeQuoteStore terms,
    [FromKeyedServices(CheckoutOrdersV1.Policy)] TimeProvider clock)
{

    internal async Task<bool> ApplyAsync(ReplacementConsentV1 receipt, CancellationToken ct)
    {
        var now = EntitlementSnapshotsV1.Instant(clock);
        var row = await db.Set<CoverageReplacementRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((((((persistedRow.ReplacementId == receipt.ReplacementId
                && persistedRow.AccountId == receipt.AccountId)
                && persistedRow.TermId == receipt.TermId)
                && persistedRow.IncomingShopId == receipt.ShopId)
                && persistedRow.IncomingAffiliationId == receipt.AffiliationRequestId)
                && persistedRow.EffectiveAt == receipt.EffectiveAt)
                && persistedRow.MemberAllowance == receipt.MemberAllowance))
            .Select(
                persistedRow => new Request(
                persistedRow.RequesterId,
                (int)persistedRow.RequesterRevision,
                persistedRow.SourceHash,
                persistedRow.CreatedAt,
                persistedRow.ExpiresAt,
                persistedRow.State))
            .SingleOrDefaultAsync(ct);
        if (row is null
                || receipt.RecordedAt < row.CreatedAt
                || receipt.RecordedAt > now
                || (receipt.Kind != "Revoked"
                && receipt.RecordedAt >= row.ExpiresAt))
        {
            return false;
        }

        if (row.State == "Blocked")
        {
            return true; // Revocation may arrive ahead of acceptance.
        }

        if (receipt.Kind == "Revoked")
        {
            // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics
            // until converted.
            return await db.Database.ExecuteSqlAsync(
                    $"""
                                        UPDATE public.coverage_replacements SET revoke_event={receipt.EventId}, reason='ConsentRevoked',
                                            state=CASE WHEN state='Applied' THEN state ELSE 'Blocked' END
                                        WHERE replacement_id={receipt.ReplacementId} AND revoke_event IS NULL AND state<>'Blocked'
                                        """,
                    ct) == 1;
        }

        if (row.State != "AwaitingConsent")
        {
            return false;
        }

        var source = await terms.SourceAsync(receipt.AccountId, receipt.TermId, now, ct);
        var valid = source is { Closed: false, Superseded: false }
                && source.Hash() == row.SourceHash
                && now < row.ExpiresAt
                && receipt.ActiveMembers <= receipt.MemberAllowance
                && await CurrentAsync(row, receipt, now, ct);
        return await db.Set<CoverageReplacementRecord>()
            .Where(
                persistedRow => (persistedRow.ReplacementId == receipt.ReplacementId
                && persistedRow.State == "AwaitingConsent"))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.ConsentEvent, receipt.EventId)
            .SetProperty(persistedRow => persistedRow.State, (valid ? "Scheduled" : "Blocked"))
            .SetProperty(persistedRow => persistedRow.Reason, (valid ? null : "SourceChanged")),
                ct) == 1;
    }

    private async Task<bool> CurrentAsync(Request row, ReplacementConsentV1 c, DateTimeOffset now, CancellationToken ct)
    {
        await db.SetLocalConfigAsync(LicensingSessionSetting.BillingActorId, row.RequesterId.ToString("D"), ct);
        return await db.SelectScalar(
                () => (((((bool)LicensingDbContext.ReplacementTermAvailableValue(c.AccountId, c.TermId)!)
                && ((bool)LicensingDbContext.SlotShopEligibleValue(c.AccountId, c.ShopId, now, DateTimeOffset.MaxValue)!))
                && ((
            from persistedRow21 in db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
            .AsNoTracking()
            where (((((persistedRow21.AccountId == c.AccountId)
                && (persistedRow21.MerchantUserId == row.RequesterId))
                && (persistedRow21.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)(1)))
                && (persistedRow21.Role == (Intelibill.Licensing.Domain.Entities.BillingAccountRole)(1)))
                && (persistedRow21.Revision == row.RequesterRevision))
            select 1)).Any())
                && !((
            from q in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CheckoutOrderRecord>()
            .AsNoTracking()
            where ((((q.AccountId == c.AccountId)
                && (q.TermId != null
                && q.TermId == c.TermId))
                && (PostgresJsonFunctions.Text(q.Snapshot, "startRule") != null
                && PostgresJsonFunctions.Text(q.Snapshot, "startRule") == "PriorPaidThrough"))
                && (((((
                from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentAttemptRecord>()
            .AsNoTracking()
                where ((a.OrderId == q.OrderId)
                && !((
                    from e in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentEventRecord>()
            .AsNoTracking()
                    where ((e.AttemptId == a.AttemptId)
                && (e.Kind == "CheckoutFailed"))
                    select 1)).Any())
                select 1)).Any()
                || ((
                from v in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.VerifiedPaymentRecord>()
            .AsNoTracking()
                where (v.OrderId == q.OrderId)
                select 1)).Any())
                || ((
                from m in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ManualPaymentReceiptRecord>()
            .AsNoTracking()
                where (m.OrderId == q.OrderId)
                select 1)).Any())))
            select 1)).Any()))
            .SingleAsync(ct);
    }

    private sealed record Request(Guid RequesterId, int RequesterRevision, string SourceHash,
        DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, string State);
}
