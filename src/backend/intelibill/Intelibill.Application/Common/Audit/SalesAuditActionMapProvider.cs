using System.Globalization;
using Intelibill.Domain.Events;

namespace Intelibill.Application.Common.Audit;

public sealed class SalesAuditActionMapProvider : IAuditDomainEventMapProvider
{
#pragma warning disable CA1062 // An explicit null guard on builder would change exception behavior.
    public void Configure(AuditActionMapBuilder builder)
    {
        ConfigureSales(builder);
        ConfigureSaleReturns(builder);
        ConfigureCreditNotes(builder);
        ConfigurePayments(builder);
        ConfigureOfflineSubmissions(builder);
        ConfigureReconciliationCases(builder);
    }
#pragma warning restore CA1062

    private static void ConfigureSales(AuditActionMapBuilder builder)
    {
        builder.Map<SaleRecordedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.SaleRecorded,
            "Sale",
            e.SaleId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.InvoiceNumber,
                ["total"] = Money(e.TotalAmount),
                ["taxTotal"] = Money(e.TotalTaxAmount),
                ["paidAmount"] = Money(e.PaidAmount),
                ["dueAmount"] = Money(e.DueAmount),
                ["creditNoteAppliedAmount"] = Money(e.CreditNoteAppliedAmount),
                ["paymentMethod"] = e.PaymentMethod.ToString(),
                ["lineCount"] = Int(e.LineCount),
                ["businessDate"] = Date(e.BusinessDate),
            }));

        builder.Map<SaleCancelledDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.SaleCancelled,
            "Sale",
            e.SaleId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.InvoiceNumber,
                ["cancellationId"] = OptionalId(e.CancellationId),
                ["total"] = Money(e.TotalAmount),
                ["paidAmount"] = Money(e.PaidAmount),
                ["dueAmount"] = Money(e.DueAmount),
                ["reason"] = e.Reason,
            }));

        builder.Map<SaleCreditLimitOverriddenDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.SaleCreditLimitOverridden,
            "Sale",
            e.SaleId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.InvoiceNumber,
                ["customerId"] = OptionalId(e.CustomerId),
                ["observedExposure"] = Money(e.ObservedExposure),
                ["creditLimit"] = Money(e.CreditLimit),
                ["dueAmount"] = Money(e.DueAmount),
                ["reason"] = e.Reason,
            }));
    }

    private static void ConfigureSaleReturns(AuditActionMapBuilder builder)
    {
        builder.Map<SaleReturnRecordedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.SaleReturnRecorded,
            "SaleReturn",
            e.SaleReturnId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.ReturnNumber,
                ["saleId"] = Id(e.SaleId),
                ["totalRefund"] = Money(e.TotalRefundAmount),
                ["dueReduction"] = Money(e.DueReductionAmount),
                ["payoutAmount"] = Money(e.PayoutAmount),
                ["payoutDestination"] = e.PayoutDestination?.ToString(),
                ["taxTotal"] = Money(e.TotalTaxAmount),
                ["lineCount"] = Int(e.LineCount),
                ["businessDate"] = Date(e.BusinessDate),
            }));

        builder.Map<SaleReturnVoidedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.SaleReturnVoided,
            "SaleReturn",
            e.SaleReturnId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.ReturnNumber,
                ["saleId"] = Id(e.SaleId),
                ["totalRefund"] = Money(e.TotalRefundAmount),
                ["reason"] = e.Reason,
                ["voidedBusinessDate"] = Date(e.VoidedBusinessDate),
            }));
    }

    private static void ConfigureCreditNotes(AuditActionMapBuilder builder)
    {
        builder.Map<CreditNoteIssuedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.CreditNoteIssued,
            "CreditNote",
            e.CreditNoteId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.CreditNoteCode,
                ["saleReturnId"] = Id(e.SaleReturnId),
                ["amount"] = Money(e.OriginalAmount),
                ["reason"] = e.Reason,
                ["expiresAt"] = e.ExpiresAt?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            }));

        builder.Map<CreditNoteRedeemedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.CreditNoteRedeemed,
            "CreditNote",
            e.CreditNoteId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.CreditNoteCode,
                ["saleId"] = Id(e.SaleId),
                ["redemptionId"] = Id(e.RedemptionId),
                ["amount"] = Money(e.RedeemedAmount),
                ["remainingBalance"] = Money(e.RemainingBalance),
            }));

        builder.Map<CreditNoteVoidedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.CreditNoteVoided,
            "CreditNote",
            e.CreditNoteId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.CreditNoteCode,
                ["saleReturnId"] = Id(e.SaleReturnId),
                ["amount"] = Money(e.OriginalAmount),
                ["voidedBalance"] = Money(e.VoidedBalance),
                ["reason"] = e.Reason,
            }));
    }

    private static void ConfigurePayments(AuditActionMapBuilder builder)
    {
        builder.Map<PaymentReceiptRecordedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.PaymentReceiptRecorded,
            "PaymentReceipt",
            e.ReceiptId,
            new Dictionary<string, string?>
            {
                ["partyType"] = e.PartyType.ToString(),
                ["partyId"] = Id(e.PartyId),
                ["amount"] = Money(e.Amount),
                ["method"] = e.Method.ToString(),
                ["businessDate"] = Date(e.BusinessDate),
                ["bankAccountId"] = OptionalId(e.BankAccountId),
            }));

        builder.Map<PaymentReceiptReversedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.PaymentReceiptReversed,
            "PaymentReceipt",
            e.ReceiptId,
            new Dictionary<string, string?>
            {
                ["reversalId"] = Id(e.ReversalId),
                ["partyType"] = e.PartyType.ToString(),
                ["partyId"] = Id(e.PartyId),
                ["amount"] = Money(e.Amount),
                ["reason"] = e.Reason,
                ["businessDate"] = Date(e.BusinessDate),
            }));

        builder.Map<PaymentAllocationCreatedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.PaymentAllocationCreated,
            "PaymentAllocation",
            e.AllocationId,
            new Dictionary<string, string?>
            {
                ["receiptId"] = Id(e.ReceiptId),
                ["targetType"] = e.TargetType.ToString(),
                ["targetId"] = Id(e.TargetId),
                ["amount"] = Money(e.Amount),
            }));

        builder.Map<PaymentAllocationReleasedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.PaymentAllocationReleased,
            "PaymentAllocation",
            e.AllocationId,
            new Dictionary<string, string?>
            {
                ["receiptId"] = Id(e.ReceiptId),
                ["reversalId"] = Id(e.ReversalId),
                ["targetType"] = e.TargetType.ToString(),
                ["targetId"] = Id(e.TargetId),
                ["amount"] = Money(e.Amount),
                ["reason"] = e.Reason,
            }));
    }

    private static void ConfigureOfflineSubmissions(AuditActionMapBuilder builder)
    {
        builder.Map<OfflineSubmissionReceivedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.OfflineSubmissionReceived,
            "OfflineSubmission",
            e.SubmissionId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.InvoiceNumber,
                ["deviceId"] = e.DeviceId,
                ["clientSaleId"] = e.ClientSaleId,
                ["source"] = e.Source.ToString(),
                ["claimedSoldAt"] = e.ClaimedSoldAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            }));

        builder.Map<OfflineInvoicePostedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.OfflineInvoicePosted,
            "Sale",
            e.SaleId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.InvoiceNumber,
                ["deviceId"] = e.DeviceId,
                ["clientSaleId"] = e.ClientSaleId,
                ["total"] = Money(e.TotalAmount),
                ["taxTotal"] = Money(e.TotalTaxAmount),
                ["paidAmount"] = Money(e.PaidAmount),
                ["dueAmount"] = Money(e.DueAmount),
                ["paymentMethod"] = e.PaymentMethod.ToString(),
                ["lineCount"] = Int(e.LineCount),
                ["businessDate"] = Date(e.BusinessDate),
            }));
    }

    private static void ConfigureReconciliationCases(AuditActionMapBuilder builder)
    {
        builder.Map<ReconciliationIssueRaisedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.ReconciliationIssueRaised,
            "ReconciliationIssue",
            e.IssueId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.InvoiceNumber,
                ["deviceId"] = e.DeviceId,
                ["clientSaleId"] = e.ClientSaleId,
                ["saleId"] = OptionalId(e.SaleId),
                ["offlineSubmissionId"] = OptionalId(e.OfflineSubmissionId),
                ["issueType"] = e.IssueType.ToString(),
                ["issueCode"] = e.IssueCode,
            }));

        builder.Map<ReconciliationCaseEscalatedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.ReconciliationCaseEscalated,
            "ReconciliationIssue",
            e.IssueId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.InvoiceNumber,
                ["deviceId"] = e.DeviceId,
                ["clientSaleId"] = e.ClientSaleId,
                ["saleId"] = OptionalId(e.SaleId),
                ["issueType"] = e.IssueType.ToString(),
                ["issueCode"] = e.IssueCode,
            }));

        builder.Map<ReconciliationCaseResolvedDomainEvent>(e => Fact(
            e.ShopId,
            AuditActions.ReconciliationCaseResolved,
            "ReconciliationIssue",
            e.IssueId,
            new Dictionary<string, string?>
            {
                ["documentNumber"] = e.InvoiceNumber,
                ["deviceId"] = e.DeviceId,
                ["clientSaleId"] = e.ClientSaleId,
                ["saleId"] = OptionalId(e.SaleId),
                ["issueType"] = e.IssueType.ToString(),
                ["issueCode"] = e.IssueCode,
                ["resolution"] = e.Resolution.ToString(),
                ["reason"] = e.Reason,
                ["linkedOperationId"] = OptionalId(e.LinkedOperationId),
                ["stockTransactionId"] = OptionalId(e.ResolutionStockTransactionId),
            }));
    }

    private static AuditMappedEvent Fact(
        Guid shopId,
        string action,
        string entityType,
        Guid entityId,
        IReadOnlyDictionary<string, string?> summary) =>
        new(new StagedAuditEvent(
            shopId,
            action,
            AuditCategory.Fact,
            new AuditEntityRef(entityType, Id(entityId)),
            Summary: summary));

    private static string Id(Guid id) => id.ToString("D");

    private static string? OptionalId(Guid? id) => id?.ToString("D");

    private static string Money(decimal value) => AuditEventWriter.FormatDecimal(value);

    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
