using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Restrictions;
using Intelibill.Licensing.Infrastructure.Status;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Subscriptions;

internal sealed partial class CapacityChangeQuoteStore
{

    private static CapacityChangeQuoteRecord CreateCapacityChangeQuoteRecordForSave(
        CapacityChangeQuoteV1 q,
        (Guid Actor, Guid Key, String RequestHash, Guid Replay) operation,
        PaymentProviderPin? pin,
        Int64? routingRevision)
    {
        var (actor, key, requestHash, replay) = operation;
        return new CapacityChangeQuoteRecord
        {

            AccountId = q.AccountId,
            QuoteId = q.QuoteId,
            TermId = q.TermId,
            ActorId = actor,
            OperationKey = key,
            RequestHash = requestHash,
            ReplayId = replay,
            Outcome = q.Outcome,
            Reason = q.Reason,
            SourcePlanVersionId = q.SourcePlanVersionId,
            TargetPlanVersionId = q.TargetPlanVersionId,
            PriorCapacity = q.PriorCapacity,
            TargetCapacity = q.TargetCapacity,
            PriorMemberAllowance = q.PriorMemberAllowance,
            TargetMemberAllowance = q.TargetMemberAllowance,
            ShopCount = q.ShopCount,
            ShopHash = q.ShopHash,
            SourceHash = q.SourceHash,
            PurchasedGrossPaise = q.PurchasedGrossPaise,
            TargetGrossPaise = q.TargetGrossPaise,
            DifferencePaise = q.DifferencePaise,
            AmountPaise = q.AmountPaise,
            IntervalStartsAt = q.IntervalStartsAt,
            PaidThrough = q.PaidThrough,
            TotalSeconds = q.TotalSeconds,
            RemainingSeconds = q.RemainingSeconds,
            ProrationVersion = q.ProrationVersion,
            ProviderId = pin?.ProviderId,
            ProviderAccountId = pin?.ProviderAccountId,
            ProviderEnvironment = pin?.Environment,
            ProviderConfigurationVersion = pin?.ConfigurationVersion,
            RoutingRevision = routingRevision,
            CreatedAt = q.CreatedAt,
            ExpiresAt = q.ExpiresAt,
            SnapshotHash = q.SnapshotHash,
            Snapshot = JsonSerializer.Serialize(q, Json),
        };
    }
}
