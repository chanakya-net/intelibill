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

    private static SubscriptionCoverageTermRecord CreateSubscriptionCoverageTermRecordForApplySuccessor(
        ReductionReservationV1 c,
        SourceRow row) =>
        new SubscriptionCoverageTermRecord
        {

            TermId = c.SuccessorTermId,
            AccountId = c.AccountId,
            Mode = row.TargetMode,
            Capacity = row.TargetCapacity,
            StartsAt = c.PriorPaidThrough,
            EndsAt = c.SuccessorEndsAt,
        };
}
