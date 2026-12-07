using Intelibill.Application.Common.Operations;
using Intelibill.Domain.Entities;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Services;

internal static class Gstr2bEvidence
{
    public static string Of(Gstr2bLine line) => FinancialOperationHasher.Compute(new
    {
        line.Section,
        line.DocumentKind,
        line.MatchKey,
        line.DocumentNumber,
        line.Irn,
        line.OriginalDocumentNumber,
        line.OriginalDocumentDate,
        line.DocumentDate,
        line.PlaceOfSupplyStateCode,
        line.ReverseCharge,
        line.ItcAvailability,
        line.ItcUnavailableReason,
        DocumentValue = FinancialOperationHasher.NormalizeAmount(line.DocumentValue),
        Amounts = Normalized(line.Amounts),
    });

    public static Gstr2bAmounts Sum(IEnumerable<Gstr2bAmounts> amounts)
    {
        var result = default(Gstr2bAmounts);
        foreach (var item in amounts)
        {
            result = new Gstr2bAmounts(
                result.TaxableValue + item.TaxableValue,
                result.Igst + item.Igst,
                result.Cgst + item.Cgst,
                result.Sgst + item.Sgst,
                result.Cess + item.Cess);
        }

        return result;
    }

    public static Gstr2bAmounts Signed(Gstr2bAmounts amounts, int sign) =>
        new(amounts.TaxableValue * sign, amounts.Igst * sign, amounts.Cgst * sign, amounts.Sgst * sign, amounts.Cess * sign);

    private static Gstr2bAmounts Normalized(Gstr2bAmounts amounts) =>
        new(FinancialOperationHasher.NormalizeAmount(amounts.TaxableValue),
            FinancialOperationHasher.NormalizeAmount(amounts.Igst),
            FinancialOperationHasher.NormalizeAmount(amounts.Cgst),
            FinancialOperationHasher.NormalizeAmount(amounts.Sgst),
            FinancialOperationHasher.NormalizeAmount(amounts.Cess));
}
