using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

public static class ShopAffiliationPolicy
{
#pragma warning disable CA1062 // An explicit null guard on request would change exception behavior.
    public static bool IsExplicit(RequestShopAffiliationV1 request) =>
        request.OperationKey != Guid.Empty && request.ShopId != Guid.Empty && request.TermId != Guid.Empty &&
        request.WithoutCoverage == (request.TermId is null);
#pragma warning restore CA1062
}
