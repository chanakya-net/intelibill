using System.Globalization;
using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Infrastructure.Services.Exports;

internal sealed record Gstr3bExportColumn(string Label, float Width, string? Group = null);
internal sealed record Gstr3bExportRow(IReadOnlyList<Gstr3bExportCell> Cells, bool PortalOnly = false);
internal sealed record Gstr3bExportTable(
    string Title, IReadOnlyList<Gstr3bExportColumn> Columns, IEnumerable<Gstr3bExportRow> Rows)
{
    public bool HasGroups => Columns.Any(column => column.Group is not null);

    public IEnumerable<(string? Label, int Start, int Count)> Groups()
    {
        var start = 0;
        while (start < Columns.Count)
        {
            var label = Columns[start].Group;
            var next = start + 1;
            while (next < Columns.Count && Columns[next].Group == label)
            {
                next++;
            }

            yield return (label, start, next - start);
            start = next;
        }
    }
}

internal readonly record struct Gstr3bExportCell(
    string? Text, decimal? Number = null, string Format = "0.00", bool Highlight = false)
{
    public static Gstr3bExportCell Amount(decimal? value, bool highlight = false) => new(null, value, "0.00", highlight);
    public static Gstr3bExportCell Count(int value) => new(null, value, "0");
    public static implicit operator Gstr3bExportCell(string? value) => new(value);
}

internal static partial class Gstr3bExportPresentation
{
    public const string Disclaimer = "Worksheet for review only. Use the GST portal to file the return.";
    public const string RcmWorksheetNote = "Review source documents for any required self-invoice number or date.";

    private static readonly string[] TaxColumns = ["Taxable value", "IGST", "CGST", "SGST/UTGST", "Cess"];
    private static readonly string[] PosTaxColumns = ["Taxable value", "IGST"];

    public static IEnumerable<Gstr3bExportTable> Build(Gstr3bExportData data)
    {
        var figures = data.Figures;
        yield return new("GSTR-3B", GroupedColumns([new("Row", 9), new("Description", 32)], TaxColumns),
            figures.Rows.Select(row => FigureRow(row, figures.DifferenceThreshold)));
        yield return new("3.2 by POS", GroupedColumns([new("POS", 14), new("Recipient type", 26)], PosTaxColumns),
            figures.PosRows.Select(row => PosRow(row, figures.DifferenceThreshold)));
        yield return new("Table 5", [new("Description", 42), new("Interstate value", 23), new("Intrastate value", 23)],
            figures.Rows.Where(row => Table5(row.Code)).Select(Table5Row));
        yield return Adjustments(figures);
        yield return Checklist(figures);
        yield return new("RCM documentation",
            [new("Source document number", 38), new("Self-invoice number missing", 29), new("Self-invoice date missing", 29)],
            figures.RcmReferences.Select(row => new Gstr3bExportRow(
                [row.DocumentNumber, YesNo(row.MissingNumber), YesNo(row.MissingDate)])));
        yield return Reconciliation(figures);
        yield return Reclaims(figures);
        yield return About(data);
        yield return new("GSTR-2B statements", [new("Period", 18), new("Version", 12), new("Generated on", 21)],
            figures.Statements.Select(row => new Gstr3bExportRow(
                [row.Period, Gstr3bExportCell.Count(row.Version), Date(row.GeneratedOn)])));
    }

    private static Gstr3bExportColumn[] GroupedColumns(Gstr3bExportColumn[] leading, IReadOnlyList<string> fields) =>
        [.. leading, .. MoneyColumns(fields, "Books"), .. MoneyColumns(fields, "Auto-populated"), .. MoneyColumns(fields, "Difference")];

    private static IEnumerable<Gstr3bExportColumn> MoneyColumns(IEnumerable<string> fields, string group) =>
        fields.Select(field => new Gstr3bExportColumn(field, 13, group));

    private static Gstr3bExportRow FigureRow(Gstr3bRowDto row, decimal threshold)
    {
        var (number, label) = RowLabel(row.Code);
        var portalOnly = row.Code is nameof(Gstr3bRowCode.R51) or nameof(Gstr3bRowCode.R61);
        if (portalOnly)
        {
            return new([number, label, "Portal only", .. new Gstr3bExportCell[14]], PortalOnly: true);
        }

        var books = ApplicableAmounts(row.Code, row.Books);
        var auto = AvailableAmounts(row.Code, row.AutoPopulated);
        var difference = ApplicableAmounts(row.Code, row.Difference).Select(value => Variance(value, threshold));
        return new([number, label, .. books.Select(value => Gstr3bExportCell.Amount(value)), .. auto, .. difference]);
    }

    private static Gstr3bExportRow PosRow(Gstr3bPosRowDto row, decimal threshold) => new(
        [
            row.PlaceOfSupply,
            row.BuyerType == "Uin" ? "UIN" : row.BuyerType,
            Gstr3bExportCell.Amount(row.Books.TaxableValue),
            Gstr3bExportCell.Amount(row.Books.Igst),
            ComparisonFirst(row.AutoPopulated?.TaxableValue),
            Gstr3bExportCell.Amount(row.AutoPopulated?.Igst),
            Variance(row.Difference?.TaxableValue, threshold),
            Variance(row.Difference?.Igst, threshold),
        ]);

    private static Gstr3bExportRow Table5Row(Gstr3bRowDto row) =>
        new([RowLabel(row.Code).Label, Gstr3bExportCell.Amount(row.Books?.TaxableValue), Gstr3bExportCell.Amount(row.IntrastateValue)]);

    private static bool Table5(string code) => code is nameof(Gstr3bRowCode.R5CompExemptNil) or nameof(Gstr3bRowCode.R5NonGst);

    private static decimal?[] ApplicableAmounts(string code, Gstr3bAmounts? amounts)
    {
        if (code is nameof(Gstr3bRowCode.R32))
        {
            return [amounts?.TaxableValue, amounts?.Igst, null, null, null];
        }

        if (Table5(code) || code is nameof(Gstr3bRowCode.R31c) or nameof(Gstr3bRowCode.R31e) or nameof(Gstr3bRowCode.R311ii))
        {
            return [amounts?.TaxableValue, null, null, null, null];
        }

        return
        [
            code.StartsWith("R4", StringComparison.Ordinal) ? null : amounts?.TaxableValue,
            amounts?.Igst,
            amounts?.Cgst,
            amounts?.Sgst,
            amounts?.Cess,
        ];
    }

    private static Gstr3bExportCell[] AvailableAmounts(string code, Gstr3bAmounts? amounts)
    {
        var cells = ApplicableAmounts(code, amounts).Select(value => Gstr3bExportCell.Amount(value)).ToArray();
        if (amounts is null)
        {
            var firstApplicable = code.StartsWith("R4", StringComparison.Ordinal) ? 1 : 0;
            cells[firstApplicable] = "Unavailable";
        }

        return cells;
    }

    private static Gstr3bExportCell ComparisonFirst(decimal? value) => value is null ? "Unavailable" : Gstr3bExportCell.Amount(value);

    private static Gstr3bExportCell Variance(decimal? value, decimal threshold) =>
        Gstr3bExportCell.Amount(value, value > threshold || value < -threshold);

    private static IEnumerable<Gstr3bExportCell> Amounts(Gstr3bAmounts amount) =>
    [
        Gstr3bExportCell.Amount(amount.TaxableValue), Gstr3bExportCell.Amount(amount.Igst),
        Gstr3bExportCell.Amount(amount.Cgst), Gstr3bExportCell.Amount(amount.Sgst), Gstr3bExportCell.Amount(amount.Cess),
    ];

    private static string YesNo(bool value) => value ? "Yes" : "No";

    private static string? Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Timestamp(DateTimeOffset time) =>
        time.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);

    private static (string Number, string Label) RowLabel(string code) => code switch
    {
        nameof(Gstr3bRowCode.R31a) => ("3.1(a)", "Outward taxable supplies"),
        nameof(Gstr3bRowCode.R31b) => ("3.1(b)", "Zero-rated outward supplies"),
        nameof(Gstr3bRowCode.R31c) => ("3.1(c)", "Nil-rated and exempt outward supplies"),
        nameof(Gstr3bRowCode.R31d) => ("3.1(d)", "Inward supplies liable to reverse charge"),
        nameof(Gstr3bRowCode.R31e) => ("3.1(e)", "Non-GST outward supplies"),
        nameof(Gstr3bRowCode.R311i) => ("3.1.1(i)", "Section 9(5) supplies reported by the e-commerce operator"),
        nameof(Gstr3bRowCode.R311ii) => ("3.1.1(ii)", "Section 9(5) supplies reported by the registered supplier"),
        nameof(Gstr3bRowCode.R32) => ("3.2", "Interstate outward supplies by recipient type"),
        nameof(Gstr3bRowCode.R4A1) => ("4A(1)", "Import of goods"),
        nameof(Gstr3bRowCode.R4A2) => ("4A(2)", "Import of services"),
        nameof(Gstr3bRowCode.R4A3) => ("4A(3)", "Reverse-charge ITC"),
        nameof(Gstr3bRowCode.R4A4) => ("4A(4)", "Inward supplies from ISD"),
        nameof(Gstr3bRowCode.R4A5) => ("4A(5)", "All other ITC"),
        nameof(Gstr3bRowCode.R4B1) => ("4B(1)", "Permanent ITC reversals"),
        nameof(Gstr3bRowCode.R4B2) => ("4B(2)", "Temporary ITC reversals"),
        nameof(Gstr3bRowCode.R4C) => ("4C", "Net ITC"),
        nameof(Gstr3bRowCode.R4D1) => ("4D(1)", "ITC reclaimed after earlier temporary reversal"),
        nameof(Gstr3bRowCode.R4D2) => ("4D(2)", "Ineligible ITC under section 16(4) or POS provisions"),
        nameof(Gstr3bRowCode.R5CompExemptNil) => ("5", "Composition, exempt and nil-rated inward supplies"),
        nameof(Gstr3bRowCode.R5NonGst) => ("5", "Non-GST inward supplies"),
        nameof(Gstr3bRowCode.R51) => ("5.1", "Interest and late fee"),
        nameof(Gstr3bRowCode.R61) => ("6.1", "Payment of tax"),
        _ => (code, string.Empty),
    };
}
