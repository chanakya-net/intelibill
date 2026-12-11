using System.Globalization;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Live Billing-only query of current unresolved finance attention items in one repeatable-read transaction per page.
/// Re-checks live authority before and after reading so ended sessions or downgraded grants never leak finance rows.
/// </summary>
public sealed class ReadFinanceAttentionQueryHandler(
    ISubscriptionStatusStore store,
    IFinanceAttentionReader reader,
    InvoiceIssuanceTargets targets,
    ReportingCursors cursors,
    SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<FinanceAttentionV1>> Handle(ReadFinanceAttentionQuery query, CancellationToken ct)
    {
        var (caller, request) = query;
        return store.InReportingTransactionAsync(
            token => ReadLockedAsync(caller, request, token),
            ct);
    }

    private async Task<ErrorOr<FinanceAttentionV1>> ReadLockedAsync(
        AdminSessionCaller caller,
        FinanceAttentionRequest request,
        CancellationToken ct)
    {
        var grant = await ReportingReadScope.AuthorizeUntilAsync(store, clocks.Session, caller, ct);
        if (grant.IsError)
        {
            return grant.Errors;
        }

        if (!grant.Value.Partitions.Contains(ReportingPartitions.Finance))
        {
            return Errors.Reporting.FinanceDenied;
        }

        var validated = ValidateSelectionAndCursor(caller, request);
        if (validated.IsError)
        {
            return validated.Errors;
        }

        var (selection, cursor) = validated.Value;

        var targetPolicy = targets.Policy.Read();
        if (cursor is { } priorPolicy && !priorPolicy.MatchesPolicy(targetPolicy))
        {
            return Errors.Reporting.Restart;
        }

        var evaluatedAt = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
        var filter = new FinanceAttentionFilter(
            caller.AdminId,
            caller.SessionId,
            selection.Account,
            selection.Kind,
            evaluatedAt,
            targetPolicy);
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

        // A session that ended while the query waited never receives the finance rows it gathered.
        if (clocks.Session.GetUtcNow() >= grant.Value.Deadline)
        {
            return Errors.Admin.SessionEnded;
        }

        return Build(filter, selection.Limit, read.Value, rows.Value);
    }

    private ErrorOr<(FinanceAttentionSelection Selection, FinanceAttentionCursor? Cursor)> ValidateSelectionAndCursor(
        AdminSessionCaller caller,
        FinanceAttentionRequest request)
    {
        var selection = FinanceAttentionSelection.Parse(request);
        if (selection.IsError)
        {
            return selection.Errors;
        }

        var cursor = FinanceAttentionCursor.Decode(cursors.Protector, request.After, caller, selection.Value);
        if (cursor.IsError)
        {
            return cursor.Errors;
        }

        return (selection.Value, cursor.Value);
    }

    private FinanceAttentionV1 Build(
        FinanceAttentionFilter filter,
        int limit,
        FinanceAttentionSelectionRead read,
        IReadOnlyList<FinanceAttentionRow> rows)
    {
        var page = rows.Take(limit).ToArray();
        var next = rows.Count > page.Length
            ? new FinanceAttentionCursor(
                1,
                filter.Admin,
                filter.Session,
                filter.Account,
                filter.Kind,
                filter.Policy.Status,
                filter.Policy.TargetDuration,
                read.Fence,
                page[^1].SourceAt,
                page[^1].ItemKind,
                page[^1].ItemId).Encode(cursors.Protector)
            : null;
        return new(
            ReportingPartitions.SchemaVersion,
            filter.Account is null ? "Provider" : "Account",
            filter.Account,
            filter.Kind,
            filter.EvaluatedAt,
            filter.Policy.ToContract(),
            SummarizeCounts(read.Counts),
            [.. page.Select(ToItem)],
            next);
    }

    private static FinanceAttentionCountsV1 SummarizeCounts(IReadOnlyList<FinanceAttentionCountRow> counts)
    {
        var unknownCapture = CountOf(counts, FinanceAttentionKinds.UnknownCapture);
        var unmatchedMoney = CountOf(counts, FinanceAttentionKinds.UnmatchedMoney);
        var refundAttention = CountOf(counts, FinanceAttentionKinds.RefundAttention);
        var missingInvoice = CountOf(counts, FinanceAttentionKinds.MissingInvoice);
        return new(
            unknownCapture + unmatchedMoney + refundAttention + missingInvoice,
            unknownCapture,
            unmatchedMoney,
            refundAttention,
            missingInvoice);
    }

    private static int CountOf(IReadOnlyList<FinanceAttentionCountRow> counts, string kind) =>
        counts.Where(row => string.Equals(row.ItemKind, kind, StringComparison.Ordinal))
            .Sum(row => row.Count);

    private static FinanceAttentionItemV1 ToItem(FinanceAttentionRow row) =>
        new(
            row.ItemKind,
            row.ItemId,
            row.AccountId,
            row.OrderId,
            row.AttemptId,
            row.CaseId,
            row.RefundRequestId,
            row.SourceAt,
            row.DueAt,
            row.Status,
            row.Detail,
            row.AmountPaise.ToString("0", CultureInfo.InvariantCulture),
            row.Currency,
            ToAction(row));

    private static FinanceAttentionActionV1 ToAction(FinanceAttentionRow row) =>
        row.ItemKind switch
        {
            FinanceAttentionKinds.UnknownCapture => new(
                FinanceAttentionActionKinds.InspectPayment,
                row.AccountId,
                row.OrderId,
                null,
                null),
            FinanceAttentionKinds.UnmatchedMoney => new(
                FinanceAttentionActionKinds.ReviewUnmatchedMoney,
                row.AccountId,
                null,
                row.CaseId,
                null),
            FinanceAttentionKinds.RefundAttention => new(
                FinanceAttentionActionKinds.ReconcileRefund,
                row.AccountId,
                null,
                null,
                row.RefundRequestId),
            _ => new(
                FinanceAttentionActionKinds.UploadAccountingInvoice,
                row.AccountId,
                row.OrderId,
                null,
                null),
        };
}
