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

    private static CapacityReductionPreviewRecord CreateCapacityReductionPreviewRecordForSavePreview(
        CapacityReductionPreviewV1 p,
        Guid actor,
        Guid key,
        String requestHash,
        Guid replay) =>
        new CapacityReductionPreviewRecord
        {

            AccountId = p.AccountId,
            PreviewId = p.PreviewId,
            TermId = p.TermId,
            ActorId = actor,
            OperationKey = key,
            RequestHash = requestHash,
            ReplayId = replay,
            SourcePlanVersionId = p.SourcePlanVersionId,
            TargetPlanVersionId = p.TargetPlanVersionId,
            PriorCapacity = p.PriorCapacity,
            TargetCapacity = p.TargetCapacity,
            PriorMemberAllowance = p.PriorMemberAllowance,
            TargetMemberAllowance = p.TargetMemberAllowance,
            TargetMode = p.TargetMode,
            SourceShopCount = p.SourceShopCount,
            SourceShopHash = p.SourceShopHash,
            SourceHash = p.SourceHash,
            ObservationDigest = p.ObservationDigest,
            AmountPaise = p.AmountPaise,
            CurrentStartsAt = p.CurrentStartsAt,
            CurrentPaidThrough = p.CurrentPaidThrough,
            RenewalEndsAt = p.RenewalEndsAt,
            CreatedAt = p.CreatedAt,
            ExpiresAt = p.ExpiresAt,
            SnapshotHash = p.SnapshotHash,
            Snapshot = JsonSerializer.Serialize(p, Json),
        };
}
