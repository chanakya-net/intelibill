using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class ClosureStore
{

    public Task<ReopeningChoiceV1[]> OpenReopeningsAsync(Guid account, Guid shop, Guid affiliation, CancellationToken ct) =>
        (
        from t in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalClosureTargetsView>()
        .AsNoTracking()
        from c in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalClosureRecord>()
        .AsNoTracking()
        .Where(c => (t.ClosureId != null
            && c.Id == t.ClosureId))
        from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
        .AsNoTracking()
        .Where(
            a => (((a.AccountId != null
            && t.AccountId != null
            && a.AccountId == t.AccountId)
            && (a.ShopId != null
            && t.ShopId != null
            && a.ShopId == t.ShopId))
            && (a.RequestId != null
            && t.AffiliationRequestId != null
            && a.RequestId == t.AffiliationRequestId)))
        where (((t.AccountId != null
            && t.AccountId == account)
            && (t.ShopId != null
            && t.ShopId == shop))
            && (t.AffiliationRequestId != null
            && t.AffiliationRequestId == affiliation))
        orderby c.RecordedAt descending, c.Id
        select new ReopeningChoiceV1(c.Id, ((c.ShopId == null) ? "Account" : "Shop"), c.RecordedAt, t.ShopName!))
        .Take(100)
        .ToArrayAsync(ct);

    public Task<StoredOwnerConsent?> OwnerConsentAsync(
        Guid account,
        Guid closure,
        Guid shop,
        Guid actor,
        ReopeningAuthorityV1 owner,
        CancellationToken ct) =>
        db.Set<ReopeningOwnerConsentRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (((((persistedRow.AccountId == account
            && persistedRow.ClosureId == closure)
            && persistedRow.ShopId == shop)
            && persistedRow.ActorId == actor)
            && persistedRow.MembershipId == owner.MembershipId)
            && persistedRow.OwnerVersion == owner.Version))
        .Select(
            persistedRow => new StoredOwnerConsent(
            persistedRow.ActorId,
            persistedRow.BusinessReference,
            persistedRow.DisplayName,
            persistedRow.ConsentedAt,
            persistedRow.MembershipId,
            (long)persistedRow.OwnerVersion))
        .SingleOrDefaultAsync(ct);

    public Task<StoredOwnerConsent?> ResolveConsentAsync(
        Guid account,
        Guid closure,
        Guid shop,
        string reference,
        CancellationToken ct) =>
        db.Set<ReopeningOwnerConsentRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (((persistedRow.AccountId == account
            && persistedRow.ClosureId == closure)
            && persistedRow.ShopId == shop)
            && persistedRow.BusinessReference == reference))
        .Select(
            persistedRow => new StoredOwnerConsent(
            persistedRow.ActorId,
            persistedRow.BusinessReference,
            persistedRow.DisplayName,
            persistedRow.ConsentedAt,
            persistedRow.MembershipId,
            (long)persistedRow.OwnerVersion))
        .SingleOrDefaultAsync(ct);

    public Task<ReopeningConsentV1[]> ListOwnerConsentsAsync(
        Guid account,
        Guid closure,
        Guid shop,
        CancellationToken ct) =>
        db.Set<ReopeningOwnerConsentRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.AccountId == account
            && persistedRow.ClosureId == closure)
            && persistedRow.ShopId == shop))
        .OrderByDescending(persistedRow => persistedRow.ConsentedAt)
        .ThenBy(persistedRow => persistedRow.BusinessReference)
        .Take(100)
        .Select(
            persistedRow => new ReopeningConsentV1(
            persistedRow.BusinessReference,
            persistedRow.DisplayName,
            persistedRow.ConsentedAt))
        .ToArrayAsync(ct);

    public async Task<ReopeningConsentV1> SaveOwnerConsentAsync(
        Guid account,
        ReopeningTarget target,
        (Guid Actor, string Name, ReopeningAuthorityV1 Owner) signatory,
        Guid operation,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var (actor, name, owner) = signatory;
        await ReferenceInsert.RunAsync(
                db,
                "reopening_owner_consents",
                async () =>
        {
            var statementRow = CreateReopeningOwnerConsentRecordForSaveOwnerConsent(account, target, (actor, name), operation, now, owner);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            return await statementWrite.SaveChangesAsync(ct);
        },
                ct);
        var stored = await OwnerConsentAsync(account, target.ClosureId, target.ShopId, actor, owner, ct);
        return stored!.ToContract();
    }
}
