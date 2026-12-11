using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Payments;
using Intelibill.Licensing.Infrastructure.Subscriptions;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

internal sealed partial class ReductionReservationAcknowledgements
{

    private static PaymentFulfilmentRecord CreatePaymentFulfilmentRecordForApplySuccessor(
        ReductionReservationV1 c,
        SourceRow row,
        DateTimeOffset now) =>
        new PaymentFulfilmentRecord
        {

            AccountId = c.AccountId,
            OrderId = c.OrderId,
            AttemptId = row.AttemptId,
            ManualReceiptId = row.ReceiptId,
            TermId = c.SuccessorTermId,
            PolicyVersion = PaymentFulfilmentPolicy.Version,
            FulfilledAt = now,
            PredecessorTermId = c.TermId,
            PaymentEffectiveAt = row.PaymentEffectiveAt,
            GraceDaysIncluded = row.GraceDaysIncluded,
            RenewalPolicyVersion = RenewalPolicy.Version,
        };
}
