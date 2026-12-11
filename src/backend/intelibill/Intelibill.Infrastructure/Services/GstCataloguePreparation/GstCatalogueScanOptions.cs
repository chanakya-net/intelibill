using System.ComponentModel.DataAnnotations;

namespace Intelibill.Infrastructure.Services.GstCataloguePreparation;

public sealed class GstCatalogueScanOptions
{
    public const string SectionName = "GstCatalogueScan";

    [Range(1, 4)]
    public int MaxConcurrentScans { get; set; } = 1;

    [Range(30, 1800)]
    public int LeaseDurationSeconds { get; set; } = 300;

    [Range(1, 300)]
    public int FallbackSweepSeconds { get; set; } = 15;

    [Range(10, 200)]
    public int PageSize { get; set; } = 50;
}
