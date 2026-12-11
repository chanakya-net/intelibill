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
        WriteToStream(stream, document);
        return stream.ToArray();
    }

    internal static void WriteToStream(Stream destination, XDocument document)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(document);

        using var writer = XmlWriter.Create(destination, CreateSettings());
        document.Save(writer);
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    internal static void WriteEnvelope(
        Stream destination,
        string reportName,
        string? companyName,
        string accountingExportVersion,
        IEnumerable<XElement> messages,
        string? extraComment = null,
        CancellationToken cancellationToken = default)
#pragma warning restore IB1004
    {
        WriteEnvelopeCore(
            destination,
            reportName,
            companyName,
            accountingExportVersion,
            extraComment,
            writer =>
            {
                foreach (var message in messages)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    message.WriteTo(writer);
                }
            });
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    internal static void WritePayloadEnvelope(
        Stream destination,
        string reportName,
        string? companyName,
        string accountingExportVersion,
        IEnumerable<XElement> payloads,
        string? extraComment = null,
        CancellationToken cancellationToken = default)
#pragma warning restore IB1004
    {
        WriteEnvelopeCore(
            destination,
            reportName,
            companyName,
            accountingExportVersion,
            extraComment,
            writer =>
            {
                foreach (var payload in payloads)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    writer.WriteStartElement("TALLYMESSAGE");
                    writer.WriteAttributeString("xmlns", "UDF", null, "TallyUDF");
                    payload.WriteTo(writer);
                    writer.WriteEndElement();
                }
            });
    }

    private static void WriteEnvelopeCore(
        Stream destination,
        string reportName,
        string? companyName,
        string accountingExportVersion,
        string? extraComment,
        Action<XmlWriter> writeMessages)
    {
        ArgumentNullException.ThrowIfNull(destination);

        using var writer = XmlWriter.Create(destination, CreateSettings());
        writer.WriteStartDocument();
        writer.WriteComment($" Intelibill sales export; Tally format {FormatId}; accounting v{accountingExportVersion} ");
        if (!string.IsNullOrEmpty(extraComment))
        {
            writer.WriteComment(extraComment);
        }

        writer.WriteStartElement("ENVELOPE");
        writer.WriteStartElement("HEADER");
        writer.WriteElementString("TALLYREQUEST", "Import Data");
        writer.WriteEndElement();

        writer.WriteStartElement("BODY");
        writer.WriteStartElement("IMPORTDATA");
        writer.WriteStartElement("REQUESTDESC");
        writer.WriteElementString("REPORTNAME", reportName);
        if (!string.IsNullOrWhiteSpace(companyName))
        {
            writer.WriteStartElement("STATICVARIABLES");
            writer.WriteElementString("SVCURRENTCOMPANY", companyName);
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
        writer.WriteStartElement("REQUESTDATA");
        writeMessages(writer);
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndDocument();
        writer.Flush();
    }

    private static XmlWriterSettings CreateSettings() =>
        new()
        {
            Encoding = Utf8WithoutBom,
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace,
            OmitXmlDeclaration = false,
            CloseOutput = false,
        };
}
