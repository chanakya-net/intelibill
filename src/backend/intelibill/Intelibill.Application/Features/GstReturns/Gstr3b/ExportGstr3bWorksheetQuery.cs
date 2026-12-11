using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

public sealed record ExportGstr3bWorksheetQuery(Guid ShopId, Guid ActorUserId, Gstr3bPeriod Period, string Format, string? View);

public sealed record Gstr3bExportResult(byte[] Content, string ContentType, string FileName, string FiguresHash);

public sealed record Gstr3bExportData(
    Gstr3bWorksheetDto Worksheet, Gstr3bFiguresDto Figures, string View, DateTimeOffset GeneratedAt);

public interface IGstr3bExcelRenderer
{
    byte[] Render(Gstr3bExportData data, CancellationToken ct);

    Task WriteToStreamAsync(Gstr3bExportData data, Stream destination, CancellationToken ct);
}

public interface IGstr3bPdfRenderer
{
    byte[] Render(Gstr3bExportData data, CancellationToken ct);

    Task WriteToStreamAsync(Gstr3bExportData data, Stream destination, CancellationToken ct);
}

public sealed class ExportGstr3bWorksheetQueryHandler(
    Gstr3bWorksheetService worksheets,
    IGstr3bExcelRenderer excel,
    IGstr3bPdfRenderer pdf,
    IExportFileNameBuilder fileNames,
    TimeProvider clock)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<Gstr3bExportResult>> HandleAsync(ExportGstr3bWorksheetQuery query, CancellationToken ct)
    {
        var format = query.Format?.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "pdf"))
        {
            return Errors.Export.UnsupportedFormat;
        }

        var requestedView = query.View?.Trim().ToLowerInvariant();
        if (requestedView is not (null or "filed" or "current"))
        {
            return Errors.Gstr3b.ExportViewInvalid;
        }

        var loaded = await worksheets.GetAsync(query.ShopId, query.ActorUserId, query.Period, ct);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var worksheet = loaded.Value;
        var view = requestedView ?? (worksheet.Status == nameof(GstReturnStatus.Filed) ? "filed" : "current");
        var figures = view == "filed" ? worksheet.Filed : worksheet.Current;
        if (figures is null)
        {
            return Errors.Gstr3b.ExportFiledUnavailable;
        }

        var data = new Gstr3bExportData(worksheet, figures, view, clock.GetUtcNow());
        var bytes = format == "xlsx" ? excel.Render(data, ct) : pdf.Render(data, ct);
        var fileName = $"GSTR3B_{worksheet.Gstin}_{worksheet.Period}_{view}.{format}";
        return new Gstr3bExportResult(bytes, fileNames.GetContentType(format), fileName, figures.FiguresHash);
    }
#pragma warning restore CA1062
}
