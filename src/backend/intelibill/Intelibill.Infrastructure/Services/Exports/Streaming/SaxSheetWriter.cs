using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal sealed class SaxSheetWriter : IDisposable
{
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    private static readonly Row RowPrototype = new();
    private static readonly Cell CellPrototype = new();
    private static readonly InlineString InlineStringPrototype = new();
    private static readonly Text TextPrototype = new();
    private static readonly CellValue CellValuePrototype = new();
    private static readonly CellFormula CellFormulaPrototype = new();
    private static readonly OpenXmlAttribute PreserveSpaceAttribute = new("xml", "space", XmlNamespace, "preserve");

    private readonly OpenXmlWriter _writer;
    private uint _currentRow;
    private string? _autoFilterReference;
    private bool _disposed;

    public SaxSheetWriter(WorksheetPart worksheetPart, int freezeRows, IReadOnlyList<double> columnWidths)
    {
        _writer = OpenXmlWriter.Create(worksheetPart);
        _writer.WriteStartElement(new Worksheet());

        if (freezeRows > 0)
        {
            WriteFreezePane(freezeRows);
        }

        if (columnWidths.Count > 0)
        {
            WriteColumns(columnWidths);
        }

        _writer.WriteStartElement(new SheetData());
    }

    public void BeginRow(int rowNumber)
    {
        _currentRow = checked((uint)rowNumber);
        _writer.WriteStartElement(
            RowPrototype,
            [new OpenXmlAttribute("r", string.Empty, _currentRow.ToString(CultureInfo.InvariantCulture))]);
    }

    public void EndRow()
    {
        _writer.WriteEndElement();
    }

    public void WriteText(int column, string? value, uint style = SaxStyle.Default)
    {
        var sanitized = SanitizeXmlText(value ?? string.Empty);
        var attributes = BuildCellAttributes(column, style, "inlineStr");
        _writer.WriteStartElement(CellPrototype, attributes);
        _writer.WriteStartElement(InlineStringPrototype);
        if (NeedsSpacePreservation(sanitized))
        {
            _writer.WriteStartElement(TextPrototype, [PreserveSpaceAttribute]);
        }
        else
        {
            _writer.WriteStartElement(TextPrototype);
        }

        _writer.WriteString(sanitized);
        _writer.WriteEndElement();
        _writer.WriteEndElement();
        _writer.WriteEndElement();
    }

    public void WriteNumber(int column, decimal value, uint style = SaxStyle.Amount)
    {
        WriteRawNumeric(column, value.ToString(CultureInfo.InvariantCulture), style);
    }

    public void WriteInt(int column, int value, uint style = SaxStyle.Integer)
    {
        WriteRawNumeric(column, value.ToString(CultureInfo.InvariantCulture), style);
    }

    public void WriteLong(int column, long value, uint style = SaxStyle.Integer)
    {
        WriteRawNumeric(column, value.ToString(CultureInfo.InvariantCulture), style);
    }

    public void WriteBool(int column, bool value, uint style = SaxStyle.Default)
    {
        var attributes = BuildCellAttributes(column, style, "b");
        _writer.WriteStartElement(CellPrototype, attributes);
        _writer.WriteStartElement(CellValuePrototype);
        _writer.WriteString(value ? "1" : "0");
        _writer.WriteEndElement();
        _writer.WriteEndElement();
    }

    public void WriteDate(int column, DateTime value, uint style = SaxStyle.Date)
    {
        WriteRawNumeric(column, value.ToOADate().ToString("R", CultureInfo.InvariantCulture), style);
    }

    public void WriteFormula(int column, string formula, decimal cachedValue, uint style = SaxStyle.TotalsAmount)
    {
        var attributes = BuildCellAttributes(column, style, dataType: null);
        _writer.WriteStartElement(CellPrototype, attributes);
        _writer.WriteStartElement(CellFormulaPrototype);
        _writer.WriteString(formula);
        _writer.WriteEndElement();
        _writer.WriteStartElement(CellValuePrototype);
        _writer.WriteString(cachedValue.ToString(CultureInfo.InvariantCulture));
        _writer.WriteEndElement();
        _writer.WriteEndElement();
    }

    public void WriteBlank(int column, uint style = SaxStyle.Default)
    {
        var attributes = BuildCellAttributes(column, style, dataType: null);
        _writer.WriteStartElement(CellPrototype, attributes);
        _writer.WriteEndElement();
    }

    public void SetAutoFilter(int headerRow, int lastColumn)
    {
        if (lastColumn < 1)
        {
            return;
        }

        _autoFilterReference = $"A{headerRow}:{GetColumnLetter(lastColumn)}{headerRow}";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _writer.WriteEndElement();
        if (_autoFilterReference is not null)
        {
            _writer.WriteElement(new AutoFilter { Reference = _autoFilterReference });
        }

        _writer.WriteEndElement();
        _writer.Close();
        _writer.Dispose();
    }

    public static string GetColumnLetter(int columnNumber)
    {
        var dividend = columnNumber;
        Span<char> buffer = stackalloc char[8];
        var index = buffer.Length;
        while (dividend > 0)
        {
            var modulo = (dividend - 1) % 26;
            buffer[--index] = (char)('A' + modulo);
            dividend = (dividend - modulo) / 26;
        }

        return new string(buffer[index..]);
    }

    private void WriteRawNumeric(int column, string rawValue, uint style)
    {
        var attributes = BuildCellAttributes(column, style, dataType: null);
        _writer.WriteStartElement(CellPrototype, attributes);
        _writer.WriteStartElement(CellValuePrototype);
        _writer.WriteString(rawValue);
        _writer.WriteEndElement();
        _writer.WriteEndElement();
    }

    private OpenXmlAttribute[] BuildCellAttributes(int column, uint style, string? dataType)
    {
        var reference = $"{GetColumnLetter(column)}{_currentRow}";
        var styleText = style.ToString(CultureInfo.InvariantCulture);
        if (dataType is not null && style > 0)
        {
            return
            [
                new OpenXmlAttribute("r", string.Empty, reference),
                new OpenXmlAttribute("s", string.Empty, styleText),
                new OpenXmlAttribute("t", string.Empty, dataType),
            ];
        }

        if (dataType is not null)
        {
            return
            [
                new OpenXmlAttribute("r", string.Empty, reference),
                new OpenXmlAttribute("t", string.Empty, dataType),
            ];
        }

        if (style > 0)
        {
            return
            [
                new OpenXmlAttribute("r", string.Empty, reference),
                new OpenXmlAttribute("s", string.Empty, styleText),
            ];
        }

        return [new OpenXmlAttribute("r", string.Empty, reference)];
    }

    private void WriteFreezePane(int freezeRows)
    {
        var pane = new Pane
        {
            VerticalSplit = freezeRows,
            TopLeftCell = $"A{freezeRows + 1}",
            ActivePane = PaneValues.BottomLeft,
            State = PaneStateValues.Frozen,
        };
        var sheetView = new SheetView(pane) { WorkbookViewId = 0 };
        _writer.WriteElement(new SheetViews(sheetView));
    }

    private void WriteColumns(IReadOnlyList<double> widths)
    {
        _writer.WriteStartElement(new Columns());
        for (var i = 0; i < widths.Count; i++)
        {
            var index = (uint)(i + 1);
            var column = new Column
            {
                Min = index,
                Max = index,
                Width = widths[i],
                CustomWidth = true,
            };
            _writer.WriteElement(column);
        }

        _writer.WriteEndElement();
    }

    private static bool NeedsSpacePreservation(string value) =>
        value.Length > 0 && (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1]) || value.Contains('\n'));

    private static string SanitizeXmlText(string value)
    {
        var hasInvalid = false;
        foreach (var ch in value)
        {
            if (IsInvalidXmlChar(ch))
            {
                hasInvalid = true;
                break;
            }
        }

        if (!hasInvalid)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (!IsInvalidXmlChar(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    private static bool IsInvalidXmlChar(char ch) =>
        ch < 0x20 && ch is not ('\t' or '\n' or '\r');
}
