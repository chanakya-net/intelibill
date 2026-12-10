using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

public static class ShopAffiliationPolicy
{
    public static bool IsExplicit(RequestShopAffiliationV1 request) =>
        request.OperationKey != Guid.Empty && request.ShopId != Guid.Empty && request.TermId != Guid.Empty &&
        request.WithoutCoverage == (request.TermId is null);
}
