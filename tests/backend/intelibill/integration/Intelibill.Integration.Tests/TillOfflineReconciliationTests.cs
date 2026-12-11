using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static Intelibill.Integration.Tests.TillTestContext;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class TillOfflineReconciliationTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private const string Device = "device-1";
    private const string Route = "/api/offline-reconciliation";
    private readonly ApiWebApplicationFactory _factory = new(fixture);
    public ValueTask InitializeAsync() => _factory.InitializeAsync();
    public ValueTask DisposeAsync() => _factory.DisposeAsync();
    public void Dispose() { _factory.Dispose(); GC.SuppressFinalize(this); }

    [Fact]
    public async Task OfflineAfterClose_CreatesVisibleReconciliation()
    {
        using var client = CreateClient();
        var (owner, payload, session) = await ArrangeAsync(client);
        await CloseAsync(owner, session);
        var result = await SyncAsync(client, owner.Token, payload);
        Assert.Equal("NeedsReview", result.GetProperty("status").GetString());
        var detail = await GetCaseAsync(client, owner.Token, result.GetProperty("reviewCaseId").GetGuid());
        Assert.Equal("TillReview", detail.GetProperty("issueType").GetString());
        Assert.Contains("ReconcileTillSale", Strings(detail.GetProperty("availableActions")));
        Assert.Contains("RetryHistoricalLease", Strings(detail.GetProperty("availableActions")));
        using var refused = await ResolveAsync(
            client,
            owner.Token,
            detail.GetProperty("caseId").GetGuid(),
            detail.GetProperty("version").GetUInt32(),
            "RetryHistoricalLease",
            "Closed drawers cannot accept ordinary replay");
        Assert.False(refused.IsSuccessStatusCode);
        Assert.Contains("Till.SessionClosed", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var resend = await SyncAsync(client, owner.Token, payload);
        Assert.Equal(result.GetProperty("reviewCaseId").GetGuid(), resend.GetProperty("reviewCaseId").GetGuid());
    }

    [Fact]
    public async Task OfflineBeforeClose_IncludedOnce()
    {
        using var client = CreateClient();
        var (owner, payload, session) = await ArrangeAsync(client);
        var first = await SyncAsync(client, owner.Token, payload);
        Assert.True(first.GetProperty("status").GetString() is "created" or "SyncedWithWarnings");
        Assert.Equal("duplicate", (await SyncAsync(client, owner.Token, payload)).GetProperty("status").GetString());
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var movement = Assert.Single(await db.TillMovements.Where(x => x.SessionId == session.Id).ToArrayAsync());
        Assert.Equal(118m, movement.SignedAmount);
        Assert.Equal(TillMovementSource.OfflineSale, movement.SourceType);
        Assert.Equal(first.GetProperty("saleId").GetGuid(), movement.SourceId);
        Assert.Equal(1, await db.TillSourceRecords.CountAsync(x => x.SessionId == session.Id));
        Assert.False(await db.TillLatePostings.AnyAsync(x => x.ShopId == owner.ShopId));
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task ReconcileTillSale_PreservesInvoiceDateAndCloseBytes_AndNoCurrentDrawerCash()
#pragma warning restore CA1506
    {
        using var client = CreateClient();
        var (owner, payload, session) = await ArrangeAsync(client);
        await CloseAsync(owner, session);
        var held = await SyncAsync(client, owner.Token, payload);
        var caseId = held.GetProperty("reviewCaseId").GetGuid();
        var detail = await GetCaseAsync(client, owner.Token, caseId);
        await using var app = new TillTestContext(_factory.MigratorConnectionString, owner.ShopId, new() { Now = DateTimeOffset.UtcNow });
        var original = await app.Db.TillCloses.AsNoTracking().SingleAsync(x => x.SessionId == session.Id);
        var closeBytes = JsonSerializer.Serialize(original);
        var envelope = await app.Db.OfflineSubmissions.AsNoTracking().SingleAsync(x => x.ShopId == owner.ShopId);
        var current = await app.OpenAsync(owner.ShopId, owner.UserId, session.TillId);
        using var resolved = await ResolveTillAsync(client, owner, caseId, detail.GetProperty("version").GetUInt32(), payload);
        Assert.True(resolved.IsSuccessStatusCode, await resolved.Content.ReadAsStringAsync());
        var body = await resolved.Content.ReadFromJsonAsync<JsonElement>();
        var sale = await app.Db.Sales.AsNoTracking().SingleAsync(x => x.ShopId == owner.ShopId);
        Assert.Equal(payload["invoiceNumber"]!.GetValue<string>(), sale.InvoiceNumber);
        AssertSameInstant(payload["soldAt"]!.GetValue<DateTimeOffset>(), sale.SoldAt);
        Assert.Equal(session.BusinessDate, sale.BusinessDate);
        Assert.Equal(envelope.PayloadHash, sale.RequestHash);
        Assert.Equal(
            envelope.PayloadJson,
            (await app.Db.OfflineSubmissions.AsNoTracking().SingleAsync(x => x.Id == envelope.Id)).PayloadJson);
        Assert.Equal(closeBytes, JsonSerializer.Serialize(await app.Db.TillCloses.AsNoTracking().SingleAsync(x => x.Id == original.Id)));
        var late = await app.Db.TillLatePostings.AsNoTracking().SingleAsync(x => x.ShopId == owner.ShopId);
        Assert.Equal(session.Id, late.SessionId);
        Assert.Equal(original.Id, late.CloseId);
        Assert.False(late.IncludedInCount);
        Assert.Equal(118m, Assert.Single(late.TenderLines).AppliedAmount);
        Assert.False(await app.Db.TillMovements.AnyAsync(x => x.ShopId == owner.ShopId));
        Assert.Equal(
            1000m,
            Success(await app.Reads.SessionAsync(owner.ShopId, owner.UserId, current.Id, 1, 20, default)).Session.ExpectedCash);
        Assert.Equal("Recorded", body.GetProperty("tillLatePosting").GetProperty("evidenceStatus").GetString());
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("Recorded")]
    public async Task LegacyMissingEvidence_RemainsExplicit(string status)
    {
        using var client = CreateClient();
        var (owner, payload, _) = await ArrangeAsync(client);
        var managerEvidence = payload.DeepClone().AsObject();
        foreach (var name in new[] { "till", "tenderLines", "tillBusinessDate", "tillCashierId" })
        {
            payload.Remove(name);
        }

        var held = await SyncAsync(client, owner.Token, payload);
        var caseId = held.GetProperty("reviewCaseId").GetGuid();
        var detail = await GetCaseAsync(client, owner.Token, caseId);
        using var resolved = await ResolveTillAsync(
            client,
            owner,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            managerEvidence,
            status);
        Assert.True(resolved.IsSuccessStatusCode, await resolved.Content.ReadAsStringAsync());
        var late = (await resolved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("tillLatePosting");
        Assert.Equal(status, late.GetProperty("evidenceStatus").GetString());
        if (status == "Unknown")
        {
            Assert.Equal(JsonValueKind.Null, late.GetProperty("supplementalAmount").ValueKind);
        }
        else
        {
            Assert.Equal(118m, late.GetProperty("supplementalAmount").GetDecimal());
        }

        Assert.Equal(JsonValueKind.Null, late.GetProperty("sessionId").ValueKind);
        Assert.Equal(status == "Unknown" ? 0 : 1, late.GetProperty("tenderLines").GetArrayLength());
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Null((await db.Sales.SingleAsync(x => x.ShopId == owner.ShopId)).TenderLines);
        Assert.False(await db.TillMovements.AnyAsync(x => x.ShopId == owner.ShopId));
        Assert.Contains(
            "Verified payment evidence",
            (await db.TillLatePostings.SingleAsync(x => x.ShopId == owner.ShopId)).EvidenceReason,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("cashier")]
    [InlineData("time")]
    [InlineData("missing")]
    public async Task WrongCashierOrIssueTime_NotAssigned(string mismatch)
    {
        using var client = CreateClient();
        var (owner, payload, session) = await ArrangeAsync(client);
        if (mismatch == "cashier")
        {
            payload["tillCashierId"] = Guid.NewGuid();
        }

        if (mismatch == "time")
        {
            payload["soldAt"] = session.OpenedAt.AddSeconds(-1);
        }

        if (mismatch == "missing")
        {
            payload["till"]!["sessionId"] = Guid.NewGuid();
        }

        var held = await SyncAsync(client, owner.Token, payload);
        var caseId = held.GetProperty("reviewCaseId").GetGuid();
        var detail = await GetCaseAsync(client, owner.Token, caseId);
        using var resolved = await ResolveTillAsync(client, owner, caseId, detail.GetProperty("version").GetUInt32(), payload);
        Assert.True(resolved.IsSuccessStatusCode, await resolved.Content.ReadAsStringAsync());
        var late = (await resolved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("tillLatePosting");
        Assert.Equal(JsonValueKind.Null, late.GetProperty("sessionId").ValueKind);
        Assert.Equal(JsonValueKind.Null, late.GetProperty("closeId").ValueKind);
        Assert.False(late.GetProperty("includedInCount").GetBoolean());
    }

    [Fact]
    public async Task RetryHistoricalLease_CannotBypassTillReview_AfterOriginalPeriodReopens()
    {
        using var client = CreateClient();
        var (owner, payload, session) = await ArrangeAsync(client);
        await CloseAsync(owner, session);
        await using var app = new TillTestContext(_factory.MigratorConnectionString, owner.ShopId);
        var period = await app.Db.PostingPeriods.SingleAsync(x => x.ShopId == owner.ShopId);
        var closed = period.Close(owner.UserId, DateTimeOffset.UtcNow, period.EndDate.AddDays(1), "Test month closure");
        Assert.False(closed.IsError);
        app.Db.PostingPeriodEvents.Add(closed.Value);
        await app.Db.SaveChangesAsync();
        var held = await SyncAsync(client, owner.Token, payload);
        var caseId = held.GetProperty("reviewCaseId").GetGuid();
        var detail = await GetCaseAsync(client, owner.Token, caseId);
        Assert.Equal("ClosedPeriodReview", detail.GetProperty("issueType").GetString());
        Assert.Contains("ReconcileTillSale", Strings(detail.GetProperty("availableActions")));
        using var refusedWhileClosed = await ResolveTillAsync(client, owner, caseId, detail.GetProperty("version").GetUInt32(), payload);
        Assert.False(refusedWhileClosed.IsSuccessStatusCode);
        Assert.Contains("PostingPeriod.Closed", await refusedWhileClosed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var reopened = period.Reopen(owner.UserId, DateTimeOffset.UtcNow, "Owner reopened original month");
        app.Db.PostingPeriodEvents.Add(Success(reopened));
        await app.Db.SaveChangesAsync();
        var resent = await SyncAsync(client, owner.Token, payload);
        Assert.Equal(caseId, resent.GetProperty("reviewCaseId").GetGuid());
        using var refused = await ResolveAsync(
            client,
            owner.Token,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            "RetryHistoricalLease",
            "Historical review alone");
        Assert.False(refused.IsSuccessStatusCode);
        Assert.Contains("Till.SessionClosed", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False(await app.Db.Sales.AnyAsync(x => x.ShopId == owner.ShopId));
        using var explicitReview = await ResolveTillAsync(client, owner, caseId, detail.GetProperty("version").GetUInt32(), payload);
        Assert.True(explicitReview.IsSuccessStatusCode, await explicitReview.Content.ReadAsStringAsync());
        Assert.Single(
            await app.Db.ReconciliationIssues.Where(x => x.OfflineSubmissionId != null && x.ShopId == owner.ShopId).ToArrayAsync());
    }

    [Fact]
    public async Task HeldEnvelope_DisableCannotTurnIntoLegacyPosting_AndResolvedReplaySurvivesDisable()
    {
        using var client = CreateClient();
        var (owner, payload, session) = await ArrangeAsync(client);
        await CloseAsync(owner, session);
        var held = await SyncAsync(client, owner.Token, payload);
        var caseId = held.GetProperty("reviewCaseId").GetGuid();
        var detail = await GetCaseAsync(client, owner.Token, caseId);
        var options = _factory.Services.GetRequiredService<IOptions<TillSessionOptions>>().Value;
        options.Enabled = false;
        Assert.Equal(caseId, (await SyncAsync(client, owner.Token, payload)).GetProperty("reviewCaseId").GetGuid());
        var operation = Guid.NewGuid().ToString();
        using var refused = await ResolveTillAsync(
            client,
            owner,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            payload,
            operation: operation);
        Assert.False(refused.IsSuccessStatusCode);
        Assert.Contains("Till.Disabled", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        options.Enabled = true;
        using var resolved = await ResolveTillAsync(
            client,
            owner,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            payload,
            operation: operation);
        Assert.True(resolved.IsSuccessStatusCode, await resolved.Content.ReadAsStringAsync());
        var saved = await resolved.Content.ReadAsStringAsync();
        options.Enabled = false;
        using var replay = await ResolveTillAsync(
            client,
            owner,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            payload,
            operation: operation);
        Assert.Equal(saved, await replay.Content.ReadAsStringAsync());
        Assert.Equal("duplicate", (await SyncAsync(client, owner.Token, payload)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task TwoManagers_DuplicateResolutionRace_PostsOneSupplementOnly()
    {
        using var client = CreateClient();
        var (owner, payload, session) = await ArrangeAsync(client);
        await CloseAsync(owner, session);
        var held = await SyncAsync(client, owner.Token, payload);
        var caseId = held.GetProperty("reviewCaseId").GetGuid();
        var detail = await GetCaseAsync(client, owner.Token, caseId);
        using var secondClient = CreateClient();
        var manager = await AddManagerAsync(secondClient, owner);
        var tasks = await Task.WhenAll(
            ResolveTillAsync(client, owner, caseId, detail.GetProperty("version").GetUInt32(), payload),
            ResolveTillAsync(secondClient, manager, caseId, detail.GetProperty("version").GetUInt32(), payload));
        try
        {
            Assert.Single(tasks, x => x.IsSuccessStatusCode);
            Assert.Equal(HttpStatusCode.Conflict, Assert.Single(tasks, x => !x.IsSuccessStatusCode).StatusCode);
        }
        finally
        {
            foreach (var response in tasks)
            {
                response.Dispose();
            }
        }
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.TillLatePostings.CountAsync(x => x.ShopId == owner.ShopId));
        Assert.Equal(1, await db.Sales.CountAsync(x => x.ShopId == owner.ShopId));
        Assert.False(await db.TillMovements.AnyAsync(x => x.ShopId == owner.ShopId));
    }

    [Fact]
    public async Task TwoManagers_CrossCaseRace_DoesNotDuplicateSaleOrSupplement()
    {
        using var client = CreateClient();
        var (owner, payload, session) = await ArrangeAsync(client);
        await CloseAsync(owner, session);
        var held = await SyncAsync(client, owner.Token, payload);
        var caseId = held.GetProperty("reviewCaseId").GetGuid();
        var detail = await GetCaseAsync(client, owner.Token, caseId);
        await using var app = new TillTestContext(_factory.MigratorConnectionString, owner.ShopId);
        var submission = await app.Db.OfflineSubmissions.SingleAsync(x => x.ShopId == owner.ShopId);
        var second = ReconciliationIssue.Create(owner.ShopId, null, submission.ClientSaleId, Device,
            ReconciliationIssueType.TillReview, "Till.ReviewRequired", "Earlier independent hold", owner.UserId);
        second.AttachEvidence(submission.InvoiceNumber, submission.Id);
        app.Db.ReconciliationIssues.Add(second);
        await app.Db.SaveChangesAsync();
        using var otherClient = CreateClient();
        var manager = await AddManagerAsync(otherClient, owner);
        var responses = await Task.WhenAll(
            ResolveTillAsync(client, owner, caseId, detail.GetProperty("version").GetUInt32(), payload),
            ResolveTillAsync(otherClient, manager, second.Id, second.Version, payload));
        try
        {
            Assert.Contains(responses, x => x.IsSuccessStatusCode);
            Assert.All(responses, x => Assert.True(x.IsSuccessStatusCode || x.StatusCode == HttpStatusCode.Conflict));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
        Assert.Equal(1, await app.Db.Sales.CountAsync(x => x.ShopId == owner.ShopId));
        Assert.Equal(1, await app.Db.TillLatePostings.CountAsync(x => x.ShopId == owner.ShopId));
        Assert.False(await app.Db.TillMovements.AnyAsync(x => x.ShopId == owner.ShopId));
        Assert.Equal(9m, (await app.Db.InventoryBatches.SingleAsync(x => x.ShopId == owner.ShopId)).Quantity);
    }

    [Theory]
    [InlineData("tender")]
    [InlineData("override")]
    public async Task UnstorableFrozenTillText_RefusedBeforeEnvelope(string field)
    {
        using var client = CreateClient();
        var (owner, payload, _) = await ArrangeAsync(client);
        if (field == "tender")
        {
            payload["tenderLines"]![0]!["externalReference"] = "bad\0reference";
        }
        else
        {
            payload["till"]!["overrideReason"] = "bad\0reason";
        }

        var result = await SyncAsync(client, owner.Token, payload);
        Assert.Equal("Sale.OfflineTextInvalid", result.GetProperty("errors")[0].GetProperty("code").GetString());
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.OfflineSubmissions.AnyAsync(x => x.ShopId == owner.ShopId));
    }

    [Fact]
    public async Task UnstorableManagerTender_RefusedAndLeavesHeldEnvelope()
    {
        using var client = CreateClient();
        var (owner, payload, _) = await ArrangeAsync(client);
        foreach (var name in new[] { "till", "tenderLines", "tillBusinessDate", "tillCashierId" })
        {
            payload.Remove(name);
        }

        var held = await SyncAsync(client, owner.Token, payload);
        var caseId = held.GetProperty("reviewCaseId").GetGuid();
        var detail = await GetCaseAsync(client, owner.Token, caseId);
        var evidencePayload = payload.DeepClone().AsObject();
        evidencePayload["tenderLines"] = JsonNode.Parse("""[{"method":2,"appliedAmount":118}]""");
        evidencePayload["tenderLines"]![0]!["externalReference"] = "bad\0reference";
        using var refused = await ResolveTillAsync(client, owner, caseId, detail.GetProperty("version").GetUInt32(), evidencePayload);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("OfflineTextInvalid", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal("Open", (await GetCaseAsync(client, owner.Token, caseId)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task OverdueOpenSession_HoldsOriginalInvoice_AndReviewedPostingDoesNotAppend()
    {
        using var client = CreateClient();
        var (owner, payload, session) = await ArrangeAsync(client);
        var soldAt = DateTimeOffset.UtcNow.AddDays(-1);
        var date = DateOnly.FromDateTime(soldAt.AddHours(5.5).DateTime);
        payload["soldAt"] = soldAt;
        payload["tillBusinessDate"] = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        await using var app = new TillTestContext(_factory.MigratorConnectionString, owner.ShopId);
        await app.Db.Database.ExecuteSqlAsync(
            $"UPDATE till_sessions SET opened_at={soldAt.AddMinutes(-1)}, business_date={date} WHERE id={session.Id}");
        await app.Db.Database.ExecuteSqlAsync($"UPDATE invoice_leases SET reserved_at={soldAt.AddHours(-1)} WHERE shop_id={owner.ShopId}");
        var held = await SyncAsync(client, owner.Token, payload);
        var caseId = held.GetProperty("reviewCaseId").GetGuid();
        var detail = await GetCaseAsync(client, owner.Token, caseId);
        Assert.Equal("TillReview", detail.GetProperty("issueType").GetString());
        Assert.Contains("Till.Overdue", Strings(detail.GetProperty("reasonCodes")));
        using var resolved = await ResolveTillAsync(client, owner, caseId, detail.GetProperty("version").GetUInt32(), payload);
        Assert.True(resolved.IsSuccessStatusCode, await resolved.Content.ReadAsStringAsync());
        var late = await app.Db.TillLatePostings.SingleAsync(x => x.ShopId == owner.ShopId);
        Assert.Equal(session.Id, late.SessionId);
        Assert.Null(late.CloseId);
        Assert.False(late.IncludedInCount);
        Assert.False(await app.Db.TillMovements.AnyAsync(x => x.ShopId == owner.ShopId));
        var original = await app.Db.TillSessions.SingleAsync(x => x.Id == session.Id);
        Assert.Equal(TillSessionState.Open, original.State);
        Assert.Equal(0, original.SourceCount);
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("amount")]
    [InlineData("method")]
    public async Task ManagerCannotRelabelFrozenEvidenceOrNewEvidenceAsUnknown(string change)
    {
        using var client = CreateClient();
        var (owner, payload, session) = await ArrangeAsync(client);
        await CloseAsync(owner, session);
        var held = await SyncAsync(client, owner.Token, payload);
        var caseId = held.GetProperty("reviewCaseId").GetGuid();
        var detail = await GetCaseAsync(client, owner.Token, caseId);
        var evidence = payload.DeepClone().AsObject();
        if (change == "amount")
        {
            evidence["tenderLines"]![0]!["appliedAmount"] = 117m;
        }

        if (change == "method")
        {
            evidence["tenderLines"]![0]!["method"] = 3;
        }

        using var refused = await ResolveTillAsync(
            client,
            owner,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            evidence,
            change == "Unknown" ? "Unknown" : "Recorded");
        Assert.False(refused.IsSuccessStatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Sales.AnyAsync(x => x.ShopId == owner.ShopId));
        Assert.False(await db.TillLatePostings.AnyAsync(x => x.ShopId == owner.ShopId));
    }
}
