using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Policies;

public static class Gstr3bAdjustmentRules
{
    public static IReadOnlyList<Gstr3bAdjustmentBasis> BasesFor(Gstr3bRowCode row) => row switch
    {
        Gstr3bRowCode.R4A3 => [Gstr3bAdjustmentBasis.RcmOffset],
        Gstr3bRowCode.R4A5 => [Gstr3bAdjustmentBasis.Reclaim],
        Gstr3bRowCode.R4B1 =>
            [Gstr3bAdjustmentBasis.Rule42, Gstr3bAdjustmentBasis.Rule43, Gstr3bAdjustmentBasis.Section175, Gstr3bAdjustmentBasis.Other],
        Gstr3bRowCode.R4B2 => [Gstr3bAdjustmentBasis.Rule37NonPayment, Gstr3bAdjustmentBasis.Other],
        Gstr3bRowCode.R4D2 => [Gstr3bAdjustmentBasis.Section164, Gstr3bAdjustmentBasis.PlaceOfSupply],
        _ => [],
    };
}
