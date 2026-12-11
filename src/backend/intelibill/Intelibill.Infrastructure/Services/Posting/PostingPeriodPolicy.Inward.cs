using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Posting;
using Intelibill.Domain.Entities;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Infrastructure.Services.Posting;

internal sealed partial class PostingPeriodPolicy
{
    public async Task<GstReturnMonth> PreviewInwardMonthAsync(
        Guid shopId, DateOnly businessDate, string? recipientGstin, CancellationToken cancellationToken = default)
    {
        if (recipientGstin is null)
        {
            return GstReturnMonth.Of(businessDate);
        }

        var start = PostingPeriod.MonthOf(businessDate).Start;
        var filed = await gstResolver.ReadFiledGstr3bAsync(shopId, [recipientGstin], start, cancellationToken);
        return ResolveInwardMonth(start, recipientGstin, filed);
    }

    public async Task<ErrorOr<PostingPeriodLease>> AuthorizeForInwardWriteAsync(
        Guid shopId, InwardPostingRequest request, CancellationToken cancellationToken = default)
    {
        RequireTransactionIfNpgsql();
        var (start, end) = PostingPeriod.MonthOf(request.BusinessDate);
        var recipients = request.RecipientGstins;
        if (recipients is null)
        {
            recipients = await gstResolver.ReadShopGstinAsync(shopId, cancellationToken) is { } gstin ? [gstin] : [];
        }

        var allGstins = recipients.Append(request.Reversal?.RecipientGstin).OfType<string>().Distinct().ToArray();
        var priorMonth = request.Reversal?.ReturnMonth.FirstDay;
        var readFrom = priorMonth is { } prior && prior < start ? prior : start;

        // Read speculatively, then acquire the union of financial and reporting locks in one ascending pass.
        var filed = await gstResolver.ReadFiledGstr3bAsync(shopId, allGstins, readFrom, cancellationToken);
        var targets = ResolveInwardMonths(start, recipients, filed);
        var businessMonths = (request.AdditionalBusinessDates ?? [])
            .Select(date => PostingPeriod.MonthOf(date).Start)
            .Append(start);
        if (priorMonth is { } reversalMonth)
        {
            businessMonths = businessMonths.Append(reversalMonth);
        }

        var lockMonths = businessMonths.Concat(targets.Values.Select(month => month.FirstDay)).Distinct().Order();

        var postingPeriodId = Guid.Empty;
        foreach (var month in lockMonths)
        {
            var locked = await LockPostingMonthForShareAsync(shopId, month, cancellationToken);
            if (locked.IsError)
            {
                return locked.Errors;
            }

            if (month == start)
            {
                postingPeriodId = locked.Value;
            }
        }

        // Filing must lock every month it covers before it changes status. The second read is stable for our
        // targets now; if a filing won a race, retry rather than taking a newly discovered lock out of order.
        var verified = await gstResolver.ReadFiledGstr3bAsync(shopId, allGstins, readFrom, cancellationToken);
        if (request.Reversal is { RecipientGstin: { } reversalGstin } reversal
            && verified.Any(period => period.Gstin == reversalGstin
                && period.Start <= reversal.ReturnMonth.FirstDay && period.End >= reversal.ReturnMonth.FirstDay))
        {
            return Errors.GstReturn.DocumentInFiledReturn;
        }

        var verifiedTargets = ResolveInwardMonths(start, recipients, verified);
        if (verifiedTargets.Any(pair => targets[pair.Key] != pair.Value))
        {
            return Errors.GstReturn.Busy;
        }

        return new PostingPeriodLease(postingPeriodId, start, end)
        {
            Inward = new InwardGstReporting(GstReturnMonth.Of(start), verifiedTargets),
        };
    }

    private static Dictionary<string, GstReturnMonth> ResolveInwardMonths(
        DateOnly start, IReadOnlyCollection<string> recipients, IReadOnlyList<GstReportingResolver.FiledGstr3bPeriod> periods)
    {
        return recipients.Distinct().ToDictionary(gstin => gstin, gstin => ResolveInwardMonth(start, gstin, periods));
    }

    private static GstReturnMonth ResolveInwardMonth(
        DateOnly start, string gstin, IReadOnlyList<GstReportingResolver.FiledGstr3bPeriod> periods)
    {
        var candidate = start;
        foreach (var period in periods)
        {
            if (period.Gstin != gstin || period.End < candidate)
            {
                continue;
            }

            if (period.Start > candidate)
            {
                break;
            }

            candidate = period.End.AddDays(1);
        }

        return GstReturnMonth.Of(candidate);
    }
}
