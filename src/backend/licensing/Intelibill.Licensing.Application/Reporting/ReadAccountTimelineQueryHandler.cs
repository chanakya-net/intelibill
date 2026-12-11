using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Immutable commercial, restriction and closure decisions, newest first. The first page pins the greatest visible
/// key and the number of visible decisions at or below it; a later page restarts if either view changed.
/// Hidden families are excluded before ordering, counting and limiting.
/// </summary>
public sealed class ReadAccountTimelineQueryHandler(ISubscriptionStatusStore store, IAccessReportingReader reader,
    ReportingCursors cursors, SubscriptionStatusClocks clocks)
{
    public const string Kind = "timeline";
    private const string CommercialFamily = "Commercial";
    private const string RestrictionFamily = "Restriction";
    private const string ClosureFamily = "Closure";

    public Task<ErrorOr<AccountTimelineV1>> Handle(ReadAccountTimelineQuery query, CancellationToken ct)
    {
        var (caller, account, shop, limit, after) = query;
        return store.InReportingTransactionAsync<AccountTimelineV1>(async token =>
        {
            var partitions = await ReportingReadScope.AuthorizeAsync(store, clocks.Session, caller, token);
            if (partitions.IsError)
            {
                return partitions.Errors;
            }

            var cursor = ReportingCursor.Decode(cursors.Protector, after, Kind, account, shop);
            if (!ReportingReadScope.ValidPage(account, shop, limit) || cursor.IsError ||
                cursor.Value is { FenceAt: null } or { FenceKey: null } or { FenceCount: null } or { LastAt: null } or { LastKey: null })
            {
                return Errors.Reporting.InvalidPage;
            }

            if (cursor.Value is { } prior && !prior.SameView(partitions.Value))
            {
                return Errors.Reporting.Restart;
            }

            await store.UseAccountAsync(account, token);
            if (!await reader.AccountExistsAsync(account, token))
            {
                return Errors.Reporting.NotFound;
            }

            if (shop is { } named && await reader.ReadRosterAsync(account, named, null, 1, token) is null)
            {
                return Errors.Reporting.NotFound;
            }

            var read = await reader.ReadTimelineAsync(Query(account, shop, partitions.Value, cursor.Value, limit), token);
            if (cursor.Value is { } seen && seen.FenceCount != read.FenceCount)
            {
                return Errors.Reporting.Restart;
            }

            return Build(account, shop, partitions.Value, limit, cursor.Value, read);
        }, ct);
    }

    private static TimelineQuery Query(Guid account, Guid? shop, string[] partitions, ReportingCursor? cursor, int limit)
    {
        var families = new List<string>();
        if (partitions.Contains(ReportingPartitions.Access))
        {
            families.Add(CommercialFamily);
        }

        if (partitions.Contains(ReportingPartitions.Restrictions))
        {
            families.Add(RestrictionFamily);
        }

        if (partitions.Contains(ReportingPartitions.Closures))
        {
            families.Add(ClosureFamily);
        }

        return new(account, shop, [.. families], partitions, cursor is null ? null : (cursor.FenceAt!.Value, cursor.FenceKey!),
            cursor is null ? null : (cursor.LastAt!.Value, cursor.LastKey!), limit + 1);
    }

    private AccountTimelineV1 Build(Guid account, Guid? shop, string[] partitions, int limit, ReportingCursor? cursor,
        TimelineRead read)
    {
        var page = read.Rows.Take(limit).ToArray();
        string? next = null;
        if (read.Rows.Count > page.Length)
        {
            var fence = cursor is null ? (page[0].RecordedAt, page[0].SortKey) : (cursor.FenceAt!.Value, cursor.FenceKey!);
            next = new ReportingCursor(1, Kind, account, shop, partitions, FenceAt: fence.Item1, FenceKey: fence.Item2,
                FenceCount: read.FenceCount, LastAt: page[^1].RecordedAt, LastKey: page[^1].SortKey).Encode(cursors.Protector);
        }
        return new(ReportingPartitions.SchemaVersion, shop is null ? "Account" : "Shop", account, shop,
            SubscriptionStatusProjection.EvaluationInstant(clocks.Status), partitions,
            [.. page.Select(row => Item(row, read.Receipts))], next);
    }

    private static TimelineItemV1 Item(TimelineRow row, ILookup<Guid, DecisionReceiptV1> receipts) =>
        new(row.Family, row.Kind, row.SourceId, row.RecordedAt, row.EffectiveAt, row.EndsAt, row.PreviousEndsAt, row.Scope,
            row.ShopIds, row.RevisionSource, row.Revision, row.TermId, row.Mode,
            row.RelatedId, row.ExceptionId, row.Family is RestrictionFamily or ClosureFamily ? [.. receipts[row.SourceId]] : null,
            row.OrderId is not null || row.RefundRequestId is not null || row.PricePaise is not null
                ? new TimelineCommercialV1(row.OrderId, row.PricePaise, row.Currency, row.RefundRequestId) : null);
}
