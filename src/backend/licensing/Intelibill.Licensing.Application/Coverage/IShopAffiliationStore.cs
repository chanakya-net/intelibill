using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

public interface IShopAffiliationStore
{
    Task<ErrorOr<ShopAffiliationRequestV1>> RequestAsync(Guid account, Guid actor, RequestShopAffiliationV1 request, CancellationToken ct);
    Task<ErrorOr<ShopAffiliationAcknowledgementV1>> ApplyAsync(ShopAffiliationDecisionV1 decision, string digest,
        Guid replayId, DateTimeOffset expiresAt, CancellationToken ct);
    Task<ErrorOr<AccountAffiliationsV1>> ListAsync(Guid account, CancellationToken ct);
    Task<ErrorOr<ShopAffiliationRequestV1>> ReadForOwnerAsync(Guid account, Guid shop, Guid request, CancellationToken ct);
}
