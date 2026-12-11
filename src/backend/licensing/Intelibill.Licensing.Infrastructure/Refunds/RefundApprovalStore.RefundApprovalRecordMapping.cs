using Intelibill.Licensing.Application.Refunds;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Status;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Refunds;

internal sealed partial class RefundApprovalStore
{

    private static RefundApprovalRecord CreateRefundApprovalRecordForSave(
        RefundApprovalReceipt receipt,
        RefundApprovalSource source,
        NewRefundApproval approval) =>
        new RefundApprovalRecord
        {

            AccountId = receipt.AccountId,
            ApprovalId = receipt.ApprovalId,
            ReservationId = receipt.ReservationId,
            RefundRequestId = receipt.RefundRequestId,
            OrderId = receipt.OrderId,
            ConfirmationId = receipt.ConfirmationId,
            AttemptId = source.AttemptId,
            ManualReceiptId = source.ManualReceiptId,
            OperationKey = receipt.OperationKey,
            PayloadHash = approval.PayloadHash,
            ImpactDigest = approval.ImpactDigest,
            AdminId = receipt.AdminId,
            SessionId = approval.SessionId,
            MfaVerifiedAt = receipt.MfaVerifiedAt,
            AuthorizedAt = approval.AuthorizedAt,
            DecidedAt = receipt.DecidedAt,
            ProviderId = source.ProviderId,
            ProviderAccountId = source.ProviderAccountId,
            Environment = source.Environment,
            ConfigurationVersion = source.ConfigurationVersion,
            RefundPolicyVersion = source.RefundPolicyVersion,
            PaymentAmountPaise = receipt.VerifiedAmountPaise,
            RequestedAmountPaise = receipt.RequestedAmountPaise,
            AmountPaise = receipt.ApprovedAmountPaise,
            RemainingBeforePaise = receipt.RemainingBeforePaise,
            RemainingAfterPaise = receipt.RemainingAfterPaise,
            ReceiptRevision = receipt.ReceiptVersion,
            Currency = receipt.Currency,
            Reason = receipt.Reason,
        };
}
