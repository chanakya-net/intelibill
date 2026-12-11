using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Live role-filtered query of access and delivery attention items in one repeatable-read transaction per page.
/// Authorizes under the identity → session lock before parsing filters or cursors and re-checks the session deadline
/// before emitting any row.
/// </summary>
public sealed class ReadAccessAttentionQueryHandler(
    ISubscriptionStatusStore store,
    IAccessAttentionReader reader,
    ReportingCursors cursors,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<AccessAttentionV1>> Handle(ReadAccessAttentionQuery query, CancellationToken ct)
    {
        var (caller, request) = query;
        return store.InReportingTransactionAsync(
            token => ReadLockedAsync(caller, request, token),
            ct);
    }

    private async Task<ErrorOr<AccessAttentionV1>> ReadLockedAsync(
        AdminSessionCaller caller,
        AccessAttentionRequest request,
        CancellationToken ct)
    {
        var grant = await ReportingReadScope.AuthorizeAccessAttentionAsync(store, clocks.Session, caller, ct);
        if (grant.IsError)
        {
            return grant.Errors;
        }

        var validated = ValidateSelectionAndCursor(caller, request, grant.Value);
        if (validated.IsError)
        {
            return validated.Errors;
        }

        var (selection, cursor) = validated.Value;

        var evaluatedAt = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
        var filter = new AccessAttentionFilter(
            caller.AdminId,
            caller.SessionId,
            selection.Account,
            selection.Kind,
            selection.ItemId,
            evaluatedAt,
            selection.EndingWithinMinutes,
            selection.AckAgeMinutes);
        var read = await reader.ReadSelectionAsync(filter, ct);
        if (read.IsError)
        {
            return read.Errors;
        }

        if (cursor is { } prior && !string.Equals(prior.Fence, read.Value.Fence, StringComparison.Ordinal))
        {
            return Errors.Reporting.Restart;
        }

        var rows = await reader.ReadPageAsync(filter, cursor?.Last, selection.Limit + 1, ct);
        if (rows.IsError)
        {
            return rows.Errors;
        }

        if (clocks.Session.GetUtcNow() >= grant.Value.Deadline)
        {
            return Errors.Admin.SessionEnded;
        }

        return Build(grant.Value, filter, selection.Limit, read.Value, rows.Value);
    }

    private ErrorOr<(AccessAttentionSelection Selection, AccessAttentionCursor? Cursor)> ValidateSelectionAndCursor(
        AdminSessionCaller caller,
        AccessAttentionRequest request,
        AccessAttentionGrant grant)
    {
        var selection = AccessAttentionSelection.Parse(request);
        if (selection.IsError)
        {
            return selection.Errors;
        }

        if (selection.Value.Kind is { } requestedKind
            && !grant.AllowedKinds.Contains(requestedKind, StringComparer.Ordinal))
        {
            return Errors.Reporting.AccessDenied;
        }

        var cursor = AccessAttentionCursor.Decode(cursors.Protector, request.After, caller, selection.Value);
        if (cursor.IsError)
        {
            return cursor.Errors;
        }

        if (cursor.Value is { } priorGrant && priorGrant.Capabilities != (int)grant.Capabilities)
        {
            return Errors.Reporting.Restart;
        }

        return (selection.Value, cursor.Value);
    }

    private AccessAttentionV1 Build(
        AccessAttentionGrant grant,
        AccessAttentionFilter filter,
        int limit,
        AccessAttentionSelectionRead read,
        IReadOnlyList<AccessAttentionRow> rows)
    {
        var page = rows.Take(limit).ToArray();
        var next = rows.Count > page.Length
            ? new AccessAttentionCursor(
                1,
                filter.Admin,
                filter.Session,
                (int)grant.Capabilities,
                filter.Account,
                filter.Kind,
                filter.ItemId,
                filter.EndingWithinMinutes,
                filter.AckAgeMinutes,
                read.Fence,
                page[^1].SourceAt,
                page[^1].ItemKind,
                page[^1].SubKind,
                page[^1].ItemId,
                page[^1].ShopId ?? Guid.Empty,
                page[^1].AffiliationId ?? Guid.Empty).Encode(cursors.Protector)
            : null;
        return new(
            ReportingPartitions.SchemaVersion,
            filter.Account is null ? "Provider" : "Account",
            filter.EvaluatedAt,
            grant.AllowedKinds,
            new(
                filter.Account,
                filter.Kind,
                filter.ItemId,
                filter.EndingWithinMinutes,
                filter.AckAgeMinutes),
            SummarizeCounts(read.Counts),
            [.. page.Select(ToItem)],
            next);
    }

    private static AccessAttentionCountsV1 SummarizeCounts(IReadOnlyList<AccessAttentionCountRow> counts)
    {
        var ending = CountOf(counts, AccessAttentionKinds.EndingException);
        var capacity = CountOf(counts, AccessAttentionKinds.PendingCapacity);
        var stale = CountOf(counts, AccessAttentionKinds.StaleAcknowledgement);
        var deadLetter = CountOf(counts, AccessAttentionKinds.DeliveryDeadLetter);
        var recovery = CountOf(counts, AccessAttentionKinds.ReviewedRecovery);
        return new(
            ending + capacity + stale + deadLetter + recovery,
            ending,
            capacity,
            stale,
            deadLetter,
            recovery);
    }

    private static int CountOf(IReadOnlyList<AccessAttentionCountRow> counts, string kind) =>
        counts
            .Where(row => string.Equals(row.ItemKind, kind, StringComparison.Ordinal))
            .Sum(row => row.Count);

    private static AccessAttentionItemV1 ToItem(AccessAttentionRow row) =>
        new(
            row.ItemKind,
            row.SubKind,
            row.ItemId,
            row.AccountId,
            row.ShopId,
            row.AffiliationId,
            row.TermId,
            row.AffectedShopCount,
            row.SourceAt,
            row.ExpiresAt,
            row.Status,
            row.Detail,
            row.ActorGuidance,
            ToFreshness(row),
            ToDelivery(row),
            ToPermit(row),
            ToRecovery(row),
            new(
                row.ActionKind,
                row.AccountId,
                row.ActionShopId,
                row.TermId,
                row.ExceptionId,
                row.TransferId,
                row.CaseId,
                row.RecoveryId,
                row.ActionFocus));

    private static AccessAttentionFreshnessV1? ToFreshness(AccessAttentionRow row) =>
        row.SavedState is null
            ? null
            : new(
                row.SavedState,
                row.SavedAccountRevision,
                row.SavedShopRevision,
                row.SavedAt,
                row.AppliedAccountRevision,
                row.AppliedShopRevision,
                row.MerchantAppliedAt);

    private static AccessAttentionDeliveryV1? ToDelivery(AccessAttentionRow row) =>
        row.EventId is null || row.MessageKind is null || row.OutboxStatus is null
            ? null
            : new(
                row.EventId.Value,
                row.MessageKind,
                row.OutboxStatus,
                row.FailureCode,
                row.Attempts ?? 0,
                row.Generation);

    private static AccessAttentionPermitV1? ToPermit(AccessAttentionRow row) =>
        row.DeviceObservationState is null
            ? null
            : new(
                row.DeviceObservationState,
                row.ObservedDevices ?? 0,
                row.OutstandingPermits ?? 0,
                row.KnownPermitEnd,
                row.LastContactAt,
                row.LastSynchronizedAt,
                row.LastPermitIssuedAt,
                row.AuthorityVerifiedAt,
                row.PermitAccountRevision,
                row.PermitShopRevision,
                row.DisconnectedQueues ?? "Unavailable");

    private static AccessAttentionRecoveryV1? ToRecovery(AccessAttentionRow row) =>
        row.RecoveryReason is null || row.RecoveryVerification is null || row.ExpiresAt is null
            ? null
            : new(
                row.RecoveryReason,
                row.RecoveryVerification,
                row.SourceAt,
                row.ExpiresAt.Value);
}
