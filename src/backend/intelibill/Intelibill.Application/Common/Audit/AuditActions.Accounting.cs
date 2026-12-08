namespace Intelibill.Application.Common.Audit;

public static partial class AuditActions
{
    public const string TillOpened = "Till.Opened";
    public const string TillCashMovementRecorded = "Till.CashMovementRecorded";
    public const string TillClosed = "Till.Closed";
    public const string TillCloseReviewed = "Till.CloseReviewed";

    public const string PostingPeriodClosed = "PostingPeriod.Closed";
    public const string PostingPeriodReopened = "PostingPeriod.Reopened";
}
