using System.Globalization;
using System.Xml.Linq;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Tally;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallyOpeningBalanceXmlWriter
{
    internal static XDocument ToXml(TallyOpeningBalances source, TallyLedgerResolver ledger)
    {
        var partyByName = source.Parties.ToLookup(
            party => ledger.Party(party.Kind, party.Id, party.Name, party.Gstin, party.StateCode, party.Registration),
            StringComparer.OrdinalIgnoreCase);
        var cash = ledger.Ledger("Cash", "", "Cash", "Cash-in-Hand");
        var banks = source.Banks.Select(bank => ledger.Ledger("Bank", bank.Id.ToString("D"), bank.Name, "Bank Accounts"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var balances = TallyMasterXmlWriter.Masters(ledger.Masters)
            .Select(element => OpeningLedger(element, partyByName, cash, source.CountedCash, banks));

        var stock = source.Stock.GroupBy(batch => batch.Item.Id).OrderBy(group => group.Key).ToArray();
        var items = stock.Select(group => group.First().Item).ToArray();
        var openings = stock.Select(group => StockOpening(group.First().Item, group, ledger.DefaultGodownName));
        var messages = balances.Concat(TallyStockMasterXmlWriter.Messages(items, openings));
        var document = TallyEnvelopeWriter.Build(
            TallyEnvelopeWriter.AllMastersReportName, ledger.CompanyName, SalesExportMetadataDto.CurrentAccountingExportVersion, messages);
        document.Root?.AddBeforeSelf(new XComment(
            $" Opening balances through {source.AsOf:yyyy-MM-dd}. Cash uses counted till closes. Bank balances are zero. "));
        return document;
    }

    private static XElement OpeningLedger(
        XElement element, ILookup<string, TallyOpeningParty> parties, string cash, decimal amount, HashSet<string> banks)
    {
        if (element.Name.LocalName == "LEDGER" && element.Attribute("NAME")?.Value is { } name)
        {
            if (parties[name].FirstOrDefault() is { } party)
            {
                AddPartyBalance(element, party);
            }
            else if (name == cash || banks.Contains(name))
            {
                element.Add(new XElement("OPENINGBALANCE", Money(name == cash ? -amount : 0m)));
            }
        }

        return TallyStockMasterXmlWriter.Message(element);
    }

    private static void AddPartyBalance(XElement element, TallyOpeningParty party)
    {
        element.SetElementValue("ISBILLWISEON", "Yes");
        element.Add(new XElement("OPENINGBALANCE", Money(-party.Balance)));
        foreach (var bill in party.Bills)
        {
            element.Add(new XElement(
                "BILLALLOCATIONS.LIST",
                new XElement("NAME", bill.Number),
                new XElement("BILLDATE", bill.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)),
                new XElement("OPENINGBALANCE", Money(-bill.Balance))));
        }
    }

    private static XElement StockOpening(TallyStockMaster item, IEnumerable<TallyOpeningStockBatch> source, string godown)
    {
        var batches = source.OrderBy(batch => batch.BatchId).ToArray();
        var unit = TallyStockNames.Unit(item.UnitCode, item.QuantityScale);
        var element = TallyStockMasterXmlWriter.Item(item);
        var quantity = batches.Sum(batch => batch.Quantity);
        var value = batches.Sum(batch => batch.Value);
        AddStockAmounts(element, quantity, value / quantity, value, unit, item.QuantityScale);
        foreach (var batch in batches)
        {
            var allocation = new XElement(
                "BATCHALLOCATIONS.LIST",
                new XElement("BATCHNAME", TallyStockNames.Batch(batch.BatchId)),
                new XElement("GODOWNNAME", godown));
            AddStockAmounts(allocation, batch.Quantity, batch.Rate, batch.Value, unit, item.QuantityScale);
            element.Add(allocation);
        }

        return element;
    }

    private static void AddStockAmounts(XElement element, decimal quantity, decimal rate, decimal value, string unit, int scale)
    {
        element.Add(
            new XElement("OPENINGBALANCE", TallyInventoryVoucherXmlWriter.Quantity(quantity, unit, scale)),
            new XElement("OPENINGRATE", TallyInventoryVoucherXmlWriter.Rate(rate, unit)),
            // Tally writes a debit opening value negative, as its own XML exports do (-10000.00 for stock worth 10000).
            new XElement("OPENINGVALUE", Money(-value)));
    }

    private static string Money(decimal value) => TallyInventoryVoucherXmlWriter.Money(value);
}
