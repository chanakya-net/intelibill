using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Intelibill.Licensing.Infrastructure.Notifications;

internal sealed class BillingEmailCaptureLinks(IOptions<BillingEmailOptions> options, IOptions<AdminMailOptions> smtp, IHostEnvironment env)
{
    internal string? For(Guid id, string state)
    {
        if (state is not ("SmtpAccepted" or "Uncertain") || !options.Value.CanCapture(smtp.Value, env)
            || BillingEmailOptions.LocalOrigin(options.Value.MailpitUiOrigin) is not { } origin)
        {
            return null;
        }

        return new Uri(origin, "/search?q=" + Uri.EscapeDataString($"message-id:{id:N}@notices.intelibill.invalid")).AbsoluteUri;
    }
}

internal sealed partial class NotificationJobReader
{
    private sealed record EmailDetail(Guid Id, Guid JobId, string State, int Attempts,
        DateTimeOffset? LastAttemptAt, DateTimeOffset? NextAttemptAt, DateTimeOffset? OutcomeAt, string? Reason);

    private async Task<NotificationReadPage> WithDeliveryAsync(Guid account, NotificationReadPage page, CancellationToken ct)
    {
        var ids = page.Rows
            .Select(row => row.Id).ToArray();
        var deliveries = await (
            from d in db.Set<Intelibill.Licensing.Domain.Entities.NotificationEmailDelivery>()
            .AsNoTracking()
            from e in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.NotificationEmailEventRecord>()
            .AsNoTracking()
            .Where(
                e => (((((d.State == "Suppressed")
                && (e.State == d.State))
                && (e.AccountId == d.AccountId))
                && (e.DeliveryId == d.Id))
                && (e.Attempt == d.Attempts))).DefaultIfEmpty()
            where ((d.AccountId == account)
                && (d.JobId != null
                && (ids).Contains((System.Guid)d.JobId!)))
            select new EmailDetail(
                d.Id,
                (Guid)d.JobId!,
                d.State,
                (int)d.Attempts,
                (DateTimeOffset?)d.LastAttemptAt,
                (DateTimeOffset?)((d.State == "RetryPending") ? d.NextAttemptAt : null),
                (DateTimeOffset?)d.OutcomeAt,
                e.Reason)).ToDictionaryAsync(row => row.JobId, ct);
        return page with
        {
            Rows = page.Rows
            .Select(
                job => deliveries.TryGetValue(job.Id, out var d) ? job with
                {
                    EmailDelivery = new ProviderEmailDeliveryV1(
                d.State,
                d.Attempts,
                d.LastAttemptAt,
                d.NextAttemptAt,
                d.OutcomeAt,
                links.For(d.Id, d.State),
                LicenseNoticesV1.SuppressionReasons.Contains(d.Reason) ? d.Reason : null)
                } : job).ToArray(),
        };
    }
}
