using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Payments;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class CheckoutOrderStore
{

    public Task<ReviewSourceShop[]> ReviewShopsAsync(
        Guid account,
        Guid order,
        CancellationToken ct) =>
        db.Set<CheckoutOrderShopRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && persistedRow.OrderId == order))
        .OrderBy(persistedRow => persistedRow.ShopId)
        .Select(
            persistedRow => new ReviewSourceShop(persistedRow.ShopId, persistedRow.ShopName, persistedRow.AffiliationRequestId))
        .ToArrayAsync(ct);

    public Task<ReviewCancellationWithdrawal[]> WithdrawnRevisionsAsync(
        Guid account,
        Guid term,
        CancellationToken ct) =>
        db.Set<ScheduledSubscriptionChangeRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.AccountId == account
            && persistedRow.TermId == term)
            && persistedRow.Kind == "WithdrawCancellation"))
        .OrderBy(persistedRow => persistedRow.Revision)
        .Select(
            persistedRow => new ReviewCancellationWithdrawal((int)persistedRow.Revision, persistedRow.RecordedAt))
        .ToArrayAsync(ct);
}
