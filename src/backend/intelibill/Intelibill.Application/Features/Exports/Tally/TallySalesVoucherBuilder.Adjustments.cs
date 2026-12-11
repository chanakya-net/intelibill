using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Exports.Tally;

public static partial class TallySalesVoucherBuilder
{
#pragma warning disable CA1062 // An explicit null guard on these inputs would change exception behavior.
    public static AccountingVoucher Return(
        ReturnAdjustmentEntry entry,
        Sale original,
        TallyLedgerResolver ledgers,
        Func<Guid?, DateTimeOffset, string> returnReversalLedger)
    {
        var debit = !entry.IsReversal;
        var lines = new List<AccountingVoucherLine>();
        AddReturnRevenue(lines, entry, ledgers, debit);
        AddReturnTaxes(lines, entry, ledgers, debit);
        if (entry.NonTaxAdjustment != 0m)
        {
            var ledger = ledgers.Ledger("SalesReturnAdjustments", "", "Sales Return Adjustments", "Indirect Expenses");
            Add(lines, ledger, Math.Abs(entry.NonTaxAdjustment), debit);
        }

        var party = AddReturnSettlements(lines, entry, original, ledgers, debit, returnReversalLedger);
        var document = entry.CreditNoteDocument;
        var number = document?.Number ?? entry.ReturnNumber;
        var reference = entry.IsReversal ? number : document?.Original.Number ?? entry.InvoiceNumber;
        var referenceDate = entry.IsReversal
            ? document?.BusinessDate ?? entry.ReturnBusinessDate
            : document?.Original.BusinessDate ?? entry.InvoiceBusinessDate;

        return new AccountingVoucher(
            entry.IsReversal ? $"{entry.SaleReturnId:D}-void" : entry.SaleReturnId.ToString("D"),
            entry.IsReversal ? $"{number}-VOID" : number,
            entry.IsReversal ? "Journal" : "Credit Note",
            entry.BusinessDate,
            reference,
            referenceDate,
            entry.IsReversal ? entry.VoidReason : null,
            lines)
        {
            PartyLedger = party ?? (entry.IsReversal ? null : lines.FirstOrDefault(line => !line.IsDebit)?.Ledger),
            Gst = document is not null && !entry.IsReversal
                ? GstDetails(document.Seller, document.Buyer, document.PlaceOfSupplyStateName)
                : null,
        };
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on entry and ledgers and original would change exception behavior.
    public static AccountingVoucher Cancellation(SaleCancellationAdjustmentEntry entry, Sale original, TallyLedgerResolver ledgers)
    {
        var lines = new List<AccountingVoucherLine>();
        if (entry.RevenueAmount != 0m)
        {
            if (ledgers.UsesSalesByRate)
            {
                lines.AddRange(RevenueLines(original, ledgers).Select(line => line with { IsDebit = true }));
            }
            else
            {
                Add(lines, ledgers.Sales(0m, null), entry.RevenueAmount, true);
            }
        }
        if (entry.CashRefundAmount != 0m)
        {
            Add(lines, Cash(ledgers), entry.CashRefundAmount, false);
        }

        var party = entry.DueReductionAmount > 0m ? Customer(original, ledgers) : null;
        if (party is not null)
        {
            Add(lines, party, entry.DueReductionAmount, false,
                new AccountingBillAllocation(entry.InvoiceNumber, AccountingBillKind.AgainstReference));
        }

        return new AccountingVoucher(
            entry.CancellationId.ToString("D"), entry.ReferenceNumber, "Journal", entry.BusinessDate,
            entry.InvoiceNumber, entry.InvoiceBusinessDate,
            $"Cancellation ({entry.PolicyVersion}): {entry.Reason}. {entry.Disclaimer}", lines)
        {
            PartyLedger = party,
        };
    }
#pragma warning restore CA1062

    private static void AddReturnRevenue(
        List<AccountingVoucherLine> lines,
        ReturnAdjustmentEntry entry,
        TallyLedgerResolver ledgers,
        bool debit)
    {
        IEnumerable<(decimal Rate, string? Class, decimal Amount)> sources = entry.CreditNoteDocument is { } document
            ? document.Lines.Select(line => (line.TaxRatePercent, (string?)line.SupplyClass.ToString(), line.TaxableValue))
            : entry.TaxComponents.Select(line => (line.TaxRatePercent, (string?)null, Math.Abs(line.TaxableAmount)));

        foreach (var group in sources.Where(line => line.Amount != 0m).GroupBy(line => ledgers.Sales(line.Rate, line.Class)))
        {
            Add(lines, group.Key, group.Sum(line => line.Amount), debit);
        }
    }

    private static void AddReturnTaxes(
        List<AccountingVoucherLine> lines,
        ReturnAdjustmentEntry entry,
        TallyLedgerResolver ledgers,
        bool debit)
    {
        if (entry.DocumentTaxComponents is { } components)
        {
            foreach (var component in components.Where(component => component.Amount != 0m))
            {
                Add(lines, OutputTax(ledgers, component.Kind.ToString(), component.RatePercent), Math.Abs(component.Amount), debit);
            }
            return;
        }

        foreach (var tax in entry.TaxComponents.Where(tax => tax.TaxAmount != 0m))
        {
            Add(lines, OutputTax(ledgers, "Gst", tax.TaxRatePercent), Math.Abs(tax.TaxAmount), debit);
        }
    }

    private static string? AddReturnSettlements(
        List<AccountingVoucherLine> lines,
        ReturnAdjustmentEntry entry,
        Sale original,
        TallyLedgerResolver ledgers,
        bool debit,
        Func<Guid?, DateTimeOffset, string> returnReversalLedger)
    {
        string? party = null;
        foreach (var settlement in entry.Settlements)
        {
            if (settlement.Kind == ReturnSettlementKind.ReceivableReduction)
            {
                party = Customer(original, ledgers);
                Add(lines, party, Math.Abs(settlement.Amount), !debit,
                    new AccountingBillAllocation(entry.InvoiceNumber, AccountingBillKind.AgainstReference));
                continue;
            }

            var ledger = settlement.Kind == ReturnSettlementKind.StoreCreditIssued
                ? entry.IsReversal ? returnReversalLedger(settlement.CreditNoteId, entry.PostedAt) : StoreCredit(ledgers)
                : ledgers.Ledger("RefundClearing", "", "Customer Refunds Clearing", "Current Liabilities");
            Add(lines, ledger, Math.Abs(settlement.Amount), !debit);
        }

        return party;
    }
}
