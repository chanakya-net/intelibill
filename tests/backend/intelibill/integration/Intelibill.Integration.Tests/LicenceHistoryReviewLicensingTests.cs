using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
[Collection("Integration Tests")]
public sealed partial class LicenceHistoryReviewLicensingTests(PostgreSqlTestFixture fixture, ITestOutputHelper output)
#pragma warning restore CA1506
    : OfflinePermitHttpFixture(fixture, output)
{
    [Fact]
    public async Task Unsupported_history_retains_original_case_and_evidence()
    {
        var start = At("2027-01-20T12:00:00Z");
        var end = start.AddHours(1);
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var actor = await OpenHistoricalShopAsync(client, start, end);
        var before = await ReadEconomicFactsAsync(actor.Shop);
        var sale = await BuildIssuedInvoiceAsync(client, actor, start, end, "unsupported");

        var firstReceived = end.AddMinutes(5);
        _clock.Now = firstReceived;
        var first = await SyncInvoiceAsync(client, sale);
        Assert.Equal("NeedsReview", first.GetProperty("status").GetString());
        Assert.Equal("OfflineLicenceHistory.EvidenceUnsupported", first.GetProperty("errors")[0].GetProperty("code").GetString());
        var caseId = first.GetProperty("reviewCaseId").GetGuid();

        _clock.Now = end.AddMinutes(10);
        var second = await SyncInvoiceAsync(client, sale.DeepClone());
        Assert.Equal("NeedsReview", second.GetProperty("status").GetString());
        Assert.Equal("OfflineLicenceHistory.EvidenceUnsupported", second.GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.Equal(caseId, second.GetProperty("reviewCaseId").GetGuid());

        Assert.Equal(before, await ReadEconomicFactsAsync(actor.Shop));
        await using (var db = Open(Migrator))
        {
            var envelope = await db.OfflineSubmissions.SingleAsync(x => x.ShopId == actor.Shop, Ct);
            Assert.Equal(firstReceived, envelope.ReceivedAt);
            Assert.Null(envelope.SaleId);
            var expected = sale.Deserialize<OfflineSaleSyncCommand>(JsonSerializerOptions.Web);
            Assert.True(JsonNode.DeepEquals(
                JsonSerializer.SerializeToNode(expected, JsonSerializerOptions.Web),
                JsonNode.Parse(envelope.PayloadJson)), "Persisted invoice changed.");
            Assert.Equal(1, await db.ReconciliationIssues.CountAsync(x => x.ShopId == actor.Shop, Ct));
        }

        var detail = await GetCaseDetailAsync(client, caseId);
        _output.WriteLine(
            $"LicenceHistoryReview detail: issueType={detail.GetProperty("issueType").GetString()} " +
            $"codes={detail.GetProperty("reasonCodes")} actions={detail.GetProperty("availableActions")}");

        Assert.Equal("LicenseHistoryReview", detail.GetProperty("issueType").GetString());
        Assert.Equal(["OfflineLicenceHistory.EvidenceUnsupported"],
            detail.GetProperty("reasonCodes").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.Equal(["Escalate"],
            detail.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.True(detail.TryGetProperty("licenceHistory", out var history) && history.ValueKind == JsonValueKind.Object,
            "Detail response missing licenceHistory evidence.");
        Assert.Equal("OfflineLicenceHistory.EvidenceUnsupported", history.GetProperty("currentReasonCode").GetString());
        Assert.False(history.GetProperty("retryEligible").GetBoolean());
        Assert.False(history.GetProperty("linkEligible").GetBoolean());
        Assert.True(history.GetProperty("hasStoredObservations").GetBoolean());
        Assert.Equal(firstReceived, history.GetProperty("firstReceivedAt").GetDateTimeOffset());
        var observations = history.GetProperty("observations").EnumerateArray().ToArray();
        var observation = Assert.Single(observations);
        Assert.Equal("OfflineLicenceHistory.EvidenceUnsupported", observation.GetProperty("reasonCode").GetString());
        Assert.Equal("version", observation.GetProperty("comparedField").GetString());
        Assert.DoesNotContain("signedPermit", detail.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Sync_and_bundle_races_keep_one_case_per_held_envelope()
    {
        var start = At("2027-01-20T12:00:00Z");
        var end = start.AddHours(1);
        using var host = CreateHost();
        await host.InitializeAsync();
        using var owner1 = CreateClient(host);
        var actor = await OpenHistoricalShopAsync(owner1, start, end);
        using var owner2 = await CreateSecondSessionClientAsync(host, actor, start.AddDays(400));
        using var staff = await CreateStaffClientAsync(host, actor.Shop, start.AddDays(400));

        // Issue all four offline invoices while the shop is operating within its valid permit window.
        var saleA = await BuildIssuedInvoiceAsync(owner1, actor, start, end, "unsupported");
        var saleB = await BuildIssuedInvoiceAsync(owner1, actor, start, end, "unsupported", device: "licence-history-review-dev-b");
        var saleC = await BuildIssuedInvoiceAsync(owner1, actor, start, end, "unsupported", device: "licence-history-review-dev-c");
        var saleD = await BuildIssuedInvoiceAsync(owner1, actor, start, end, "unsupported", device: "licence-history-review-dev-d");

        // 1. Concurrent sync/sync race on the same held invoice.
        _clock.Now = end.AddMinutes(5);
        var syncRace = await RunBarrierRaceAsync(
            () => SyncInvoiceAsync(owner1, saleA.DeepClone()),
            () => SyncInvoiceAsync(owner2, saleA.DeepClone()));
        Assert.All(syncRace, r => Assert.Equal("NeedsReview", r.GetProperty("status").GetString()));
        var caseA = syncRace[0].GetProperty("reviewCaseId").GetGuid();
        Assert.Equal(caseA, syncRace[1].GetProperty("reviewCaseId").GetGuid());

        await VerifyConcurrentBundleReplayAsync(owner1, actor, owner2, saleB);

        // 3. Concurrent sync/bundle race + escalate + advance across lease expiry + actor change.
        var firstReceivedC = end.AddMinutes(6);
        _clock.Now = firstReceivedC;
        var mixedRace = await RunBarrierRaceAsync(
            async () => (await SyncInvoiceAsync(
                owner1,
                saleC.DeepClone(),
                device: "licence-history-review-dev-c")).GetProperty("reviewCaseId").GetGuid(),
            async () => (await SubmitRecoveryBundleAsync(
                owner2,
                actor.Shop,
                _clock.Now,
                "mixed-op-1",
                [saleC],
                device: "licence-history-review-dev-c"))
                .GetProperty("results")[0].GetProperty("caseId").GetGuid());
        var caseC = mixedRace[0];
        Assert.Equal(caseC, mixedRace[1]);

        var detailCBefore = await GetCaseDetailAsync(owner1, caseC);
        var origSourceC = detailCBefore.GetProperty("submission").GetProperty("source").GetString();
        using var escalateResp = await owner1.PostAsJsonAsync($"/api/offline-reconciliation/{caseC:D}/resolve", new
        {
            operationId = "esc-c",
            expectedVersion = detailCBefore.GetProperty("version").GetUInt32(),
            action = "Escalate",
            reason = "Escalating held case during race verification",
        }, Ct);
        await ReadSuccessAsync(escalateResp);

        await VerifyExpiredLeaseRecoveryAsync(end, owner1, actor, staff, saleC, caseC);

        await VerifyBundleBeforeSyncAsync(end, owner1, actor, saleA, saleD, caseA);

        await using var db = Open(Migrator);
        Assert.Equal(origSourceC, (await GetCaseDetailAsync(owner1, caseC)).GetProperty("submission").GetProperty("source").GetString());
        Assert.Equal(5, await db.OfflineSubmissions.CountAsync(x => x.ShopId == actor.Shop, Ct));
        Assert.Equal(5, await db.ReconciliationIssues.CountAsync(x => x.ShopId == actor.Shop, Ct));
        Assert.False(await db.Sales.AnyAsync(x => x.ShopId == actor.Shop, Ct));
    }

    private async Task VerifyConcurrentBundleReplayAsync(
        HttpClient owner1,
        Actor actor,
        HttpClient owner2,
        JsonNode saleB)
    {
        // 2. Concurrent bundle/bundle race with different operation keys on a second held invoice.
        var bundleRace = await RunBarrierRaceAsync(
            () => SubmitRecoveryBundleAsync(owner1, actor.Shop, _clock.Now, "bundle-op-1", [saleB], device: "licence-history-review-dev-b"),
            () => SubmitRecoveryBundleAsync(
                owner2,
                actor.Shop,
                _clock.Now,
                "bundle-op-2",
                [saleB],
                device: "licence-history-review-dev-b"));
        var caseB1 = bundleRace[0].GetProperty("results")[0].GetProperty("caseId").GetGuid();
        var caseB2 = bundleRace[1].GetProperty("results")[0].GetProperty("caseId").GetGuid();
        Assert.Equal(caseB1, caseB2);
    }

    private async Task VerifyExpiredLeaseRecoveryAsync(
        DateTimeOffset end,
        HttpClient owner1,
        Actor actor,
        HttpClient staff,
        JsonNode saleC,
        Guid caseC)
    {
        // Advance past 7-day lease expiry and repeat via bundle & staff sync.
        _clock.Now = end.AddDays(9);
        var repeatBundle = await SubmitRecoveryBundleAsync(
            owner1,
            actor.Shop,
            _clock.Now,
            "mixed-op-2",
            [saleC],
            device: "licence-history-review-dev-c");
        Assert.Equal(caseC, repeatBundle.GetProperty("results")[0].GetProperty("caseId").GetGuid());
        Assert.Equal("Escalated", repeatBundle.GetProperty("results")[0].GetProperty("status").GetString());

        // Staff (different actor, not the case creator) resending the same invoice must not receive owner's caseId or open a second case.
        var staffResend = await SyncInvoiceAsync(staff, saleC.DeepClone(), device: "licence-history-review-dev-c");
        Assert.Equal("NeedsReview", staffResend.GetProperty("status").GetString());
        Assert.True(
            !staffResend.TryGetProperty("reviewCaseId", out var hiddenId) || hiddenId.ValueKind == JsonValueKind.Null,
            "Staff caller must not learn another user's case ID.");
    }

    private async Task VerifyBundleBeforeSyncAsync(
        DateTimeOffset end,
        HttpClient owner1,
        Actor actor,
        JsonNode saleA,
        JsonNode saleD,
        Guid caseA)
    {
        // 4. Reverse order: bundle first (owner), then sync (owner) across lease expiry keeps first Recovery receipt.
        _clock.Now = end.AddMinutes(7);
        var bundleFirst = await SubmitRecoveryBundleAsync(
            owner1,
            actor.Shop,
            _clock.Now,
            "bundle-first-d",
            [saleD],
            device: "licence-history-review-dev-d");
        var caseD = bundleFirst.GetProperty("results")[0].GetProperty("caseId").GetGuid();
        _clock.Now = end.AddDays(10);
        var syncSecond = await SyncInvoiceAsync(owner1, saleD.DeepClone(), device: "licence-history-review-dev-d");
        Assert.Equal(caseD, syncSecond.GetProperty("reviewCaseId").GetGuid());
        var detailD = await GetCaseDetailAsync(owner1, caseD);
        Assert.Equal("Recovery", detailD.GetProperty("submission").GetProperty("source").GetString());
        Assert.Equal(end.AddMinutes(7), detailD.GetProperty("submission").GetProperty("receivedAt").GetDateTimeOffset());

        // 5. Changed hash for saleA gets its own receipt and ConflictingReceipt case referencing saleA's original receipt,
        //    and resending saleA appends a distinct observation and advances caseA's version.
        var versionABefore = (await GetCaseDetailAsync(owner1, caseA)).GetProperty("version").GetUInt32();
        var changedA = saleA.DeepClone();
        changedA["customerName"] = "Tampered payload";
        var conflictResult = await SyncInvoiceAsync(owner1, changedA);
        Assert.Equal("NeedsReview", conflictResult.GetProperty("status").GetString());
        Assert.Equal("OfflineLicenceHistory.ConflictingReceipt", conflictResult.GetProperty("errors")[0].GetProperty("code").GetString());
        var conflictCaseId = conflictResult.GetProperty("reviewCaseId").GetGuid();
        Assert.NotEqual(caseA, conflictCaseId);

        var resendA = await SyncInvoiceAsync(owner1, saleA.DeepClone());
        Assert.Equal(caseA, resendA.GetProperty("reviewCaseId").GetGuid());
        var detailAAfter = await GetCaseDetailAsync(owner1, caseA);
        Assert.True(detailAAfter.GetProperty("version").GetUInt32() != versionABefore,
            "Distinct ConflictingReceipt observation must advance case version.");
        var obsCodesA = detailAAfter.GetProperty("licenceHistory").GetProperty("observations")
            .EnumerateArray().Select(o => o.GetProperty("reasonCode").GetString()).ToArray();
        Assert.Contains("OfflineLicenceHistory.EvidenceUnsupported", obsCodesA);
        Assert.Contains("OfflineLicenceHistory.ConflictingReceipt", obsCodesA);
    }

    private static async Task<T[]> RunBarrierRaceAsync<T>(Func<Task<T>> first, Func<Task<T>> second)
    {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var ready = new CountdownEvent(2);
#pragma warning restore CA2000
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<T> RunAsync(Func<Task<T>> op)
        {
            ready.Signal();
            await go.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return await op();
        }

        var t1 = Task.Run(() => RunAsync(first));
        var t2 = Task.Run(() => RunAsync(second));
        Assert.True(ready.Wait(TimeSpan.FromSeconds(10)), "Race participants failed to reach barrier.");
        go.SetResult();
        return await Task.WhenAll(t1, t2);
    }
}
