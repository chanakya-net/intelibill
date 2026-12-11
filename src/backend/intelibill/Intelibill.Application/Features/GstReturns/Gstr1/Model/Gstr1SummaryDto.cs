using System.Globalization;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Model;

public sealed record Gstr1TotalsDto(
    decimal TaxableValue,
    decimal Igst,
    decimal Cgst,
    decimal SgstUtgst,
    decimal Cess,
    int DocumentCount);

public sealed record Gstr1SectionCountsDto(
    int B2b,
    int B2cl,
    int B2cs,
    int Cdnr,
    int Cdnur,
    int Exemp,
    int HsnB2b,
    int HsnB2c,
    int Docs);

public sealed record Gstr1B2bRowDto(
    string RecipientGstin,
    string? RecipientName,
    string InvoiceNumber,
    DateOnly InvoiceDate,
    decimal InvoiceValue,
    string PlaceOfSupply,
    decimal Rate,
    decimal TaxableValue,
    decimal Igst,
    decimal Cgst,
    decimal SgstUtgst,
    decimal Cess,
    string? CarriedForwardFrom);

public sealed record Gstr1B2clRowDto(
    string InvoiceNumber,
    DateOnly InvoiceDate,
    decimal InvoiceValue,
    string PlaceOfSupply,
    decimal Rate,
    decimal TaxableValue,
    decimal Igst,
    decimal Cess,
    string? CarriedForwardFrom);

public sealed record Gstr1B2csRowDto(
    string SupplyType,
    string PlaceOfSupply,
    decimal Rate,
    decimal TaxableValue,
    decimal Igst,
    decimal Cgst,
    decimal SgstUtgst,
    decimal Cess);

public sealed record Gstr1CdnrRowDto(
    string RecipientGstin,
    string? RecipientName,
    string NoteNumber,
    DateOnly NoteDate,
    decimal NoteValue,
    string PlaceOfSupply,
    decimal Rate,
    decimal TaxableValue,
    decimal Igst,
    decimal Cgst,
    decimal SgstUtgst,
    decimal Cess,
    string? CarriedForwardFrom);

public sealed record Gstr1CdnurRowDto(
    string SupplyCategory,
    string NoteNumber,
    DateOnly NoteDate,
    decimal NoteValue,
    string PlaceOfSupply,
    decimal Rate,
    decimal TaxableValue,
    decimal Igst,
    decimal Cgst,
    decimal SgstUtgst,
    decimal Cess,
    string? CarriedForwardFrom);

public sealed record Gstr1ExempRowDto(
    string SupplyType,
    decimal NilRated,
    decimal Exempt,
    decimal NonGst);

public sealed record Gstr1HsnRowDto(
    string Hsn,
    string Description,
    string Uqc,
    decimal Quantity,
    decimal Rate,
    decimal TaxableValue,
    decimal Igst,
    decimal Cgst,
    decimal SgstUtgst,
    decimal Cess);

public sealed record Gstr1DocsRowDto(
    string DocumentType,
    string Series,
    string From,
    string To,
    int TotalCount,
    int CancelledCount,
    int NetIssuedCount);

public sealed record Gstr1SectionsDto(
    IReadOnlyList<Gstr1B2bRowDto> B2b,
    IReadOnlyList<Gstr1B2clRowDto> B2cl,
    IReadOnlyList<Gstr1B2csRowDto> B2cs,
    IReadOnlyList<Gstr1CdnrRowDto> Cdnr,
    IReadOnlyList<Gstr1CdnurRowDto> Cdnur,
    IReadOnlyList<Gstr1ExempRowDto> Exemp,
    IReadOnlyList<Gstr1HsnRowDto> HsnB2b,
    IReadOnlyList<Gstr1HsnRowDto> HsnB2c,
    IReadOnlyList<Gstr1DocsRowDto> Docs);

public sealed record Gstr1ChecklistItemDto(
    string Code,
    string Severity,
    int Count,
    IReadOnlyList<string> Samples);

public sealed record Gstr1SummaryDto(
    string ReturnType,
    string PeriodKind,
    string Period,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    string Fp,
    string Gstin,
    string FilingFrequency,
    string Status,
    DateTimeOffset? PreparedAt,
    string? PreparedHash,
    DateTimeOffset? FiledAt,
    DateOnly? FiledOn,
    string? Arn,
    string FiguresHash,
    bool IsDraft,
    int CarriedForwardCount,
    int UnprojectedSalesCount,
    Gstr1TotalsDto Totals,
    Gstr1SectionCountsDto SectionCounts,
    Gstr1SectionsDto Sections,
    IReadOnlyList<Gstr1ChecklistItemDto> Checklist);

public sealed record Gstr1ExportResult(
    byte[] Content,
    string ContentType,
    string FileName,
    string FiguresHash);

public static class Gstr1ReportMapper
{
#pragma warning disable CA1062 // An explicit null guard on report would change exception behavior.
    public static Gstr1SummaryDto ToSummaryDto(
        Gstr1Report report,
        GstReturnPeriod? period,
        string figuresHash,
        DateOnly today)
    {
        var sections = BuildSections(report);
        var sectionCounts = new Gstr1SectionCountsDto(
            sections.B2b.Count,
            sections.B2cl.Count,
            sections.B2cs.Count,
            sections.Cdnr.Count,
            sections.Cdnur.Count,
            sections.Exemp.Count,
            sections.HsnB2b.Count,
            sections.HsnB2c.Count,
            sections.Docs.Count);

        var status = period?.Status ?? GstReturnStatus.Open;
        var isDraft = status != GstReturnStatus.Filed && today <= report.PeriodEnd;
        var checklist = report.Checklist
            .Select(item => new Gstr1ChecklistItemDto(
                item.Code,
                item.Severity.ToString(),
                item.Count,
                item.Samples))
            .ToArray();

        return new Gstr1SummaryDto(
            report.ReturnType.ToString(),
            report.PeriodKind.ToString(),
            report.PeriodStart.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            report.PeriodStart,
            report.PeriodEnd,
            report.Fp,
            report.Gstin,
            report.FilingFrequency.ToString(),
            status.ToString(),
            period?.PreparedAt,
            period?.PreparedHash,
            period?.FiledAt,
            period?.FiledOn,
            period?.Arn,
            figuresHash,
            isDraft,
            report.CarriedForwardCount,
            report.UnprojectedSalesCount,
            new Gstr1TotalsDto(
                report.Totals.TaxableValue,
                report.Totals.Igst,
                report.Totals.Cgst,
                report.Totals.SgstUtgst,
                report.Totals.Cess,
                report.Totals.DocumentCount),
            sectionCounts,
            sections,
            checklist);
    }
#pragma warning restore CA1062

    private static Gstr1SectionsDto BuildSections(Gstr1Report report)
    {
        return new Gstr1SectionsDto(
            MapB2b(report),
            MapB2cl(report),
            MapB2cs(report),
            MapCdnr(report),
            MapCdnur(report),
            MapExemp(report),
            MapHsn(report.HsnB2b),
            MapHsn(report.HsnB2c),
            MapDocs(report));
    }

    private static Gstr1B2bRowDto[] MapB2b(Gstr1Report report) =>
        report.B2b
            .SelectMany(inv => inv.Items.Select(item => new Gstr1B2bRowDto(
                inv.RecipientGstin,
                inv.RecipientName,
                inv.InvoiceNumber,
                inv.InvoiceDate,
                inv.InvoiceValue,
                inv.PlaceOfSupply,
                item.RatePercent,
                item.TaxableValue,
                item.Igst,
                item.Cgst,
                item.SgstUtgst,
                item.Cess,
                FormatMonth(inv.CarriedForwardFrom))))
            .ToArray();

    private static Gstr1B2clRowDto[] MapB2cl(Gstr1Report report) =>
        report.B2cl
            .SelectMany(inv => inv.Items.Select(item => new Gstr1B2clRowDto(
                inv.InvoiceNumber,
                inv.InvoiceDate,
                inv.InvoiceValue,
                inv.PlaceOfSupply,
                item.RatePercent,
                item.TaxableValue,
                item.Igst,
                item.Cess,
                FormatMonth(inv.CarriedForwardFrom))))
            .ToArray();

    private static Gstr1B2csRowDto[] MapB2cs(Gstr1Report report) =>
        report.B2cs
            .Select(row => new Gstr1B2csRowDto(
                row.SupplyType,
                row.PlaceOfSupply,
                row.RatePercent,
                row.TaxableValue,
                row.Igst,
                row.Cgst,
                row.SgstUtgst,
                row.Cess))
            .ToArray();

    private static Gstr1CdnrRowDto[] MapCdnr(Gstr1Report report) =>
        report.Cdnr
            .SelectMany(note => note.Items.Select(item => new Gstr1CdnrRowDto(
                note.RecipientGstin!,
                note.RecipientName,
                note.NoteNumber,
                note.NoteDate,
                note.NoteValue,
                note.PlaceOfSupply,
                item.RatePercent,
                item.TaxableValue,
                item.Igst,
                item.Cgst,
                item.SgstUtgst,
                item.Cess,
                FormatMonth(note.CarriedForwardFrom))))
            .ToArray();

    private static Gstr1CdnurRowDto[] MapCdnur(Gstr1Report report) =>
        report.Cdnur
            .SelectMany(note => note.Items.Select(item => new Gstr1CdnurRowDto(
                note.SupplyCategory,
                note.NoteNumber,
                note.NoteDate,
                note.NoteValue,
                note.PlaceOfSupply,
                item.RatePercent,
                item.TaxableValue,
                item.Igst,
                item.Cgst,
                item.SgstUtgst,
                item.Cess,
                FormatMonth(note.CarriedForwardFrom))))
            .ToArray();

    private static Gstr1ExempRowDto[] MapExemp(Gstr1Report report) =>
        report.Exemp
            .Select(row => new Gstr1ExempRowDto(row.SupplyType, row.NilRated, row.Exempt, row.NonGst))
            .ToArray();

    private static Gstr1HsnRowDto[] MapHsn(IReadOnlyList<Gstr1HsnRow> rows) =>
        rows
            .Select(row => new Gstr1HsnRowDto(
                row.HsnSac,
                row.Description,
                row.Uqc,
                row.Quantity,
                row.RatePercent,
                row.TaxableValue,
                row.Igst,
                row.Cgst,
                row.SgstUtgst,
                row.Cess))
            .ToArray();

    private static Gstr1DocsRowDto[] MapDocs(Gstr1Report report) =>
        report.Docs
            .Select(row => new Gstr1DocsRowDto(
                row.DocumentType,
                row.Series,
                row.From,
                row.To,
                row.TotalCount,
                row.CancelledCount,
                row.NetIssuedCount))
            .ToArray();

    private static string? FormatMonth(DateOnly? monthStart) =>
        monthStart?.ToString("yyyy-MM", CultureInfo.InvariantCulture);
}
