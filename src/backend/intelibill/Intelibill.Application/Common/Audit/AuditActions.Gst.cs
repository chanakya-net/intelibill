namespace Intelibill.Application.Common.Audit;

public static partial class AuditActions
{
    public const string GstReturnPrepared = "GstReturn.Prepared";
    public const string GstReturnFiled = "GstReturn.Filed";
    public const string GstReturnPostingReopenAcknowledged = "GstReturn.PostingReopenAcknowledged";

    public const string Gstr3bAdjustmentRecorded = "Gstr3bAdjustment.Recorded";
    public const string Gstr3bAdjustmentReversed = "Gstr3bAdjustment.Reversed";

    public const string Gstr2bStatementImported = "Gstr2bStatement.Imported";
    public const string Gstr2bStatementRematched = "Gstr2bStatement.Rematched";
    public const string Gstr2bMatchCaseResolved = "Gstr2bMatchCase.Resolved";
    public const string Gstr2bMatchCaseSupplierFlagged = "Gstr2bMatchCase.SupplierFlagged";
    public const string Gstr2bMatchCaseReopened = "Gstr2bMatchCase.Reopened";
}
