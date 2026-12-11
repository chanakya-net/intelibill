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

    private static RefundWorkRecord CreateRefundWorkRecordForSave(RefundApprovalReceipt receipt) =>
        new RefundWorkRecord
        {

            ReservationId = receipt.ReservationId,
            DueAt = receipt.DecidedAt,
        };
}
