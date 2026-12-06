using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallyEnvelopeWriter
{
    internal const string FormatId = "tallyprime/1";
    internal const string AllMastersReportName = "All Masters";
    internal const string VouchersReportName = "Vouchers";

    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    internal static XDocument Build(
        string reportName,
        string? companyName,
        string accountingExportVersion,
        IEnumerable<XElement> messages)
    {
        var requestDesc = new XElement(
            "REQUESTDESC",
            new XElement("REPORTNAME", reportName));

        if (!string.IsNullOrWhiteSpace(companyName))
        {
            requestDesc.Add(new XElement(
                "STATICVARIABLES",
                new XElement("SVCURRENTCOMPANY", companyName)));
        }

        var requestData = new XElement("REQUESTDATA");
        foreach (var message in messages)
        {
            requestData.Add(message);
        }

        var envelope = new XElement(
            "ENVELOPE",
            new XElement(
                "HEADER",
                new XElement("TALLYREQUEST", "Import Data")),
            new XElement(
                "BODY",
                new XElement("IMPORTDATA", requestDesc, requestData)));

        return new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XComment($" Intelibill sales export; Tally format {FormatId}; accounting v{accountingExportVersion} "),
            envelope);
    }

    internal static byte[] ToUtf8Bytes(XDocument document)
    {
        using var stream = new MemoryStream();
        var settings = new XmlWriterSettings
        {
            Encoding = Utf8WithoutBom,
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace,
            OmitXmlDeclaration = false,
        };

        using (var writer = XmlWriter.Create(stream, settings))
        {
            document.Save(writer);
        }

        return stream.ToArray();
    }
}
