using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Sales.Services;

namespace Intelibill.Application.Features.Exports.Sales.Renderers;

public sealed class SalesExcelExportRenderer : ISalesExcelExportRenderer
{
    public Task<SalesExportResult> RenderAsync(SalesExportDatasetDto dataset, CancellationToken cancellationToken)
    {
        return Task.FromResult(new SalesExportResult(
            Array.Empty<byte>(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "sales-export.xlsx"));
    }

    public Task WriteToStreamAsync(
        SalesExportDatasetDto dataset,
        Stream destination,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public Task WriteToStreamAsync(
        SalesExportMetadataDto metadata,
        IExportReadSnapshot snapshot,
        Guid shopId,
        ExportWindow window,
        Stream destination,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}

public sealed class SalesPdfExportRenderer : ISalesPdfExportRenderer
{
    public Task<SalesExportResult> RenderAsync(SalesExportDatasetDto dataset, CancellationToken cancellationToken)
    {
        return Task.FromResult(new SalesExportResult(Array.Empty<byte>(), "application/pdf", "sales-export.pdf"));
    }

    public Task WriteToStreamAsync(
        SalesExportDatasetDto dataset,
        Stream destination,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
