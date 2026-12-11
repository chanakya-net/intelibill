namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class EntitlementRequestUseRecord
{
    public Guid ReplayId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
