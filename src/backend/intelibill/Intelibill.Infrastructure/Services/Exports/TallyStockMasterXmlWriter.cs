using System.Globalization;
using System.Xml.Linq;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallyStockNames
{
    internal static string Item(Guid id) => $"Item {id:N}";
    internal static string Batch(Guid id) => $"Batch {id:N}";

    internal static string Unit(string? unitCode, int scale) =>
        unitCode is null && scale > 0 ? $"OTH{scale}" : QuantityUnits.DocumentUnitFor(unitCode, scale);
}

internal static class TallyStockMasterXmlWriter
{
    private const string StockGroup = "Intelibill Stock";

    internal static IEnumerable<XElement> Messages(IEnumerable<TallyStockMaster> items)
    {
        var all = items.OrderBy(item => item.Id).ToArray();
        return Messages(all, all.Select(Item));
    }

    internal static IEnumerable<XElement> Messages(IReadOnlyList<TallyStockMaster> items, IEnumerable<XElement> stockItems)
    {
        if (items.Count == 0)
        {
            yield break;
        }

        foreach (var unit in items.GroupBy(item => TallyStockNames.Unit(item.UnitCode, item.QuantityScale)).OrderBy(group => group.Key))
        {
            yield return Message(new XElement(
                "UNIT",
                new XAttribute("NAME", unit.Key),
                new XElement("NAME", unit.Key),
                new XElement("ORIGINALNAME", unit.Key),
                new XElement("ISSIMPLEUNIT", "Yes"),
                new XElement("DECIMALPLACES", unit.Max(item => item.QuantityScale))));
        }

        yield return Message(new XElement(
            "STOCKGROUP",
            new XAttribute("NAME", StockGroup),
            new XElement("NAME", StockGroup),
            new XElement("PARENT", "Primary")));

        foreach (var item in stockItems)
        {
            yield return Message(item);
        }
    }

    internal static XElement Item(TallyStockMaster item)
    {
        var name = TallyStockNames.Item(item.Id);
        var xml = new XElement(
            "STOCKITEM",
            new XAttribute("NAME", name),
            new XElement("NAME", name),
            TallyProfileRules.IsXmlText(item.Name) ? new XElement("DESCRIPTION", item.Name) : null,
            new XElement("PARENT", StockGroup),
            new XElement("BASEUNITS", TallyStockNames.Unit(item.UnitCode, item.QuantityScale)),
            new XElement("ISBATCHWISEON", "Yes"),
            new XElement("GSTTYPEOFSUPPLY", "Goods"),
            new XElement("GSTAPPLICABLE", item.SupplyClass == GstSupplyClass.NonGst ? "Not Applicable" : "Applicable"));
        if (!string.IsNullOrWhiteSpace(item.HsnCode))
        {
            xml.Add(new XElement("HSNDETAILS.LIST", new XElement("HSNCODE", item.HsnCode)));
        }

        if (item.SupplyClass != GstSupplyClass.NonGst)
        {
            xml.Add(GstDetails(item));
        }

        return xml;
    }

    private static XElement GstDetails(TallyStockMaster item)
    {
        var classification = item.SupplyClass switch
        {
            GstSupplyClass.NilRated => "Nil Rated",
            GstSupplyClass.Exempt => "Exempt",
            _ => "Taxable",
        };
        var rate = item.Rate;
        return new XElement(
            "GSTDETAILS.LIST",
            new XElement("CALCULATIONTYPE", "On Value"),
            new XElement("TAXABILITY", classification),
            new XElement(
                "STATEWISEDETAILS.LIST",
                new XElement("STATENAME", "Any"),
                RateDetails("Integrated Tax", rate),
                RateDetails("Central Tax", rate / 2m),
                RateDetails("State Tax", rate / 2m)));
    }

    private static XElement RateDetails(string head, decimal value) =>
        new("RATEDETAILS.LIST",
            new XElement("GSTRATEDUTYHEAD", head),
            new XElement("GSTRATEVALUATIONTYPE", "Based on Value"),
            new XElement("GSTRATE", value.ToString("0.###", CultureInfo.InvariantCulture)));

    internal static XElement Message(XElement master) =>
        new("TALLYMESSAGE", new XAttribute(XNamespace.Xmlns + "UDF", "TallyUDF"), master);
}
