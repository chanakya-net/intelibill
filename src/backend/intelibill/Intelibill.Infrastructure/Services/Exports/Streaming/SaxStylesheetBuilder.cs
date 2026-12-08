using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal static class SaxStyle
{
    public const uint Default = 0;
    public const uint Bold = 1;
    public const uint Header = 2;
    public const uint Date = 3;
    public const uint DateTime = 4;
    public const uint Amount = 5;
    public const uint Percent = 6;
    public const uint DecimalShort = 7;
    public const uint Quantity = 8;
    public const uint Integer = 9;
    public const uint Text = 10;
    public const uint DateShortMonth = 11;
    public const uint ReturnHighlightText = 12;
    public const uint ReturnHighlightDate = 13;
    public const uint ReturnHighlightAmount = 14;
    public const uint EarlierReturnText = 15;
    public const uint EarlierReturnAmount = 16;
    public const uint TotalsLabel = 17;
    public const uint TotalsAmount = 18;
    public const uint TotalsBlank = 19;
    public const uint Italic = 20;
}

internal static class SaxStylesheetBuilder
{
    private const uint DateFormatId = 164;
    private const uint DateTimeFormatId = 165;
    private const uint AmountFormatId = 166;
    private const uint PercentFormatId = 167;
    private const uint DecimalShortFormatId = 168;
    private const uint QuantityFormatId = 169;
    private const uint IntegerFormatId = 170;
    private const uint DateShortMonthFormatId = 171;
    private const uint TextFormatId = 172;

    public static Stylesheet Build()
    {
        return new Stylesheet(
            BuildNumberingFormats(),
            BuildFonts(),
            BuildFills(),
            BuildBorders(),
            new CellStyleFormats(new CellFormat()),
            BuildCellFormats());
    }

    private static NumberingFormats BuildNumberingFormats() =>
        new(
            new NumberingFormat { NumberFormatId = DateFormatId, FormatCode = "yyyy-MM-dd" },
            new NumberingFormat { NumberFormatId = DateTimeFormatId, FormatCode = "yyyy-MM-dd HH:mm" },
            new NumberingFormat { NumberFormatId = AmountFormatId, FormatCode = "#,##0.00" },
            new NumberingFormat { NumberFormatId = PercentFormatId, FormatCode = "0.##\"%\"" },
            new NumberingFormat { NumberFormatId = DecimalShortFormatId, FormatCode = "0.##" },
            new NumberingFormat { NumberFormatId = QuantityFormatId, FormatCode = "0.###" },
            new NumberingFormat { NumberFormatId = IntegerFormatId, FormatCode = "0" },
            new NumberingFormat { NumberFormatId = DateShortMonthFormatId, FormatCode = "dd-MMM-yyyy" },
            new NumberingFormat { NumberFormatId = TextFormatId, FormatCode = "@" });

    private static Fonts BuildFonts() =>
        new(
            CreateFont(bold: false, italic: false, colorRgb: null),
            CreateFont(bold: true, italic: false, colorRgb: null),
            CreateFont(bold: true, italic: false, colorRgb: "FFFFFFFF"),
            CreateFont(bold: false, italic: true, colorRgb: null));

    private static Font CreateFont(bool bold, bool italic, string? colorRgb)
    {
        var font = new Font();
        if (bold)
        {
            font.Append(new Bold());
        }

        if (italic)
        {
            font.Append(new Italic());
        }

        font.Append(new FontSize { Val = 11 });
        if (colorRgb is not null)
        {
            font.Append(new Color { Rgb = HexBinaryValue.FromString(colorRgb) });
        }

        font.Append(new FontName { Val = "Calibri" });
        return font;
    }

    private static Fills BuildFills() =>
        // OOXML reserves fill indices 0 (None) and 1 (Gray125); custom solid fills start at index 2.
        new(
            new Fill(new PatternFill { PatternType = PatternValues.None }),
            new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
            CreateSolidFill("FF2D4A87"),
            CreateSolidFill("FFFFF8E1"),
            CreateSolidFill("FFEAF3FF"));

    private static Fill CreateSolidFill(string argb) =>
        new(
            new PatternFill(
                new ForegroundColor { Rgb = HexBinaryValue.FromString(argb) })
            {
                PatternType = PatternValues.Solid,
            });

    private static Borders BuildBorders() =>
        new(
            new Border(new LeftBorder(), new RightBorder(), new TopBorder(), new BottomBorder(), new DiagonalBorder()),
            new Border(
                new LeftBorder(),
                new RightBorder(),
                new TopBorder { Style = BorderStyleValues.Thick },
                new BottomBorder { Style = BorderStyleValues.Thick },
                new DiagonalBorder()));

    private static CellFormats BuildCellFormats() =>
        new(
            CreateCellFormat(),
            CreateCellFormat(fontId: 1),
            CreateCellFormat(fontId: 2, fillId: 2, horizontal: HorizontalAlignmentValues.Center),
            CreateCellFormat(numberFormatId: DateFormatId),
            CreateCellFormat(numberFormatId: DateTimeFormatId),
            CreateCellFormat(numberFormatId: AmountFormatId),
            CreateCellFormat(numberFormatId: PercentFormatId),
            CreateCellFormat(numberFormatId: DecimalShortFormatId),
            CreateCellFormat(numberFormatId: QuantityFormatId),
            CreateCellFormat(numberFormatId: IntegerFormatId),
            CreateCellFormat(numberFormatId: TextFormatId),
            CreateCellFormat(numberFormatId: DateShortMonthFormatId),
            CreateCellFormat(fillId: 3),
            CreateCellFormat(fillId: 3, numberFormatId: DateFormatId),
            CreateCellFormat(fillId: 3, numberFormatId: AmountFormatId),
            CreateCellFormat(fontId: 3, fillId: 3),
            CreateCellFormat(fontId: 3, fillId: 3, numberFormatId: AmountFormatId),
            CreateCellFormat(fontId: 1, fillId: 4, borderId: 1),
            CreateCellFormat(fontId: 1, fillId: 4, borderId: 1, numberFormatId: AmountFormatId),
            CreateCellFormat(fillId: 4, borderId: 1),
            CreateCellFormat(fontId: 3));

    private static CellFormat CreateCellFormat(
        uint fontId = 0,
        uint fillId = 0,
        uint borderId = 0,
        uint numberFormatId = 0,
        HorizontalAlignmentValues? horizontal = null)
    {
        var alignment = new Alignment { Vertical = VerticalAlignmentValues.Center };
        if (horizontal.HasValue)
        {
            alignment.Horizontal = horizontal.Value;
        }

        return new CellFormat(alignment)
        {
            FormatId = 0,
            FontId = fontId,
            FillId = fillId,
            BorderId = borderId,
            NumberFormatId = numberFormatId,
            ApplyFont = fontId > 0,
            ApplyFill = fillId > 0,
            ApplyBorder = borderId > 0,
            ApplyNumberFormat = numberFormatId > 0,
            ApplyAlignment = true,
        };
    }
}
