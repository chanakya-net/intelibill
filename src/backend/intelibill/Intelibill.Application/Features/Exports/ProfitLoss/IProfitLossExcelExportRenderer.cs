using Intelibill.Application.Features.Exports.ProfitLoss.DTOs;

namespace Intelibill.Application.Features.Exports.ProfitLoss;

public interface IProfitLossExcelExportRenderer
{
    Task<ProfitLossExportResult> RenderAsync(ProfitLossExportDatasetDto dataset, CancellationToken cancellationToken);

    Task WriteToStreamAsync(
        ProfitLossExportDatasetDto dataset,
        Stream destination,
        CancellationToken cancellationToken);

    Task WriteToStreamAsync(
        ProfitLossExportMetadataDto metadata,
        ProfitLossExportSummaryDto summary,
        IAsyncEnumerable<ProfitLossExportRowDto> rows,
        Stream destination,
        CancellationToken cancellationToken);
}
