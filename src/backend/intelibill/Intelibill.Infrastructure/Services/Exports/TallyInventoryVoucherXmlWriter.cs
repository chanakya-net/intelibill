using System.Globalization;
using System.Xml.Linq;
using Intelibill.Application.Features.Exports.Accounting;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallyInventoryVoucherXmlWriter
{
    private const string InvoiceView = "Invoice Voucher View";

    internal static XElement ToXml(AccountingVoucher voucher, string godown)
    {
        if (voucher.Inventory.Count == 0)
        {
            return TallyVoucherXmlWriter.ToXml(voucher);
        }

        var journal = voucher.Lines.Count == 0;
        var narrative = journal ? voucher : WithoutAllocatedAmounts(voucher);
        var xml = TallyVoucherXmlWriter.ToXml(narrative);
        if (journal)
        {
            xml.Attribute("OBJVIEW")?.Remove();
            xml.Element("PERSISTEDVIEW")?.Remove();
            xml.Element("ISINVOICE")?.Remove();
        }
        else
        {
            SetInvoiceView(xml);
        }

        foreach (var line in voucher.Inventory)
        {
            xml.Add(InventoryEntry(line, godown, journal));
        }

        return xml;
    }

    private static void SetInvoiceView(XElement xml)
    {
        xml.SetAttributeValue("OBJVIEW", InvoiceView);
        xml.SetElementValue("OBJVIEW", InvoiceView);
        xml.SetElementValue("PERSISTEDVIEW", InvoiceView);
        xml.SetElementValue("ISINVOICE", "Yes");
        foreach (var ledger in xml.Elements("ALLLEDGERENTRIES.LIST"))
        {
            ledger.Name = "LEDGERENTRIES.LIST";
        }
    }

    private static AccountingVoucher WithoutAllocatedAmounts(AccountingVoucher voucher)
    {
        var allocations = voucher.Inventory
            .Where(line => line.Ledger is not null)
            .GroupBy(line => (line.Ledger!, line.IsDebit))
            .ToDictionary(group => group.Key, group => group.Sum(line => line.Amount));
        var lines = new List<AccountingVoucherLine>();

        foreach (var line in voucher.Lines)
        {
            var key = (line.Ledger, line.IsDebit);
            var allocated = Math.Min(line.Amount, allocations.GetValueOrDefault(key));
            if (allocated > 0m)
            {
                allocations[key] -= allocated;
            }

            if (line.Amount > allocated)
            {
                lines.Add(line with { Amount = line.Amount - allocated });
            }
        }

        return voucher with { Lines = lines };
    }

    private static XElement InventoryEntry(AccountingInventoryLine row, string godown, bool journal)
    {
        var elementName = journal
            ? row.IsStockIn ? "INVENTORYENTRIESIN.LIST" : "INVENTORYENTRIESOUT.LIST"
            : "ALLINVENTORYENTRIES.LIST";
        var positive = row.IsStockIn ? "Yes" : "No";
        var isDebit = journal ? row.IsStockIn : row.IsDebit;
        var signedAmount = Money(isDebit ? -row.Amount : row.Amount);
        var quantity = Quantity(row.Quantity, row.Unit, row.QuantityScale);
        var result = new XElement(
            elementName,
            new XElement("STOCKITEMNAME", row.StockItem),
            new XElement("ISDEEMEDPOSITIVE", positive),
            new XElement("RATE", Rate(row.Rate, row.Unit)),
            new XElement("AMOUNT", signedAmount),
            new XElement("ACTUALQTY", quantity),
            new XElement("BILLEDQTY", quantity),
            new XElement(
                "BATCHALLOCATIONS.LIST",
                new XElement("GODOWNNAME", godown),
                new XElement("BATCHNAME", row.Batch),
                !journal ? new XElement("DESTINATIONGODOWNNAME", godown) : null,
                new XElement("AMOUNT", signedAmount),
                new XElement("ACTUALQTY", quantity),
                new XElement("BILLEDQTY", quantity)));

        if (row.Ledger is not null)
        {
            result.Add(new XElement(
                "ACCOUNTINGALLOCATIONS.LIST",
                new XElement("LEDGERNAME", row.Ledger),
                new XElement("ISDEEMEDPOSITIVE", row.IsDebit ? "Yes" : "No"),
                new XElement("AMOUNT", signedAmount)));
        }

        return result;
    }

    internal static string Quantity(decimal amount, string unit, int quantityScale) =>
        $"{amount.ToString($"F{quantityScale}", CultureInfo.InvariantCulture)} {unit}";

    internal static string Rate(decimal rate, string unit) =>
        $"{rate.ToString("0.00######", CultureInfo.InvariantCulture)}/{unit}";

    internal static string Money(decimal amount) => amount.ToString("F2", CultureInfo.InvariantCulture);
}
