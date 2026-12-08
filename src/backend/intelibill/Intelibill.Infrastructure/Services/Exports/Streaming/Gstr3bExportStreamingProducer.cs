using System.Text.Json;
using System.Text.Json.Serialization;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Enums;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal sealed class Gstr3bExportStreamingProducer(
    Gstr3bWorksheetService worksheets,
    IGstr3bExcelRenderer excelRenderer,
    IGstr3bPdfRenderer pdfRenderer,
    IExportFileNameBuilder fileNameBuilder,
    TimeProvider clock) : IExportStreamingProducer
{
    public ExportJobKind Kind => ExportJobKind.Gstr3b;

    public async Task<ErrorOr<ExportJobProducedArtifact>> ProduceAsync(
        ExportJobExecutionContext context,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var parsed = ParseParameters(context.ParametersJson);
        if (parsed.IsError)
        {
            return parsed.Errors;
        }

        var parameters = parsed.Value;
        var loaded = await worksheets.GetAsync(
            context.ShopId,
            context.RequestedByUserId,
            parameters.Period,
            cancellationToken);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var worksheet = loaded.Value;
        var view = parameters.View ?? (worksheet.Status == nameof(GstReturnStatus.Filed) ? "filed" : "current");
        var figures = view == "filed" ? worksheet.Filed : worksheet.Current;
        if (figures is null)
        {
            return Errors.Gstr3b.ExportFiledUnavailable;
        }

        var data = new Gstr3bExportData(worksheet, figures, view, clock.GetUtcNow());
        if (string.Equals(parameters.Format, "xlsx", StringComparison.Ordinal))
        {
            await excelRenderer.WriteToStreamAsync(data, destination, cancellationToken);
        }
        else
        {
            await pdfRenderer.WriteToStreamAsync(data, destination, cancellationToken);
        }

        var fileName = $"GSTR3B_{worksheet.Gstin}_{worksheet.Period}_{view}.{parameters.Format}";
        var contentType = fileNameBuilder.GetContentType(parameters.Format);
        var metadataJson = JsonSerializer.Serialize(new Gstr3bFiguresMetadata(figures.FiguresHash));
        return new ExportJobProducedArtifact(fileName, contentType, metadataJson);
    }

    private static ErrorOr<Gstr3bJobParameters> ParseParameters(string parametersJson)
    {
        var parsedDoc = ExportJobParameterReader.ParseObject(parametersJson);
        if (parsedDoc.IsError)
        {
            return parsedDoc.Errors;
        }

        using var document = parsedDoc.Value;
        var root = document.RootElement;
        if (!ExportJobParameterReader.TryGetRequiredString(root, "period", out var periodText)
            || !Gstr3bPeriod.TryParse(periodText, out var period))
        {
            return Errors.Gstr3b.PeriodInvalid;
        }

        if (!ExportJobParameterReader.TryGetRequiredString(root, "format", out var rawFormat))
        {
            return Errors.Export.UnsupportedFormat;
        }

        var format = rawFormat.ToLowerInvariant();
        if (format is not ("xlsx" or "pdf"))
        {
            return Errors.Export.UnsupportedFormat;
        }

        if (!ExportJobParameterReader.TryGetOptionalString(root, "view", out var rawView))
        {
            return Errors.Gstr3b.ExportViewInvalid;
        }

        var view = rawView?.ToLowerInvariant();
        if (view is not (null or "current" or "filed"))
        {
            return Errors.Gstr3b.ExportViewInvalid;
        }

        return new Gstr3bJobParameters(period, format, view);
    }

    private sealed record Gstr3bJobParameters(Gstr3bPeriod Period, string Format, string? View);

    private sealed record Gstr3bFiguresMetadata(
        [property: JsonPropertyName("gstFiguresHash")]
        string GstFiguresHash);
}
