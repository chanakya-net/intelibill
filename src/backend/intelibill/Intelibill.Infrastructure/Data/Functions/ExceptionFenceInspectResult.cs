namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class ExceptionFenceInspectResult
{
    public bool? OutgoingBound { get; set; }
    public bool? IncomingBound { get; set; }
    public bool? OutgoingConsentValid { get; set; }
    public bool? IncomingConsentValid { get; set; }
    public int? IncomingActiveMembers { get; set; }
    public int? OutgoingPermitCount { get; set; }
    public DateTimeOffset? MaxPermitValidUntil { get; set; }
    public string? PermitDigest { get; set; }
    public string? FenceHash { get; set; }
}
