using Intelibill.Tests.Fixtures;
using Intelibill.Domain.Entities;
using Npgsql;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Linq;
using Intelibill.Domain.Enums;
using Intelibill.Api.Controllers;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
[Collection("Integration Tests")]
public sealed partial class SupplierReturnWorkflowTests : IAsyncLifetime, IDisposable
#pragma warning restore CA1506
{
    private readonly CapturingStockUpdates _updates = new();
    private readonly ApiWebApplicationFactory _factory;
    public SupplierReturnWorkflowTests(PostgreSqlTestFixture fixture)
    {
        _factory = new(fixture, services => services.AddSingleton<Intelibill.Application.Common.Interfaces.IShopUpdatesNotifier>(_updates));
    }
    private sealed class CapturingStockUpdates : Intelibill.Application.Common.Interfaces.IShopUpdatesNotifier
    {
        public System.Threading.Channels.Channel<(Guid ShopId, IReadOnlyCollection<Guid> Items)> Queue { get; } = System.Threading.Channels
            .Channel.CreateUnbounded<(Guid, IReadOnlyCollection<Guid>)>();
        public int Count { get; private set; }
        public Func<Guid, Task>? ObserveCommitted { get; set; }
        public async Task NotifyShopUpdateAsync(
            string eventType,
            Guid shopId,
            IReadOnlyCollection<Guid> changedIds,
            DateTimeOffset occurredOn,
            CancellationToken cancellationToken = default)
        {
            if (eventType != "InventoryStockChanged")
            {
                return;
            }

            if (ObserveCommitted is not null)
            {
                await ObserveCommitted(shopId);
            }

            Count++;
            await Queue.Writer.WriteAsync((shopId, changedIds), cancellationToken);
        }
    }

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private HttpClient CreateClient() => _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    });

    private static string UniqueEmail() => $"po-{Guid.NewGuid():N}@test.com";
    private static string UniquePhone() => $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}";

    private static async Task<string> RegisterAsync(HttpClient client)
    {
        var response = await client.EnrollAsync(new
        {
            email = UniqueEmail(),
            password = "Pass123!Aa",
            firstName = "Test",
            lastName = "User",
            phoneNumber = UniquePhone(),
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private static async Task<string> CreateShopAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name = $"Shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
            gstNumber = TestTaxProfile.NewGstin(),
            taxProfile = TestTaxProfile.Regular,
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private static async Task<Guid> CreateSupplierAsync(HttpClient client, string token, string name)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/suppliers");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name,
            address = "42 MG Road",
            city = "Bengaluru",
            stateCode = "29",
            pin = "560001",
            isActive = true,
            isPreferred = false,
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("supplierId").GetGuid();
    }

    private async Task<(HttpClient Client, Guid Supplier, Guid Receipt, Guid Batch)> SetupAsync(
        decimal cost = 1000m,
        DateTimeOffset? performedAt = null,
        DateOnly? expiryDate = null)
    {
        var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var supplier = await CreateSupplierAsync(client, token, "Return supplier");
        var barcode = $"SR-{Guid.NewGuid():N}";
        var inbound = await client.PostAsJsonAsync(
            "/api/inventory/inbound",
            new
            {
                itemName = "Return item",
                barcode,
                hsnCode = "1006",
                uom = "pcs",
                batchNumber = $"B-{Guid.NewGuid():N}",
                quantity = 10,
                totalPurchaseCost = cost,
                performedAt,
                expiryDate,
                mrp = 150,
                salesPrice = 120,
                supplierId = supplier
            });
        inbound.EnsureSuccessStatusCode();
        var b = await inbound.Content.ReadFromJsonAsync<JsonElement>();
        var itemId = b.GetProperty("itemId").GetGuid();
        var batch = b.GetProperty("inventoryBatchId").GetGuid();
        (await client.PatchAsJsonAsync(
            $"/api/items/{itemId}",
            new
            {
                name = "Return item",
                barcode,
                description = (string?)null,
                uom = "pcs",
                hsnCode = "1006",
                defaultTaxRatePercent = 0m,
                supplyClass = "Exempt"
            })).EnsureSuccessStatusCode();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var receipt = await db.PurchaseReceiptValues.SingleAsync(x => x.InventoryBatchId == batch);
        return (client, supplier, receipt.Id, batch);
    }
    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    [Fact]
    public async Task Quarantine_RestrictsSupplierShipment_AndBlocksReceiptReversalAfterDisposal()
    {
        var x = await SetupAsync(expiryDate: BusinessDates.Today.AddDays(-1));
        using var client = x.Client;
        Guid root;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await QuarantineFixture.SeedAsync(db, x.Batch, 3m);
            root = await db.BatchDispositionChanges.Where(
                c => c.InventoryBatchId == x.Batch && c.RootChangeId == null).Select(c => c.Id).SingleAsync();
        }
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(7m, detail.GetProperty("returnableQuantity").GetDecimal());
        using (var excessive = await client.PostAsJsonAsync(
            "/api/supplier-returns",
            Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString(), 8m, 0)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, excessive.StatusCode);
        }

        await JsonAsync(
            await client.PostAsJsonAsync(
                "/api/supplier-returns",
                Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString(), 7m, 0)));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var b = await db.InventoryBatches.SingleAsync(c => c.Id == x.Batch);
            Assert.Equal((3m, 3m), (b.Quantity, b.QuarantinedQuantity));
            await JsonAsync(await client.PostAsJsonAsync($"/api/inventory/batches/{b.Id}/dispositions", new
            {
                operationKey = Guid.NewGuid().ToString(),
                expectedVersion = b.Version,
                quarantineChangeId = root,
                action = "Dispose",
                quantity = 3m,
                reason = "Expired recovered goods"
            }));
        }
        detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        using var refused = await client.PostAsJsonAsync($"/api/purchase-receipts/{x.Receipt}/reversal", new
        {
            operationKey = Guid.NewGuid().ToString(),
            reason = "Reverse source receipt",
            expectedReceiptVersion = detail.GetProperty("receiptVersion").GetUInt32(),
            expectedBatchVersion = detail.GetProperty("batchVersion").GetUInt32()
        });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("PurchaseReceipt.QuarantineHistory", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using var voided = await client.PostAsJsonAsync($"/api/inventory/batches/{x.Batch}/void", new { });
        Assert.Equal(HttpStatusCode.Conflict, voided.StatusCode);
        Assert.Contains("PurchaseReceipt.QuarantineHistory", await voided.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await QuarantineReconciliation.AssertReconciledAsync(_factory.MigratorConnectionString);
    }

    [Fact]
    public async Task ReturnHistory_PagesAndSearchesMatchingRowsAcrossTheShop()
    {
        var source = await SetupAsync();
        using var client = source.Client;
        for (var index = 0; index < 3; index++)
        {
            var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{source.Receipt}"));
            var shipment = Shipment(detail, source.Supplier, source.Receipt, Guid.NewGuid().ToString(), 1m, 0m);
            await JsonAsync(await client.PostAsJsonAsync("/api/supplier-returns", shipment));
        }

        var query = $"supplierId={source.Supplier}&status=PendingSupplierCredit&pageSize=2&search=RETURN%20ITEM";
        var first = await JsonAsync(await client.GetAsync($"/api/supplier-returns/page?{query}"));
        var second = await JsonAsync(await client.GetAsync($"/api/supplier-returns/page?{query}&page=2"));
        Assert.Equal(3, first.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, first.GetProperty("items").GetArrayLength());
        Assert.Equal(2, second.GetProperty("pageNumber").GetInt32());
        var older = Assert.Single(second.GetProperty("items").EnumerateArray());
        Assert.DoesNotContain(first.GetProperty("items").EnumerateArray(), row =>
            row.GetProperty("returnId").GetGuid() == older.GetProperty("returnId").GetGuid());

        var literal = await JsonAsync(await client.GetAsync("/api/supplier-returns/page?search=%25"));
        Assert.Equal(0, literal.GetProperty("totalCount").GetInt32());
        var legacy = await JsonAsync(await client.GetAsync("/api/supplier-returns?page=2&pageSize=2"));
        Assert.Single(legacy.EnumerateArray());
    }

    [Fact]
    public async Task PendingThenAccepted_OneCreditOnAcceptanceDate()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var key = Guid.NewGuid().ToString();
        var payload = new
        {
            operationKey = key,
            supplierId = x.Supplier,
            reason = "Damaged packaging",
            creditAccepted = false,
            lines = new[] {
            new {
            receiptValueId = x.Receipt,
            expectedReceiptVersion = detail.GetProperty(
            "receiptVersion").GetUInt32(), expectedBatchVersion = detail.GetProperty(
                "batchVersion").GetUInt32(), quantity = 3, proposedCreditAmount = 300 } }
        };
        var shipped = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-returns", payload));
        var id = shipped.GetProperty("returnId").GetGuid();
        Assert.Equal("PendingSupplierCredit", shipped.GetProperty("status").GetString());
        var replay = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-returns", payload));
        Assert.Equal(id, replay.GetProperty("returnId").GetGuid());
        var after = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(7, after.GetProperty("availableQuantity").GetDecimal());
        Assert.Equal(10, after.GetProperty("receivedQuantity").GetDecimal());
        Assert.Equal(7, after.GetProperty("netRetainedQuantity").GetDecimal());
        Assert.Equal(1000, after.GetProperty("netPayableAmount").GetDecimal());
        var credit = new
        {
            operationKey = Guid.NewGuid().ToString(),
            expectedVersion = shipped.GetProperty(
            "version").GetUInt32(),
            reason = "Supplier agreed",
            lines = new[] { new { returnLineId = shipped.GetProperty(
                "lines")[0].GetProperty("returnLineId").GetGuid(), acceptedAmount = 300 } }
        };
        var accepted = await JsonAsync(await client.PostAsJsonAsync($"/api/supplier-returns/{id}/credit", credit));
        Assert.Equal("CreditAccepted", accepted.GetProperty("status").GetString());
        after = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(700, after.GetProperty("netPayableAmount").GetDecimal());
        Assert.Equal(7, after.GetProperty("availableQuantity").GetDecimal());
    }
    [Fact]
    public async Task UnsoldUnallocatedReceipt_ReversesExactEffectiveTotal()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var payload = new
        {
            operationKey = Guid.NewGuid().ToString(),
            reason = "Wrong receipt",
            expectedReceiptVersion = detail.GetProperty(
            "receiptVersion").GetUInt32(),
            expectedBatchVersion = detail.GetProperty("batchVersion").GetUInt32()
        };
        var reversed = await JsonAsync(await client.PostAsJsonAsync($"/api/purchase-receipts/{x.Receipt}/reversal", payload));
        Assert.Equal(1000, reversed.GetProperty("lots")[0].GetProperty("effectiveAmount").GetDecimal());
        var after = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(0, after.GetProperty("availableQuantity").GetDecimal());
        Assert.Equal(0, after.GetProperty("netRetainedQuantity").GetDecimal());
        Assert.Equal(0, after.GetProperty("netPayableAmount").GetDecimal());
        Assert.Equal(0, after.GetProperty("outstandingAmount").GetDecimal());
        Assert.Equal(1000, after.GetProperty("effectiveTotalCost").GetDecimal());
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static object Shipment(
        JsonElement detail,
        Guid supplier,
        Guid receipt,
        string key,
        decimal quantity = 3m,
        decimal credit = 300m,
        bool accepted = false) => new
#pragma warning restore IB1004
        {
            operationKey = key,
            supplierId = supplier,
            reason = "Damaged goods",
            creditAccepted = accepted,
            lines = new[] {
            new {
            receiptValueId = receipt,
            expectedReceiptVersion = detail.GetProperty(
            "receiptVersion").GetUInt32(), expectedBatchVersion = detail.GetProperty(
                "batchVersion").GetUInt32(), quantity, proposedCreditAmount = credit } }
        };
}
