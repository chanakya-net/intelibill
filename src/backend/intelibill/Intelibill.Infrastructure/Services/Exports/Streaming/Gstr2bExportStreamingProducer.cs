using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;
using Intelibill.Application.Features.GstReturns.Gstr2b.Queries;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal sealed class Gstr2bExportStreamingProducer(
    Gstr2bReadService reader,
    IGstReturnReadStore snapshots,
    IGstr2bWorkbookRenderer workbooks,
    IExportFileNameBuilder fileNameBuilder) : IExportStreamingProducer
{
    public ExportJobKind Kind => ExportJobKind.Gstr2b;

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
        var report = await ReadReportAsync(context, parameters.Period, cancellationToken);
        if (report.IsError)
        {
            return report.Errors;
        }

        if (report.Value.Summary.CurrentImport is null)
        {
            return Errors.Gstr2b.NotImported;
        }

        await workbooks.WriteToStreamAsync(report.Value, parameters.ExportKind, destination, cancellationToken);
        var suffix = parameters.ExportKind == Gstr2bExportKind.Reconciliation ? "reconciliation" : "ims-advice";
        var fileName = $"gstr2b-{report.Value.Summary.Period}-{suffix}.xlsx";
        var contentType = fileNameBuilder.GetContentType("xlsx");
        return new ExportJobProducedArtifact(fileName, contentType);
    }

    private async Task<ErrorOr<Gstr2bReport>> ReadReportAsync(
        ExportJobExecutionContext context,
        GstReturnMonth period,
        CancellationToken cancellationToken)
    {
        await using var snapshot = await snapshots.OpenSnapshotAsync(cancellationToken);
        return await reader.ReadAuthorizedReportAsync(
            context.ShopId,
            context.RequestedByUserId,
            period,
            cancellationToken);
    }

    private static ErrorOr<Gstr2bJobParameters> ParseParameters(string parametersJson)
    {
        var parsedDoc = ExportJobParameterReader.ParseObject(parametersJson);
        if (parsedDoc.IsError)
        {
            return parsedDoc.Errors;
        }

        using var document = parsedDoc.Value;
        var root = document.RootElement;
        if (!ExportJobParameterReader.TryGetRequiredString(root, "period", out var periodText)
            || !GstReturnMonth.TryParse(periodText, out var period)
            || !period.IsValidGstPeriod)
        {
            return Errors.GstReturn.PeriodInvalid;
        }

        if (!ExportJobParameterReader.TryGetRequiredString(root, "kind", out var kindText)
            || !TryParseKind(kindText, out var exportKind))
        {
            return Errors.Gstr2b.ExportInvalid;
        }

        if (!ExportJobParameterReader.TryGetOptionalString(root, "format", out var format))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (format is not null && !string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return Errors.Export.UnsupportedFormat;
        }

        return new Gstr2bJobParameters(period, exportKind);
    }

    private static bool TryParseKind(string value, out Gstr2bExportKind kind)
    {
        if (string.Equals(value, "reconciliation", StringComparison.OrdinalIgnoreCase))
        {
            kind = Gstr2bExportKind.Reconciliation;
            return true;
        }

        if (string.Equals(value, "ims-advice", StringComparison.OrdinalIgnoreCase))
        {
            kind = Gstr2bExportKind.ImsAdvice;
            return true;
        }

        kind = default;
        return false;
    }

    private sealed record Gstr2bJobParameters(GstReturnMonth Period, Gstr2bExportKind ExportKind);
}
