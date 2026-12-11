namespace Intelibill.Infrastructure.Data.Records;

internal sealed class RateLimitBucketRecord
{
    public string PolicyId { get; set; } = null!;
    public string BucketKey { get; set; } = null!;
    public DateTimeOffset WindowStart { get; set; }
    public int WindowSeconds { get; set; }
    public int Count { get; set; }
    public DateTimeOffset? BlockedUntil { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
