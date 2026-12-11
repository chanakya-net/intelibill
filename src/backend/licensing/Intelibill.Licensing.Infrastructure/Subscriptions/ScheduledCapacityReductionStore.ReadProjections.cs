using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Text.Json;
using Intelibill.Licensing.Application.Changes;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Subscriptions;

internal sealed partial class ScheduledCapacityReductionStore
{

    private IQueryable<ScheduleRow> Schedules(
        Guid account) =>
        db.Set<ScheduledCapacityReductionRecord>()
        .AsNoTracking()
        .Where(persistedRow => persistedRow.AccountId == account)
        .Select(
            persistedRow => new ScheduleRow
            {
                ScheduleId = persistedRow.ScheduleId,
                TermId = persistedRow.TermId,
                ActorId = persistedRow.ActorId,
                OperationKey = persistedRow.OperationKey,
                RequestHash = persistedRow.RequestHash,
                State = persistedRow.State,
                Reason = persistedRow.Reason,
                Conflicts = persistedRow.Conflicts,
                ExpectedSourceRevision = (long)persistedRow.ExpectedSourceRevision,
                ResolutionGeneration = (long)persistedRow.ResolutionGeneration,
                OrderId = (Guid?)persistedRow.OrderId,
                AttemptId = (Guid?)persistedRow.AttemptId,
                ReceiptId = (Guid?)persistedRow.ReceiptId,
                PaymentEffectiveAt = (DateTimeOffset?)persistedRow.PaymentEffectiveAt,
                GraceDaysIncluded = (int?)persistedRow.GraceDaysIncluded,
                FundedAt = (DateTimeOffset?)persistedRow.FundedAt,
                SuccessorTermId = (Guid?)persistedRow.SuccessorTermId,
                AppliedAt = (DateTimeOffset?)persistedRow.AppliedAt,
                CreatedAt = persistedRow.CreatedAt,
                Snapshot = persistedRow.Snapshot
            });

    private static StoredScheduledReduction? ToStored(ScheduleRow? row)
    {
        if (row is null)
        {
            return null;
        }

        var snap = JsonSerializer.Deserialize<ScheduledCapacityReductionV1>(row.Snapshot, Json)!;
        var conflicts = row.Conflicts is null ? null : JsonSerializer.Deserialize<ReductionConflictV1[]>(row.Conflicts, Json);
        var current = snap with
        {
            State = row.State,
            Reason = row.Reason,
            ResolutionGeneration = row.ResolutionGeneration,
            OrderId = row.OrderId,
            AppliedTermId = row.State == "Applied" ? row.SuccessorTermId : null,
            FundedAt = row.FundedAt?.ToUniversalTime(),
            AppliedAt = row.AppliedAt?.ToUniversalTime(),
            Conflicts = conflicts,
        };
        return new(
                current,
                row.ActorId,
                row.RequestHash,
                row.ExpectedSourceRevision,
                row.AttemptId,
                row.ReceiptId,
                row.PaymentEffectiveAt?.ToUniversalTime(),
                row.GraceDaysIncluded);
    }

    private sealed record PreviewRow(string Snapshot, Guid ActorId, string RequestHash);

    private sealed record ObservedShopRow(Guid ShopId, Guid AffiliationRequestId, int ActiveMembers, string SeatHash);

    private sealed record PreviewShopRow(
        Guid ShopId,
        string Name,
        Guid AffiliationRequestId,
        int ActiveMembers,
        bool ExceedsAllowance);

    private sealed record ScheduleShopRow(
        Guid ShopId,
        string Name,
        Guid AffiliationRequestId,
        bool Retained,
        int ActiveMembers);

    private sealed record ScheduleRow
    {
        public Guid ScheduleId { get; init; }
        public Guid TermId { get; init; }
        public Guid ActorId { get; init; }
        public Guid OperationKey { get; init; }
        public string RequestHash { get; init; } = null!;
        public string State { get; init; } = null!;
        public string? Reason { get; init; }
        public string? Conflicts { get; init; }
        public long ExpectedSourceRevision { get; init; }
        public long ResolutionGeneration { get; init; }
        public Guid? OrderId { get; init; }
        public Guid? AttemptId { get; init; }
        public Guid? ReceiptId { get; init; }
        public DateTimeOffset? PaymentEffectiveAt { get; init; }
        public int? GraceDaysIncluded { get; init; }
        public DateTimeOffset? FundedAt { get; init; }
        public Guid? SuccessorTermId { get; init; }
        public DateTimeOffset? AppliedAt { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public string Snapshot { get; init; } = null!;
    }

}
