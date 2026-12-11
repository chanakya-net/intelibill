using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Licensing.Application.Payments;
using static Intelibill.Licensing.Integration.Tests.SimulatorPurchaseFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class FinanceAttentionTests
{
    /// <summary>
    /// Unmatched money clears only on a terminal P03 decision, an exact later fulfilment of that same source payment,
    /// or a confirmed P06 refund for that exact verified source. A distinct capture on the same fulfilled order, an
    /// unfulfilled verified payment, and an unverified refund referral stay visible under their original case IDs.
    /// </summary>
    [Fact]
    public async Task UnmatchedMoneyResolvesOnlyOnOriginalEvidence()
    {
        await AssertCorrectedDiscrepancyClearsAsync();

        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);

        // 1. Fulfilled payment plus a distinct second capture (DuplicateFunds) on the same order.
        var fulfilled = await AcceptedAsync(fixture, "Fulfilled Branch");
        var fulfilledAttempt = await StartPaymentAsync(fulfilled.Package, fulfilled.Quote);
        await CaptureAsync(fulfilled.Package.Payer.Client, fulfilled.Quote, fulfilledAttempt);
        AssertStatus(await VerifyAsync(fulfilled.Package.Payer.Client, fulfilled.Quote, fulfilledAttempt),
            "Verified", "Fulfilled", "Applying");
        var duplicateCase = await InsertDistinctCaptureCaseAsync(fixture, fulfilledAttempt, "DuplicateFunds");

        // 2. Unmatched overpayment case resolved by a terminal RecordNoAccessDecision.
        var decided = await AcceptedAsync(fixture, "Decided Branch");
        var decidedAttempt = await StartPaymentAsync(decided.Package, decided.Quote);
        var decidedCase = await InsertOverpaymentCaseAsync(fixture, decidedAttempt);

        // 3. Verified payment held by account restriction (RestorationPending): verified_payments exists, no fulfilment.
        var held = await AcceptedAsync(fixture, "Held Branch");
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            UPDATE public.entitlement_account_heads
            SET revision = revision + 1, released_revision = NULL, restriction = 'Security'
            WHERE account_id = '{held.Package.Account:D}';
            """);
        var heldAttempt = await StartPaymentAsync(held.Package, held.Quote);
        await CaptureAsync(held.Package.Payer.Client, held.Quote, heldAttempt);
        AssertStatus(await VerifyAsync(held.Package.Payer.Client, held.Quote, heldAttempt),
            "Verified", "NeedsReview", "NotApplicable");

        using var billing = await MoneyReportingTests.SeededBillingAsync(fixture);
        var heldCase = await SingleCaseIdAsync(billing, held.Package.Account);

        var initial = Items(await ReadAttentionAsync(billing, $"{Route}?kind=UnmatchedMoney"), "UnmatchedMoney");
        Assert.Equal(3, initial.Length);
        AssertUnmatchedRow(SingleItem(initial, duplicateCase), fulfilled.Package.Account, duplicateCase,
            "NeedsReview", "DuplicateFunds");
        AssertUnmatchedRow(SingleItem(initial, decidedCase), decided.Package.Account, decidedCase,
            "NeedsReview", "Overpayment");
        AssertUnmatchedRow(SingleItem(initial, heldCase), held.Package.Account, heldCase,
            "NeedsReview", "RestorationPending");

        // Terminal decision clears decidedCase; ReferForRefundReview keeps duplicateCase and heldCase visible.
        await DecideReviewAsync(billing, decided.Package.Account, decidedCase, "RecordNoAccessDecision");
        await DecideReviewAsync(billing, fulfilled.Package.Account, duplicateCase, "ReferForRefundReview");
        await DecideReviewAsync(billing, held.Package.Account, heldCase, "ReferForRefundReview");

        var referred = Items(await ReadAttentionAsync(billing, $"{Route}?kind=UnmatchedMoney"), "UnmatchedMoney");
        Assert.Equal(2, referred.Length);
        AssertUnmatchedRow(SingleItem(referred, duplicateCase), fulfilled.Package.Account, duplicateCase,
            "RefundReviewPending", "DuplicateFunds");
        AssertUnmatchedRow(SingleItem(referred, heldCase), held.Package.Account, heldCase,
            "RefundReviewPending", "RestorationPending");

        // Confirming a P06 refund on fulfilled's verified payment cannot clear the distinct duplicateCase capture.
        await ConfirmFullRefundAsync(fixture, billing, fulfilled.Package, fulfilled.Quote);
        var afterOtherRefund = Items(await ReadAttentionAsync(billing, $"{Route}?kind=UnmatchedMoney"), "UnmatchedMoney");
        Assert.Equal(2, afterOtherRefund.Length);
        AssertUnmatchedRow(SingleItem(afterOtherRefund, duplicateCase), fulfilled.Package.Account, duplicateCase,
            "RefundReviewPending", "DuplicateFunds");

        // Confirming a P06 refund on held's exact verified payment clears heldCase, leaving only duplicateCase.
        await ConfirmFullRefundAsync(fixture, billing, held.Package, held.Quote);
        var finalRows = Items(await ReadAttentionAsync(billing, $"{Route}?kind=UnmatchedMoney"), "UnmatchedMoney");
        var remaining = Assert.Single(finalRows);
        AssertUnmatchedRow(remaining, fulfilled.Package.Account, duplicateCase, "RefundReviewPending", "DuplicateFunds");
        Assert.Equal(3L, await fixture.CountAsync("unmatched_payments"));
        Assert.Equal(3L, await fixture.CountAsync("payment_review_decisions"));
    }

    /// <summary>
    /// Unknown dispatch (even before the first observation) and confirmed provider failure both surface under their
    /// original refund request ID. Requeue, lookup and repeated observations never falsely clear them; only a committed
    /// Confirmed provider outcome removes the resolved request while preserving history.
    /// </summary>
    [Fact]
    public async Task RefundFollowsOriginalProviderOutcome()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var (requestedPkg, requestedId, _, _) = await RefundApprovalTests.RequestedAsync(fixture, 3000);
        var (reservedPkg, reservedId, _, _) = await RefundApprovalTests.RequestedAsync(fixture, 3000);
        var (preObsPkg, preObsId, _, _) = await RefundApprovalTests.RequestedAsync(fixture, 3500);
        var (dispatchedPkg, dispatchedId, _, _) = await RefundApprovalTests.RequestedAsync(fixture, 4500);
        var (failedPkg, failedId, _, _) = await RefundApprovalTests.RequestedAsync(fixture, 4000);

        using var billing = await MoneyReportingTests.SeededBillingAsync(fixture);
        await ApproveRefundAsync(billing, reservedPkg.Account, reservedId, 3000);
        await ApproveRefundAsync(billing, preObsPkg.Account, preObsId, 3500);
        await ApproveRefundAsync(billing, dispatchedPkg.Account, dispatchedId, 4500);
        await ApproveRefundAsync(billing, failedPkg.Account, failedId, 4000);

        // Before any send, Requested and Reserved refunds stay out of RefundAttention.
        Assert.Empty(Items(await ReadAttentionAsync(billing, $"{Route}?kind=RefundAttention"), "RefundAttention"));

        // Durable send before first observation immediately marks preObsId as Unknown.
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            WITH target AS (
                SELECT reservation_id FROM public.refund_attempts WHERE refund_request_id = '{preObsId:D}'
            )
            INSERT INTO public.refund_sends (reservation_id, started_at)
            SELECT reservation_id, '{Instant.AddSeconds(10):O}'::timestamptz FROM target;
            UPDATE public.refund_work
            SET state = 'Unknown', reason = 'DispatchStarted', last_check = NULL, due_at = 'infinity'::timestamptz
            WHERE reservation_id = (
                SELECT reservation_id FROM public.refund_attempts WHERE refund_request_id = '{preObsId:D}'
            );
            """);

        var preObs = Items(await ReadAttentionAsync(billing, $"{Route}?kind=RefundAttention"), "RefundAttention");
        AssertRefundRow(Assert.Single(preObs), preObsPkg.Account, preObsId, "Unknown", "DispatchStarted");
        Assert.Equal(0L, await fixture.CountAsync("refund_observations",
            $"reservation_id = (SELECT reservation_id FROM public.refund_attempts WHERE refund_request_id = '{preObsId:D}')"));

        // Real simulator dispatch: Timeout keeps dispatchedId Unknown; Failed puts failedId in Failed.
        var dispatchedPath = RefundApprovalTests.RequestPath(dispatchedPkg.Account, dispatchedId);
        var failedPath = RefundApprovalTests.RequestPath(failedPkg.Account, failedId);
        using (var timeout = await ComplimentaryGrantFixture.PostAsync(billing, dispatchedPath + "/simulator", new { outcome = "Timeout" }))
        {
            Assert.Equal(HttpStatusCode.OK, timeout.StatusCode);
        }

        await VerifyRefundRoutingAsync(fixture, reservedId, dispatchedPkg, billing, dispatchedPath, failedPath);

        await RefundReconciliationTests.PumpRefundsAsync(fixture);
        await RefundReconciliationTests.PumpRefundsAsync(fixture);

        var unresolved = Items(await ReadAttentionAsync(billing, $"{Route}?kind=RefundAttention"), "RefundAttention");
        Assert.Equal(3, unresolved.Length);
        AssertRefundRow(SingleItem(unresolved, preObsId), preObsPkg.Account, preObsId, "Unknown", "DispatchStarted");
        AssertRefundRow(SingleItem(unresolved, dispatchedId), dispatchedPkg.Account, dispatchedId, "Unknown", null);
        AssertRefundRow(SingleItem(unresolved, failedId), failedPkg.Account, failedId, "Failed", "OriginalProviderRead");
        Assert.DoesNotContain(unresolved, row => row.GetProperty("itemId").GetGuid() == requestedId);
        Assert.DoesNotContain(unresolved, row => row.GetProperty("itemId").GetGuid() == reservedId);

        // Confirmed provider outcome removes dispatchedId after commit, preserves Failed and keeps all history rows.
        fixture.At(Instant.AddMinutes(3));
        using (var processed = await ComplimentaryGrantFixture.PostAsync(
            billing,
            dispatchedPath + "/simulator",
            new { outcome = "Processed" }))
        {
            Assert.Equal(HttpStatusCode.OK, processed.StatusCode);
        }

        await RefundReconciliationTests.PumpRefundsAsync(fixture);

        var afterConfirm = Items(await ReadAttentionAsync(billing, $"{Route}?kind=RefundAttention"), "RefundAttention");
        Assert.Equal(2, afterConfirm.Length);
        AssertRefundRow(SingleItem(afterConfirm, preObsId), preObsPkg.Account, preObsId, "Unknown", "DispatchStarted");
        AssertRefundRow(SingleItem(afterConfirm, failedId), failedPkg.Account, failedId, "Failed", "OriginalProviderRead");
        Assert.Equal(5L, await fixture.CountAsync("refund_requests"));
        Assert.Equal(4L, await fixture.CountAsync("refund_approvals"));
        Assert.Equal(1L, await fixture.CountAsync("refund_observations", "outcome = 'Confirmed'"));
        Assert.True(await fixture.CountAsync("refund_observations", "outcome = 'Failed'") >= 1);
    }

    private static async Task VerifyRefundRoutingAsync(
        SubscriptionRenewalFixture fixture,
        Guid reservedId,
        Package dispatchedPkg,
        SessionRefreshCookieBrowser billing,
        string dispatchedPath,
        string failedPath)
    {
        using (var fail = await ComplimentaryGrantFixture.PostAsync(billing, failedPath + "/simulator", new { outcome = "Failed" }))
        {
            Assert.Equal(HttpStatusCode.OK, fail.StatusCode);
        }

        // Hold reservedId back so pumping only processes dispatchedId and failedId.
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            UPDATE public.refund_work SET due_at = 'infinity'::timestamptz
            WHERE reservation_id = (
                SELECT reservation_id FROM public.refund_attempts WHERE refund_request_id = '{reservedId:D}'
            );
            """);
        await RefundReconciliationTests.PumpRefundsAsync(fixture);
        await RefundReconciliationTests.PumpRefundsAsync(fixture);

        // Repeated inconclusive observations (Mismatch), requeue and lookup cannot falsely clear Unknown or Failed.
        using (var mismatch = await ComplimentaryGrantFixture.PostAsync(
            billing,
            dispatchedPath + "/simulator",
            new { outcome = "Mismatch" }))
        {
            Assert.Equal(HttpStatusCode.OK, mismatch.StatusCode);
        }

        using (var wakeUnknown = await ComplimentaryGrantFixture.PostAsync(billing, dispatchedPath + "/reconcile", new { }))
        {
            Assert.Equal(HttpStatusCode.OK, wakeUnknown.StatusCode);
        }

        using (var wakeFailed = await ComplimentaryGrantFixture.PostAsync(billing, failedPath + "/reconcile", new { }))
        {
            Assert.Equal(HttpStatusCode.OK, wakeFailed.StatusCode);
        }

        using (var lookup = await billing.SendAsync(HttpMethod.Get,
                   $"/api/admin/accounts/{dispatchedPkg.Account:D}/refund-requests"))
        {
            Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
        }
    }

    private static async Task ApproveRefundAsync(SessionRefreshCookieBrowser billing, Guid accountId, Guid requestId, long amountPaise)
    {
        var preview = await RefundApprovalTests.PreviewAsync(billing, accountId, requestId, amountPaise, "Preserve", null);
        await RefundApprovalTests.ReadAsync(
            await RefundApprovalTests.ApproveAsync(billing, accountId, requestId,
                RefundApprovalTests.Command(preview, amountPaise, "Preserve", null)),
            HttpStatusCode.Created);
    }

    private static void AssertRefundRow(JsonElement row, Guid accountId, Guid requestId, string status, string? detail)
    {
        Assert.Equal(status, row.GetProperty("status").GetString());
        if (detail is not null)
        {
            Assert.Equal(detail, row.GetProperty("detail").GetString());
        }

        Assert.Equal(requestId, row.GetProperty("refundRequestId").GetGuid());
        AssertAction(row, "ReconcileRefund", accountId, refundRequestId: requestId);
    }

    /// <summary>A later exact read of the same captured payment fulfils the order and clears its discrepancy.</summary>
    private async Task AssertCorrectedDiscrepancyClearsAsync()
    {
        var probe = new SimulatorPurchaseTests.GatewayProbe();
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant, services: probe.Install);
        probe.Database = fixture.Hosts.LicensingOwner;
        var corrected = await AcceptedAsync(fixture, "Corrected Branch");
        probe.Account = corrected.Package.Account;
        var attempt = await StartPaymentAsync(corrected.Package, corrected.Quote);
        await CaptureAsync(corrected.Package.Payer.Client, corrected.Quote, attempt);
        probe.Tamper = payment => payment with { AmountPaise = payment.AmountPaise - 1 };
        AssertStatus(await VerifyAsync(corrected.Package.Payer.Client, corrected.Quote, attempt),
            "PendingVerification", "NotFulfilled", "NotApplicable");
        probe.Tamper = null;

        using var billing = await MoneyReportingTests.SeededBillingAsync(fixture);
        var caseId = await SingleCaseIdAsync(billing, corrected.Package.Account);
        var before = Items(await ReadAttentionAsync(billing, $"{Route}?kind=UnmatchedMoney"), "UnmatchedMoney");
        AssertUnmatchedRow(Assert.Single(before), corrected.Package.Account, caseId, "NeedsReview", "Underpayment");

        AssertStatus(await VerifyAsync(corrected.Package.Payer.Client, corrected.Quote, attempt),
            "Verified", "Fulfilled", "Applying");
        var after = Items(await ReadAttentionAsync(billing, $"{Route}?kind=UnmatchedMoney"), "UnmatchedMoney");
        Assert.Empty(after);
        Assert.Equal(1L, await fixture.CountAsync("unmatched_payments"));
    }

    private static async Task<Guid> InsertDistinctCaptureCaseAsync(
        SubscriptionRenewalFixture fixture,
        Guid attemptId,
        string classification)
    {
        var caseId = Guid.NewGuid();
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO public.unmatched_payments (
                case_id, account_id, order_id, attempt_id, classification, expected_amount_paise, expected_currency,
                observed_amount_paise, observed_currency, provider_id, receiving_account_id, environment,
                configuration_version, provider_order_reference, provider_payment_reference, observed_at, captured_at)
            SELECT
                '{caseId:D}', v.account_id, v.order_id, v.attempt_id, '{classification}', v.amount_paise,
                v.currency, v.amount_paise, v.currency, v.provider_id, v.provider_account_id, v.environment,
                v.configuration_version, 'dev_order_dup', 'dev_pay_distinct_second',
                '{Instant.AddSeconds(15):O}'::timestamptz, '{Instant.AddSeconds(14):O}'::timestamptz
            FROM public.verified_payments v
            WHERE v.attempt_id = '{attemptId:D}';
            """);
        return caseId;
    }

    private static async Task<Guid> InsertOverpaymentCaseAsync(
        SubscriptionRenewalFixture fixture,
        Guid attemptId,
        DateTimeOffset? observedAt = null)
    {
        var at = observedAt ?? Instant.AddSeconds(12);
        var captured = observedAt ?? Instant.AddSeconds(11);
        var caseId = Guid.NewGuid();
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO public.unmatched_payments (
                case_id, account_id, order_id, attempt_id, classification, expected_amount_paise, expected_currency,
                observed_amount_paise, observed_currency, provider_id, receiving_account_id, environment,
                configuration_version, provider_order_reference, provider_payment_reference, observed_at, captured_at)
            SELECT
                '{caseId:D}', a.account_id, a.order_id, a.attempt_id, 'Overpayment', a.amount_paise,
                a.currency, a.amount_paise + 500, a.currency, a.provider_id, a.provider_account_id, a.environment,
                a.configuration_version, s.provider_order_reference, 'dev_pay_overpayment',
                '{at:O}'::timestamptz, '{captured:O}'::timestamptz
            FROM public.payment_attempts a
            JOIN public.payment_attempt_sessions s USING (account_id, attempt_id)
            WHERE a.attempt_id = '{attemptId:D}';
            """);
        return caseId;
    }

    private static void AssertUnmatchedRow(JsonElement row, Guid accountId, Guid caseId, string status, string detail)
    {
        Assert.Equal(status, row.GetProperty("status").GetString());
        Assert.Equal(detail, row.GetProperty("detail").GetString());
        Assert.Equal(caseId, row.GetProperty("caseId").GetGuid());
        AssertAction(row, "ReviewUnmatchedMoney", accountId, caseId: caseId);
    }

    private static async Task<Guid> SingleCaseIdAsync(SessionRefreshCookieBrowser billing, Guid accountId)
    {
        using var response = await billing.SendAsync(HttpMethod.Get, $"/api/admin/accounts/{accountId:D}/payment-reviews");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cases = await response.Content.ReadFromJsonAsync<JsonElement>();
        return Assert.Single(cases.EnumerateArray()).GetProperty("caseId").GetGuid();
    }

    private static async Task DecideReviewAsync(SessionRefreshCookieBrowser billing, Guid accountId, Guid caseId, string action)
    {
        var path = $"/api/admin/accounts/{accountId:D}/payment-reviews/{caseId:D}/decisions";
        using var response = await ComplimentaryGrantFixture.PostAsync(
            billing,
            path,
            new ReviewPaymentCommand(Guid.NewGuid(), 0, action, "Finance review decision", "REF-FinanceAttention"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task ConfirmFullRefundAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser billing,
        Package package,
        Shared.Contracts.V1.CheckoutQuoteV1 quote)
    {
        var confirmation = (Guid)(await fixture.ScalarAsync(
            $"SELECT confirmation_id FROM public.payment_confirmations WHERE order_id = '{quote.OrderId:D}'"))!;
        var requestId = await RefundApprovalTests.RequestRefundAsync(
            package,
            quote.OrderId,
            confirmation,
            quote.AmountPaise);
        var preview = await RefundApprovalTests.PreviewAsync(billing, package.Account, requestId, quote.AmountPaise, "Preserve", null);
        await RefundApprovalTests.ReadAsync(
            await RefundApprovalTests.ApproveAsync(billing, package.Account, requestId,
                RefundApprovalTests.Command(preview, quote.AmountPaise, "Preserve", null)),
            HttpStatusCode.Created);
        var path = RefundApprovalTests.RequestPath(package.Account, requestId);
        using (var processed = await ComplimentaryGrantFixture.PostAsync(billing, path + "/simulator", new { outcome = "Processed" }))
        {
            Assert.Equal(HttpStatusCode.OK, processed.StatusCode);
        }

        await RefundReconciliationTests.PumpRefundsAsync(fixture);
        Assert.Equal(1L, await fixture.CountAsync("refund_work",
            $"state = 'Confirmed' AND reservation_id = (SELECT reservation_id FROM public.refund_attempts WHERE " +
            $"refund_request_id = '{requestId:D}')"));
    }
}
