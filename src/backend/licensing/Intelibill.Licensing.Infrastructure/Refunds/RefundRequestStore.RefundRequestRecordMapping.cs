using Intelibill.Licensing.Application.Refunds;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Refunds;

internal sealed partial class RefundRequestStore
{

    private static RefundRequestRecord CreateRefundRequestRecordForSave(
        RefundRequestV1 request,
        RefundablePayment payment,
        Guid actor,
        Guid operationKey,
        String requestHash,
        Guid replay) =>
        new RefundRequestRecord
        {

            AccountId = request.AccountId,
            RefundRequestId = request.RefundRequestId,
            OrderId = request.OrderId,
            ConfirmationId = request.ConfirmationId,
            AttemptId = payment.AttemptId,
            ManualReceiptId = payment.ManualReceiptId,
            ActorId = actor,
            OperationKey = operationKey,
            RequestHash = requestHash,
            ReplayId = replay,
            ProviderId = payment.ProviderId,
            ProviderAccountId = payment.ProviderAccountId,
            Environment = payment.Environment,
            ConfigurationVersion = payment.ConfigurationVersion,
            PaymentAmountPaise = request.PaymentAmountPaise,
            AmountPaise = request.AmountPaise,
            Currency = request.Currency,
            Reason = request.Reason,
            RequestedAt = request.RequestedAt,
        };
}
