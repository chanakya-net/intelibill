using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.Persistence;
using System.Data;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Changes;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class CoverageReplacementExceptionStore
{

    public async Task<StoredExceptionApproval?> FindApprovalByKeyAsync(
        Guid account,
        Guid operationKey,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var row = await (
            from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionApprovalRecord>()
            .AsNoTracking()
            from e in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionRecord>()
            .AsNoTracking()
            .Where(e => (a.ExceptionId == e.ExceptionId)
                && (a.AccountId == e.AccountId))
            from h in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaidSlotHandoffRecord>()
            .AsNoTracking()
            .Where(h => ((h.ApprovalId == a.ApprovalId)
                && (h.AccountId == a.AccountId))).DefaultIfEmpty()
            where ((a.AccountId == account)
                && (a.OperationKey == operationKey))
            select new ApprovalRow(
                a.ApprovalId,
                a.ExceptionId,
                a.AccountId,
                a.TermId,
                (long)a.Generation,
                a.OperationKey,
                a.AdminId,
                a.PayloadDigest,
                a.Disposition,
                a.Reason,
                a.DecidedAt,
                a.State,
                a.OutcomeReason,
                (int?)a.MerchantPermitCount,
                (DateTimeOffset?)a.MerchantMaxPermitEnd,
                (Guid?)a.CourtesyGrantId,
                (Guid?)a.CourtesyTermId,
                (DateTimeOffset?)h.CourtesyStartsAt,
                (DateTimeOffset?)((h.CourtesyGrantId != null) ? h.CutoverAt : null),
                e.PaidCutoverAt,
                e.NormalRenewalAt,
                (DateTimeOffset?)a.AppliedAt,
                LicensingDbContext.CoverageExceptionLegActivationValue(e.ExceptionId, "Outgoing", now)!,
                LicensingDbContext.CoverageExceptionLegActivationValue(e.ExceptionId, "IncomingPaid", now)!,
                LicensingDbContext.CoverageExceptionLegActivationValue(e.ExceptionId, "IncomingCourtesy", now)!))
            .SingleOrDefaultAsync(ct);
        return row is null ? null : new(row.ApprovalId, row.ExceptionId, row.AdminId, row.PayloadDigest, row.ToView());
    }

    private async Task<AdminLiveContext> ReadAdminLiveContextAsync(
        Guid account,
        ExceptionDetailRow row,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var source = await terms.SourceAsync(account, row.TermId, now, ct);
        var grantVersion = await db.Set<ComplimentaryGrantScopeRecord>()
            .AsNoTracking()
            .Where(persistedRow => persistedRow.AccountId == account)
            .Select(persistedRow => (long?)persistedRow.Revision)
            .SingleOrDefaultAsync(ct) ?? 0;
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var heads = await db.Database.SqlQuery<HeadRevisions>(
                $"""
                                    SELECT coalesce((SELECT revision FROM public.entitlement_account_heads WHERE account_id = {account}), 0) AS account_rev,
                                        coalesce((SELECT revision FROM public.entitlement_shop_heads WHERE account_id = {account} AND shop_id = {row.OutgoingShopId}), 0) AS out_rev,
                                        coalesce((SELECT revision FROM public.entitlement_shop_heads WHERE account_id = {account} AND shop_id = {row.IncomingShopId}), 0) AS in_rev
                                    """)
            .SingleAsync(ct);
        var obs = (await ReadObservedPermitsAsync(
            account,
            [row.OutgoingShopId],
            now,
            ct)).GetValueOrDefault((row.OutgoingShopId, row.OutgoingAffiliationId));
        var incomingSuspended = await db.SelectScalar(
                () => ((
            from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalRestrictionsView>()
            .AsNoTracking()
            where (((r.AccountId != null
                && r.AccountId == account)
                && (r.EffectiveAt <= now))
                && (((r.ShopId == null)
                || (r.ShopId == row.OutgoingShopId
                || r.ShopId == row.IncomingShopId))))
            select 1)).Any())
            .SingleAsync(ct);
        return new(
                source,
                grantVersion,
                heads.AccountRev,
                heads.OutRev,
                heads.InRev,
                obs?.ValidUntil,
                obs?.LastContactAt,
                obs?.LastSynchronizedAt,
                obs?.OutstandingCount ?? 0,
                incomingSuspended);
    }

    private async Task<AdminCoverageExceptionApprovalV1?> ReadLatestApprovalAsync(
        Guid account,
        Guid exceptionId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var row = await (
            from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionApprovalRecord>()
            .AsNoTracking()
            from e in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionRecord>()
            .AsNoTracking()
            .Where(e => (a.ExceptionId == e.ExceptionId)
                && (a.AccountId == e.AccountId))
            from h in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaidSlotHandoffRecord>()
            .AsNoTracking()
            .Where(h => ((h.ApprovalId == a.ApprovalId)
                && (h.AccountId == a.AccountId))).DefaultIfEmpty()
            where ((a.AccountId == account)
                && (a.ExceptionId == exceptionId))
            orderby a.Generation descending
            select new ApprovalRow(
                a.ApprovalId,
                a.ExceptionId,
                a.AccountId,
                a.TermId,
                (long)a.Generation,
                a.OperationKey,
                a.AdminId,
                a.PayloadDigest,
                a.Disposition,
                a.Reason,
                a.DecidedAt,
                a.State,
                a.OutcomeReason,
                (int?)a.MerchantPermitCount,
                (DateTimeOffset?)a.MerchantMaxPermitEnd,
                (Guid?)a.CourtesyGrantId,
                (Guid?)a.CourtesyTermId,
                (DateTimeOffset?)h.CourtesyStartsAt,
                (DateTimeOffset?)((h.CourtesyGrantId != null) ? h.CutoverAt : null),
                e.PaidCutoverAt,
                e.NormalRenewalAt,
                (DateTimeOffset?)a.AppliedAt,
                LicensingDbContext.CoverageExceptionLegActivationValue(e.ExceptionId, "Outgoing", now)!,
                LicensingDbContext.CoverageExceptionLegActivationValue(e.ExceptionId, "IncomingPaid", now)!,
                LicensingDbContext.CoverageExceptionLegActivationValue(e.ExceptionId, "IncomingCourtesy", now)!))
            .Take(1)
            .SingleOrDefaultAsync(ct);
        return row?.ToView();
    }

}
