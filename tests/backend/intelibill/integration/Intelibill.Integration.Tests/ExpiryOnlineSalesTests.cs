using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Expiry;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Services.Expiry;
using Intelibill.Infrastructure.Services.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class ExpiryOnlineSalesTests : IAsyncLifetime, IDisposable
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly TestTime _time = new();
    private readonly SaleBarrier _barrier = new();
    private readonly ProjectionReadBarrier _projectionRead = new();
    public ExpiryOnlineSalesTests(PostgreSqlTestFixture fixture)
    {
        _factory = new(fixture, services =>
        {
            services.RemoveAll<IBusinessClock>();
            services.AddSingleton<IBusinessClock>(new BusinessClock(_time));
            services.AddScoped<IInterceptor>(
                sp => new ProjectionReadInterceptor(sp.GetRequiredService<IHttpContextAccessor>(), _projectionRead));
            services.RemoveAll<IExpiryPolicyFence>();
            services.AddScoped<IExpiryPolicyFence>(
                sp => new BarrierFence(
                    new ExpiryPolicyFence(sp.GetRequiredService<ApplicationDbContext>()),
                    sp.GetRequiredService<IHttpContextAccessor>(),
                    _barrier));
        });
    }
    public ValueTask InitializeAsync() => _factory.InitializeAsync();
    public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    public void Dispose() { _factory.Dispose(); GC.SuppressFinalize(this); }
    private sealed class TestTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.Parse(
            "2026-10-21T18:29:59Z",
            global::System.Globalization.CultureInfo.InvariantCulture);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class SaleBarrier
    {
        public bool Enabled { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Acquired { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private sealed class BarrierFence(IExpiryPolicyFence inner, IHttpContextAccessor context, SaleBarrier barrier) : IExpiryPolicyFence
    {
        public async Task<ErrorOr<Success>> AcquireAsync(Guid shopId, bool exclusive, CancellationToken ct)
        {
            var sale = barrier.Enabled && !exclusive && context.HttpContext?.Request.Path == "/api/sales";
            if (sale)
            {
                barrier.Entered.TrySetResult();
            }

            var result = await inner.AcquireAsync(shopId, exclusive, ct);
            if (sale && !result.IsError)
            { barrier.Acquired.TrySetResult(); await barrier.Release.Task.WaitAsync(ct); }
            return result;
        }
    }
    private sealed class ProjectionReadBarrier
    {
        public bool Enabled { get; set; }
        public int Paused;
        public TaskCompletionSource Read { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private sealed class ProjectionReadInterceptor(IHttpContextAccessor context, ProjectionReadBarrier barrier) : DbCommandInterceptor
    {
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            var path = context.HttpContext?.Request.Path.Value;
            if (barrier.Enabled
                && path is "/api/sales/preview" or "/api/inventory/batches"
                    && command.CommandText.Contains("inventory_batches", StringComparison.Ordinal)
                && Interlocked.CompareExchange(ref barrier.Paused, 1, 0) == 0)
            {
                // The SELECT has its PostgreSQL snapshot, but EF has not consumed its batch facts yet.
                barrier.Read.TrySetResult();
                await barrier.Release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }
    private async Task<(HttpClient Client, Guid Shop, Guid Actor)> Shop()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var enrolled = await client.EnrollAsync(
            new
            {
                email = $"expiry-online-{Guid.NewGuid():N}@example.test",
                password = "Pass123!Aa",
                firstName = "Expiry",
                lastName = "Owner"
            });
        Assert.True(enrolled.IsSuccessStatusCode, await enrolled.Content.ReadAsStringAsync());
        var auth = await enrolled.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("accessToken").GetString());
        using var created = await client.PostAsJsonAsync(
            "/api/shops",
            new
            {
                name = "Expiry online",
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
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        var shop = await created.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", shop.GetProperty("accessToken").GetString());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var shopId = await db.Shops.Where(
            x => x.Name == "Expiry online").OrderByDescending(x => x.CreatedAt).Select(x => x.Id).FirstAsync();
        var actor = await db.ShopMemberships.Where(x => x.ShopId == shopId && x.Role == ShopRole.Owner).Select(x => x.UserId).SingleAsync();
        return (client, shopId, actor);
    }
    private static object Intake(string barcode, string number, DateOnly? expiry, DateOnly? manufacturing = null) => new
    {
        itemName = $"Expiry item {barcode}",
        barcode,
        uom = "pcs",
        batchNumber = number,
        quantity = 10m,
        totalPurchaseCost = 10m,
        mrp = 2m,
        salesPrice = 2m,
        taxRatePercent = 0m,
        taxIncluded = false,
        purchaseTaxIncluded = false,
        expiryDate = expiry,
        manufacturingDate = manufacturing,
    };
    private static async Task<Guid> Receive(HttpClient client, string barcode, DateOnly? expiry, string number = "lot")
    {
        using var response = await client.PostAsJsonAsync("/api/inventory/inbound", Intake(barcode, number, expiry));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("inventoryBatchId").GetGuid();
    }
    private static async Task Policy(HttpClient client, string mode, bool required = false, bool overrides = false, long expected = 1)
    {
        using var result = await client.PutAsJsonAsync(
            "/api/expiry-policies",
            new
            {
                expectedCatalogVersion = expected,
                policy = new
                {
                    mode,
                    expiryRequired = required,
                    sellThroughExpiryDate = true,
                    warningDays = 7,
                    overrideAllowed = overrides
                },
                reason = "verify selling policy"
            });
        Assert.True(result.IsSuccessStatusCode, await result.Content.ReadAsStringAsync());
    }
    private static object Line(
        Guid batch,
        string barcode,
        decimal quantity = 1) => new
        {
            inventoryBatchId = batch,
            barcode,
            batchNumber = "lot",
            itemName = $"Expiry item {barcode}",
            quantity,
            costPrice = 1,
            salesPrice = 2,
            mrp = 2,
            taxRatePercent = 0,
            isPriceIncludingTax = false,
            itemDiscount = new
            {
                type = "None",
                value = 0
            }
        };
    private static object Sale(
        Guid batch,
        string barcode,
        string? key = null,
        object? approvals = null,
        int duplicate = 1) => new
        {
            idempotencyKey = key ?? Guid.NewGuid().ToString(),
            paymentMethod = "Cash",
            paidAmount = 2 * duplicate,
            dueAmount = 0,
            items = Enumerable.Range(
            0,
            duplicate).Select(_ => Line(batch, barcode)).ToArray(),
            expiryApprovals = approvals
        };
    private async Task<(int Sales, int Sequences, int Stock, int Ledger, int Till, decimal Quantity, decimal AggregateQuantity)> Facts(
        Guid shopId,
        Guid batchId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (await db.Sales.CountAsync(
            x => x.ShopId == shopId), await db.InvoiceSequences.Where(x => x.ShopId == shopId).SumAsync(x => (int?)x.NextNumber) ?? 0,
            await db.StockTransactions.CountAsync(
                x => x.ShopId == shopId), await db.CustomerLedgerEntries.CountAsync(x => x.ShopId == shopId),
            await db.Set<TillSourceRecord>().CountAsync(
                x => x.ShopId == shopId), await db.InventoryBatches.Where(
                    x => x.Id == batchId).Select(
                        x => x.Quantity).SingleAsync(), await db.Inventory.Where(x => x.ShopId == shopId).SumAsync(x => x.Quantity));
    }
    private async Task LoginAgain(HttpClient client, Guid actor, Guid shopId)
    {
        using var scope = _factory.Services.CreateScope();
        var email = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.Where(
            x => x.Id == actor).Select(x => x.Email).SingleAsync();
        using var signed = await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = "Pass123!Aa" });
        Assert.True(signed.IsSuccessStatusCode, await signed.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            (await signed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString());
        using var switched = await client.PostAsJsonAsync("/api/shops/switch", new { shopId });
        Assert.True(switched.IsSuccessStatusCode, await switched.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            (await switched.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString());
    }
}
