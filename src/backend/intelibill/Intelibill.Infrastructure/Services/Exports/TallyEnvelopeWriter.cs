using System.Xml.Linq;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallyEnvelopeWriter
{
    internal static XElement Build(string accountingExportVersion, IEnumerable<XElement> messages)
    {
        var envelope = new XElement("ENVELOPE");

        envelope.Add(new XElement(
            "HEADER",
            new XElement("TALLYREQUEST", "Import"),
            new XElement("TYPE", "Data"),
            new XElement("ID", "SalesVoucherExport")));

        var requestData = new XElement("REQUESTDATA");
        foreach (var message in messages)
        {
            requestData.Add(message);
        }

        var importData = new XElement(
            "IMPORTDATA",
            new XElement("REQUESTDESC", $"Intelibill Sales Export (accounting v{accountingExportVersion})"),
            requestData);
        envelope.Add(new XElement("BODY", importData));

        return envelope;
    }
}
