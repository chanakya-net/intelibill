using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Exports.Tally;

public static partial class TallySalesVoucherBuilder
{
#pragma warning disable CA1062 // An explicit null guard on ledgers and sale would change exception behavior.
    public static ErrorOr<IReadOnlyList<AccountingVoucher>> Sales(
        Sale sale,
        TallyLedgerResolver ledgers,
        IReadOnlyDictionary<Guid, string> banks)
    {
        if (sale.TotalAmount == 0m)
        {
            return Array.Empty<AccountingVoucher>();
        }

        var salesLines = RevenueLines(sale, ledgers);
        AddTaxLines(salesLines, sale, ledgers);
        if (sale.InvoiceDocument is { Totals.RoundingAdjustment: not 0m } invoice)
        {
            var rounding = invoice.Totals.RoundingAdjustment;
            Add(salesLines, ledgers.Ledger("RoundOff", "", "Round Off", "Indirect Expenses"), Math.Abs(rounding), rounding < 0m);
        }

        var tender = SaleTender(sale, ledgers, banks);
        if (tender.IsError)
        {
            return tender.Errors;
        }

        var number = sale.InvoiceNumber;
        var date = sale.BusinessDate;
        var customer = sale.DueAmount > 0m || (sale.CustomerId is null && ledgers.UsesWalkInDebtor)
            ? Customer(sale, ledgers)
            : null;
        var receivesSeparately = sale.CustomerId is null && ledgers.UsesWalkInDebtor && tender.Value.Count > 0;
        var due = sale.DueAmount + (receivesSeparately ? sale.PaidAmount : 0m);
        if (customer is not null)
        {
            Add(salesLines, customer, due, true, new AccountingBillAllocation(number, AccountingBillKind.NewReference));
        }

        if (!receivesSeparately)
        {
            salesLines.AddRange(tender.Value);
        }

        if (sale.CreditNoteAppliedAmount > 0m)
        {
            Add(salesLines, StoreCredit(ledgers), sale.CreditNoteAppliedAmount, true);
        }

        var voucher = new AccountingVoucher(sale.Id.ToString("D"), number, "Sales", date, number, date, null, salesLines)
        {
            PartyLedger = salesLines.FirstOrDefault(line => line.IsDebit)?.Ledger,
            Gst = sale.InvoiceDocument is { } document
                ? GstDetails(document.Seller, document.Buyer, document.PlaceOfSupplyStateName)
                : null,
        };
        if (!receivesSeparately || customer is null)
        {
            return new[] { voucher };
        }

        var settlement = tender.Value.ToList();
        Add(settlement, customer, sale.PaidAmount, false, new AccountingBillAllocation(number, AccountingBillKind.AgainstReference));
        var receipt = new AccountingVoucher(
            WalkInReceiptId(sale.Id), $"{number}-PAY", "Receipt", date, number, date, null, settlement)
        {
            PartyLedger = customer,
        };
        return new[] { voucher, receipt };
    }
#pragma warning restore CA1062

    private static List<AccountingVoucherLine> RevenueLines(Sale sale, TallyLedgerResolver ledgers)
    {
        var lines = sale.InvoiceDocument is { } document
            ? document.Lines.Select(line => (Amount: line.TaxableValue, Rate: line.TaxRatePercent, Supply: line.SupplyClass?.ToString()))
            : sale.Items.Select(line => (Amount: line.TaxableAmount, Rate: line.TaxRatePercent, Supply: (string?)null));

        return lines.Where(line => line.Amount != 0m)
            .GroupBy(line => ledgers.Sales(line.Rate, line.Supply))
            .Select(group => new AccountingVoucherLine(group.Key, group.Sum(line => line.Amount), false))
            .OrderBy(line => line.Ledger, StringComparer.Ordinal)
            .ToList();
    }

    private static void AddTaxLines(List<AccountingVoucherLine> lines, Sale sale, TallyLedgerResolver ledgers)
    {
        if (sale.InvoiceDocument is { } invoice)
        {
            foreach (var component in invoice.Totals.Components.Where(component => component.Amount != 0m))
            {
                Add(lines, OutputTax(ledgers, component.Kind.ToString(), component.RatePercent), component.Amount, false);
            }
            return;
        }

        var taxGroups = sale.Items.Where(item => item.TaxAmount != 0m)
            .GroupBy(item => item.TaxRatePercent)
            .OrderBy(group => group.Key);
        foreach (var rate in taxGroups)
        {
            Add(lines, OutputTax(ledgers, "Gst", rate.Key), rate.Sum(item => item.TaxAmount), false);
        }
    }

    private static ErrorOr<List<AccountingVoucherLine>> SaleTender(
        Sale sale,
        TallyLedgerResolver ledgers,
        IReadOnlyDictionary<Guid, string> banks)
    {
        var lines = new List<AccountingVoucherLine>();
        if (sale.PaidAmount == 0m)
        {
            return lines;
        }

        if (sale.TenderLines is { Count: > 0 } tenders)
        {
            foreach (var tender in tenders)
            {
                var name = Tender(ledgers, tender.Method, tender.BankAccountId, banks, sale.InvoiceNumber);
                if (name.IsError)
                {
                    return name.Errors;
                }

                Add(lines, name.Value, tender.AppliedAmount, true);
            }
            return lines;
        }

        var method = sale.PaymentMethod switch
        {
            PaymentMethod.Cash => ReceiptTenderMethod.Cash,
            PaymentMethod.UPI => ReceiptTenderMethod.Upi,
            PaymentMethod.Card => ReceiptTenderMethod.Card,
            _ => ReceiptTenderMethod.UnknownRecordedMethod,
        };
        var legacyTender = Tender(ledgers, method, null, banks, sale.InvoiceNumber);
        if (legacyTender.IsError)
        {
            return legacyTender.Errors;
        }

        Add(lines, legacyTender.Value, sale.PaidAmount, true);
        return lines;
    }

    private static ErrorOr<string> Tender(
        TallyLedgerResolver ledgers,
        ReceiptTenderMethod method,
        Guid? bankId,
        IReadOnlyDictionary<Guid, string> banks,
        string number)
    {
        if (method == ReceiptTenderMethod.Cash)
        {
            return Cash(ledgers);
        }

        if (bankId is { } id)
        {
            if (banks.TryGetValue(id, out var bank))
            {
                return ledgers.Ledger("Bank", id.ToString("D"), bank, "Bank Accounts");
            }

            if (ledgers.Mapping("Bank", id.ToString("D")) is { } mapped)
            {
                return ledgers.Ledger("Bank", id.ToString("D"), mapped.LedgerName, mapped.ParentGroup);
            }

            return ledgers.UnresolvedTender("Sale", number);
        }

        return method switch
        {
            ReceiptTenderMethod.Upi => ledgers.Ledger("UpiClearing", "", "UPI", "Bank Accounts"),
            ReceiptTenderMethod.Card => ledgers.Ledger("CardClearing", "", "Card", "Bank Accounts"),
            ReceiptTenderMethod.Cheque => ledgers.Ledger("ChequeClearing", "", "Cheque Clearing", "Bank Accounts"),
            ReceiptTenderMethod.BankTransfer => ledgers.Ledger("BankTransferClearing", "", "Bank Transfer Clearing", "Bank Accounts"),
            _ => ledgers.Mapping("UnknownTender", "") is { } fallback
                ? ledgers.Ledger("UnknownTender", "", fallback.LedgerName, fallback.ParentGroup)
                : ledgers.UnresolvedTender("Sale", number),
        };
    }

    private static string Customer(Sale sale, TallyLedgerResolver ledgers)
    {
        var buyer = sale.InvoiceDocument?.Buyer;
        return sale.CustomerId is { } customerId
            ? ledgers.Party("Customer", customerId, buyer?.Name ?? sale.CustomerName ?? "Customer", buyer?.Gstin, buyer?.StateCode)
            : ledgers.Ledger("WalkInDebtor", "", "Walk-in Customer", "Sundry Debtors");
    }

    private static string OutputTax(TallyLedgerResolver ledgers, string kind, decimal rate)
    {
        var formattedRate = TallyProfileRules.Rate(rate);
        var head = kind switch
        {
            "Cgst" => "Central Tax",
            "Sgst" or "Utgst" => "State Tax",
            "Igst" => "Integrated Tax",
            "Cess" => "Cess",
            _ => null,
        };
        return ledgers.Ledger(
            "OutputTax", $"{kind}:{formattedRate}", $"Output {kind.ToUpperInvariant()} {formattedRate}%", "Duties & Taxes", head);
    }

    private static AccountingVoucherGst GstDetails(
        InvoiceSeller seller,
        InvoiceBuyer buyer,
        string placeOfSupply) =>
        new(seller.Gstin, seller.StateName, buyer.Name, buyer.Gstin, buyer.StateName, placeOfSupply);

    public static string WalkInReceiptId(Guid saleId) => $"{saleId:D}-walkin-payment";

#pragma warning disable CA1062 // An explicit null guard on ledgers would change exception behavior.
    public static string Cash(TallyLedgerResolver ledgers) => ledgers.Ledger("Cash", "", "Cash", "Cash-in-Hand");
#pragma warning restore CA1062

    private static string StoreCredit(TallyLedgerResolver ledgers) =>
        ledgers.Ledger("StoreCreditLiability", "", "Credit Note Liability", "Current Liabilities");

    private static void Add(
        List<AccountingVoucherLine> lines,
        string name,
        decimal amount,
        bool debit,
        AccountingBillAllocation? bill = null)
    {
        if (amount != 0m)
        {
            lines.Add(new AccountingVoucherLine(name, amount, debit) { Bill = bill });
        }
    }
}
