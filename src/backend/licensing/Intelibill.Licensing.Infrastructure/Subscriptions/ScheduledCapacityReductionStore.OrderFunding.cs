using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Text.Json;
using Intelibill.Licensing.Application.Changes;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Subscriptions;

internal sealed partial class ScheduledCapacityReductionStore
{

    public Task<Guid?> FindReusableOrderAsync(Guid account, Guid scheduleId, DateTimeOffset now, CancellationToken ct) =>
        (
        from q in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CheckoutOrderRecord>()
        .AsNoTracking()
        where (((q.AccountId == account)
            && (PostgresJsonFunctions.Text(q.Snapshot, "reduction", "scheduleId") != null
            && PostgresJsonFunctions.Text(q.Snapshot, "reduction", "scheduleId") == scheduleId.ToString("D")))
            && ((((q.ExpiresAt > now)
            || ((
            from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentAttemptRecord>()
        .AsNoTracking()
            where (((a.AccountId == q.AccountId)
            && (a.OrderId == q.OrderId))
            && !((
                from e in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentEventRecord>()
        .AsNoTracking()
                where ((e.AttemptId == a.AttemptId)
            && (e.Kind == "CheckoutFailed"))
                select 1)).Any())
            select 1)).Any())
            || ((
            from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ManualPaymentReceiptRecord>()
        .AsNoTracking()
            where ((r.AccountId == q.AccountId)
            && (r.OrderId == q.OrderId))
            select 1)).Any())))
        orderby q.CreatedAt descending
        select (Guid?)q.OrderId)
        .Take(1)
        .SingleOrDefaultAsync(ct);

    public Task<bool> IsLiveOwnerAsync(
        Guid account,
        Guid actorId,
        CancellationToken ct) =>
        db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
        .AsNoTracking()
        .Where(
            persistedRow => (((persistedRow.AccountId == account
            && persistedRow.MerchantUserId == actorId)
            && persistedRow.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)(1))
            && persistedRow.Role == (Intelibill.Licensing.Domain.Entities.BillingAccountRole)(1)))
        .AnyAsync(ct);

    public Task<bool> IsReductionOwnerAsync(
        Guid account,
        Guid orderId,
        Guid actorId,
        CancellationToken ct) =>
        db.SelectScalar(
            () => ((
        from q in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CheckoutOrderRecord>()
        .AsNoTracking()
        from m in db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
        .AsNoTracking()
        .Where(m => (m.AccountId == q.AccountId))
        where ((((((q.AccountId == account)
            && (q.OrderId == orderId))
            && (PostgresJsonFunctions.Json(q.Snapshot, "reduction") != null))
            && (m.MerchantUserId == actorId))
            && (m.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)(1)))
            && (m.Role == (Intelibill.Licensing.Domain.Entities.BillingAccountRole)(1)))
        select 1)).Any())
        .SingleAsync(ct);

    public async Task<bool> ReductionOrderCurrentAsync(CheckoutQuoteV1 quote, DateTimeOffset now, CancellationToken ct)
    {
        if (quote.Reduction is not { } red)
        {
            return true;
        }

        if (quote.TermId is not { } term
                || await quotes.SourceAsync(
                    quote.AccountId,
                    term,
                    now,
                    ct) is not { CompleteEvidence: true, Superseded: false, Closed: false } live
                || live.CancellationRevision % 2 != 0)
        {
            return false;
        }

        var hash = live.Hash();
        return await db.SelectScalar(
                () => ((
            from s in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ScheduledCapacityReductionRecord>()
            .AsNoTracking()
            where ((((((((s.AccountId == quote.AccountId)
                && (s.ScheduleId == red.ScheduleId))
                && (s.TermId == term))
                && (s.State == "Scheduled"))
                && (s.SnapshotHash == red.ScheduleHash))
                && (s.SourceHash == hash))
                && (s.AmountPaise == quote.AmountPaise))
                && (PostgresJsonFunctions.Boolean((PostgresJsonFunctions.Text(s.Snapshot, "suspensionDisclosed"))) != null
                && PostgresJsonFunctions.Boolean((PostgresJsonFunctions.Text(s.Snapshot, "suspensionDisclosed"))) == live.Suspended))
            select 1)).Any())
            .SingleAsync(ct);
    }

    // The order and its one payment are written once, by the move that funds the schedule.
    public async Task FundAsync(
        ReductionFunding f,
        Guid? attemptId,
        Guid? receiptId,
        DateTimeOffset fundedAt,
        CancellationToken ct)
    {
        var from = ScheduledReductionLifecycle.From(ScheduledReductionLifecycle.Scheduled, ScheduledReductionLifecycle.Funded);
        var updated = await db.Set<ScheduledCapacityReductionRecord>()
            .Where(
                persistedRow => (((((persistedRow.AccountId == f.AccountId
                && persistedRow.ScheduleId == f.ScheduleId)
                && persistedRow.State == from)
                && persistedRow.OrderId == null)
                && persistedRow.AttemptId == null)
                && persistedRow.ReceiptId == null))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, ScheduledReductionLifecycle.Funded)
            .SetProperty(persistedRow => persistedRow.OrderId, f.OrderId)
            .SetProperty(persistedRow => persistedRow.AttemptId, attemptId)
            .SetProperty(persistedRow => persistedRow.ReceiptId, receiptId)
            .SetProperty(persistedRow => persistedRow.PaymentEffectiveAt, f.EffectiveAt)
            .SetProperty(persistedRow => persistedRow.GraceDaysIncluded, f.GraceDaysIncluded)
            .SetProperty(persistedRow => persistedRow.FundedAt, fundedAt),
                ct);
        if (updated != 1)
        {
            throw new InvalidOperationException("Verified reduction order has no open schedule.");
        }
    }

    public Task<string?> OrderStateAsync(Guid account, Guid orderId, CancellationToken ct) =>
        (
        from s in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ScheduledCapacityReductionRecord>()
        .AsNoTracking()
        from o in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.EntitlementOutboxRecord>()
        .AsNoTracking()
        .Where(o => (o.EventId == (s.ConsumeEvent ?? s.ReserveEvent))).DefaultIfEmpty()
        where ((s.AccountId == account)
            && (s.OrderId != null
            && s.OrderId == orderId))
        select (((s.State == "Applying")
            && (o.Status == "DeadLetter")) ? "NeedsReview" : s.State))
        .SingleOrDefaultAsync(ct);

}
