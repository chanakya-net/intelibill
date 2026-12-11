using System.Globalization;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Verified money for the whole provider or one account, in one repeatable-read transaction per page. The live
/// grant is re-read under the identity → session lock order and must include Finance; the first page freezes the
/// evaluation instant, and a later page restarts when any selected fact as of that instant changed.
/// </summary>
public sealed class ReadMoneyReportQueryHandler(ISubscriptionStatusStore store, IBillingMoneyReportReader reader,
    ReportingCursors cursors, SubscriptionStatusClocks clocks)
{
    private const string Receipt = "Receipt";
    private const string Refund = "Refund";
    private const string Order = "Order";
    private const string Confirmed = "Confirmed";
    private const string Open = "Open";

    public Task<ErrorOr<BillingMoneyReportV1>> Handle(ReadMoneyReportQuery query, CancellationToken ct)
    {
        var (caller, request) = query;
        return store.InReportingTransactionAsync<BillingMoneyReportV1>(async token =>
        {
            var grant = await ReportingReadScope.AuthorizeUntilAsync(store, clocks.Session, caller, token);
            if (grant.IsError)
            {
                return grant.Errors;
            }

            if (!grant.Value.Partitions.Contains(ReportingPartitions.Finance))
            {
                return Errors.Reporting.FinanceDenied;
            }

            var selection = MoneyReportSelection.Parse(request);
            if (selection.IsError)
            {
                return selection.Errors;
            }

            var cursor = BillingMoneyReportCursor.Decode(cursors.Protector, request.After, caller, selection.Value);
            if (cursor.IsError)
            {
                return cursor.Errors;
            }

            var s = selection.Value;
            var filter = new MoneyReportFilter(caller.AdminId, caller.SessionId, s.Account, s.Currency, s.From, s.To,
                cursor.Value?.Cutoff ?? SubscriptionStatusProjection.EvaluationInstant(clocks.Status));
            var read = await reader.ReadSelectionAsync(filter, token);
            if (read.IsError)
            {
                return read.Errors;
            }

            if (cursor.Value is { } prior && prior.Fence != read.Value.Fence)
            {
                return Errors.Reporting.Restart;
            }

            var rows = await reader.ReadPageAsync(filter, cursor.Value?.Last, s.Limit + 1, token);
            if (rows.IsError)
            {
                return rows.Errors;
            }
            // A session that ended while the read waited never receives the finance facts it gathered.
            if (clocks.Session.GetUtcNow() >= grant.Value.Deadline)
            {
                return Errors.Admin.SessionEnded;
            }

            return Build(filter, s.Limit, read.Value, rows.Value);
        }, ct);
    }

    private BillingMoneyReportV1 Build(MoneyReportFilter filter, int limit, MoneySelectionRead read,
        IReadOnlyList<MoneyFactRow> rows)
    {
        var page = rows.Take(limit).ToArray();
        var next = rows.Count > page.Length
            ? new BillingMoneyReportCursor(1, filter.Admin, filter.Session, filter.Account, filter.Currency, filter.From,
                filter.To, filter.Cutoff, read.Fence, page[^1].EventAt, page[^1].FactKind, page[^1].FactId).Encode(cursors.Protector)
            : null;
        return new(ReportingPartitions.SchemaVersion, filter.Account is null ? "Provider" : "Account", filter.Account,
            filter.Currency, filter.From, filter.To, filter.Cutoff, Summarize(read.Totals), [.. page.Select(Item)], next);
    }

    /// <summary>Exact totals of widened per-status sums; no section can overflow a 64-bit integer.</summary>
    public static MoneySummaryV1 Summarize(IReadOnlyList<MoneyTotalRow> totals)
    {
        var gross = Sum(totals, Receipt, null);
        var refunds = Sum(totals, Refund, Confirmed);
        var uncertain = totals.Where(row => row.FactKind == Refund && row.Status != Confirmed)
            .OrderBy(row => row.Status, StringComparer.Ordinal).Select(Status).ToArray();
        var unpaid = totals.Where(row => row.FactKind == Order).OrderBy(row => row.Status, StringComparer.Ordinal).ToArray();
        var open = Sum(totals, Order, Open);
        return new(Total(gross), Total(refunds), new(Paise(gross.Amount - refunds.Amount)), BankSettlementV1.Unavailable,
            uncertain, new(unpaid.Sum(row => row.Count), Paise(unpaid.Sum(row => row.AmountPaise)), [.. unpaid.Select(Status)]),
            new(ConditionalForecastV1.IfOpenOrdersPaidInFull, open.Count, Paise(open.Amount)));
    }

    private static (int Count, decimal Amount) Sum(IReadOnlyList<MoneyTotalRow> totals, string kind, string? status)
    {
        var rows = totals.Where(row => row.FactKind == kind && (status is null || row.Status == status)).ToArray();
        return (rows.Sum(row => row.Count), rows.Sum(row => row.AmountPaise));
    }

    private static MoneyTotalV1 Total((int Count, decimal Amount) total) => new(Paise(total.Amount), total.Count);

    private static MoneyStatusTotalV1 Status(MoneyTotalRow row) => new(row.Status, row.Count, Paise(row.AmountPaise));

    private static MoneyFactV1 Item(MoneyFactRow row) =>
        new(row.FactKind, row.FactId, row.AccountId, row.OrderId, row.EventAt, row.Status, Paise(row.AmountPaise),
            row.Currency, row.Source, row.ProvenanceAt, row.ProvenanceBasis, row.OrderKind, row.ExpiresAt, row.ShopCount,
            row.FactKind == Order && row.Status == Open);

    private static string Paise(decimal amount) => decimal.Truncate(amount).ToString("0", CultureInfo.InvariantCulture);
}
