namespace Intelibill.Domain.Enums;

/// <summary>Lifecycle state of a GST return period. <see cref="Filed"/> is terminal.</summary>
public enum GstReturnStatus
{
    Open = 1,
    Prepared = 2,
    Filed = 3,
}
