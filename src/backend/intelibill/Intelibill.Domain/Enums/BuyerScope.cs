namespace Intelibill.Domain.Enums;

/// <summary>
/// Whether an outward GST document is for a registered buyer (B2B/CDNR, eligible for QRMP IFF)
/// or any other buyer (B2CL/B2CS/CDNUR/exempt, reported in GSTR-1).
/// </summary>
public enum BuyerScope
{
    Registered = 1,
    Other = 2,
}
