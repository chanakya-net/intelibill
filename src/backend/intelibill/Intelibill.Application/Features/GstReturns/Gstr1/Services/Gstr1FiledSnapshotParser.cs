using System.Globalization;
using System.Text.Json;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

/// <summary>
/// Reconstructs a <see cref="Gstr1Report"/> from the immutable <see cref="GstReturnPeriod.FiledFiguresJson"/>
/// snapshot stored when a GSTR-1 or IFF period was filed.
/// </summary>
public static class Gstr1FiledSnapshotParser
{
    public static Gstr1Report Parse(GstReturnPeriod period, GstFilingFrequency frequency)
    {
        ArgumentNullException.ThrowIfNull(period);
        if (string.IsNullOrWhiteSpace(period.FiledFiguresJson))
        {
            throw new InvalidOperationException("Filed GST return period is missing its filed figures snapshot.");
        }

        using var doc = JsonDocument.Parse(period.FiledFiguresJson);
        var root = doc.RootElement;

        var gstin = root.TryGetProperty("gstin", out var gstinEl)
            ? gstinEl.GetString() ?? period.Gstin
            : period.Gstin;
        var fp = root.TryGetProperty("fp", out var fpEl)
            ? fpEl.GetString() ?? period.PeriodEnd.ToString("MMyyyy", CultureInfo.InvariantCulture)
            : period.PeriodEnd.ToString("MMyyyy", CultureInfo.InvariantCulture);

        var b2b = ParseB2b(root);
        var b2cl = ParseB2cl(root);
        var b2cs = ParseB2cs(root);
        var cdnr = ParseCdnr(root);
        var cdnur = ParseCdnur(root);
        var exemp = ParseNil(root);
        var (hsnB2b, hsnB2c) = ParseHsn(root);
        var docs = ParseDocs(root);

        var totals = ComputeTotals(b2b, b2cl, b2cs, cdnr, cdnur, docs);

        return new Gstr1Report(
            period.ReturnType,
            period.PeriodKind,
            period.PeriodStart,
            period.PeriodEnd,
            fp,
            gstin,
            frequency,
            0,
            0,
            totals,
            b2b,
            b2cl,
            b2cs,
            cdnr,
            cdnur,
            exemp,
            hsnB2b,
            hsnB2c,
            docs,
            []);
    }

    private static List<Gstr1B2bInvoice> ParseB2b(JsonElement root)
    {
        if (!root.TryGetProperty("b2b", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<Gstr1B2bInvoice>();
        foreach (var buyer in arr.EnumerateArray())
        {
            var ctin = buyer.GetProperty("ctin").GetString() ?? string.Empty;
            foreach (var inv in buyer.GetProperty("inv").EnumerateArray())
            {
                list.Add(new Gstr1B2bInvoice(
                    ctin,
                    null,
                    inv.GetProperty("inum").GetString() ?? string.Empty,
                    ParseDate(inv.GetProperty("idt").GetString()),
                    GetDecimal(inv, "val"),
                    inv.GetProperty("pos").GetString() ?? string.Empty,
                    string.Equals(inv.GetProperty("rchrg").GetString(), "Y", StringComparison.OrdinalIgnoreCase),
                    inv.GetProperty("inv_typ").GetString() ?? "R",
                    null,
                    ParseRateItems(inv.GetProperty("itms"))));
            }
        }

        return list;
    }

    private static List<Gstr1B2clInvoice> ParseB2cl(JsonElement root)
    {
        if (!root.TryGetProperty("b2cl", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<Gstr1B2clInvoice>();
        foreach (var group in arr.EnumerateArray())
        {
            var pos = group.GetProperty("pos").GetString() ?? string.Empty;
            foreach (var inv in group.GetProperty("inv").EnumerateArray())
            {
                list.Add(new Gstr1B2clInvoice(
                    inv.GetProperty("inum").GetString() ?? string.Empty,
                    ParseDate(inv.GetProperty("idt").GetString()),
                    GetDecimal(inv, "val"),
                    pos,
                    null,
                    ParseRateItems(inv.GetProperty("itms"))));
            }
        }

        return list;
    }

    private static List<Gstr1B2csRow> ParseB2cs(JsonElement root)
    {
        if (!root.TryGetProperty("b2cs", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<Gstr1B2csRow>();
        foreach (var row in arr.EnumerateArray())
        {
            list.Add(new Gstr1B2csRow(
                row.GetProperty("sply_ty").GetString() ?? string.Empty,
                row.GetProperty("typ").GetString() ?? "OE",
                row.GetProperty("pos").GetString() ?? string.Empty,
                GetDecimal(row, "rt"),
                GetDecimal(row, "txval"),
                GetDecimal(row, "iamt"),
                GetDecimal(row, "camt"),
                GetDecimal(row, "samt"),
                GetDecimal(row, "csamt")));
        }

        return list;
    }

    private static List<Gstr1CreditNote> ParseCdnr(JsonElement root)
    {
        if (!root.TryGetProperty("cdnr", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<Gstr1CreditNote>();
        foreach (var buyer in arr.EnumerateArray())
        {
            var ctin = buyer.GetProperty("ctin").GetString() ?? string.Empty;
            foreach (var nt in buyer.GetProperty("nt").EnumerateArray())
            {
                list.Add(new Gstr1CreditNote(
                    ctin,
                    null,
                    "R",
                    nt.GetProperty("nt_num").GetString() ?? string.Empty,
                    ParseDate(nt.GetProperty("nt_dt").GetString()),
                    GetDecimal(nt, "val"),
                    nt.GetProperty("pos").GetString() ?? string.Empty,
                    string.Equals(nt.GetProperty("rchrg").GetString(), "Y", StringComparison.OrdinalIgnoreCase),
                    nt.GetProperty("inv_typ").GetString() ?? "R",
                    null,
                    ParseRateItems(nt.GetProperty("itms"))));
            }
        }

        return list;
    }

    private static List<Gstr1CreditNote> ParseCdnur(JsonElement root)
    {
        if (!root.TryGetProperty("cdnur", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<Gstr1CreditNote>();
        foreach (var nt in arr.EnumerateArray())
        {
            var category = nt.GetProperty("typ").GetString() ?? "B2CL";
            list.Add(new Gstr1CreditNote(
                null,
                null,
                category,
                nt.GetProperty("nt_num").GetString() ?? string.Empty,
                ParseDate(nt.GetProperty("nt_dt").GetString()),
                GetDecimal(nt, "val"),
                nt.GetProperty("pos").GetString() ?? string.Empty,
                false,
                category,
                null,
                ParseRateItems(nt.GetProperty("itms"))));
        }

        return list;
    }

    private static List<Gstr1NilRow> ParseNil(JsonElement root)
    {
        if (!root.TryGetProperty("nil", out var nilObj)
            || !nilObj.TryGetProperty("inv", out var arr)
            || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<Gstr1NilRow>();
        foreach (var row in arr.EnumerateArray())
        {
            list.Add(new Gstr1NilRow(
                row.GetProperty("sply_ty").GetString() ?? string.Empty,
                GetDecimal(row, "nil_amt"),
                GetDecimal(row, "expt_amt"),
                GetDecimal(row, "ngsup_amt")));
        }

        return list;
    }

    private static (List<Gstr1HsnRow> B2b, List<Gstr1HsnRow> B2c) ParseHsn(JsonElement root)
    {
        if (!root.TryGetProperty("hsn", out var hsnObj) || hsnObj.ValueKind != JsonValueKind.Object)
        {
            return ([], []);
        }

        return (ParseHsnArray(hsnObj, "hsn_b2b"), ParseHsnArray(hsnObj, "hsn_b2c"));
    }

    private static List<Gstr1HsnRow> ParseHsnArray(JsonElement hsnObj, string name)
    {
        if (!hsnObj.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<Gstr1HsnRow>();
        foreach (var row in arr.EnumerateArray())
        {
            var desc = row.TryGetProperty("desc", out var descEl)
                ? descEl.GetString() ?? string.Empty
                : string.Empty;
            list.Add(new Gstr1HsnRow(
                row.GetProperty("hsn_sc").GetString() ?? string.Empty,
                desc,
                row.GetProperty("uqc").GetString() ?? string.Empty,
                GetDecimal(row, "qty"),
                GetDecimal(row, "rt"),
                GetDecimal(row, "txval"),
                GetDecimal(row, "iamt"),
                GetDecimal(row, "camt"),
                GetDecimal(row, "samt"),
                GetDecimal(row, "csamt")));
        }

        return list;
    }

    private static List<Gstr1DocumentSeries> ParseDocs(JsonElement root)
    {
        if (!root.TryGetProperty("doc_issue", out var issue)
            || !issue.TryGetProperty("doc_det", out var dets)
            || dets.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<Gstr1DocumentSeries>();
        foreach (var det in dets.EnumerateArray())
        {
            var docNum = det.GetProperty("doc_num").GetInt32();
            var docTyp = det.GetProperty("doc_typ").GetString() ?? string.Empty;
            foreach (var row in det.GetProperty("docs").EnumerateArray())
            {
                var from = row.GetProperty("from").GetString() ?? string.Empty;
                var to = row.GetProperty("to").GetString() ?? string.Empty;
                var slash = from.IndexOf('/');
                var series = slash > 0 ? from[..slash] : string.Empty;
                list.Add(new Gstr1DocumentSeries(
                    docNum,
                    docTyp,
                    series,
                    from,
                    to,
                    row.GetProperty("totnum").GetInt32(),
                    row.GetProperty("cancel").GetInt32(),
                    row.GetProperty("net_issue").GetInt32()));
            }
        }

        return list;
    }

    private static List<Gstr1RateItem> ParseRateItems(JsonElement items)
    {
        var list = new List<Gstr1RateItem>();
        foreach (var item in items.EnumerateArray())
        {
            var det = item.GetProperty("itm_det");
            list.Add(new Gstr1RateItem(
                GetDecimal(det, "rt"),
                GetDecimal(det, "txval"),
                GetDecimal(det, "iamt"),
                GetDecimal(det, "camt"),
                GetDecimal(det, "samt"),
                GetDecimal(det, "csamt")));
        }

        return list;
    }

    private static Gstr1Totals ComputeTotals(
        List<Gstr1B2bInvoice> b2b,
        List<Gstr1B2clInvoice> b2cl,
        List<Gstr1B2csRow> b2cs,
        List<Gstr1CreditNote> cdnr,
        List<Gstr1CreditNote> cdnur,
        List<Gstr1DocumentSeries> docs)
    {
        var taxable = b2b.Sum(decimal (Gstr1B2bInvoice i) => i.Items.Sum(x => x.TaxableValue))
            + b2cl.Sum(decimal (Gstr1B2clInvoice i) => i.Items.Sum(x => x.TaxableValue))
            + b2cs.Sum(r => r.TaxableValue)
            - cdnr.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.TaxableValue))
            - cdnur.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.TaxableValue));
        var igst = b2b.Sum(decimal (Gstr1B2bInvoice i) => i.Items.Sum(x => x.Igst))
            + b2cl.Sum(decimal (Gstr1B2clInvoice i) => i.Items.Sum(x => x.Igst))
            + b2cs.Sum(r => r.Igst)
            - cdnr.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.Igst))
            - cdnur.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.Igst));
        var cgst = b2b.Sum(decimal (Gstr1B2bInvoice i) => i.Items.Sum(x => x.Cgst))
            + b2cs.Sum(r => r.Cgst)
            - cdnr.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.Cgst))
            - cdnur.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.Cgst));
        var sgst = b2b.Sum(decimal (Gstr1B2bInvoice i) => i.Items.Sum(x => x.SgstUtgst))
            + b2cs.Sum(r => r.SgstUtgst)
            - cdnr.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.SgstUtgst))
            - cdnur.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.SgstUtgst));
        var cess = b2b.Sum(decimal (Gstr1B2bInvoice i) => i.Items.Sum(x => x.Cess))
            + b2cl.Sum(decimal (Gstr1B2clInvoice i) => i.Items.Sum(x => x.Cess))
            + b2cs.Sum(r => r.Cess)
            - cdnr.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.Cess))
            - cdnur.Sum(decimal (Gstr1CreditNote n) => n.Items.Sum(x => x.Cess));
        var docCount = docs.Count > 0
            ? docs.Sum(d => d.NetIssuedCount)
            : b2b.Count + b2cl.Count + cdnr.Count + cdnur.Count;

        return new Gstr1Totals(taxable, igst, cgst, sgst, cess, docCount);
    }

    private static DateOnly ParseDate(string? value) =>
        DateOnly.ParseExact(value ?? string.Empty, "dd-MM-yyyy", CultureInfo.InvariantCulture);

    private static decimal GetDecimal(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDecimal()
            : 0m;
}
