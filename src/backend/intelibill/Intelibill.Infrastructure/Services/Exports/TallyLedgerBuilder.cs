using System.Xml.Linq;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales.DTOs;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallyLedgerBuilder
{
    internal const string SundryDebtorsGroup = "Sundry Debtors";

    /// <summary>The standard ledgers, every GST rate in the period and every ledger a voucher posts to.</summary>
    internal static List<string> ExtractUniqueLedgers(
        SalesExportDatasetDto dataset,
        IEnumerable<AccountingVoucher> vouchers)
    {
        var ledgers = new HashSet<string>(StringComparer.Ordinal)
        {
            TallyVoucherBuilder.SalesLedger,
            "Cash",
            "UPI",
            "Card",
            TallyVoucherBuilder.CustomerReceivableLedger,
            TallyVoucherBuilder.CreditNoteLiabilityLedger,
        };

        foreach (var row in dataset.SummaryRows)
        {
            ledgers.Add(TallyVoucherBuilder.CustomerLedgerName(row.CustomerName));
        }

        foreach (var taxRate in dataset.TaxBreakup.Select(t => t.TaxRatePercent).Distinct())
        {
            ledgers.Add(TallyVoucherBuilder.FormatGstLedgerName(taxRate));
        }

        foreach (var line in vouchers.SelectMany(v => v.Lines))
        {
            ledgers.Add(line.Ledger);
        }

        return ledgers.Order(StringComparer.Ordinal).ToList();
    }

    internal static XElement BuildLedgerMaster(string ledgerName)
    {
        var group = GetLedgerGroup(ledgerName);
        var isBillWise = string.Equals(group, SundryDebtorsGroup, StringComparison.Ordinal);

        return new XElement(
            "LEDGER",
            new XAttribute("NAME", ledgerName),
            new XAttribute("ACTION", "Create"),
            new XElement(
                "NAME.LIST",
                new XAttribute("TYPE", "String"),
                new XElement("NAME", ledgerName)),
            new XElement("PARENT", group),
            new XElement("ISBILLWISEON", isBillWise ? "Yes" : "No"));
    }

    internal static bool IsDebtorLedger(string ledgerName) =>
        string.Equals(GetLedgerGroup(ledgerName), SundryDebtorsGroup, StringComparison.Ordinal);

    internal static string GetLedgerGroup(string ledgerName)
    {
        if (ledgerName == TallyVoucherBuilder.SalesLedger)
        {
            return "Sales Accounts";
        }

        if (ledgerName == "Cash")
        {
            return "Cash-in-Hand";
        }

        if (ledgerName is "UPI" or "Card")
        {
            return "Bank Accounts";
        }

        if (ledgerName == TallyVoucherBuilder.CustomerReceivableLedger)
        {
            return SundryDebtorsGroup;
        }

        if (TallyVoucherBuilder.IsOutputTaxLedger(ledgerName))
        {
            return "Duties & Taxes";
        }

        if (ledgerName is TallyVoucherBuilder.CreditNoteLiabilityLedger or TallyVoucherBuilder.CustomerRefundsClearingLedger)
        {
            return "Current Liabilities";
        }

        if (ledgerName == TallyVoucherBuilder.SalesReturnAdjustmentsLedger)
        {
            return "Indirect Expenses";
        }

        if (ledgerName == TallyVoucherBuilder.WalkInCustomerLedger)
        {
            return SundryDebtorsGroup;
        }

        return SundryDebtorsGroup;
    }

    internal static XElement BuildTallyMessage(XElement payload) =>
        new("TALLYMESSAGE", new XAttribute(XNamespace.Xmlns + "UDF", "TallyUDF"), payload);
}
