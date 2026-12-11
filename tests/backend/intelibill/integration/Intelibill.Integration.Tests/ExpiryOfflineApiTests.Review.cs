using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Intelibill.Application.Common.Time;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Services.Time;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Intelibill.Integration.Tests;

public sealed partial class ExpiryOfflineApiTests
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HistoricalRetry_PreservesProofAndNeverConsumesCurrentQuarantine()
#pragma warning restore CA1506
    {
        var seed = await Seed();
        using var client = seed.Client;
        var caseId = await Recover(client, seed.Shop, seed.Sale);
        var detail = await Detail(client, caseId);
        Assert.Contains("RetryHistoricalLease", detail.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()));
        using (var scope = _factory.Services.CreateScope())
        {
            await QuarantineFixture.SeedAsync(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(), seed.Batch, 10m);
        }

        _time.Now = _time.Now.AddDays(3);
        using var retry = await client.PostAsJsonAsync(
            $"/api/offline-reconciliation/{caseId}/resolve",
            new
            {
                operationId = Guid.NewGuid().ToString(),
                expectedVersion = detail.GetProperty(
                "version").GetUInt32(),
                action = "RetryHistoricalLease",
                reason = "historical issue supported by retained proof"
            });
        Assert.True(retry.IsSuccessStatusCode, await retry.Content.ReadAsStringAsync());
        using var check = _factory.Services.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.SingleAsync(x => x.ShopId == seed.Shop && x.Source == SaleSource.Offline);
        Assert.Single(sale.ExpiryDecisions!);
        var batch = await db.InventoryBatches.SingleAsync(x => x.Id == seed.Batch);
        Assert.Equal((10m, 10m), (batch.Quantity, batch.QuarantinedQuantity));
        Assert.Contains(
            await db.ReconciliationIssues.Where(x => x.ShopId == seed.Shop).ToListAsync(),
            x => x.IssueType == ReconciliationIssueType.StockVariance);
        Assert.Equal(seed.Sale["invoiceNumber"]!.GetValue<string>(), sale.InvoiceNumber);
        await QuarantineReconciliation.AssertReconciledAsync(_factory.MigratorConnectionString);
    }
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(9)]
    public async Task ExpiryReview_LinkExistingSaleRequiresExactRetainedDecisions(int subMicrosecondTicks)
    {
        // PostgreSQL drops sub-microsecond ticks from timestamps but retains them in the JSON envelope.
        _time.Now = new DateTimeOffset(_time.Now.UtcTicks / 10 * 10 + subMicrosecondTicks, TimeSpan.Zero);
        var seed = await Seed();
        using var client = seed.Client;
        var result = await Sync(client, seed.Sale);
        Assert.Contains(result.GetProperty("status").GetString(), PostedStatuses);
        var saleId = result.GetProperty("saleId").GetGuid();
        Guid caseId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var envelope = await db.OfflineSubmissions.SingleAsync(x => x.ShopId == seed.Shop);
            var issue = ReconciliationIssue.Create(
                seed.Shop,
                null,
                envelope.ClientSaleId,
                envelope.DeviceId,
                ReconciliationIssueType.ExpiryReview,
                "Expiry.ReviewRequired",
                "retained historical proof review",
                seed.Actor);
            issue.AttachEvidence(envelope.InvoiceNumber, envelope.Id);
            db.Add(issue);
            await db.SaveChangesAsync();
            caseId = issue.Id;
        }
        var detail = await Detail(client, caseId);
        Assert.Contains("LinkExistingSale", detail.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()));
        Assert.Contains(detail.GetProperty("linkCandidates").EnumerateArray(), x => x.GetProperty("operationId").GetGuid() == saleId);
        var before = await Facts(seed.Shop, seed.Batch);
        using var response = await client.PostAsJsonAsync(
            $"/api/offline-reconciliation/{caseId}/resolve",
            new
            {
                operationId = Guid.NewGuid().ToString(),
                expectedVersion = detail.GetProperty(
                "version").GetUInt32(),
                action = "LinkExistingSale",
                reason = "exact posted evidence",
                linkedOperationId = saleId
            });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Equal(before, await Facts(seed.Shop, seed.Batch));
    }
    [Fact]
    public async Task PreviouslyOfferedExpiryRetry_RechecksRetainedCatalogAtExecution()
    {
        var seed = await Seed();
        using var client = seed.Client;
        Guid caseId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            // Import first to retain authenticated attribution without posting anything.
            caseId = await Recover(client, seed.Shop, seed.Sale);
            var issue = await db.ReconciliationIssues.SingleAsync(x => x.Id == caseId);
            await db.Database.ExecuteSqlAsync(
                $"""
                UPDATE reconciliation_issues SET issue_type = {(int)ReconciliationIssueType.ExpiryReview}, code =
                'Expiry.ReviewRequired' WHERE id = {issue.Id}
                """);
        }
        var offered = await Detail(client, caseId);
        Assert.Contains("RetryHistoricalLease", offered.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()));
        var before = await Facts(seed.Shop, seed.Batch);
        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlAsync(
                $"UPDATE shop_expiry_states SET catalog_version = catalog_version + 1 WHERE shop_id = {seed.Shop}");
        }

        foreach (var action in new[] { "RetryHistoricalLease", "ReconcileTillSale" })
        {
            using var response = await client.PostAsJsonAsync(
                $"/api/offline-reconciliation/{caseId}/resolve",
                new
                {
                    operationId = Guid.NewGuid().ToString(),
                    expectedVersion = offered.GetProperty(
                    "version").GetUInt32(),
                    action,
                    reason = "stale offered action",
                    tillReconciliationEvidence = new
                    {
                        evidenceStatus = "Unknown",
                        tenderLines = Array.Empty<object>(),
                        reason = "legacy"
                    }
                });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.Equal(before, await Facts(seed.Shop, seed.Batch));
        var current = await Detail(client, caseId);
        Assert.Equal(EscalateOnly, current.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task NewShopDefaultIgnore_DoesNotManufactureLegacyHistory()
    {
        var seed = await Seed(activatePolicy: false);
        using var client = seed.Client;
        seed.Sale["items"]![0]!.AsObject().Remove("expiryEvidence");
        var before = await Facts(seed.Shop, seed.Batch);
        var result = await Sync(client, seed.Sale);
        Assert.Equal("NeedsReview", result.GetProperty("status").GetString());
        Assert.Equal(before, await Facts(seed.Shop, seed.Batch));
        using var scope = _factory.Services.CreateScope();
        Assert.Equal(
            ReconciliationIssueType.ExpiryReview,
            (await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().ReconciliationIssues.SingleAsync(
                x => x.ShopId == seed.Shop)).IssueType);
    }

    private async Task<Guid> ExpiryCase(HttpClient client, Guid shop, JsonObject sale)
    {
        var id = await Recover(client, shop, sale);
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlAsync(
            $"""
            UPDATE reconciliation_issues SET issue_type = {(int)ReconciliationIssueType.ExpiryReview}, code =
            'Expiry.ReviewRequired' WHERE id = {id}
            """);
        return id;
    }
    [Fact]
    public async Task ExpiryReview_DisabledTillNeverOffersTillReconciliation()
    {
        var seed = await Seed();
        using var client = seed.Client;
        var before = await Facts(seed.Shop, seed.Batch);
        var id = await ExpiryCase(client, seed.Shop, seed.Sale);
        var detail = await Detail(client, id);
        var actions = detail.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()).ToArray();
        Assert.Contains("RetryHistoricalLease", actions);
        Assert.DoesNotContain("ReconcileTillSale", actions);
        using var crafted = await client.PostAsJsonAsync(
            $"/api/offline-reconciliation/{id}/resolve",
            new
            {
                operationId = Guid.NewGuid().ToString(),
                expectedVersion = detail.GetProperty(
                "version").GetUInt32(),
                action = "ReconcileTillSale",
                reason = "disabled till",
                tillReconciliationEvidence = new
                {
                    evidenceStatus = "Unknown",
                    tenderLines = Array.Empty<object>(),
                    reason = "legacy"
                }
            });
        Assert.Equal(HttpStatusCode.BadRequest, crafted.StatusCode);
        Assert.Equal(before, await Facts(seed.Shop, seed.Batch));
    }
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ExpiryReview_TillReconciliationOnlyOfferedAfterOriginalDrawerCloses(bool close, bool disableAfterOffer)
#pragma warning restore CA1506
    {
        var seed = await Seed();
        using var client = seed.Client;
        var options = _factory.Services.GetRequiredService<IOptions<TillSessionOptions>>().Value;
        options.Enabled = true;
        options.AllowedShopIds = [seed.Shop];
        await TillTestContext.OptInAsync(_migratorConnection, seed.Shop);
        await using var app = new TillTestContext(_migratorConnection, seed.Shop, new() { Now = _time.Now.AddSeconds(-1) });
        var till = await app.CreateAsync(seed.Shop, seed.Actor);
        var session = await app.OpenAsync(seed.Shop, seed.Actor, till.Id);
        seed.Sale["till"] = new JsonObject { ["sessionId"] = session.Id };
        seed.Sale["tillBusinessDate"] = session.BusinessDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        seed.Sale["tillCashierId"] = seed.Actor;
        seed.Sale["tenderLines"] = JsonNode.Parse("[{\"method\":2,\"appliedAmount\":2}]");
        if (close)
        {
            app.Time.Now = _time.Now.AddSeconds(1);
            _time.Now = app.Time.Now;
            var current = await app.Db.TillSessions.AsNoTracking().SingleAsync(x => x.Id == session.Id);
            TillTestContext.Success(
                await app.Lifecycle.CloseAsync(
                    new(seed.Shop, seed.Actor, session.Id, 1000m, null, current.Version, Guid.NewGuid().ToString()),
                    default));
        }
        var before = await Facts(seed.Shop, seed.Batch);
        var id = await ExpiryCase(client, seed.Shop, seed.Sale);
        var detail = await Detail(client, id);
        var actions = detail.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()).ToArray();
        Assert.Equal(close, actions.Contains("ReconcileTillSale"));
        Assert.Contains("RetryHistoricalLease", actions);
        if (disableAfterOffer)
        {
            options.Enabled = false;
        }

        using var attempt = await client.PostAsJsonAsync(
            $"/api/offline-reconciliation/{id}/resolve",
            new
            {
                operationId = Guid.NewGuid().ToString(),
                expectedVersion = detail.GetProperty(
                "version").GetUInt32(),
                action = "ReconcileTillSale",
                reason = "historical till review",
                tillReconciliationEvidence = new
                {
                    evidenceStatus = "Recorded",
                    tenderLines = seed.Sale[
                    "tenderLines"],
                    reason = "frozen recorded tender"
                }
            });
        if (close && !disableAfterOffer)
        {
            Assert.True(attempt.IsSuccessStatusCode, await attempt.Content.ReadAsStringAsync());
            using var verify = _factory.Services.CreateScope();
            var db = verify.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Single((await db.Sales.SingleAsync(x => x.ShopId == seed.Shop)).ExpiryDecisions!);
            Assert.Single(await db.TillLatePostings.Where(x => x.ShopId == seed.Shop).ToListAsync());
        }
        else
        {
            Assert.Equal(HttpStatusCode.BadRequest, attempt.StatusCode);
            Assert.Equal(before, await Facts(seed.Shop, seed.Batch));
            if (disableAfterOffer)
            {
                Assert.DoesNotContain(
                    "ReconcileTillSale",
                    (await Detail(client, id)).GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()));
                return;
            }
            await VerifyTillRetryAsync(client, session, id, detail);
        }
    }

    private async Task VerifyTillRetryAsync(
        HttpClient client,
        Application.Features.Tills.TillSessionDto session,
        Guid id,
        JsonElement detail)
    {
        using var retry = await client.PostAsJsonAsync(
            $"/api/offline-reconciliation/{id}/resolve",
            new
            {
                operationId = Guid.NewGuid().ToString(),
                expectedVersion = detail.GetProperty(
                "version").GetUInt32(),
                action = "RetryHistoricalLease",
                reason = "original current drawer"
            });
        Assert.True(retry.IsSuccessStatusCode, await retry.Content.ReadAsStringAsync());
        using var verify = _factory.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(2m, (await db.TillMovements.SingleAsync(x => x.SessionId == session.Id)).SignedAmount);
    }
    [Fact]
    public async Task ExpiryReview_FormerlyFutureIssueUsesInjectedClockForProjectionAndExecution()
    {
        var seed = await Seed();
        using var client = seed.Client;
        var issued = _time.Now.AddHours(1);
        seed.Sale["soldAt"] = issued;
        seed.Sale[
            "items"]![
                0]![
                    "expiryEvidence"]![
                        "businessDate"] = new BusinessClock(
                            _time).GetBusinessDate(issued, "Asia/Kolkata").ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var id = await ExpiryCase(client, seed.Shop, seed.Sale);
        Assert.DoesNotContain(
            "RetryHistoricalLease",
            (await Detail(client, id)).GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()));
        _time.Now = issued.AddMinutes(1);
        var detail = await Detail(client, id);
        Assert.Contains("RetryHistoricalLease", detail.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()));
        using var retry = await client.PostAsJsonAsync(
            $"/api/offline-reconciliation/{id}/resolve",
            new
            {
                operationId = Guid.NewGuid().ToString(),
                expectedVersion = detail.GetProperty(
                "version").GetUInt32(),
                action = "RetryHistoricalLease",
                reason = "issue instant is historical under host clock"
            });
        Assert.True(retry.IsSuccessStatusCode, await retry.Content.ReadAsStringAsync());
        using var scope = _factory.Services.CreateScope();
        var sale = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Sales.SingleAsync(x => x.ShopId == seed.Shop);
        Assert.Equal(seed.Sale["invoiceNumber"]!.GetValue<string>(), sale.InvoiceNumber);
        Assert.Equal(2m, sale.TotalAmount);
        Assert.Equal(issued.UtcTicks / 10, sale.SoldAt.UtcTicks / 10);
    }
    [Theory]
    [InlineData("issuer")]
    [InlineData("lease")]
    public async Task ValidExpiryProof_CannotAuthorizeInvalidIssuerOrInvoiceLease(string mismatch)
    {
        var seed = await Seed();
        using var client = seed.Client;
        var before = await Facts(seed.Shop, seed.Batch);
        if (mismatch == "issuer")
        {
            seed.Sale["issuedByUserId"] = Guid.NewGuid();
        }
        else
        {
            seed.Sale["invoiceNumber"] = "A/2627/999999";
        }

        var result = await Sync(client, seed.Sale);
        Assert.Equal("NeedsReview", result.GetProperty("status").GetString());
        Assert.Equal(
            mismatch == "issuer" ? "OfflineReconciliation.IssuerNotSubmitter" : "Sale.InvoiceLeaseNotFound",
            result.GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.Equal(before, await Facts(seed.Shop, seed.Batch));
        var detail = await Detail(client, result.GetProperty("reviewCaseId").GetGuid());
        Assert.DoesNotContain("RetryHistoricalLease", detail.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()));
        using var crafted = await client.PostAsJsonAsync(
            $"/api/offline-reconciliation/{result.GetProperty("reviewCaseId").GetGuid()}/resolve",
            new
            {
                operationId = Guid.NewGuid().ToString(),
                expectedVersion = detail.GetProperty(
                "version").GetUInt32(),
                action = "RetryHistoricalLease",
                reason = "catalog proof is not issuer or lease permission"
            });
        Assert.False(crafted.IsSuccessStatusCode);
        Assert.Equal(before, await Facts(seed.Shop, seed.Batch));
    }
}
