using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Domain.Entities;

namespace Intelibill.Application.Features.Exports.Sales.Services;

public interface ISalesExportDatasetBuilder
{
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    Task<SalesExportDatasetDto> BuildAsync(
        IExportReadSnapshot snapshot,
        Shop shop,
        User generatedBy,
        DateOnly startDate,
        DateOnly endDate,
        string level,
        CancellationToken cancellationToken);
#pragma warning restore IB1004
}
