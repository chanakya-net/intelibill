using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class ClosureStore(LicensingDbContext db, EntitlementPublisher publisher) : IClosureStore
{
    public Task LockAccountAsync(Guid account, CancellationToken ct) => BillingAccountLock.TakeAsync(db, account, ct);

    public Task<ClosureTargetV1[]> TargetsAsync(Guid account, Guid? shop, CancellationToken ct) =>
        (
        from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
        .AsNoTracking()
        from h in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.EntitlementShopHeadRecord>()
        .AsNoTracking()
        .Where(
            h => ((a.AccountId != null
            && h.AccountId == a.AccountId)
            && (a.ShopId != null
            && h.ShopId == a.ShopId))).DefaultIfEmpty()
        from s in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.EntitlementSnapshotRecord>()
        .AsNoTracking()
        .Where(
            s => ((((a.ShopId != null
            && s.ShopId == a.ShopId)
            && (s.ShopRevision == h.Revision))
            && (a.RequestId != null
            && s.AffiliationRequestId == a.RequestId))
            && (a.AccountId != null
            && s.AccountId == a.AccountId))).DefaultIfEmpty()
        where ((a.AccountId != null
            && a.AccountId == account)
            && (((shop == null)
            || (a.ShopId != null
            && a.ShopId == shop))))
        orderby a.ShopId
        select new ClosureTargetV1(
            (Guid)a.ShopId!,
            (Guid)a.RequestId!,
            (long)(s.ClosureRevision ?? (((
            from t in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalClosureTargetsView>()
        .AsNoTracking()
            where (((t.AccountId != null
            && a.AccountId != null
            && t.AccountId == a.AccountId)
            && (t.ShopId != null
            && a.ShopId != null
            && t.ShopId == a.ShopId))
            && (t.AffiliationRequestId != null
            && a.RequestId != null
            && t.AffiliationRequestId == a.RequestId))
            select 1)).Any() ? 1 : 0)),
            a.ShopName!))
        .Take(ShopClosuresV1.MaxTargets + 1)
        .ToArrayAsync(ct);

    public Task<SavedClosure?> ReadOperationAsync(
        Guid account,
        Guid operation,
        CancellationToken ct) =>
        db.Set<OperationalClosureRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && persistedRow.OperationKey == operation))
        .Select(
            persistedRow => new SavedClosure(
            persistedRow.Id,
            persistedRow.AccountId,
            persistedRow.ActorId,
            (Guid?)persistedRow.ShopId,
            persistedRow.OperationKey,
            persistedRow.RequestDigest,
            persistedRow.RecordedAt))
        .SingleOrDefaultAsync(ct);

    public async Task<ClosureSavedV1> ReadSavedAsync(SavedClosure saved, CancellationToken ct)
    {
        // Each target keeps the cycle its own publication signed. A publication without one is the first closure.
        var targets = await (
            from t in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalClosureTargetRecord>()
            .AsNoTracking()
            from s in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.EntitlementSnapshotRecord>()
            .AsNoTracking()
            .Where(s => (s.EventId == t.EventId)).DefaultIfEmpty()
            where (t.ClosureId == saved.Id)
            orderby t.ShopId
            select new ClosureTargetV1(t.ShopId, t.AffiliationRequestId, (long)(s.ClosureRevision ?? 1), t.ShopName))
            .ToArrayAsync(ct);
        return new(
                saved.Id,
                saved.AccountId,
                saved.OperationKey,
                saved.ShopId is null ? "Account" : "Shop",
                saved.RecordedAt,
                ShopClosuresV1.FinancialTreatment,
                targets);
    }

    public async Task<ClosureSavedV1> SaveAsync(
        SavedClosure saved,
        ClosureTargetV1[] targets,
        ClosureValidatedV1 consent,
        CancellationToken ct)
    {
        {
            var statementRow = CreateOperationalClosureRecordForSave(saved);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        foreach (var target in targets)
        {
            await PublishTargetAsync(
                    saved,
                    target,
                    consent.Targets.Single(proof => proof.ShopId == target.ShopId),
                    ct);
        }

        return await ReadSavedAsync(saved, ct);
    }

    private async Task PublishTargetAsync(
        SavedClosure saved,
        ClosureTargetV1 target,
        ClosureValidatedTargetV1 consent,
        CancellationToken ct)
    {
        var publication = Guid.NewGuid();
        {
            var statementRow = CreateOperationalClosureTargetRecordForPublishTarget(saved, target, consent, publication);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        await publisher.PublishClosureAsync(saved.AccountId, target.ShopId, publication, ct);
    }
}
