using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Common;

/// <summary>Minimum HSN/SAC digit count required for a Regular GST seller's turnover band.</summary>
public static class HsnDigitRule
{
    public static int MinimumDigits(AggregateTurnoverBand? band, EInvoiceStatus eInvoiceStatus) => band switch
    {
        AggregateTurnoverBand.AboveFiveCrore => 6,
        AggregateTurnoverBand.UpToFiveCrore => 4,
        // No declared band: keep the e-invoice exempt proxy so nothing issuing now starts refusing.
        _ => eInvoiceStatus == EInvoiceStatus.Exempt ? 6 : 4,
    };
}
