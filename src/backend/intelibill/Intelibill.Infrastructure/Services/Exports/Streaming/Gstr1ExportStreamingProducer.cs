using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal sealed class Gstr1ExportStreamingProducer(
    Gstr1ReportLoader loader,
    IGstr1JsonRenderer jsonRenderer,
    IGstr1ExcelRenderer excelRenderer,
    IExportFileNameBuilder fileNameBuilder) : IExportStreamingProducer
{
    public ExportJobKind Kind => ExportJobKind.Gstr1;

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
        var loaded = await loader.LoadAsync(
            context.ShopId,
            parameters.ReturnType,
            parameters.PeriodStart,
            parameters.Format,
            cancellationToken);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var value = loaded.Value;
        var figuresHash = await WriteArtifactAsync(value, parameters.Format, destination, cancellationToken);
        var fileName = fileNameBuilder.BuildGstr1FileName(
            value.Report.ReturnType,
            value.Report.Gstin,
            value.Report.Fp,
            parameters.Format);
        var contentType = fileNameBuilder.GetContentType(parameters.Format);
        var metadataJson = JsonSerializer.Serialize(new GstrFiguresMetadata(figuresHash));
        return new ExportJobProducedArtifact(fileName, contentType, metadataJson);
    }

    private async Task<string> WriteArtifactAsync(
        LoadedGstr1Report value,
        string format,
        Stream destination,
        CancellationToken cancellationToken)
    {
        if (string.Equals(format, "xlsx", StringComparison.Ordinal))
        {
            await excelRenderer.WriteToStreamAsync(value.Report, destination, cancellationToken);
            return value.FiguresHash;
        }

        if (value.Period?.Status == GstReturnStatus.Filed
            && !string.IsNullOrWhiteSpace(value.Period.FiledFiguresJson))
        {
            var filedBytes = Encoding.UTF8.GetBytes(value.CanonicalJson);
            await destination.WriteAsync(filedBytes, cancellationToken);
            return value.FiguresHash;
        }

        return await jsonRenderer.WriteToStreamAsync(value.Report, destination, cancellationToken);
    }

    private static ErrorOr<Gstr1JobParameters> ParseParameters(string parametersJson)
    {
        var parsedDoc = ExportJobParameterReader.ParseObject(parametersJson);
        if (parsedDoc.IsError)
        {
            return parsedDoc.Errors;
        }

        using var document = parsedDoc.Value;
        var root = document.RootElement;
        if (!ExportJobParameterReader.TryGetRequiredString(root, "returnType", out var returnTypeText)
            || !TryParseReturnType(returnTypeText, out var returnType))
        {
            return Errors.GstReturn.ReturnTypeInvalid;
        }

        if (!ExportJobParameterReader.TryGetRequiredString(root, "period", out var periodText)
            || !GstReturnMonth.TryParse(periodText, out var month))
        {
            return Errors.GstReturn.PeriodInvalid;
        }

        if (!ExportJobParameterReader.TryGetOptionalString(root, "format", out var rawFormat))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        var format = (rawFormat ?? "json").ToLowerInvariant();
        if (format is not ("json" or "xlsx"))
        {
            return Errors.Export.UnsupportedFormat;
        }

        return new Gstr1JobParameters(returnType, month.FirstDay, format);
    }

    private static bool TryParseReturnType(string value, out GstReturnType returnType)
    {
        if (string.Equals(value, "gstr1", StringComparison.OrdinalIgnoreCase))
        {
            returnType = GstReturnType.Gstr1;
            return true;
        }

        if (string.Equals(value, "iff", StringComparison.OrdinalIgnoreCase))
        {
            returnType = GstReturnType.Iff;
            return true;
        }

        returnType = default;
        return false;
    }

    private sealed record Gstr1JobParameters(GstReturnType ReturnType, DateOnly PeriodStart, string Format);

    private sealed record GstrFiguresMetadata(
        [property: System.Text.Json.Serialization.JsonPropertyName("gstFiguresHash")]
        string GstFiguresHash);
}
