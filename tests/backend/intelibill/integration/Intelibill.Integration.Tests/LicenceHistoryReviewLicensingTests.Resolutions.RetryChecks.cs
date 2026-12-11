using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ErrorOr;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Licensing.Offline;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Intelibill.Integration.Tests;

public sealed partial class LicenceHistoryReviewLicensingTests
{
    private static async Task VerifyUnavailableKeyAsync(
        HttpClient owner1,
        Guid caseId,
        Guid capturedPermitId,
        Guid capturedGrantId)
    {
        var detailUnavailable = await GetCaseDetailAsync(owner1, caseId);
        Assert.Equal("LicenseHistoryReview", detailUnavailable.GetProperty("issueType").GetString());
        Assert.Equal(
            ["Escalate"],
            detailUnavailable.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()!).ToArray());
        var historyBefore = detailUnavailable.GetProperty("licenceHistory");
        Assert.Equal("VerificationKeyUnavailable", historyBefore.GetProperty("currentSubreason").GetString());
        Assert.Equal(capturedPermitId, historyBefore.GetProperty("retainedPermitId").GetGuid());
        Assert.Equal(capturedGrantId, historyBefore.GetProperty("retainedGrantId").GetGuid());
        Assert.False(historyBefore.GetProperty("retryEligible").GetBoolean());
    }

    private static async Task VerifyClosedPeriodRefusalAsync(HttpClient owner1, Guid caseId, uint readyVersion)
    {
        // 1. Close the original month (2027-01) between detail and resolve -> refusal, case stays open.
        using (var close = await owner1.PostAsJsonAsync(
            "/api/posting-periods/2027-01/close",
            new { operationKey = "close-jan", reason = "Month end" },
            Ct))
        {
            await ReadSuccessAsync(close);
        }

        using (var closedRetry = await owner1.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", new
        {
            operationId = "retry-while-closed",
            expectedVersion = readyVersion,
            action = "RetryHistoricalLease",
            reason = "Closed period check",
        }, Ct))
        {
            Assert.Equal(HttpStatusCode.Conflict, closedRetry.StatusCode);
            Assert.Contains("PostingPeriod.Closed", await closedRetry.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        // Explicitly reopen January as owner.
        using (var reopen = await owner1.PostAsJsonAsync(
            "/api/posting-periods/2027-01/reopen",
            new { operationKey = "reopen-jan", reason = "Late verified invoice" },
            Ct))
        {
            await ReadSuccessAsync(reopen);
        }
    }

    private static async Task VerifyStaleAndConcurrentRetriesAsync(
        HttpClient owner1,
        HttpClient owner2,
        Guid caseId,
        uint readyVersion)
    {
        // 3. Stale version refused with 409 CaseVersionConflict.
        using (var stale = await owner1.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", new
        {
            operationId = "retry-stale-ver",
            expectedVersion = readyVersion + 99,
            action = "RetryHistoricalLease",
            reason = "Stale version",
        }, Ct))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Contains("Reconciliation.CaseVersionConflict", await stale.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        // 4. Race two reviewers concurrently with distinct operation keys -> exactly one wins!
        var opA = "race-retry-a";
        var opB = "race-retry-b";
        var raceResponses = await RunBarrierRaceAsync(
            async () =>
            {
                using var r = await owner1.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", new
                {
                    operationId = opA,
                    expectedVersion = readyVersion,
                    action = "RetryHistoricalLease",
                    reason = "Verified original permit A",
                }, Ct);
                return (Op: opA, Reason: "Verified original permit A", r.StatusCode, Body: await r.Content.ReadAsStringAsync(Ct));
            },
            async () =>
            {
                using var r = await owner2.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", new
                {
                    operationId = opB,
                    expectedVersion = readyVersion,
                    action = "RetryHistoricalLease",
                    reason = "Verified original permit B",
                }, Ct);
                return (Op: opB, Reason: "Verified original permit B", r.StatusCode, Body: await r.Content.ReadAsStringAsync(Ct));
            });

        var winner = Assert.Single(raceResponses, x => x.StatusCode == HttpStatusCode.OK);
        var loser = Assert.Single(raceResponses, x => x.StatusCode != HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Conflict, loser.StatusCode);

        // 5. Replay winning operation key (same intent -> 200 OK; changed intent -> 409 Operation.PayloadMismatch).
        using (var replaySame = await owner1.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", new
        {
            operationId = winner.Op,
            expectedVersion = readyVersion,
            action = "RetryHistoricalLease",
            reason = winner.Reason,
        }, Ct))
        {
            var replayed = await ReadSuccessAsync(replaySame);
            Assert.Equal("Resolved", replayed.GetProperty("status").GetString());
        }
        using (var replayChanged = await owner1.PostAsJsonAsync($"/api/offline-reconciliation/{caseId:D}/resolve", new
        {
            operationId = winner.Op,
            expectedVersion = readyVersion,
            action = "RetryHistoricalLease",
            reason = "Changed intent on same key",
        }, Ct))
        {
            Assert.Equal(HttpStatusCode.Conflict, replayChanged.StatusCode);
            Assert.Contains("Operation.PayloadMismatch", await replayChanged.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }
    }

    private async Task VerifyRetryPersistenceAsync(
        Actor actor,
        JsonNode sale,
        Guid caseId,
        Guid capturedPermitId,
        Guid capturedGrantId,
        string expectedHash)
    {
        // 6. Verify single sale, single movement set, original issuer/date/number/hash/document and single closing event.
        await using (var db = Open(Migrator))
        {
            var posted = await db.Sales.SingleAsync(x => x.ShopId == actor.Shop, Ct);
            Assert.Equal(actor.User, posted.ActorUserId);
            Assert.Equal(sale["soldAt"]!.GetValue<DateTimeOffset>(), posted.SoldAt);
            Assert.Equal(new DateOnly(2027, 1, 31), posted.BusinessDate);
            Assert.Equal(sale["invoiceNumber"]!.GetValue<string>(), posted.InvoiceNumber);
            Assert.Equal(expectedHash, posted.RequestHash);
            Assert.NotNull(posted.InvoiceDocument);
            Assert.Equal(posted.InvoiceNumber, posted.InvoiceDocument!.Number);

            var facts = await ReadEconomicFactsAsync(actor.Shop);
            Assert.Equal(new ShopEconomicFacts(1, 1, 0, 0, 9m), facts);

            var closingEvents = await db.ReconciliationCaseEvents
                .Where(e => e.ShopId == actor.Shop && e.CaseId == caseId && e.ToStatus == ReconciliationCaseStatus.Resolved)
                .ToListAsync(Ct);
            var closingEvent = Assert.Single(closingEvents);
            _output.WriteLine(
                "LicenceHistoryReview retry demo: caseId={0} invoice={1} businessDate={2} soldAt={3:O} " +
                "permitId={4} grantId={5} saleId={6} closingEvent={7}->{8}",
                caseId, posted.InvoiceNumber, posted.BusinessDate, posted.SoldAt, capturedPermitId, capturedGrantId,
                posted.Id, closingEvent.Action, closingEvent.ToStatus);
        }
    }
}
