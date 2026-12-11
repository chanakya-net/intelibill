using System.Net;
using System.Net.Http.Json;
using Intelibill.Domain.Enums;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Shared.Contracts.V1;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class LicenceNoticePlanningTests
{
    internal static async Task ExtendTrialAsync(
        SessionRefreshCookieBrowser catalogueManager,
        Guid accountId,
        Guid shopId,
        DateTimeOffset extendedEnd)
    {
        var extPath = $"/api/admin/accounts/{accountId:D}/shops/{shopId:D}/trial-extensions";
        using var previewResp = await ComplimentaryGrantFixture.PostAsync(
            catalogueManager,
            extPath + "/preview",
            new { endsAt = extendedEnd.ToString("O"), reason = "Extended pilot", reviewReference = "PILOT-924" });
        Assert.Equal(HttpStatusCode.OK, previewResp.StatusCode);
        var extPreview = await CatalogueAdminFixture.BodyAsync(previewResp);
        using var extSaved = await ComplimentaryGrantFixture.PostAsync(
            catalogueManager,
            extPath,
            new
            {
                operationKey = Guid.NewGuid(),
                endsAt = extPreview.GetProperty("endsAt").GetString(),
                reason = "Extended pilot",
                reviewReference = "PILOT-924",
                currentVersion = extPreview.GetProperty("currentVersion").GetInt64(),
                sourceHash = extPreview.GetProperty("sourceHash").GetString(),
                confirmed = true,
            });
        Assert.Equal(HttpStatusCode.Created, extSaved.StatusCode);
    }

    internal static async Task ReleaseRestrictionAsync(
        SessionRefreshCookieBrowser secAdmin,
        Guid accountId,
        Guid restrictionId)
    {
        var path = $"/api/admin/accounts/{accountId:D}/restrictions/{restrictionId:D}/release";
        var command = await RestrictionReleaseTests.PreviewReleaseAsync(secAdmin, path);
        using var released = await ComplimentaryGrantFixture.PostAsync(secAdmin, path, command);
        Assert.Equal(HttpStatusCode.Created, released.StatusCode);
    }

    internal static async Task ApproveShortenedRefundAsync(
        SubscriptionRenewalFixture paid,
        SubscriptionRenewalFixture.Package package,
        Guid orderId,
        DateTimeOffset shortenedEnd)
    {
        var confirmation = await RefundRequestTests.ConfirmationIdAsync(package.Payer.Client, package.Account, orderId);
        var refundRequest = await RefundApprovalTests.RequestRefundAsync(package, orderId, confirmation, 6000L);
        using var billingAdmin = await ManualPaymentTests.SignInBillingAsync(paid.Checkout);
        var preview = await RefundApprovalTests.PreviewAsync(billingAdmin, package.Account, refundRequest, 4500L, "EndAt", shortenedEnd);
        using var approved = await RefundApprovalTests.ApproveAsync(
            billingAdmin, package.Account, refundRequest, RefundApprovalTests.Command(preview, 4500L, "EndAt", shortenedEnd));
        Assert.Equal(HttpStatusCode.Created, approved.StatusCode);
        await RefundReconciliationTests.PumpRefundsAsync(paid);
        await RefundRequestTests.DrainAsync(paid);
    }

    internal static async Task GrantComplimentaryAsync(
        SessionRefreshCookieBrowser compManager,
        Guid accountId,
        Guid shopId,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt)
    {
        var compBase = ComplimentaryGrantFixture.Base(accountId);
        using var prevResp = await ComplimentaryGrantFixture.PostAsync(
            compManager,
            compBase + "/preview",
            new
            {
                shopIds = new[] { shopId },
                startsAt = startsAt.ToString(
                "O"),
                endsAt = endsAt.ToString("O"),
                memberAllowance = 3,
                reason = "Pilot courtesy"
            });
        Assert.Equal(HttpStatusCode.OK, prevResp.StatusCode);
        var prev = await CatalogueAdminFixture.BodyAsync(prevResp);
        using var saved = await ComplimentaryGrantFixture.PostAsync(
            compManager,
            compBase,
            new
            {
                operationKey = Guid.NewGuid(),
                shopIds = new[] { shopId },
                startsAt = startsAt.ToString("O"),
                endsAt = endsAt.ToString("O"),
                memberAllowance = 3,
                reason = "Pilot courtesy",
                expectedVersion = prev.GetProperty("expectedVersion").GetInt64(),
                sourceHash = prev.GetProperty("sourceHash").GetString(),
                confirmed = true,
            });
        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);
    }
}
