namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class CoverageTransferShopInspectResult
{
    public string? Reason { get; set; }
    public int? PermitCount { get; set; }
    public DateTimeOffset? MaxPermitValidUntil { get; set; }
    public string? PermitDigest { get; set; }
}
