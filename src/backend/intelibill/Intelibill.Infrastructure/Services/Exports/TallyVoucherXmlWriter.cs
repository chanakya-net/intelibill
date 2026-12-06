using System.Globalization;
using System.Xml.Linq;
using Intelibill.Application.Features.Exports.Accounting;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallyVoucherXmlWriter
{
    private const string AccountingVoucherView = "Accounting Voucher View";

    internal static XElement ToXml(AccountingVoucher voucher)
    {
        var element = new XElement(
            "VOUCHER",
            new XAttribute("REMOTEID", voucher.RemoteId),
            new XAttribute("VCHTYPE", voucher.Type),
            new XAttribute("ACTION", "Create"),
            new XAttribute("OBJVIEW", AccountingVoucherView));

        element.Add(new XElement("DATE", FormatDate(voucher.Date)));
        element.Add(new XElement("VOUCHERTYPENAME", voucher.Type));
        element.Add(new XElement("VOUCHERNUMBER", voucher.Number));
        element.Add(new XElement("REFERENCE", voucher.Reference));
        element.Add(new XElement("REFERENCEDATE", FormatDate(voucher.ReferenceDate)));

        if (!string.IsNullOrWhiteSpace(voucher.PartyLedger))
        {
            element.Add(new XElement("PARTYLEDGERNAME", voucher.PartyLedger));
        }

        element.Add(new XElement("PERSISTEDVIEW", AccountingVoucherView));
        element.Add(new XElement("ISINVOICE", "No"));

        if (!string.IsNullOrWhiteSpace(voucher.Narration))
        {
            element.Add(new XElement("NARRATION", voucher.Narration));
        }

        foreach (var (line, isParty) in OrderLinesWithPartyFirst(voucher))
        {
            element.Add(BuildLedgerEntry(line, isParty));
        }

        return element;
    }

    private static IEnumerable<(AccountingVoucherLine Line, bool IsParty)> OrderLinesWithPartyFirst(AccountingVoucher voucher)
    {
        var partyIndex = -1;
        if (!string.IsNullOrWhiteSpace(voucher.PartyLedger))
        {
            for (var index = 0; index < voucher.Lines.Count; index++)
            {
                if (string.Equals(voucher.Lines[index].Ledger, voucher.PartyLedger, StringComparison.Ordinal))
                {
                    partyIndex = index;
                    break;
                }
            }
        }

        if (partyIndex >= 0)
        {
            yield return (voucher.Lines[partyIndex], true);
        }

        for (var index = 0; index < voucher.Lines.Count; index++)
        {
            if (index != partyIndex)
            {
                yield return (voucher.Lines[index], false);
            }
        }
    }

    private static XElement BuildLedgerEntry(AccountingVoucherLine line, bool isParty)
    {
        var signedAmount = line.IsDebit ? -line.Amount : line.Amount;
        var formattedAmount = signedAmount.ToString("F2", CultureInfo.InvariantCulture);

        var entry = new XElement(
            "ALLLEDGERENTRIES.LIST",
            new XElement("LEDGERNAME", line.Ledger),
            new XElement("ISDEEMEDPOSITIVE", line.IsDebit ? "Yes" : "No"),
            new XElement("ISPARTYLEDGER", isParty ? "Yes" : "No"),
            new XElement("AMOUNT", formattedAmount));

        if (line.Bill is { } bill)
        {
            entry.Add(new XElement(
                "BILLALLOCATIONS.LIST",
                new XElement("NAME", bill.Name),
                new XElement("BILLTYPE", FormatBillType(bill.Kind)),
                new XElement("AMOUNT", formattedAmount)));
        }

        return entry;
    }

    private static string FormatBillType(AccountingBillKind kind) =>
        kind switch
        {
            AccountingBillKind.NewReference => "New Ref",
            AccountingBillKind.AgainstReference => "Agst Ref",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown accounting bill allocation kind.")
        };

    private static string FormatDate(DateOnly date) =>
        date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
}
