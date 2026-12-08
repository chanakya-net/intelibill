using System.ComponentModel.DataAnnotations;

namespace Intelibill.Infrastructure.Options;

public sealed class ExportJobOptions
{
    public const string SectionName = "ExportJobs";

    [Range(1, 4)]
    public int MaxConcurrentJobs { get; set; } = 1;

    [Range(30, 3600)]
    public int LeaseDurationSeconds { get; set; } = 300;

    [Range(1, 5)]
    public int MaxAttempts { get; set; } = 2;

    [Range(1, 50)]
    public int MaxActiveJobsPerShop { get; set; } = 5;

    [Range(5, 3600)]
    public int FallbackSweepSeconds { get; set; } = 30;

    [Range(1, 1440)]
    public int RetentionSweepMinutes { get; set; } = 30;
}
