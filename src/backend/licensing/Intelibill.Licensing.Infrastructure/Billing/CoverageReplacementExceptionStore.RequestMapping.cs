using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class CoverageReplacementExceptionStore
{

    private static string RequestTermsDigest(
        (Guid Account, Guid Term, long Revision) proposal,
        CapacityChangeSourceShop outgoing,
        IncomingAffiliation incoming,
        CapacityChangeSource source,
        RequestCoverageReplacementExceptionV1 command)
    {
        var (account, term, revision) = proposal;
        return CoverageReplacementExceptionsV1.TermsDigest(
            account,
            term,
            revision,
            outgoing.ShopId,
            outgoing.RequestId,
            incoming.ShopId,
            incoming.RequestId,
            source.Capacity,
            command.ObservedMemberAllowance,
            command.RequestedEarlyStartAt,
            command.ProposedPaidCutoverAt,
            source.EndsAt,
            command.OverlapDisposition,
            command.ObservedPermitDeadline);
    }

    private IQueryable<IncomingAffiliation> IncomingRows(Guid account, Guid incomingShop) =>
        (
        from persistedRow225 in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
        .AsNoTracking()
        where ((persistedRow225.AccountId != null
            && persistedRow225.AccountId == account)
            && (persistedRow225.ShopId != null
            && persistedRow225.ShopId == incomingShop))
        select new IncomingAffiliation(
            (Guid)persistedRow225.ShopId!,
            persistedRow225.ShopName!,
            (Guid)persistedRow225.RequestId!));

    private IQueryable<long> NextProposalRevision(Guid account, Guid term) =>
        db.SelectScalar(
            () => (((
        from persistedRow226 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageReplacementExceptionRecord>()
        .AsNoTracking()
        where ((persistedRow226.AccountId == account)
            && (persistedRow226.TermId == term))
        select (long?)persistedRow226.ProposalRevision).Max() ?? 0) + 1));
}
