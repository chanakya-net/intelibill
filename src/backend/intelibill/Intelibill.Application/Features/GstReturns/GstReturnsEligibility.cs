using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Common;

namespace Intelibill.Application.Features.GstReturns;

public static class GstReturnsEligibility
{
    public static bool CanUse(Shop shop)
    {
        var gstin = Gstin.Normalize(shop.GstNumber);
        return shop.TaxRegime == TaxRegime.Regular && gstin is not null && Gstin.IsValid(gstin);
    }
}
