using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// OperationsReconciliation: end-to-end acceptance across notifications, Mailpit, money reporting, finance attention and access overview.
/// Real PostgreSQL, real merchant/licensing APIs, local simulator and fixed clocks; no real provider or external mail.
/// </summary>
public sealed partial class OperationsReconciliationTests(LicensingPostgreSqlFixture database, MailpitFixture mailpit)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<MailpitFixture>
{
    private const string PaidMinus7Days = "PaidMinus7Days";
    private static readonly TimeSpan Microsecond = TimeSpan.FromTicks(10);

    private sealed record QueuedNotice(
        Guid TermId,
        string ScopeKind,
        Guid ScopeId,
        string Threshold,
        Guid JobId,
        Guid DeliveryId,
        DateTimeOffset DueAt);

    [Fact]
    public async Task RenewalReconcilesNoticeDeliveryAndCurrentAccess()
    {
        await using var paid = await SubscriptionRenewalFixture.StartAsync(
            database,
            ReminderSuppressionTests.Start,
            ReminderSuppressionTests.Settings(mailpit));
        var target = await paid.PackageAsync(1, ["Target Renewal Shop"]);
        var control = await paid.PackageAsync(1, ["Control Renewal Shop"]);
        var (_, oldTerm) = await PurchaseAsync(target, "Month");
        var (_, controlTerm) = await PurchaseAsync(control, "Month");
        await RefundRequestTests.DrainAsync(paid);
        await LicenceNoticePlanningTests.RunPlannerPassAsync(paid.Hosts.Licensing.Services);

        var targetNotice = await ReadQueuedNoticeAsync(paid, target, oldTerm);
        var controlNotice = await ReadQueuedNoticeAsync(paid, control, controlTerm);
        Assert.Equal("Pending", await DeliveryStateAsync(paid, targetNotice.DeliveryId));
        Assert.Equal("Pending", await DeliveryStateAsync(paid, controlNotice.DeliveryId));

        // Due minus one PostgreSQL microsecond claims nothing and sends no mail.
        paid.At(targetNotice.DueAt - Microsecond);
        Assert.False(await DeliverOnceAsync(paid));
        Assert.Empty(await mailpit.MessagesAsync(target.Payer.Email));
        Assert.Empty(await mailpit.MessagesAsync(control.Payer.Email));

        // At due, confirm renewal before dispatch, exercise two independent dispatcher scopes, then drain to idle.
        paid.At(targetNotice.DueAt);
        var (_, renewed) = await RenewAsync(target, oldTerm, "Month");
        SimulatorPurchaseFixture.AssertStatus(renewed, "Verified", "Fulfilled", "Applying");
        var successorTerm = renewed.GetProperty("termId").GetGuid();
        var successorStartsAt = renewed.GetProperty("termStartsAt").GetDateTimeOffset();
        var successorEndsAt = renewed.GetProperty("termEndsAt").GetDateTimeOffset();
        Assert.NotEqual(oldTerm, successorTerm);

        await Task.WhenAll(DeliverOnceAsync(paid), DeliverOnceAsync(paid));
        await ReminderSuppressionTests.DrainMailAsync(paid);
        await RefundRequestTests.DrainAsync(paid);

        using var billing = await MoneyReportingTests.SeededBillingAsync(paid);
        await AssertSuppressedDeliveryAsync(paid, billing, target, targetNotice);
        await AssertControlDeliveryAsync(paid, billing, control, controlNotice);
        await AssertCurrentAccessMatchesSuccessorAsync(billing, target, successorTerm, successorStartsAt, successorEndsAt);
    }

    private static async Task<QueuedNotice> ReadQueuedNoticeAsync(SubscriptionRenewalFixture paid, Package package, Guid termId)
    {
        await using var connection = new NpgsqlConnection(paid.Hosts.LicensingOwner.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT j.id, j.scope_kind, j.scope_id, j.threshold, j.due_at, d.id
            FROM public.notification_jobs j
            JOIN public.notification_email_deliveries d ON d.job_id = j.id
            WHERE j.account_id = $1
              AND j.scope_kind = 'Account'
              AND j.source_id = $2
              AND j.threshold = $3
              AND j.recipient_user_id = $4
            """, connection);
        command.Parameters.AddWithValue(package.Account);
        command.Parameters.AddWithValue(termId);
        command.Parameters.AddWithValue(PaidMinus7Days);
        command.Parameters.AddWithValue(package.Payer.UserId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        var notice = new QueuedNotice(
            termId,
            reader.GetString(1),
            reader.GetGuid(2),
            reader.GetString(3),
            reader.GetGuid(0),
            reader.GetGuid(5),
            reader.GetFieldValue<DateTimeOffset>(4));
        Assert.False(await reader.ReadAsync());
        return notice;
    }

    private static async Task<string?> DeliveryStateAsync(SubscriptionRenewalFixture paid, Guid deliveryId) =>
        (string?)await paid.ScalarAsync($"SELECT state FROM public.notification_email_deliveries WHERE id = '{deliveryId:D}'");

    private static async Task<bool> DeliverOnceAsync(SubscriptionRenewalFixture paid)
    {
        await using var scope = paid.Hosts.Licensing.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IBillingEmailDispatcher>().DeliverOneAsync(CancellationToken.None);
    }

    private async Task AssertSuppressedDeliveryAsync(
        SubscriptionRenewalFixture paid,
        SessionRefreshCookieBrowser billing,
        Package target,
        QueuedNotice notice)
    {
        Assert.Equal("Scheduled", await ReadJobStatusAsync(paid, target.Account, notice));
        Assert.Equal("Suppressed", await DeliveryStateAsync(paid, notice.DeliveryId));
        var events = await paid.ScalarAsync($"""
            SELECT string_agg(state || '/' || reason, ',' ORDER BY recorded_at, state)
            FROM public.notification_email_events
            WHERE delivery_id = '{notice.DeliveryId:D}'
            """);
        Assert.Equal("Leased/Leased,Suppressed/SourceNoLongerCurrent", events);
        Assert.Empty(await mailpit.MessagesAsync(target.Payer.Email));

        var preview = await FindPreviewItemAsync(billing, target.Account, notice.JobId);
        Assert.NotNull(preview.EmailDelivery);
        Assert.Equal("Suppressed", preview.EmailDelivery!.State);
        Assert.Equal("SourceNoLongerCurrent", preview.EmailDelivery.SuppressionReasonCode);
        Assert.Null(preview.EmailDelivery.CaptureUrl);
    }

    private async Task AssertControlDeliveryAsync(
        SubscriptionRenewalFixture paid,
        SessionRefreshCookieBrowser billing,
        Package control,
        QueuedNotice notice)
    {
        Assert.Equal("Scheduled", await ReadJobStatusAsync(paid, control.Account, notice));
        Assert.Equal("SmtpAccepted", await DeliveryStateAsync(paid, notice.DeliveryId));
        var events = (string?)await paid.ScalarAsync($"""
            SELECT string_agg(state, ',' ORDER BY recorded_at, state)
            FROM public.notification_email_events
            WHERE delivery_id = '{notice.DeliveryId:D}'
            """);
        Assert.Contains("SmtpAccepted", events ?? string.Empty, StringComparison.Ordinal);

        var captured = Assert.Single(await mailpit.MessagesAsync(control.Payer.Email));
        var expectedMessageId = $"{notice.DeliveryId:N}@notices.intelibill.invalid";
        var actualMessageId = captured.GetProperty("MessageID").GetString()?.Trim('<', '>');
        Assert.Equal(expectedMessageId, actualMessageId);

        var preview = await FindPreviewItemAsync(billing, control.Account, notice.JobId);
        Assert.NotNull(preview.EmailDelivery);
        Assert.Equal("SmtpAccepted", preview.EmailDelivery!.State);
        Assert.Null(preview.EmailDelivery.SuppressionReasonCode);
        Assert.False(string.IsNullOrWhiteSpace(preview.EmailDelivery.CaptureUrl));
        var captureQuery = QueryHelpers.ParseQuery(new Uri(preview.EmailDelivery.CaptureUrl!).Query);
        Assert.Equal($"message-id:{expectedMessageId}", captureQuery["q"].ToString());
    }

    private static async Task AssertCurrentAccessMatchesSuccessorAsync(
        SessionRefreshCookieBrowser billing,
        Package target,
        Guid successorTerm,
        DateTimeOffset successorStartsAt,
        DateTimeOffset successorEndsAt)
    {
        var shopTerm = await ShopTermAsync(target, target.Payer);
        Assert.Equal("Active", shopTerm.GetProperty("state").GetString());
        Assert.Equal(successorEndsAt, shopTerm.GetProperty("paidThrough").GetDateTimeOffset());
        Assert.Equal(successorEndsAt.AddDays(7), shopTerm.GetProperty("graceEndsAt").GetDateTimeOffset());

        var subscriptions = await ReadAsync(
            await target.Payer.Client.GetAsync($"/api/billing/accounts/{target.Account:D}/subscriptions"));
        var successorItem = Assert.Single(
            subscriptions.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("status").GetProperty("termId").GetGuid() == successorTerm);
        Assert.Equal("Scheduled", successorItem.GetProperty("status").GetProperty("state").GetString());
        Assert.Equal(successorStartsAt, successorItem.GetProperty("status").GetProperty("startsAt").GetDateTimeOffset());
        Assert.Equal(successorEndsAt, successorItem.GetProperty("status").GetProperty("paidThrough").GetDateTimeOffset());

        var overview = await AccessTimelineTests.ReadAsync(
            await billing.SendAsync(HttpMethod.Get, AccessTimelineTests.OverviewPath(target.Account, target.Payer.ShopId)));
        var shopOverview = Assert.Single(overview.GetProperty("items").EnumerateArray());
        Assert.Equal(target.Payer.ShopId, shopOverview.GetProperty("shopId").GetGuid());
        Assert.Equal("Allowed", shopOverview.GetProperty("trading").GetString());
        var access = shopOverview.GetProperty("access");
        Assert.Equal("Active", access.GetProperty("state").GetString());
        Assert.Equal("Paid", access.GetProperty("basis").GetString());
        Assert.Equal(successorEndsAt, access.GetProperty("nextChange").GetProperty("at").GetDateTimeOffset());
        Assert.Equal("Grace", access.GetProperty("nextChange").GetProperty("stateAfter").GetString());
    }

    private static Task<object?> ReadJobStatusAsync(SubscriptionRenewalFixture paid, Guid accountId, QueuedNotice notice) =>
        paid.ScalarAsync($"""
            SELECT status FROM public.notification_jobs
            WHERE id = '{notice.JobId:D}'
              AND account_id = '{accountId:D}'
              AND scope_kind = '{notice.ScopeKind}'
              AND scope_id = '{notice.ScopeId:D}'
              AND source_id = '{notice.TermId:D}'
              AND threshold = '{notice.Threshold}'
            """);

    private static async Task<ProviderNotificationItemV1> FindPreviewItemAsync(
        SessionRefreshCookieBrowser billing,
        Guid accountId,
        Guid jobId)
    {
        Guid? after = null;
        do
        {
            var path = $"/api/admin/accounts/{accountId:D}/notifications" + (after is null ? "" : $"?after={after:D}");
            using var response = await billing.SendAsync(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            var page = await response.Content.ReadFromJsonAsync<ProviderNotificationsPageV1>();
            var match = page!.Items.FirstOrDefault(item => item.JobId == jobId);
            if (match is not null)
            {
                return match;
            }

            after = page.NextCursor;
        } while (after.HasValue);

        throw new InvalidOperationException($"Job {jobId:D} not found in Billing preview for account {accountId:D}.");
    }
}
