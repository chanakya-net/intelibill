using System.Globalization;
using System.Xml.Linq;
using Intelibill.Application.Features.Exports.Accounting;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallyVoucherXmlWriter
{
    internal static XElement ToXml(AccountingVoucher voucher)
    {
        var element = new XElement("VOUCHER", new XAttribute("ACTION", "Create"));
        element.Add(new XElement("VOUCHERNUMBER", voucher.Number));
        element.Add(new XElement("VOUCHERTYPE", voucher.Type));
        element.Add(new XElement("DATE", FormatDate(voucher.Date)));

        element.Add(new XElement(
            "REFERENCE",
            new XElement("REFERENCENUMBER", voucher.Reference),
            new XElement("REFERENCEDATE", FormatDate(voucher.ReferenceDate))));

        if (!string.IsNullOrWhiteSpace(voucher.Narration))
        {
            element.Add(new XElement("NARRATION", voucher.Narration));
        }

        var lineNumber = 1;
        foreach (var line in voucher.Lines)
        {
            element.Add(new XElement(
                "VOUCHERLINE",
                new XAttribute("LINENUMBER", (lineNumber++).ToString(CultureInfo.InvariantCulture)),
                new XElement("LEDGER", line.Ledger),
                new XElement("AMOUNT", line.Amount.ToString("F2", CultureInfo.InvariantCulture)),
                new XElement("ISDEBIT", line.IsDebit ? "Yes" : "No")));
        }

        return element;
    }

    private static string FormatDate(DateOnly date) =>
        date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
}
