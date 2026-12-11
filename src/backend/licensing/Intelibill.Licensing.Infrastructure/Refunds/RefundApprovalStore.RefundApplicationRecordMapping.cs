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

    private static RefundApplicationRecord CreateRefundApplicationRecordForSave(
        RefundApprovalReceipt receipt) =>
        new RefundApplicationRecord
        {

            AccountId = receipt.AccountId,
            DecisionId = receipt.AccessDecisionId,
            Disposition = "Applied",
            ObservedAt = receipt.DecidedAt,
        };
}
