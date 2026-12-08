using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Infrastructure.Services.Exports.Streaming;

namespace Intelibill.Infrastructure.Services.GstReturns;

/// <summary>
/// Renders a <see cref="Gstr1Report"/> to deterministic GSTN GSTR-1 / IFF Offline Tool JSON using
/// <see cref="Utf8JsonWriter"/> with invariant formatting, fixed key ordering, 2-decimal monetary numbers,
/// <c>dd-MM-yyyy</c> dates, and omitted empty sections, and computes its lowercase hex SHA-256 hash.
/// </summary>
public sealed class Gstr1JsonRenderer : IGstr1JsonRenderer
{
    public Gstr1RenderedJson Render(Gstr1Report report)
    {
        ArgumentNullException.ThrowIfNull(report);

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            WriteReport(writer, report, CancellationToken.None);
        }

        var bytes = buffer.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var json = Encoding.UTF8.GetString(bytes);
        return new Gstr1RenderedJson(json, hash);
    }

    public async Task<string> WriteToStreamAsync(
        Gstr1Report report,
        Stream destination,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(destination);
        cancellationToken.ThrowIfCancellationRequested();

        using var hashingStream = new HashingWriteStream(destination);
        await using var writer = new Utf8JsonWriter(hashingStream, new JsonWriterOptions { Indented = false });
        WriteReport(writer, report, cancellationToken);
        await writer.FlushAsync(cancellationToken);
        return hashingStream.GetLowercaseHexHash();
    }

    private static void WriteReport(Utf8JsonWriter writer, Gstr1Report report, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        writer.WriteStartObject();
        writer.WriteString("gstin", report.Gstin);
        writer.WriteString("fp", report.Fp);

        WriteB2b(writer, report.B2b);
        WriteB2cl(writer, report.B2cl);
        WriteB2cs(writer, report.B2cs);
        WriteCdnr(writer, report.Cdnr);
        WriteCdnur(writer, report.Cdnur);
        WriteNil(writer, report.Exemp);
        WriteHsn(writer, report.HsnB2b, report.HsnB2c);
        WriteDocIssue(writer, report.Docs);

        writer.WriteEndObject();
    }

    private static void WriteB2b(Utf8JsonWriter writer, IReadOnlyList<Gstr1B2bInvoice> invoices)
    {
        if (invoices.Count == 0)
        {
            return;
        }

        writer.WriteStartArray("b2b");
        foreach (var buyerGroup in invoices.GroupBy(i => i.RecipientGstin, StringComparer.Ordinal))
        {
            writer.WriteStartObject();
            writer.WriteString("ctin", buyerGroup.Key);
            writer.WriteStartArray("inv");

            foreach (var inv in buyerGroup)
            {
                writer.WriteStartObject();
                writer.WriteString("inum", inv.InvoiceNumber);
                writer.WriteString("idt", FormatDate(inv.InvoiceDate));
                WriteMoney(writer, "val", inv.InvoiceValue);
                writer.WriteString("pos", inv.PlaceOfSupply);
                writer.WriteString("rchrg", inv.ReverseCharge ? "Y" : "N");
                writer.WriteString("inv_typ", inv.InvoiceType);
                WriteRateItems(writer, inv.Items, interstateOnly: false);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteB2cl(Utf8JsonWriter writer, IReadOnlyList<Gstr1B2clInvoice> invoices)
    {
        if (invoices.Count == 0)
        {
            return;
        }

        writer.WriteStartArray("b2cl");
        foreach (var posGroup in invoices.GroupBy(i => i.PlaceOfSupply, StringComparer.Ordinal))
        {
            writer.WriteStartObject();
            writer.WriteString("pos", posGroup.Key);
            writer.WriteStartArray("inv");

            foreach (var inv in posGroup)
            {
                writer.WriteStartObject();
                writer.WriteString("inum", inv.InvoiceNumber);
                writer.WriteString("idt", FormatDate(inv.InvoiceDate));
                WriteMoney(writer, "val", inv.InvoiceValue);
                WriteRateItems(writer, inv.Items, interstateOnly: true);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteB2cs(Utf8JsonWriter writer, IReadOnlyList<Gstr1B2csRow> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        writer.WriteStartArray("b2cs");
        foreach (var row in rows)
        {
            writer.WriteStartObject();
            writer.WriteString("sply_ty", row.SupplyType);
            writer.WriteString("typ", row.Type);
            writer.WriteString("pos", row.PlaceOfSupply);
            WriteRate(writer, "rt", row.RatePercent);
            WriteMoney(writer, "txval", row.TaxableValue);
            if (string.Equals(row.SupplyType, "INTER", StringComparison.Ordinal))
            {
                WriteMoney(writer, "iamt", row.Igst);
            }
            else
            {
                WriteMoney(writer, "camt", row.Cgst);
                WriteMoney(writer, "samt", row.SgstUtgst);
            }

            WriteMoney(writer, "csamt", row.Cess);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteCdnr(Utf8JsonWriter writer, IReadOnlyList<Gstr1CreditNote> notes)
    {
        if (notes.Count == 0)
        {
            return;
        }

        writer.WriteStartArray("cdnr");
        foreach (var buyerGroup in notes.GroupBy(n => n.RecipientGstin!, StringComparer.Ordinal))
        {
            writer.WriteStartObject();
            writer.WriteString("ctin", buyerGroup.Key);
            writer.WriteStartArray("nt");

            foreach (var note in buyerGroup)
            {
                writer.WriteStartObject();
                writer.WriteString("nt_num", note.NoteNumber);
                writer.WriteString("nt_dt", FormatDate(note.NoteDate));
                writer.WriteString("ntty", "C");
                WriteMoney(writer, "val", note.NoteValue);
                writer.WriteString("pos", note.PlaceOfSupply);
                writer.WriteString("rchrg", note.ReverseCharge ? "Y" : "N");
                writer.WriteString("inv_typ", note.InvoiceType);
                WriteRateItems(writer, note.Items, interstateOnly: false);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteCdnur(Utf8JsonWriter writer, IReadOnlyList<Gstr1CreditNote> notes)
    {
        if (notes.Count == 0)
        {
            return;
        }

        writer.WriteStartArray("cdnur");
        foreach (var note in notes)
        {
            writer.WriteStartObject();
            writer.WriteString("typ", note.SupplyCategory);
            writer.WriteString("nt_num", note.NoteNumber);
            writer.WriteString("nt_dt", FormatDate(note.NoteDate));
            writer.WriteString("ntty", "C");
            WriteMoney(writer, "val", note.NoteValue);
            writer.WriteString("pos", note.PlaceOfSupply);
            WriteRateItems(writer, note.Items, interstateOnly: true);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteNil(Utf8JsonWriter writer, IReadOnlyList<Gstr1NilRow> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        writer.WriteStartObject("nil");
        writer.WriteStartArray("inv");
        foreach (var row in rows)
        {
            writer.WriteStartObject();
            writer.WriteString("sply_ty", row.SupplyType);
            WriteMoney(writer, "nil_amt", row.NilRated);
            WriteMoney(writer, "expt_amt", row.Exempt);
            WriteMoney(writer, "ngsup_amt", row.NonGst);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteHsn(
        Utf8JsonWriter writer,
        IReadOnlyList<Gstr1HsnRow> b2b,
        IReadOnlyList<Gstr1HsnRow> b2c)
    {
        if (b2b.Count == 0 && b2c.Count == 0)
        {
            return;
        }

        writer.WriteStartObject("hsn");
        if (b2b.Count > 0)
        {
            WriteHsnArray(writer, "hsn_b2b", b2b);
        }

        if (b2c.Count > 0)
        {
            WriteHsnArray(writer, "hsn_b2c", b2c);
        }

        writer.WriteEndObject();
    }

    private static void WriteHsnArray(
        Utf8JsonWriter writer,
        string propertyName,
        IReadOnlyList<Gstr1HsnRow> rows)
    {
        writer.WriteStartArray(propertyName);
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            writer.WriteStartObject();
            writer.WriteNumber("num", i + 1);
            writer.WriteString("hsn_sc", row.HsnSac);
            if (!string.IsNullOrEmpty(row.Description))
            {
                writer.WriteString("desc", row.Description);
            }

            writer.WriteString("uqc", row.Uqc);
            WriteQuantity(writer, "qty", row.Quantity);
            WriteRate(writer, "rt", row.RatePercent);
            WriteMoney(writer, "txval", row.TaxableValue);
            WriteMoney(writer, "iamt", row.Igst);
            WriteMoney(writer, "camt", row.Cgst);
            WriteMoney(writer, "samt", row.SgstUtgst);
            WriteMoney(writer, "csamt", row.Cess);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteDocIssue(Utf8JsonWriter writer, IReadOnlyList<Gstr1DocumentSeries> series)
    {
        if (series.Count == 0)
        {
            return;
        }

        writer.WriteStartObject("doc_issue");
        writer.WriteStartArray("doc_det");

        foreach (var group in series.GroupBy(s => (s.DocNum, s.DocumentType)).OrderBy(g => g.Key.DocNum))
        {
            writer.WriteStartObject();
            writer.WriteNumber("doc_num", group.Key.DocNum);
            writer.WriteString("doc_typ", group.Key.DocumentType);
            writer.WriteStartArray("docs");

            var index = 1;
            foreach (var row in group)
            {
                writer.WriteStartObject();
                writer.WriteNumber("num", index++);
                writer.WriteString("from", row.From);
                writer.WriteString("to", row.To);
                writer.WriteNumber("totnum", row.TotalCount);
                writer.WriteNumber("cancel", row.CancelledCount);
                writer.WriteNumber("net_issue", row.NetIssuedCount);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteRateItems(
        Utf8JsonWriter writer,
        IReadOnlyList<Gstr1RateItem> items,
        bool interstateOnly)
    {
        writer.WriteStartArray("itms");
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            writer.WriteStartObject();
            writer.WriteNumber("num", i + 1);
            writer.WriteStartObject("itm_det");
            WriteRate(writer, "rt", item.RatePercent);
            WriteMoney(writer, "txval", item.TaxableValue);

            var isInterstate = interstateOnly || (item.Igst != 0m && item.Cgst == 0m && item.SgstUtgst == 0m);
            if (isInterstate)
            {
                WriteMoney(writer, "iamt", item.Igst);
            }
            else
            {
                WriteMoney(writer, "camt", item.Cgst);
                WriteMoney(writer, "samt", item.SgstUtgst);
            }

            WriteMoney(writer, "csamt", item.Cess);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static string FormatDate(DateOnly date) =>
        date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    private static void WriteMoney(Utf8JsonWriter writer, string propertyName, decimal value)
    {
        writer.WritePropertyName(propertyName);
        writer.WriteRawValue(value.ToString("0.00", CultureInfo.InvariantCulture), skipInputValidation: true);
    }

    private static void WriteRate(Utf8JsonWriter writer, string propertyName, decimal value)
    {
        writer.WritePropertyName(propertyName);
        writer.WriteRawValue(value.ToString("0.##", CultureInfo.InvariantCulture), skipInputValidation: true);
    }

    private static void WriteQuantity(Utf8JsonWriter writer, string propertyName, decimal value)
    {
        writer.WritePropertyName(propertyName);
        writer.WriteRawValue(value.ToString("0.###", CultureInfo.InvariantCulture), skipInputValidation: true);
    }
}
