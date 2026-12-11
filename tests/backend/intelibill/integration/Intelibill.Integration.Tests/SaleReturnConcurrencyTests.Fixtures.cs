using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class SaleReturnConcurrencyTests
{
    /// <summary>
    /// One-shot hold at <see cref="IUnitOfWork.SaveChangesAsync"/> for the first save whose pending
    /// changes match; every later save passes straight through.
    /// </summary>
    internal sealed class SaveBarrier
    {
        private readonly Lock _gate = new();
        private Pause? _armed;

        public Pause Hold(Func<ChangeTracker, bool> when)
        {
            lock (_gate)
            {
                return _armed = new Pause(when);
            }
        }

        public Task ArriveAsync(ChangeTracker tracker)
        {
            Pause? pause;
            lock (_gate)
            {
                pause = _armed;
                if (pause is null || !pause.When(tracker))
                {
                    return Task.CompletedTask;
                }

                _armed = null;
            }

            pause.Reached.TrySetResult();
            return pause.WaitAsync();
        }
    }

    internal sealed class Pause(Func<ChangeTracker, bool> when)
    {
        public Func<ChangeTracker, bool> When { get; } = when;

        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => Released.TrySetResult();

        internal Task WaitAsync() => Released.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private sealed class BarrierUnitOfWork(UnitOfWork inner, ApplicationDbContext db, SaveBarrier barrier) : IUnitOfWork
    {
        public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            db.ChangeTracker.DetectChanges();
            await barrier.ArriveAsync(db.ChangeTracker);
            return await inner.SaveChangesAsync(cancellationToken);
        }

        public Task<int> SaveChangesAndCommitAsync(CancellationToken cancellationToken = default) =>
            inner.SaveChangesAndCommitAsync(cancellationToken);

        public void ClearChanges() => inner.ClearChanges();

        public Task BeginTransactionAsync(CancellationToken cancellationToken = default) => inner.BeginTransactionAsync(cancellationToken);

        public bool HasActiveTransaction => inner.HasActiveTransaction;

        public Task CommitTransactionAsync(
            CancellationToken cancellationToken = default) => inner.CommitTransactionAsync(cancellationToken);

        public Task RollbackTransactionAsync(
            CancellationToken cancellationToken = default) => inner.RollbackTransactionAsync(cancellationToken);

        public Task CreateSavepointAsync(
            string name,
            CancellationToken cancellationToken = default) => inner.CreateSavepointAsync(name, cancellationToken);

        public Task RollbackToSavepointAsync(
            string name,
            CancellationToken cancellationToken = default) => inner.RollbackToSavepointAsync(name, cancellationToken);

        public Task ReleaseSavepointAsync(
            string name,
            CancellationToken cancellationToken = default) => inner.ReleaseSavepointAsync(name, cancellationToken);

        public bool IsConcurrencyConflict(Exception exception) => inner.IsConcurrencyConflict(exception);

        public bool IsUniqueViolation(Exception exception, string constraintName) =>
            inner.IsUniqueViolation(exception, constraintName);
        public bool IsWriteFailure(Exception exception) => inner.IsWriteFailure(exception);

        public IReadOnlyList<object> ConflictedEntities(Exception exception) => inner.ConflictedEntities(exception);

        public Task ReloadConflictedEntitiesAsync(Exception exception, CancellationToken cancellationToken = default) =>
            inner.ReloadConflictedEntitiesAsync(exception, cancellationToken);
    }

    // ── Seeding ─────────────────────────────────────────────────────────────────

    private sealed record Shop(HttpClient Client, string Token) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

    private sealed record SoldSale(Guid SaleId, Guid GoodsLineId, Guid ServiceLineId, Guid BatchId, Guid ItemId, decimal StockAfterSale);

    private sealed record IssuedCreditNote(Guid ReturnId, string Code, Guid ServiceId);

    private async Task<Shop> OpenShopAsync()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

        var enrolled = await client.EnrollAsync(new
        {
            email = $"returns-{Guid.NewGuid():N}@test.com",
            password = "Pass123!Aa",
            firstName = "Return",
            lastName = "Owner",
        });
        enrolled.EnsureSuccessStatusCode();
        var token = (await enrolled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;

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
        using var created = await client.SendAsync(request);
        created.EnsureSuccessStatusCode();
        var shopToken = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        return new Shop(client, shopToken);
    }

    private static async Task<HttpResponseMessage> SendAsync(Shop shop, HttpMethod method, string path, object body)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", shop.Token);
        request.Content = JsonContent.Create(body);
        return await shop.Client.SendAsync(request);
    }

    private static async Task<(Guid ItemId, Guid BatchId, string Barcode)> AddStockAsync(Shop shop)
    {
        var barcode = $"RET-{Guid.NewGuid():N}";
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/inventory/inbound", new
        {
            itemName = "Return Item",
            barcode,
            itemDescription = (string?)null,
            hsnCode = "1006",
            uom = "pcs",
            batchNumber = "B-001",
            quantity = 10m,
            totalPurchaseCost = 800m,
            mrp = 120m,
            salesPrice = 100m,
            taxRatePercent = 18m,
            taxIncluded = false,
            purchaseTaxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId = (Guid?)null,
            referenceNumber = (string?)null,
            notes = (string?)null,
            performedAt = (DateTimeOffset?)null,
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("itemId").GetGuid(), body.GetProperty("inventoryBatchId").GetGuid(), barcode);
    }

    private static async Task<Guid> AddServiceAsync(Shop shop)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/services", new
        {
            name = $"Service {Guid.NewGuid():N}"[..20],
            description = "Return test service",
            price = 100m,
            hsnCode = "9987",
            taxRatePercent = 18m,
            taxIncluded = false,
            isActive = true,
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("serviceId").GetGuid();
    }

    private static object GoodsSaleLine(string barcode, Guid batchId) => new
    {
        barcode,
        batchNumber = "B-001",
        itemName = "Return Item",
        quantity = 1m,
        costPrice = 80m,
        salesPrice = 100m,
        mrp = 120m,
        taxRatePercent = 18m,
        isPriceIncludingTax = false,
        inventoryBatchId = batchId,
    };

    private static object ServiceSaleLine(Guid serviceId) => new
    {
        barcode = "SVC-RET",
        batchNumber = string.Empty,
        itemName = "Return Service",
        quantity = 1m,
        costPrice = 0m,
        salesPrice = 100m,
        mrp = 0m,
        taxRatePercent = 18m,
        isPriceIncludingTax = false,
        inventoryBatchId = Guid.Empty,
        lineType = "Service",
        serviceId,
    };

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private async Task<SoldSale> SellAsync(
        Shop shop,
        object[] lines,
        decimal total,
        Guid? customerId = null,
        Guid? batchId = null,
        Guid? itemId = null,
        bool paidInFull = false)
#pragma warning restore IB1004
    {
        var onCredit = customerId.HasValue && !paidInFull;
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/sales", new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId,
            customerName = customerId.HasValue ? "Due Customer" : "Walk-in Customer",
            customerPhone = customerId.HasValue ? "+919812345678" : "+919876543210",
            paymentMethod = onCredit ? (int)PaymentMethod.Credit : (int)PaymentMethod.Cash,
            paidAmount = onCredit ? 0m : total,
            dueAmount = onCredit ? total : 0m,
            items = lines,
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, content);
        var saleId = JsonSerializer.Deserialize<JsonElement>(content).GetProperty("saleId").GetGuid();

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var items = await db.SaleItems.Where(i => i.SaleId == saleId).ToListAsync();
        var goods = items.SingleOrDefault(i => i.LineType == SaleLineType.Goods);
        var service = items.SingleOrDefault(i => i.LineType == SaleLineType.Service);
        var stock = batchId.HasValue
            ? await db.InventoryBatches.Where(b => b.Id == batchId).Select(b => b.Quantity).SingleAsync()
            : 0m;
        return new SoldSale(saleId, goods?.Id ?? Guid.Empty, service?.Id ?? Guid.Empty, batchId ?? Guid.Empty, itemId ?? Guid.Empty, stock);
    }

    private async Task<SoldSale> SellGoodsAsync(Shop shop)
    {
        var (itemId, batchId, barcode) = await AddStockAsync(shop);
        return await SellAsync(shop, [GoodsSaleLine(barcode, batchId)], 118m, batchId: batchId, itemId: itemId);
    }

    private async Task<SoldSale> SellServiceAsync(Shop shop) =>
        await SellAsync(shop, [ServiceSaleLine(await AddServiceAsync(shop))], 118m);

    private async Task<SoldSale> SellGoodsAndServiceAsync(Shop shop)
    {
        var (itemId, batchId, barcode) = await AddStockAsync(shop);
        var serviceId = await AddServiceAsync(shop);
        return await SellAsync(shop, [GoodsSaleLine(barcode, batchId), ServiceSaleLine(serviceId)], 236m, batchId: batchId, itemId: itemId);
    }

    private static async Task<Guid> AddCustomerAsync(Shop shop)
    {
        using var customer = await SendAsync(shop, HttpMethod.Post, "/api/customers", new
        {
            name = "Due Customer",
            phoneNumber = "+919812345678",
            address = (string?)null,
            isActive = true,
            creditLimit = 1_000_000m,
            creditPolicyMode = "Enforced",
        });
        customer.EnsureSuccessStatusCode();
        return (await customer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("customerId").GetGuid();
    }

    private async Task<SoldSale> SellServiceOnCreditAsync(Shop shop) =>
        await SellAsync(shop, [ServiceSaleLine(await AddServiceAsync(shop))], 118m, await AddCustomerAsync(shop));

    private async Task<IssuedCreditNote> IssueCreditNoteAsync(Shop shop)
    {
        var sale = await SellServiceAsync(shop);
        using var response = await SendAsync(shop, HttpMethod.Post, $"/api/sales/{sale.SaleId}/returns", new
        {
            payoutDestination = (int)ReturnPayoutDestination.CreditNote,
            notes = "Store credit",
            creditNoteReason = "Store credit",
            items = new[] { ServiceLine(sale.ServiceLineId) },
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);

        var returnId = await SingleReturnIdAsync(sale.SaleId);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var code = await db.CreditNotes.Where(c => c.SaleReturnId == returnId).Select(c => c.Code).SingleAsync();
        return new IssuedCreditNote(returnId, code, await AddServiceAsync(shop));
    }

    // ── Requests ────────────────────────────────────────────────────────────────

    private static object ServiceLine(Guid saleItemId) => new
    {
        saleItemId,
        quantity = 1m,
        lineType = (int)SaleLineType.Service,
        condition = (int?)null,
        approvedRefundAmount = 118m,
        notes = (string?)null,
    };

    private static object GoodsLine(Guid saleItemId, SaleReturnCondition condition) => new
    {
        saleItemId,
        quantity = 1m,
        lineType = (int)SaleLineType.Goods,
        condition = (int)condition,
        approvedRefundAmount = 118m,
        notes = condition == SaleReturnCondition.Wastage ? "Damaged on return" : null,
    };

    private static Task<HttpResponseMessage> RecordReturnAsync(Shop shop, Guid saleId, params object[] lines) =>
        SendAsync(shop, HttpMethod.Post, $"/api/sales/{saleId}/returns", new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Concurrent return",
            items = lines,
        });

    private static Task<HttpResponseMessage> VoidReturnAsync(Shop shop, Guid returnId) =>
        SendAsync(shop, HttpMethod.Post, $"/api/sales/returns/{returnId}/void", new { reason = "Recorded twice" });

    private static Task<HttpResponseMessage> RedeemAsync(Shop shop, IssuedCreditNote note) =>
        SendAsync(shop, HttpMethod.Post, "/api/sales", new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Credit Customer",
            customerPhone = "+919876543299",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 18m,
            dueAmount = 0m,
            creditNoteAppliedAmount = 100m,
            creditNoteRedemptions = new[] { new { code = note.Code, amount = 100m } },
            items = new[] { ServiceSaleLine(note.ServiceId) },
        });

    // ── Independent reads ───────────────────────────────────────────────────────

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {content}");
        Assert.Contains(code, content, StringComparison.Ordinal);
    }

    private async Task<T> QueryAsync<T>(Func<ApplicationDbContext, Task<T>> query)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private Task<decimal> ActiveReturnedQuantityAsync(Guid saleItemId) =>
        QueryAsync(db => (from line in db.SaleReturnItems
                          join r in db.SaleReturns on line.SaleReturnId equals r.Id
                          where line.SaleItemId == saleItemId && !r.IsVoided
                          select line.Quantity).SumAsync());

    private Task<decimal> ActiveRefundTotalAsync(Guid saleId) =>
        QueryAsync(db => db.SaleReturns.Where(r => r.SaleId == saleId && !r.IsVoided).SumAsync(r => r.TotalRefundAmount));

    private Task<Guid> SingleReturnIdAsync(Guid saleId) =>
        QueryAsync(db => db.SaleReturns.Where(r => r.SaleId == saleId).Select(r => r.Id).SingleAsync());

    private Task<decimal> BatchQuantityAsync(Guid batchId) =>
        QueryAsync(db => db.InventoryBatches.Where(b => b.Id == batchId).Select(b => b.Quantity).SingleAsync());

    private Task<decimal> InventoryQuantityAsync(Guid itemId) =>
        QueryAsync(db => db.Inventory.Where(i => i.ItemId == itemId).Select(i => i.Quantity).SingleAsync());

    private Task<int> ReturnMovementCountAsync(Guid batchId) =>
        QueryAsync(
            db => db.StockTransactions.CountAsync(t => t.InventoryBatchId == batchId && t.TransactionType == StockTransactionType.Ret));

    private Task<int> LedgerCountAsync(Guid saleId, CustomerLedgerEntryType type) =>
        QueryAsync(db => db.CustomerLedgerEntries.CountAsync(e => e.SaleId == saleId && e.EntryType == type));

    private async Task AssertNoVoidedRedeemedNoteAsync(string code)
    {
        var (isVoided, redemptions) = await QueryAsync(async db =>
        {
            var note = await db.CreditNotes.AsNoTracking().SingleAsync(c => c.Code == code);
            return (note.IsVoided, await db.CreditNoteRedemptions.CountAsync(r => r.CreditNoteId == note.Id));
        });

        Assert.False(isVoided && redemptions > 0, "A credit note was both voided and redeemed.");
        Assert.True(
            isVoided ^ (redemptions > 0),
            $"Exactly one of void or redemption must win (voided {isVoided}, redemptions {redemptions}).");
    }
}
