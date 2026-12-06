namespace Intelibill.Domain.Enums;

/// <summary>An auditable lifecycle or acknowledgement event recorded on a GST return period.</summary>
public enum GstReturnEventAction
{
    Prepared = 1,
    Filed = 2,
    PostingReopenAcknowledged = 3,
}
