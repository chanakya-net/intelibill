namespace Intelibill.Application.Common.Audit;

public static partial class AuditActions
{
    public const string SaleRecorded = "Sale.Recorded";
    public const string SaleCancelled = "Sale.Cancelled";
    public const string SaleCreditLimitOverridden = "Sale.CreditLimitOverridden";

    public const string SaleReturnRecorded = "SaleReturn.Recorded";
    public const string SaleReturnVoided = "SaleReturn.Voided";

    public const string CreditNoteIssued = "CreditNote.Issued";
    public const string CreditNoteRedeemed = "CreditNote.Redeemed";
    public const string CreditNoteVoided = "CreditNote.Voided";

    public const string PaymentReceiptRecorded = "PaymentReceipt.Recorded";
    public const string PaymentReceiptReversed = "PaymentReceipt.Reversed";
    public const string PaymentAllocationCreated = "PaymentAllocation.Created";
    public const string PaymentAllocationReleased = "PaymentAllocation.Released";

    public const string OfflineSubmissionReceived = "OfflineSubmission.Received";
    public const string OfflineInvoicePosted = "OfflineInvoice.Posted";
    public const string ReconciliationIssueRaised = "ReconciliationIssue.Raised";
    public const string ReconciliationCaseEscalated = "ReconciliationCase.Escalated";
    public const string ReconciliationCaseResolved = "ReconciliationCase.Resolved";
}
