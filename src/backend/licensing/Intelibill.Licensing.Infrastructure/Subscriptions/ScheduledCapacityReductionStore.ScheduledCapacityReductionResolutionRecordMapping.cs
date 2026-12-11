using Intelibill.Licensing.Application.Changes;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Subscriptions;

internal sealed partial class ScheduledCapacityReductionStore
{

    private static ScheduledCapacityReductionResolutionRecord CreateScheduledCapacityReductionResolutionRecordForResolveAndQueue(
        ScheduledCapacityReductionV1 s,
        (Guid Actor, Guid Key, String RequestHash, Guid Replay) operation,
        Int64 nextGen,
        String digest,
        DateTimeOffset now)
    {
        var (actor, key, requestHash, replay) = operation;
        return new ScheduledCapacityReductionResolutionRecord
        {

            AccountId = s.AccountId,
            ResolutionId = Guid.NewGuid(),
            ScheduleId = s.ScheduleId,
            ActorId = actor,
            OperationKey = key,
            RequestHash = requestHash,
            ReplayId = replay,
            Generation = nextGen,
            ObservationDigest = digest,
            RecordedAt = now,
        };
    }
}
