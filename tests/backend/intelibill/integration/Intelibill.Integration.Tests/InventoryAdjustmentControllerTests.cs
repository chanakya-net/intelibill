using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class InventoryAdjustmentControllerTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private readonly ApiWebApplicationFactory _factory = new(fixture);

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    });

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task CreateAdjustment_AsOwnerDecrease_PersistsAdjustmentStockTransactionAndQuantityChanges()
#pragma warning restore CA1506
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token);
        var inbound = await CreateInboundAsync(client, ownerToken, 10m, 80m);
        var performedAt = new DateTimeOffset(2026, 5, 1, 9, 30, 0, TimeSpan.Zero);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/batches/{inbound.BatchId}/adjust");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            direction = InventoryAdjustmentDirection.Decrease,
            reason = InventoryAdjustmentReason.Damaged,
            quantity = 3m,
            performedAt,
            notes = "Damaged in storage",
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var adjustmentId = body.GetProperty("adjustmentId").GetGuid();
        var adjustmentNumber = body.GetProperty("adjustmentNumber").GetString()!;
        var stockTransactionId = body.GetProperty("stockTransactionId").GetGuid();
        Assert.StartsWith("ADJ-20260501-", adjustmentNumber, StringComparison.Ordinal);
        Assert.Equal(10m, body.GetProperty("batchQuantityBefore").GetDecimal());
        Assert.Equal(7m, body.GetProperty("batchQuantityAfter").GetDecimal());
        Assert.Equal(10m, body.GetProperty("inventoryQuantityBefore").GetDecimal());
        Assert.Equal(7m, body.GetProperty("inventoryQuantityAfter").GetDecimal());
        Assert.Equal(240m, body.GetProperty("costImpact").GetDecimal());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var batch = await db.InventoryBatches.SingleAsync(b => b.Id == inbound.BatchId);
        Assert.Equal(7m, batch.Quantity);

        var inventory = await db.Inventory.SingleAsync(i => i.ItemId == inbound.ItemId);
        Assert.Equal(7m, inventory.Quantity);

        var transaction = await db.StockTransactions.SingleAsync(t => t.Id == stockTransactionId);
        Assert.Equal(StockTransactionType.Dmg, transaction.TransactionType);
        Assert.Equal(-3m, transaction.Quantity);
        Assert.Equal(adjustmentNumber, transaction.ReferenceNumber);

        var adjustment = await db.InventoryAdjustments.SingleAsync(a => a.Id == adjustmentId);
        Assert.Equal(InventoryAdjustmentDirection.Decrease, adjustment.Direction);
        Assert.Equal(InventoryAdjustmentReason.Damaged, adjustment.Reason);
        Assert.Equal(3m, adjustment.Quantity);
        Assert.Equal(80m, adjustment.UnitCost);
        Assert.Equal(240m, adjustment.CostImpact);
        Assert.Equal(10m, adjustment.BatchQuantityBefore);
        Assert.Equal(7m, adjustment.BatchQuantityAfter);
        Assert.Equal(10m, adjustment.InventoryQuantityBefore);
        Assert.Equal(7m, adjustment.InventoryQuantityAfter);
    }

    [Fact]
    public async Task CreateAdjustment_AsManagerIncrease_ReturnsOk()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (shopId, ownerScopedToken) = await CreateShopAsync(client, ownerToken);
        var inbound = await CreateInboundAsync(client, ownerScopedToken, 5m, 50m);
        var managerToken = await AddUserAndLoginAsync(client, ownerScopedToken, shopId, "Manager");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/batches/{inbound.BatchId}/adjust");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        request.Content = JsonContent.Create(new
        {
            direction = InventoryAdjustmentDirection.Increase,
            reason = InventoryAdjustmentReason.FoundStock,
            quantity = 2m,
            performedAt = (DateTimeOffset?)null,
            notes = "Found stock",
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var batch = await db.InventoryBatches.SingleAsync(b => b.Id == inbound.BatchId);
        Assert.Equal(7m, batch.Quantity);
    }

    [Fact]
    public async Task CreateAdjustment_WithNonUtcPerformedAt_PersistsAsUtc()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token);
        var inbound = await CreateInboundAsync(client, ownerToken, 20m, 30m);
        var performedAt = new DateTimeOffset(2026, 5, 15, 0, 0, 0, TimeSpan.FromHours(5.5));
        var expectedUtc = performedAt.ToUniversalTime();

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/batches/{inbound.BatchId}/adjust");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            direction = InventoryAdjustmentDirection.Increase,
            reason = InventoryAdjustmentReason.StockCountCorrection,
            quantity = 4m,
            performedAt,
            notes = "Updated quantity",
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var adjustmentId = body.GetProperty("adjustmentId").GetGuid();
        Assert.Equal(expectedUtc, body.GetProperty("performedAt").GetDateTimeOffset());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var adjustment = await db.InventoryAdjustments.SingleAsync(a => a.Id == adjustmentId);
        Assert.Equal(expectedUtc, adjustment.PerformedAt);
        Assert.Equal(TimeSpan.Zero, adjustment.PerformedAt.Offset);
    }

    [Fact]
    public async Task CreateAdjustment_AsStaff_ReturnsForbidden()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (shopId, ownerScopedToken) = await CreateShopAsync(client, ownerToken);
        var inbound = await CreateInboundAsync(client, ownerScopedToken, 5m, 50m);
        var staffToken = await AddUserAndLoginAsync(client, ownerScopedToken, shopId, "Staff");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/batches/{inbound.BatchId}/adjust");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        request.Content = JsonContent.Create(new
        {
            direction = InventoryAdjustmentDirection.Increase,
            reason = InventoryAdjustmentReason.FoundStock,
            quantity = 1m,
            performedAt = (DateTimeOffset?)null,
            notes = "Found stock",
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CreateAdjustment_ForOtherShopBatch_ReturnsNotFound()
    {
        using var client = CreateClient();
        var tokenA = await RegisterAsync(client);
        var (_, ownerTokenA) = await CreateShopAsync(client, tokenA);
        var inboundA = await CreateInboundAsync(client, ownerTokenA, 5m, 50m);

        var tokenB = await RegisterAsync(client);
        var (_, ownerTokenB) = await CreateShopAsync(client, tokenB);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/batches/{inboundA.BatchId}/adjust");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerTokenB);
        request.Content = JsonContent.Create(new
        {
            direction = InventoryAdjustmentDirection.Increase,
            reason = InventoryAdjustmentReason.FoundStock,
            quantity = 1m,
            performedAt = (DateTimeOffset?)null,
            notes = "Wrong shop",
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateAdjustment_WithFuturePerformedAt_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token);
        var inbound = await CreateInboundAsync(client, ownerToken, 5m, 50m);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/batches/{inbound.BatchId}/adjust");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            direction = InventoryAdjustmentDirection.Increase,
            reason = InventoryAdjustmentReason.FoundStock,
            quantity = 1m,
            performedAt = DateTimeOffset.UtcNow.AddDays(1),
            notes = "Future stock count",
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("future", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VoidAdjustment_AsOwnerForDecrease_RestoresStockCreatesReversalAndMarksAdjustmentVoided()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token);
        var inbound = await CreateInboundAsync(client, ownerToken, 10m, 80m);
        var adjustment = await CreateAdjustmentAsync(
            client,
            ownerToken,
            inbound.BatchId,
            InventoryAdjustmentDirection.Decrease,
            InventoryAdjustmentReason.Damaged,
            3m,
            "Damaged in storage");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/adjustments/{adjustment.AdjustmentId}/void");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new { reason = "Entered twice" });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var reversalStockTransactionId = body.GetProperty("reversalStockTransactionId").GetGuid();
        Assert.Equal(7m, body.GetProperty("batchQuantityBefore").GetDecimal());
        Assert.Equal(10m, body.GetProperty("batchQuantityAfter").GetDecimal());
        Assert.Equal(7m, body.GetProperty("inventoryQuantityBefore").GetDecimal());
        Assert.Equal(10m, body.GetProperty("inventoryQuantityAfter").GetDecimal());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var batch = await db.InventoryBatches.SingleAsync(b => b.Id == inbound.BatchId);
        Assert.Equal(10m, batch.Quantity);

        var inventory = await db.Inventory.SingleAsync(i => i.ItemId == inbound.ItemId);
        Assert.Equal(10m, inventory.Quantity);

        var reversal = await db.StockTransactions.SingleAsync(t => t.Id == reversalStockTransactionId);
        Assert.Equal(StockTransactionType.Reversal, reversal.TransactionType);
        Assert.Equal(3m, reversal.Quantity);
        Assert.Equal(adjustment.AdjustmentNumber, reversal.ReferenceNumber);
        Assert.Equal("Entered twice", reversal.Notes);

        var voidedAdjustment = await db.InventoryAdjustments.SingleAsync(a => a.Id == adjustment.AdjustmentId);
        Assert.True(voidedAdjustment.IsVoided);
        Assert.Equal("Entered twice", voidedAdjustment.VoidReason);
        Assert.Equal(reversalStockTransactionId, voidedAdjustment.ReversalStockTransactionId);
        Assert.NotNull(voidedAdjustment.VoidedAt);
        Assert.NotNull(voidedAdjustment.VoidedBy);
    }

    [Theory]
    [InlineData("Manager")]
    [InlineData("Staff")]
    public async Task VoidAdjustment_AsManagerOrStaff_ReturnsForbidden(string role)
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var (shopId, ownerScopedToken) = await CreateShopAsync(client, ownerToken);
        var inbound = await CreateInboundAsync(client, ownerScopedToken, 5m, 50m);
        var adjustment = await CreateAdjustmentAsync(
            client,
            ownerScopedToken,
            inbound.BatchId,
            InventoryAdjustmentDirection.Decrease,
            InventoryAdjustmentReason.Damaged,
            1m,
            "Damaged");
        var memberToken = await AddUserAndLoginAsync(client, ownerScopedToken, shopId, role);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/adjustments/{adjustment.AdjustmentId}/void");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
        request.Content = JsonContent.Create(new { reason = "No access" });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task VoidAdjustment_WhenAlreadyVoided_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token);
        var inbound = await CreateInboundAsync(client, ownerToken, 5m, 50m);
        var adjustment = await CreateAdjustmentAsync(
            client,
            ownerToken,
            inbound.BatchId,
            InventoryAdjustmentDirection.Decrease,
            InventoryAdjustmentReason.Damaged,
            1m,
            "Damaged");

        using var first = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/adjustments/{adjustment.AdjustmentId}/void");
        first.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        first.Content = JsonContent.Create(new { reason = "Entered twice" });
        var firstResponse = await client.SendAsync(first);
        firstResponse.EnsureSuccessStatusCode();

        using var second = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/adjustments/{adjustment.AdjustmentId}/void");
        second.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        second.Content = JsonContent.Create(new { reason = "Try again" });
        var secondResponse = await client.SendAsync(second);

        Assert.Equal(HttpStatusCode.BadRequest, secondResponse.StatusCode);
        var body = await secondResponse.Content.ReadAsStringAsync();
        Assert.Contains("already voided", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VoidAdjustment_ForIncreaseWhenReversalWouldMakeStockNegative_ReturnsConflictAndDoesNotVoid()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var (_, ownerToken) = await CreateShopAsync(client, token);
        var inbound = await CreateInboundAsync(client, ownerToken, 1m, 50m);
        var increase = await CreateAdjustmentAsync(
            client,
            ownerToken,
            inbound.BatchId,
            InventoryAdjustmentDirection.Increase,
            InventoryAdjustmentReason.FoundStock,
            3m,
            "Found stock");

        using (var setupScope = _factory.Services.CreateScope())
        {
            var setupDb = setupScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await setupDb.Inventory
                .Where(i => i.ItemId == inbound.ItemId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(i => i.Quantity, 1m));
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/adjustments/{increase.AdjustmentId}/void");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new { reason = "Invalid found stock" });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var adjustment = await db.InventoryAdjustments.SingleAsync(a => a.Id == increase.AdjustmentId);
        Assert.False(adjustment.IsVoided);
        Assert.Null(adjustment.ReversalStockTransactionId);
        var batch = await db.InventoryBatches.SingleAsync(b => b.Id == inbound.BatchId);
        Assert.Equal(4m, batch.Quantity);
    }

    [Fact]
    public async Task VoidAdjustment_ForOtherShopAdjustment_ReturnsNotFound()
    {
        using var client = CreateClient();
        var tokenA = await RegisterAsync(client);
        var (_, ownerTokenA) = await CreateShopAsync(client, tokenA);
        var inboundA = await CreateInboundAsync(client, ownerTokenA, 5m, 50m);
        var adjustmentA = await CreateAdjustmentAsync(
            client,
            ownerTokenA,
            inboundA.BatchId,
            InventoryAdjustmentDirection.Decrease,
            InventoryAdjustmentReason.Damaged,
            1m,
            "Damaged");

        var tokenB = await RegisterAsync(client);
        var (_, ownerTokenB) = await CreateShopAsync(client, tokenB);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/adjustments/{adjustmentA.AdjustmentId}/void");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerTokenB);
        request.Content = JsonContent.Create(new { reason = "Wrong shop" });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
