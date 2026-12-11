using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Sales.Queries.ExportSales;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal sealed class SalesExportStreamingProducer(
    IUserRepository userRepository,
    IShopRepository shopRepository,
    IExportReadStore readStore,
    ISalesExportDatasetBuilder datasetBuilder,
    ISalesExcelExportRenderer excelRenderer,
    ISalesPdfExportRenderer pdfRenderer,
    IExportFileNameBuilder fileNameBuilder,
    IBusinessClock businessClock,
    TimeProvider clock) : IExportStreamingProducer
{
    public ExportJobKind Kind => ExportJobKind.Sales;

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
        var loaded = await LoadActorAndShopAsync(context, cancellationToken);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var (user, shop) = loaded.Value;
        var endDate = parameters.EndDate ?? businessClock.Today(shop.BusinessTimeZoneId);
        var startDate = parameters.StartDate ?? endDate.AddDays(-29);
        if (SalesExportRange.Validate(startDate, endDate) is { } rangeError)
        {
            return rangeError;
        }

        var writeResult = string.Equals(parameters.Format, SalesExportFormat.Xlsx, StringComparison.OrdinalIgnoreCase)
            ? await StreamExcelAsync(shop, user, (startDate, endDate), parameters.DatasetLevel, destination, cancellationToken)
            : await StreamPdfAsync(shop, user, (startDate, endDate), parameters.DatasetLevel, destination, cancellationToken);
        if (writeResult.IsError)
        {
            return writeResult.Errors;
        }

        var fileName = fileNameBuilder.BuildFileName(
            shop.Name,
            parameters.Format,
            parameters.DatasetLevel,
            startDate,
            endDate);
        var contentType = fileNameBuilder.GetContentType(parameters.Format);
        return new ExportJobProducedArtifact(fileName, contentType);
    }

    private async Task<ErrorOr<(User User, Shop Shop)>> LoadActorAndShopAsync(
        ExportJobExecutionContext context,
        CancellationToken cancellationToken)
    {
        var user = await userRepository.GetByIdAsync(context.RequestedByUserId, cancellationToken);
        if (user is null)
        {
            return Errors.General.NotFound(nameof(user), context.RequestedByUserId);
        }

        var shop = await shopRepository.GetByIdAsync(context.ShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        return (user, shop);
    }

    private async Task<ErrorOr<Success>> StreamExcelAsync(
        Shop shop,
        User user,
        (DateOnly StartDate, DateOnly EndDate) period,
        string datasetLevel,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var (startDate, endDate) = period;
        var window = new ExportWindow(startDate, endDate);
        var metadata = new SalesExportMetadataDto(
            shop.Name,
            $"{shop.Address}, {shop.City}, {shop.State} - {shop.Pincode}",
            shop.GstNumber,
            $"{user.FirstName} {user.LastName}".Trim(),
            clock.GetUtcNow(),
            startDate,
            endDate,
            datasetLevel);

        await using var snapshot = await readStore.OpenStreamingSnapshotAsync(cancellationToken);
        var counts = await snapshot.CountAsync(
            shop.Id,
            window,
            datasetLevel,
            SalesExportFormat.Xlsx,
            cancellationToken);

        if (counts.OutputRows > ExportReadLimits.FileRows)
        {
            return Errors.Export.RowLimitExceeded(
                ExportReadLimits.FileRows,
                counts.OutputRows,
                datasetLevel,
                SalesExportFormat.Xlsx);
        }

        if (counts.SourceRows > ExportReadLimits.SourceRows)
        {
            return Errors.Export.ReadLimitExceeded(
                ExportReadLimits.SourceRows,
                counts.SourceRows,
                datasetLevel,
                SalesExportFormat.Xlsx);
        }

        await excelRenderer.WriteToStreamAsync(metadata, snapshot, shop.Id, window, destination, cancellationToken);
        return Result.Success;
    }

    private async Task<ErrorOr<Success>> StreamPdfAsync(
        Shop shop,
        User user,
        (DateOnly StartDate, DateOnly EndDate) period,
        string datasetLevel,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var (startDate, endDate) = period;
        var window = new ExportWindow(startDate, endDate);
        await using var snapshot = await readStore.OpenSnapshotAsync(cancellationToken);
        var counts = await snapshot.CountAsync(
            shop.Id,
            window,
            datasetLevel,
            SalesExportFormat.Pdf,
            cancellationToken);

        if (counts.OutputRows > ExportReadLimits.PdfRows)
        {
            return Errors.Export.PdfRowLimitExceeded(
                (int)ExportReadLimits.PdfRows,
                counts.OutputRows,
                datasetLevel,
                SalesExportFormat.Pdf);
        }

        if (counts.SourceRows > ExportReadLimits.SourceRows)
        {
            return Errors.Export.ReadLimitExceeded(
                ExportReadLimits.SourceRows,
                counts.SourceRows,
                datasetLevel,
                SalesExportFormat.Pdf);
        }

        var dataset = await datasetBuilder.BuildAsync(
            snapshot,
            shop,
            user,
            startDate,
            endDate,
            datasetLevel,
            cancellationToken);
        await pdfRenderer.WriteToStreamAsync(dataset, destination, cancellationToken);
        return Result.Success;
    }

    private static ErrorOr<SalesJobParameters> ParseParameters(string parametersJson)
    {
        var parsedDoc = ExportJobParameterReader.ParseObject(parametersJson);
        if (parsedDoc.IsError)
        {
            return parsedDoc.Errors;
        }

        using var document = parsedDoc.Value;
        var root = document.RootElement;
        if (!ExportJobParameterReader.TryGetRequiredString(root, "format", out var format)
            || !SalesExportFormat.IsSupported(format))
        {
            return Errors.Export.UnsupportedFormat;
        }

        if (!ExportJobParameterReader.TryGetRequiredString(root, "level", out var rawLevel))
        {
            return Errors.Export.UnsupportedLevel;
        }

        var datasetLevel = NormalizeLevel(rawLevel);
        if (datasetLevel is null)
        {
            return Errors.Export.UnsupportedLevel;
        }

        if (!ExportJobParameterReader.TryGetOptionalDate(root, "startDate", out var startDate)
            || !ExportJobParameterReader.TryGetOptionalDate(root, "endDate", out var endDate))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        return new SalesJobParameters(format.ToLowerInvariant(), datasetLevel, startDate, endDate);
    }

    private static string? NormalizeLevel(string level)
    {
        if (string.Equals(level, SalesExportLevel.Summary, StringComparison.OrdinalIgnoreCase))
        {
            return SalesExportLevel.Summary;
        }

        if (string.Equals(level, SalesExportLevel.LineItems, StringComparison.OrdinalIgnoreCase)
            || string.Equals(level, "line-items", StringComparison.OrdinalIgnoreCase))
        {
            return SalesExportLevel.LineItems;
        }

        return null;
    }

    private sealed record SalesJobParameters(
        string Format,
        string DatasetLevel,
        DateOnly? StartDate,
        DateOnly? EndDate);
}
