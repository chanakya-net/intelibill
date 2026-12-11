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

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
[Collection("Integration Tests")]
public sealed partial class ExpiryOfflineApiTests : IAsyncLifetime, IDisposable
#pragma warning restore CA1506
{
    private static readonly string[] PostedStatuses = ["created", "syncedWithWarnings"];
    private static readonly string[] EscalateOnly = ["Escalate"];
    private readonly ApiWebApplicationFactory _factory;
    private string _migratorConnection => _factory.MigratorConnectionString;
    private readonly TestTime _time = new();
    private sealed class TestTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    public ExpiryOfflineApiTests(PostgreSqlTestFixture fixture)
    {
        _factory = new(fixture, clock: _time);
    }
    public ValueTask InitializeAsync() => _factory.InitializeAsync();
    public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    public void Dispose() { _factory.Dispose(); GC.SuppressFinalize(this); }
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    private async Task<(HttpClient Client, Guid Shop, Guid Actor, Guid Batch, JsonObject Sale)> Seed(bool activatePolicy = true)
#pragma warning restore CA1506
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var enrolled = await EnrollOfflineOwnerAsync(client);
        using var created = await CreateOfflineShopAsync(client, enrolled);
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var shop = await db.Shops.Where(x => x.Name == "Offline expiry").OrderByDescending(x => x.CreatedAt).FirstAsync();
        var actor = await db.ShopMemberships.Where(
            x => x.ShopId == shop.Id && x.Role == ShopRole.Owner).Select(x => x.UserId).SingleAsync();
        var barcode = Guid.NewGuid().ToString("N");
        var expiry = new BusinessClock(_time).Today("Asia/Kolkata").AddDays(1);
        using var inbound = await ReceiveExpiringLotAsync(client, barcode, expiry);
        Assert.True(inbound.IsSuccessStatusCode, await inbound.Content.ReadAsStringAsync());
        var batch = (await inbound.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("inventoryBatchId").GetGuid();
        using var leaseResponse = await ReserveExpiryInvoiceRangeAsync(activatePolicy, client);
        Assert.True(leaseResponse.IsSuccessStatusCode, await leaseResponse.Content.ReadAsStringAsync());
        var lease = await leaseResponse.Content.ReadFromJsonAsync<JsonElement>();
        using var snapshot = await client.GetAsync("/api/sales/offline-snapshot/stream");
        var (metadata, lot) = await ReadSnapshotMetadataAndLotAsync(snapshot);
        var number = lease.GetProperty(
            "prefix").GetString() + lease.GetProperty("rangeStart").GetInt32().ToString("D6", CultureInfo.InvariantCulture);
        var sale = new JsonObject
        {
            ["clientSaleId"] = Guid.NewGuid().ToString(),
            ["invoiceNumber"] = number,
            ["soldAt"] = _time.Now,
            ["paymentMethod"] = "Cash",
            ["paidAmount"] = 2m,
            ["dueAmount"] = 0m,
            ["subtotalBeforeDiscount"] = 2m,
            ["totalBeforeDiscount"] = 2m,
            ["totalDiscountAmount"] = 0m,
            ["totalTaxAmount"] = 0m,
            ["totalAmount"] = 2m,
            ["saleDiscountOverrideType"] = "None",
            ["saleDiscountOverrideValue"] = 0m,
            ["calculationVersion"] = 1,
            ["issuedByUserId"] = actor,
            ["items"] = new JsonArray(new JsonObject
            {
                ["barcode"] = barcode,
                ["batchNumber"] = "lot",
                ["itemName"] = "Offline expiry item",
                ["quantity"] = 1m,
                ["costPrice"] = 1m,
                ["salesPrice"] = 2m,
                ["mrp"] = 2m,
                ["taxRatePercent"] = 0m,
                ["isPriceIncludingTax"] = false,
                ["inventoryBatchId"] = batch,
                ["preTaxAmountBeforeDiscount"] = 2m,
                ["itemDiscountAmount"] = 0m,
                ["saleDiscountAmount"] = 0m,
                ["taxableAmount"] = 2m,
                ["taxAmount"] = 0m,
                ["totalAmount"] = 2m,
                ["itemDiscountOverrideType"] = "None",
                ["itemDiscountOverrideValue"] = 0m,
                ["expiryEvidence"] = new JsonObject
                {
                    ["evidenceId"] = lot["expiryEvidenceId"]!.DeepClone(),
                    ["catalogVersion"] = metadata["catalogVersion"]!.DeepClone(),
                    ["policyVersion"] = lot["effectivePolicy"]!["version"]!.DeepClone(),
                    ["businessDate"] = expiry.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["expiryDate"] = expiry.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["decisionCode"] = activatePolicy ? "Expiry.ExpiringSoon" : "Allowed"
                }
            })
        };
        return (client, shop.Id, actor, batch, sale);
    }

    private static async Task<HttpResponseMessage> ReceiveExpiringLotAsync(HttpClient client, string barcode, DateOnly expiry)
    {
        var inbound = await client.PostAsJsonAsync(
            "/api/inventory/inbound",
            new
            {
                itemName = "Offline expiry item",
                barcode,
                uom = "pcs",
                batchNumber = "lot",
                quantity = 10m,
                totalPurchaseCost = 10m,
                mrp = 2m,
                salesPrice = 2m,
                taxRatePercent = 0m,
                taxIncluded = false,
                purchaseTaxIncluded = false,
                expiryDate = expiry
            });
        return inbound;
    }

    private static async Task<HttpResponseMessage> EnrollOfflineOwnerAsync(HttpClient client)
    {
        var enrolled = await client.EnrollAsync(
            new
            {
                email = $"expiry-offline-api-{Guid.NewGuid():N}@example.test",
                password = "Pass123!Aa",
                firstName = "Expiry",
                lastName = "Owner"
            });
        return enrolled;
    }

    private static async Task<HttpResponseMessage> CreateOfflineShopAsync(
        HttpClient client,
        HttpResponseMessage enrolled)
    {
        Assert.True(enrolled.IsSuccessStatusCode, await enrolled.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            (await enrolled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString());
        var created = await client.PostAsJsonAsync(
            "/api/shops",
            new
            {
                name = "Offline expiry",
                address = "42 MG Road",
                city = "Bengaluru",
                state = "Karnataka",
                pincode = "560001",
                taxProfile = new
                {
                    stateCode = "29",
                    taxRegime = "Unregistered",
                    eInvoiceStatus = "BelowThreshold",
                    invoiceSeriesCode = "A"
                }
            });
        return created;
    }

    private static async Task<HttpResponseMessage> ReserveExpiryInvoiceRangeAsync(
        bool activatePolicy,
        HttpClient client)
    {
        if (activatePolicy)
        {
            await ConfigureRequiredExpiryAsync(client);
        }
        var leaseResponse = await client.PostAsJsonAsync(
            "/api/sales/invoice-leases/reserve",
            new { deviceId = "expiry-device", blockSize = 50 });
        return leaseResponse;
    }

    private static async Task<(JsonNode metadata, JsonNode lot)> ReadSnapshotMetadataAndLotAsync(
        HttpResponseMessage snapshot)
    {
        var records = (await snapshot.Content.ReadAsStringAsync()).Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries).Select(x => JsonNode.Parse(x)!.AsObject()).ToArray();
        Assert.Equal("complete", records[^1]["type"]!.GetValue<string>());
        var metadata = records[0]["metadata"]!;
        Assert.Equal(4, metadata["schemaVersion"]!.GetValue<int>());
        var lot = records.Single(x => x["type"]!.GetValue<string>() == "batch")["batch"]!;
        return (metadata, lot);
    }

    private static async Task ConfigureRequiredExpiryAsync(HttpClient client)
    {
        using var policy = await client.PutAsJsonAsync(
            "/api/expiry-policies",
            new
            {
                expectedCatalogVersion = 1,
                policy = new
                {
                    mode = "Block",
                    expiryRequired = true,
                    sellThroughExpiryDate = true,
                    warningDays = 7,
                    overrideAllowed = false
                },
                reason = "test policy"
            });
        Assert.True(policy.IsSuccessStatusCode, await policy.Content.ReadAsStringAsync());
    }
    private static async Task<JsonElement> Sync(HttpClient client, JsonObject sale)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/sales/offline-sync",
            new { deviceId = "expiry-device", sales = new[] { sale } });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0].Clone();
    }
    private async Task<(int Sales, int Stock, int Ledger, int Till, decimal Quantity)> Facts(Guid shopId, Guid batch)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (await db.Sales.CountAsync(
            x => x.ShopId == shopId), await db.StockTransactions.CountAsync(
                x => x.ShopId == shopId), await db.CustomerLedgerEntries.CountAsync(
                    x => x.ShopId == shopId), await db.Set<TillSourceRecord>().CountAsync(
                        x => x.ShopId == shopId), await db.InventoryBatches.Where(
                            x => x.Id == batch).Select(x => x.Quantity).SingleAsync());
    }
    [Fact]
    public async Task OfflineIssueBeforeExpiry_SyncAfterExpiry_PostsFrozenInvoiceAndReplaysOriginalDecisions()
    {
        var seed = await Seed();
        using var client = seed.Client;
        _time.Now = _time.Now.AddDays(3);
        var result = await Sync(client, seed.Sale);
        Assert.Contains(result.GetProperty("status").GetString(), PostedStatuses);
        var saleId = result.GetProperty("saleId").GetGuid();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.SingleAsync(x => x.Id == saleId);
        var decision = Assert.Single(sale.ExpiryDecisions!);
        Assert.Equal(seed.Sale["invoiceNumber"]!.GetValue<string>(), sale.InvoiceNumber);
        Assert.Equal(2m, sale.TotalAmount);
        Assert.Equal(2, decision.Policy.Version);
        Assert.Null(decision.ApprovedBy);
        // Keep this authenticated test device valid while moving the application clock past the proof window.
        await db.Database.ExecuteSqlAsync($"UPDATE auth_sessions SET expires_at = {_time.Now.AddDays(30)} WHERE user_id = {seed.Actor}");
        _time.Now = _time.Now.AddDays(10);
        var replay = await Sync(client, seed.Sale);
        Assert.Equal(saleId, replay.GetProperty("saleId").GetGuid());
        Assert.Equal(9, (await Facts(seed.Shop, seed.Batch)).Quantity);
    }
    [Theory]
    [InlineData("missing")]
    [InlineData("partial")]
    [InlineData("forged")]
    public async Task OrdinarySync_UntrustedProofRetainsEnvelopeAndHasNoPostingEffects(string kind)
    {
        var seed = await Seed();
        using var client = seed.Client;
        var before = await Facts(seed.Shop, seed.Batch);
        var line = seed.Sale["items"]![0]!;
        line[
            "expiryEvidence"] = kind switch
            {
                "missing" => null,
                "partial" => new JsonObject
                {
                    [
                "catalogVersion"] = 2
                },
                _ => new JsonObject
                {
                    [
                    "evidenceId"] = Guid.NewGuid(),
                    [
                        "catalogVersion"] = 2,
                    ["policyVersion"] = 2,
                    ["businessDate"] = "2026-10-20",
                    ["decisionCode"] = "Allowed"
                }
            };
        var result = await Sync(client, seed.Sale);
        Assert.Equal("NeedsReview", result.GetProperty("status").GetString());
        Assert.Equal(before, await Facts(seed.Shop, seed.Batch));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var envelope = await db.OfflineSubmissions.SingleAsync(x => x.ShopId == seed.Shop);
        var issue = await db.ReconciliationIssues.SingleAsync(x => x.OfflineSubmissionId == envelope.Id);
        Assert.Equal(ReconciliationIssueType.ExpiryReview, issue.IssueType);
        Assert.Null(envelope.SaleId);
        using var detailResponse = await client.GetAsync($"/api/offline-reconciliation/{issue.Id}");
        var detail = await detailResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(EscalateOnly, detail.GetProperty("availableActions").EnumerateArray().Select(x => x.GetString()));
        foreach (var action in new[] {
            "RetryHistoricalLease",
            "ReconcileTillSale",
            "LinkStockCorrection",
            "AcknowledgeVariance",
            "LinkExistingSale" })
        {
            using var resolved = await client.PostAsJsonAsync(
                $"/api/offline-reconciliation/{issue.Id}/resolve",
                new
                {
                    operationId = Guid.NewGuid().ToString(),
                    expectedVersion = issue.Version,
                    action,
                    reason = "Manager reason cannot manufacture authority",
                    linkedOperationId = Guid.NewGuid(),
                    tillReconciliationEvidence = new
                    {
                        evidenceStatus = "Unknown",
                        tenderLines = Array.Empty<object>(),
                        reason = "legacy"
                    }
                });
            Assert.Equal(HttpStatusCode.BadRequest, resolved.StatusCode);
        }
        Assert.Equal(before, await Facts(seed.Shop, seed.Batch));
    }
    [Fact]
    public async Task RecoverySubmission_UntrustedProofRetainsExpiryReviewWithoutEffects()
    {
        var seed = await Seed();
        using var client = seed.Client;
        seed.Sale["items"]![0]!["expiryEvidence"]!["evidenceId"] = Guid.NewGuid();
        var before = await Facts(seed.Shop, seed.Batch);
        var invoices = new JsonArray(seed.Sale.DeepClone());
        var json = invoices.ToJsonString();
        using var response = await client.PostAsJsonAsync("/api/offline-reconciliation/recovery-submissions", new
        {
            operationId = Guid.NewGuid().ToString(),
            bundle = new
            {
                format = "intelibill.offline-recovery",
                version = 1,
                shopId = seed.Shop,
                deviceId = "expiry-device",
                exportedAt = _time.Now,
                checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))),
                invoices
            }
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var issue = await db.ReconciliationIssues.SingleAsync(x => x.ShopId == seed.Shop);
        Assert.Equal(ReconciliationIssueType.ExpiryReview, issue.IssueType);
        Assert.Equal(before, await Facts(seed.Shop, seed.Batch));
    }

    private async Task<Guid> Recover(HttpClient client, Guid shopId, JsonObject sale)
    {
        var invoices = new JsonArray(sale.DeepClone());
        using var response = await client.PostAsJsonAsync("/api/offline-reconciliation/recovery-submissions", new
        {
            operationId = Guid.NewGuid().ToString(),
            bundle = new
            {
                format = "intelibill.offline-recovery",
                version = 1,
                shopId,
                deviceId = "expiry-device",
                exportedAt = _time.Now,
                checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(invoices.ToJsonString()))),
                invoices
            }
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().ReconciliationIssues.Where(
            x => x.ShopId == shopId).Select(x => x.Id).SingleAsync();
    }
    private static async Task<JsonElement> Detail(HttpClient client, Guid caseId)
    {
        using var response = await client.GetAsync($"/api/offline-reconciliation/{caseId}");
        Assert.True(response.IsSuccessStatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();
    }
}
