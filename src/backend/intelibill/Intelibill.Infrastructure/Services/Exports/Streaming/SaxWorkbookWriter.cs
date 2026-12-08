using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal sealed class SaxWorkbookWriter : IDisposable
{
    private readonly SpreadsheetDocument _document;
    private readonly WorkbookPart _workbookPart;
    private readonly List<SheetEntry> _sheets = [];
    private bool _disposed;

    public SaxWorkbookWriter(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        _document = SpreadsheetDocument.Create(destination, SpreadsheetDocumentType.Workbook, autoSave: true);
        _workbookPart = _document.AddWorkbookPart();
        var stylesPart = _workbookPart.AddNewPart<WorkbookStylesPart>();
        stylesPart.Stylesheet = SaxStylesheetBuilder.Build();
        stylesPart.Stylesheet.Save();
    }

    public void WriteSheet(
        string name,
        int freezeRows,
        IReadOnlyList<double> columnWidths,
        Action<SaxSheetWriter> writeBody,
        int? displayOrder = null)
    {
        var worksheetPart = _workbookPart.AddNewPart<WorksheetPart>();
        var relationshipId = _workbookPart.GetIdOfPart(worksheetPart);
        using (var writer = new SaxSheetWriter(worksheetPart, freezeRows, columnWidths))
        {
            writeBody(writer);
        }

        _sheets.Add(new SheetEntry(name, relationshipId, displayOrder ?? _sheets.Count));
    }

    public async Task WriteSheetAsync(
        string name,
        int freezeRows,
        IReadOnlyList<double> columnWidths,
        Func<SaxSheetWriter, Task> writeBody,
        int? displayOrder = null)
    {
        var worksheetPart = _workbookPart.AddNewPart<WorksheetPart>();
        var relationshipId = _workbookPart.GetIdOfPart(worksheetPart);
        using (var writer = new SaxSheetWriter(worksheetPart, freezeRows, columnWidths))
        {
            await writeBody(writer);
        }

        _sheets.Add(new SheetEntry(name, relationshipId, displayOrder ?? _sheets.Count));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var sheetsElement = new Sheets();
        uint sheetId = 1;
        foreach (var entry in _sheets.OrderBy(s => s.DisplayOrder))
        {
            sheetsElement.Append(new Sheet
            {
                Id = entry.RelationshipId,
                SheetId = sheetId++,
                Name = entry.Name,
            });
        }

        _workbookPart.Workbook = new Workbook(sheetsElement);
        _workbookPart.Workbook.Save();
        _document.Dispose();
    }

    public static double[] UniformWidths(int count, double width = 16)
    {
        var widths = new double[count];
        Array.Fill(widths, width);
        return widths;
    }

    private sealed record SheetEntry(string Name, string RelationshipId, int DisplayOrder);
}
