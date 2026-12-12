using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Application.Features.Exports.ProfitLoss;
using Intelibill.Application.Features.Exports.ProfitLoss.DTOs;
using Intelibill.Application.Features.Exports.ProfitLoss.Queries.ExportProfitLoss;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.Sales.Queries.GetProfitLossReport;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal sealed class ProfitLossExportStreamingProducer(
    IUserRepository userRepository,
    IShopRepository shopRepository,
    ProfitLossReportBuilder reportBuilder,
    IProfitLossExcelExportRenderer excelRenderer,
    IExportFileNameBuilder fileNameBuilder,
    IBusinessClock businessClock,
    TimeProvider clock) : IExportStreamingProducer
{
    public ExportJobKind Kind => ExportJobKind.ProfitLoss;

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

        var to = parameters.To ?? businessClock.Today(shop.BusinessTimeZoneId);
        var from = parameters.From ?? to.AddDays(-6);
        if (!ProfitLossExportRange.IsValid(from, to))
        {
            return Errors.Export.InvalidDateRange;
        }

        var report = await reportBuilder.BuildAsync(
            (context.ShopId, shop.BusinessTimeZoneId),
            (from, to),
            parameters.Type,
            parameters.Search,
            shop.InventoryCostBasisSince,
            cancellationToken);

        var dataset = BuildDataset(shop, user, report, parameters.Format, clock.GetUtcNow());
        await excelRenderer.WriteToStreamAsync(
            dataset.Metadata,
            dataset.Summary,
            dataset.Rows,
            destination,
            cancellationToken);

        var fileName = ProfitLossExcelExportRenderer.BuildFileName(dataset.Metadata);
        var contentType = fileNameBuilder.GetContentType("xlsx");
        return new ExportJobProducedArtifact(fileName, contentType);
    }

    private static (
        ProfitLossExportMetadataDto Metadata,
        ProfitLossExportSummaryDto Summary,
        IAsyncEnumerable<ProfitLossExportRowDto> Rows) BuildDataset(
        Shop shop,
        User user,
        ProfitLossReportBuildResult report,
        string format,
        DateTimeOffset generatedAt)
    {
        var metadata = new ProfitLossExportMetadataDto(
            shop.Name,
            shop.Address,
            $"{user.FirstName} {user.LastName}".Trim(),
            generatedAt,
            report.From,
            report.To,
            report.Type,
            report.Search,
            format,
            shop.BusinessTimeZoneId);

        var summary = new ProfitLossExportSummaryDto(
            report.Summary.NetProfitAfterTax,
            report.Summary.RevenueIncludingTax,
            report.Summary.TotalCost,
            report.Summary.AverageMarginPercent,
            report.Summary.InvoiceCount,
            report.Summary.ReturnCount,
            report.Summary.AdjustmentCount,
            report.Summary.Economics,
            report.Summary.CancellationAmount,
            report.Summary.CancellationCount);

        var rows = report.Items
            .Select(static row => new ProfitLossExportRowDto(
                row.ReferenceNumber,
                row.OccurredAt,
                row.RowType,
                row.PartyName,
                row.TotalCost,
                row.WastageCost,
                row.RevenueBeforeTax,
                row.RevenueAfterTax,
                row.ProfitBeforeTax,
                row.ProfitAfterTax,
                row.MarginPercent,
                row.Economics,
                row.IsReversal))
            .ToAsyncEnumerable();

        return (metadata, summary, rows);
    }

    private static ErrorOr<ProfitLossJobParameters> ParseParameters(string parametersJson)
    {
        var parsedDoc = ExportJobParameterReader.ParseObject(parametersJson);
        if (parsedDoc.IsError)
        {
            return parsedDoc.Errors;
        }

        using var document = parsedDoc.Value;
        var root = document.RootElement;
        if (!ExportJobParameterReader.TryGetOptionalString(root, "format", out var format))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        var normalizedFormat = format ?? "xlsx";
        if (!string.Equals(normalizedFormat, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return Errors.Export.UnsupportedFormat;
        }

        if (!ExportJobParameterReader.TryGetOptionalDate(root, "from", out var from)
            || !ExportJobParameterReader.TryGetOptionalDate(root, "to", out var to)
            || !ExportJobParameterReader.TryGetOptionalString(root, "type", out var type)
            || !ExportJobParameterReader.TryGetOptionalString(root, "search", out var search))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        return new ProfitLossJobParameters("xlsx", from, to, type, search);
    }

    private sealed record ProfitLossJobParameters(
        string Format,
        DateOnly? From,
        DateOnly? To,
        string? Type,
        string? Search);
}
