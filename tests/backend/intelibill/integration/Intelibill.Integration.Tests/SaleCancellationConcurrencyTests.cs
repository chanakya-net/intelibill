using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Intelibill.Application.Common.Time;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Intelibill.Infrastructure.Options;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
[Collection("Integration Tests")]
public sealed partial class SaleCancellationConcurrencyTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
#pragma warning restore CA1506
{
    private readonly ApiWebApplicationFactory factory = new(fixture, services =>
    {
        services.AddSingleton<SaleReturnConcurrencyTests.SaveBarrier>();
        services.AddScoped<UnitOfWork>();
        services.AddScoped<IUnitOfWork>(
            sp => new BarrierUnitOfWork(
                sp.GetRequiredService<UnitOfWork>(),
                sp.GetRequiredService<ApplicationDbContext>(),
                sp.GetRequiredService<SaleReturnConcurrencyTests.SaveBarrier>()));
        services.RemoveAll<IBusinessClock>();
        services.AddSingleton<SettableClock>();
        services.AddSingleton<IBusinessClock>(
            sp => new Intelibill.Infrastructure.Services.Time.BusinessClock(sp.GetRequiredService<SettableClock>()));
    });
    private sealed class SettableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    public ValueTask InitializeAsync() => factory.InitializeAsync();
    public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    public void Dispose() { factory.Dispose(); GC.SuppressFinalize(this); }

    private sealed record Seed(HttpClient Client, Guid ShopId, Guid ActorId, Sale Sale, Guid BatchId, Guid CustomerId);
    private async Task<Seed> SeedAsync(
        decimal paid = 200m,
        PaymentMethod method = PaymentMethod.Cash,
        bool split = false,
        decimal cost = 60m,
        decimal quantity = 2m)
    {
        var (client, actor, shop) = await EnrollCancellationOwnerAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var customer = Customer.Create(shop, "Buyer", Guid.NewGuid().ToString("N")[..10], null);
        var item = Item.Create(shop, "Sugar", null, "kg", Guid.NewGuid().ToString("N"), true, actor);
        var batch = InventoryBatch.Create(shop, item.Id, "LOT", 8m, cost, 100m, 100m, 0m, false, null, null, null, actor).Value;
        var stock = Inventory.Create(shop, item.Id, 8m, 0m, 100m, actor).Value;
        var now = factory.Services.GetRequiredService<IBusinessClock>().UtcNow;
        var total = quantity * 100m;
        SaleLineInput Line(
            decimal q) => new(
                shop,
                SaleLineType.Goods,
                item.Id,
                batch.Id,
                null,
                "Frozen sugar",
                "SUGAR",
                q,
                cost,
                100m,
                100m,
                0m,
                false,
                false);
        var sale = Sale.Record(
            shop,
            actor,
            Guid.NewGuid().ToString("N"),
            "HASH",
            "A/2627/000001",
            split ? [Line(1m), Line(1m)] : [Line(quantity)],
            customer.Id,
            "Buyer",
            null,
            method,
            paid,
            total - paid,
            now,
            BusinessDay.InDefaultZone(now)).Value;
        SaleCancellationTests.AttachFrozenReceipt(sale, now, total);
        db.AddRange(customer, item, batch, stock, sale);
        if (paid < total)
        {
            db.Add(
                CustomerLedgerEntry.Create(
                    shop,
                    customer.Id,
                    sale.Id,
                    CustomerLedgerEntryType.SaleDue,
                    total - paid,
                    sale.BusinessDate,
                    null,
                    actor).Value);
        }

        await db.SaveChangesAsync();
        var rollout = factory.Services.GetRequiredService<IOptionsMonitor<SaleCancellationOptions>>().CurrentValue;
        rollout.Enabled = true;
        rollout.AllowedShopIds = [shop];
        return new(client, shop, actor, sale, batch.Id, customer.Id);
    }

    private async Task<(HttpClient client, Guid actor, Guid shop)> EnrollCancellationOwnerAsync()
    {
        var client = factory.CreateClient(new() { BaseAddress = new("https://localhost") });
        var registration = await client.EnrollAsync(
            new
            {
                email = $"cancel-{Guid.NewGuid():N}@test.com",
                password = "Pass123!Aa",
                firstName = "Cancel",
                lastName = "Owner",
                phoneNumber = $"+91{Random.Shared.NextInt64(1000000000, 9999999999)}"
            });
        registration.EnsureSuccessStatusCode();
        var token = (await registration.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var create = await client.PostAsJsonAsync(
            "/api/shops",
            new { name = "Cancellation shop", address = "Address", city = "City", state = "Karnataka", pincode = "560001" });
        create.EnsureSuccessStatusCode();
        token = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        var actor = Guid.Parse(jwt.Subject);
        var shop = Guid.Parse(jwt.Claims.Single(x => x.Type == "active_shop_id").Value);
        return (client, actor, shop);
    }
    private static object Request(
        Seed s,
        string key = "cancel-key",
        uint? version = null,
        bool goods = true,
        bool? cash = null,
        string reason = "Mistaken entry") => new
        {
            operationKey = key,
            expectedVersion = version ?? s.Sale.Version,
            reason,
            goodsRecoveredConfirmed = goods,
            cashRefundConfirmed = cash ?? s.Sale.PaidAmount > 0m
        };


    private static Task<HttpResponseMessage> CancelAsync(Seed s, string key = "cancel-key") =>
        s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s, key));
    private static Task<HttpResponseMessage> ReturnAsync(Seed s) => s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/returns", new
    {
        payoutDestination = (int)ReturnPayoutDestination.Refund,
        notes = "Goods returned",
        items = new[] { new { saleItemId = s.Sale.Items[
            0].Id, quantity = 2m, lineType = (int)SaleLineType.Goods, condition = (int)SaleReturnCondition.Restockable } }
    });
    private static Task<HttpResponseMessage> CollectAsync(
        Seed s,
        bool allocated) => s.Client.PostAsJsonAsync($"/api/customers/{s.CustomerId}/payments", new
        {
            operationKey = "collect-key",
            amount = 20m,
            paymentDate = s.Sale.BusinessDate,
            method = "Cash",
            allocations = allocated ? new[] { new { targetId = s.Sale.Id, amount = 20m } } : []
        });
    private static bool Cancelling(ChangeTracker t) => t.Entries<SaleCancellation>().Any(e => e.State == EntityState.Added);
    private static bool Returning(ChangeTracker t) => t.Entries<SaleReturn>().Any(e => e.State == EntityState.Added);
    private static bool Collecting(ChangeTracker t) => t.Entries<PaymentReceipt>().Any(e => e.State == EntityState.Added);

    private SaleReturnConcurrencyTests.SaveBarrier Barrier => factory.Services.GetRequiredService<SaleReturnConcurrencyTests.SaveBarrier>();
}
