using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Common;

namespace Intelibill.Application.Features.GstReturns;

public static class GstReturnsEligibility
{
#pragma warning disable CA1062 // An explicit null guard on shop would change exception behavior.
    public static bool CanUse(Shop shop)
    {
        var gstin = Gstin.Normalize(shop.GstNumber);
        return shop.TaxRegime == TaxRegime.Regular && gstin is not null && Gstin.IsValid(gstin);
    }
#pragma warning restore CA1062
}
