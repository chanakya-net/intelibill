using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Tally;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed partial class TallySupplementalVouchers
{
    private static void AddInputTax(
        TallyLedgerResolver ledgers,
        List<AccountingVoucherLine> lines,
        InwardTaxPosting posting,
        bool debitPurchase)
    {
        foreach (var component in posting.Components.Where(component => component.Amount != 0m))
        {
            var rate = TallyProfileRules.Rate(component.Rate);
            var qualifier = $"{component.Head}:{rate}";
            var label = component.Head.ToUpperInvariant();
            var dutyHead = component.Head switch
            {
                "Cgst" => "Central Tax",
                "Sgst" or "Utgst" => "State Tax",
                "Igst" => "Integrated Tax",
                _ => "Cess",
            };
            if (posting.Eligible)
            {
                var ledger = posting.ReverseCharge
                    ? ledgers.Ledger("RcmInputTax", qualifier, $"Input {label} {rate}% (RCM)", "Duties & Taxes", dutyHead)
                    : ledgers.Ledger("InputTax", qualifier, $"Input {label} {rate}%", "Duties & Taxes", dutyHead);
                lines.Add(new(ledger, component.Amount, debitPurchase));
            }

            if (posting.ReverseCharge)
            {
                var ledger = ledgers.Ledger("RcmOutputLiability", qualifier,
                    $"{label} RCM Payable {rate}%", "Duties & Taxes", dutyHead);
                lines.Add(new(ledger, component.Amount, !debitPurchase));
            }
        }
    }

    private static IEnumerable<TaxComponent> TaxComponents(
        (decimal Rate, decimal CessRate) rates,
        decimal igst,
        decimal cgst,
        decimal local,
        decimal cess,
        bool utgst) =>
        [new("Igst", rates.Rate, igst), new("Cgst", rates.Rate / 2m, cgst), new(utgst ? "Utgst" : "Sgst", rates.Rate / 2m, local),
            new("Cess", rates.CessRate, cess)];

    private sealed record TaxComponent(string Head, decimal Rate, decimal Amount);
    private sealed record InwardTaxPosting(IEnumerable<TaxComponent> Components, bool Eligible, bool ReverseCharge);
}
