using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class CheckoutOrderStore
{

    public async Task<CoverageReplacementOrderV1?> ReplacementAsync(
        Guid account,
        Guid term,
        (int Capacity, int Allowance) package,
        DateTimeOffset boundary,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var (capacity, allowance) = package;
        var candidate = await (
            from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementRecord>()
            .AsNoTracking()
            where ((((((((((((r.AccountId == account)
                && (r.TermId == term))
                && (r.State == "Scheduled"))
                && (r.ConsentEvent != null))
                && (r.RevokeEvent == null))
                && (r.Capacity == capacity))
                && (r.MemberAllowance == allowance))
                && (r.EffectiveAt == boundary))
                && (LicensingDbContext.ReplacementTermAvailableValue(account, term) == true))
                && (LicensingDbContext.ReplacementOwnerCurrentValue(account, r.ReplacementId) == true))
                && (LicensingDbContext.SlotShopEligibleValue(account, r.IncomingShopId, now, DateTimeOffset.MaxValue) == true))
                && ((
                from a in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
            .AsNoTracking()
                where (((a.AccountId != null
                && a.AccountId == r.AccountId)
                && (a.ShopId != null
                && a.ShopId == r.IncomingShopId))
                && (a.RequestId != null
                && a.RequestId == r.IncomingAffiliationId))
                select 1)).Any())
            select new Candidate(
                r.ReplacementId,
                r.OutgoingShopId,
                r.IncomingShopId,
                r.IncomingAffiliationId,
                (Guid)r.ConsentEvent!,
                r.SourceHash))
            .SingleOrDefaultAsync(ct);
        if (candidate is null)
        {
            return null;
        }

        var source = await changes.SourceAsync(account, term, now, ct);
        return source is { Closed: false, Superseded: false }
                && source.Hash() == candidate.SourceHash ? new(
                candidate.ReplacementId,
                candidate.OutgoingShopId,
                candidate.IncomingShopId,
                candidate.IncomingAffiliationId,
                candidate.ConsentEvent) : null;
    }

    private sealed record Candidate(Guid ReplacementId, Guid OutgoingShopId, Guid IncomingShopId,
        Guid IncomingAffiliationId, Guid ConsentEvent, string SourceHash);
}
