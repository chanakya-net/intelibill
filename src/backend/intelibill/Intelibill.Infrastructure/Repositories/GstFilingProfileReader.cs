using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class GstFilingProfileReader(IShopGstFilingProfileRepository profiles) : IGstFilingProfileReader
{
    public async Task<GstFilingProfileInForce?> InForceOnAsync(
        Guid shopId,
        DateOnly businessDate,
        CancellationToken ct = default)
    {
        var history = await HistoryAsync(shopId, ct);
        var inForce = history.InForceOn(businessDate);
        return inForce is null
            ? null
            : new GstFilingProfileInForce(
                inForce.Revision,
                inForce.EffectiveFrom,
                inForce.FilingFrequency,
                inForce.TurnoverBand);
    }

    public async Task<GstFilingProfileHistory> HistoryAsync(
        Guid shopId,
        CancellationToken ct = default)
    {
        var revisions = await profiles.ListAsync(shopId, ct);
        return new GstFilingProfileHistory(revisions);
    }
}
