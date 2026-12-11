namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class SubscriptionCancellationScopeResult
{
    public Guid? ShopId { get; set; }
    public Guid? RequestId { get; set; }
    public string? ShopName { get; set; }
    public DateTimeOffset? AppliedAt { get; set; }
    public DateTimeOffset? CoverageEndsAt { get; set; }
}
