namespace Intelibill.Domain.Enums;

/// <summary>Buyer registration as GSTR-1 needs it. Until step 09 records it, a GSTIN means Regular.</summary>
public enum GstBuyerRegistrationType
{
    Unregistered = 0,
    Regular = 1,
    Composition = 2,
    Uin = 3,
    Sez = 4,
}
