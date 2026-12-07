using Intelibill.Application.Common.Gst;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Services.DTOs;

public sealed record ServiceDto(
    Guid ServiceId,
    string Code,
    string Name,
    string? Description,
    decimal Price,
    string? HsnCode,
    decimal TaxRatePercent,
    bool TaxIncluded,
    bool IsActive,
    GstSupplyClass SupplyClass = GstSupplyClass.Taxable);

public sealed record ServiceCatalogResultDto(
    IReadOnlyList<ServiceDto> Services,
    GstGapCounts GstGaps);
