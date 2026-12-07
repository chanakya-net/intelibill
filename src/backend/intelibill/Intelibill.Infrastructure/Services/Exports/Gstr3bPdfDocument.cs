using System.Globalization;
using Intelibill.Application.Features.GstReturns.Gstr3b;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Intelibill.Infrastructure.Services.Exports;

internal sealed class Gstr3bPdfDocument(Gstr3bExportData data, CancellationToken ct) : IDocument
{
    private const string HeaderColor = "#2D4A87";
    private const string PortalColor = "#ECEEF1";
    private const string DifferenceColor = "#FDE8C5";
    private const float PageMargin = 24;
    private const float CellPadding = 2;
    private const float BodyFontSize = 8;
    private static readonly PageSize Landscape = PageSizes.A4.Landscape();

    public DocumentMetadata GetMetadata() => new() { Title = "GSTR-3B worksheet" };

    public void Compose(IDocumentContainer container)
    {
        container.Page(page =>
        {
            page.Size(Landscape);
            page.Margin(PageMargin);
            page.DefaultTextStyle(style => style.FontSize(BodyFontSize));

            page.Header().Element(ComposeHeader);
            page.Content().PaddingVertical(10).Column(column =>
            {
                column.Spacing(10);
                foreach (var section in Gstr3bExportPresentation.Build(data))
                {
                    ct.ThrowIfCancellationRequested();
                    column.Item().Element(content => ComposeSection(content, section));
                }
            });
            page.Footer().AlignRight().Text(text =>
            {
                text.Span("Intelibill   |   Page ");
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        });
    }

    private void ComposeHeader(IContainer container)
    {
        var worksheet = data.Worksheet;
        var view = data.View == "filed" ? "Filed snapshot" : "Current worksheet";

        container.Column(column =>
        {
            column.Spacing(3);
            column.Item().Text("GSTR-3B worksheet").FontColor(HeaderColor).FontSize(16).SemiBold();
            column.Item().Text($"GSTIN {worksheet.Gstin}   |   Period {worksheet.Period}   |   {view}   |   Amounts in INR");
            column.Item().Text(Gstr3bExportPresentation.Disclaimer);
        });
    }

    private void ComposeSection(IContainer container, Gstr3bExportTable section)
    {
        var widthPerUnit = (Landscape.Width - (2 * PageMargin)) / section.Columns.Sum(column => column.Width);
        var columnWidths = section.Columns.Select(column => column.Width * widthPerUnit).ToArray();

        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                foreach (var definition in section.Columns)
                {
                    columns.RelativeColumn(definition.Width);
                }
            });

            table.Header(header => ComposeTableHeaders(header, section));
            var anyRows = false;
            foreach (var row in section.Rows)
            {
                ct.ThrowIfCancellationRequested();
                anyRows = true;
                ComposeRow(table, row, columnWidths);
            }

            if (!anyRows)
            {
                table.Cell().ColumnSpan((uint)section.Columns.Count).Padding(3).Text("None recorded").Italic();
            }
        });
    }

    private static void ComposeTableHeaders(TableCellDescriptor header, Gstr3bExportTable section)
    {
        header.Cell().ColumnSpan((uint)section.Columns.Count).PaddingBottom(3)
            .Text(section.Title).FontColor(HeaderColor).FontSize(11).SemiBold();

        if (section.HasGroups)
        {
            foreach (var group in section.Groups())
            {
                var cell = header.Cell().ColumnSpan((uint)group.Count);
                HeaderCell(cell).AlignCenter().Text(group.Label ?? string.Empty).SemiBold();
            }
        }

        foreach (var column in section.Columns)
        {
            HeaderCell(header.Cell()).Text(column.Label).SemiBold();
        }
    }

    private static void ComposeRow(TableDescriptor table, Gstr3bExportRow row, float[] columnWidths)
    {
        for (var index = 0; index < row.Cells.Count; index++)
        {
            var cell = row.Cells[index];
            var background = cell.Highlight ? DifferenceColor : row.PortalOnly ? PortalColor : Colors.White;
            var container = table.Cell().Background(background).Padding(CellPadding)
                .BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten2).PreventPageBreak();
            if (cell.Number is { } number)
            {
                var text = number.ToString(cell.Format, CultureInfo.InvariantCulture);
                // Keep amounts, including their decimal places, together across the narrow tax columns.
                var fontSize = Math.Min(BodyFontSize, (columnWidths[index] - (2 * CellPadding)) / (0.6f * text.Length));
                container.AlignRight().Text(text).FontSize(fontSize);
            }
            else
            {
                var size = cell.Text == "Unavailable" ? 7 : BodyFontSize;
                container.Text(cell.Text ?? string.Empty).FontSize(size);
            }
        }
    }

    private static IContainer HeaderCell(IContainer container) =>
        container.Background(HeaderColor).DefaultTextStyle(style => style.FontColor(Colors.White)).Padding(3);
}
