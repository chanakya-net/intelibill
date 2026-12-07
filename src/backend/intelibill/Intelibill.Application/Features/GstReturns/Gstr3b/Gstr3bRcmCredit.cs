using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

internal sealed record Gstr3bRcmCredit(Gstr3bAmounts Claimed, bool HasUnverified, bool OffsetsAboveCurrentEvidence)
{
    internal static Gstr3bRcmCredit Read(Gstr3bSources source)
    {
        var offsets = source.Adjustments.Where(row => row.Basis == Gstr3bAdjustmentBasis.RcmOffset && row.RcmDocumentId.HasValue)
            .GroupBy(row => row.RcmDocumentId!.Value)
            .Select(group => (group.Key, Amount: Gstr3bWorksheetBuilder.TaxOnly(
                Gstr3bWorksheetBuilder.Sum(group.Select(row => row.EffectiveAmounts)))))
            .ToArray();
        var claimed = Gstr3bWorksheetBuilder.Sum(offsets.Select(row =>
            Cap(row.Amount, source.RcmClaimCaps?.GetValueOrDefault(row.Key) ?? default)));
        var recorded = Gstr3bWorksheetBuilder.Sum(offsets.Select(row => row.Amount));
        return new(claimed, source.RcmDocuments?.Count > 0, claimed != recorded);
    }

    private static Gstr3bAmounts Cap(Gstr3bAmounts amount, Gstr3bAmounts available) => new(0,
        Math.Min(amount.Igst, Math.Max(0, available.Igst)), Math.Min(amount.Cgst, Math.Max(0, available.Cgst)),
        Math.Min(amount.Sgst, Math.Max(0, available.Sgst)), Math.Min(amount.Cess, Math.Max(0, available.Cess)));
}
