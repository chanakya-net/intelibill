using Intelibill.Domain.Entities;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class PaymentAllocationTests
{
    [Fact]
    public async Task ConcurrentCollections_CannotOverAllocate()
    {
        using var shop = await OpenShopAsync();
        var customerId = await AddCustomerAsync(shop);
        var saleId = await SellServiceOnCreditAsync(shop, customerId);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            using var client = await shop.CloneAsync(_factory);
            return await PayCustomerAsync(client, customerId, 100m, Allocate(saleId, 100m));
        })));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        var allocated = await QueryAsync(db => db.PaymentAllocations.Where(a => a.TargetId == saleId).SumAsync(a => a.Amount));
        Assert.Equal(100m, allocated);
        Assert.Equal(1, await CountAsync(db => db.PaymentReceipts.CountAsync(r => r.PartyId == customerId)));
        await AssertBalancesReconcileAsync(shop, customerId);
    }

    [Fact]
    public async Task PaymentVersusReturn_UsesCurrentOutstanding()
    {
        using var shop = await OpenShopAsync();
        var customerId = await AddCustomerAsync(shop);
        var settled = await SellServiceOnCreditAsync(shop, customerId);
        var open = await SellServiceOnCreditAsync(shop, customerId);

        // The first invoice is settled by an allocated payment: returning it cannot also cut the
        // account's debt, which belongs to the second invoice. The refund goes out instead.
        await AssertOkAsync(await PayCustomerAsync(shop, customerId, InvoiceTotal, Allocate(settled, InvoiceTotal)));
        await AssertOkAsync(await ReturnServiceAsync(shop, settled));

        var dueReduction = await QueryAsync(db => db.SaleReturns.Where(r => r.SaleId == settled).SumAsync(r => r.DueReductionAmount));
        Assert.Equal(0m, dueReduction);
        var account = await GetAccountAsync(shop, customerId);
        Assert.Equal(InvoiceTotal, account.GetProperty("outstandingDue").GetDecimal());
        Assert.Equal(InvoiceTotal, SaleOf(account, open).GetProperty("currentOutstandingAmount").GetDecimal());

        // Raced: a payment allocating the whole open invoice and a return of it. Whichever commits
        // first, the other sees what it left: the invoice is never reduced twice.
        var raced = await Task.WhenAll(
            Task.Run(async () =>
            {
                using var client = await shop.CloneAsync(_factory);
                return await PayCustomerAsync(client, customerId, InvoiceTotal, Allocate(open, InvoiceTotal));
            }),
            Task.Run(async () =>
            {
                using var client = await shop.CloneAsync(_factory);
                return await ReturnServiceAsync(client, open);
            }));
        Assert.Contains(raced, r => r.StatusCode == HttpStatusCode.OK);

        var returned = await QueryAsync(
            db => db.SaleReturns.Where(r => r.SaleId == open && !r.IsVoided).SumAsync(r => r.DueReductionAmount));
        var paidToInvoice = await QueryAsync(db => db.PaymentAllocations.Where(a => a.TargetId == open).SumAsync(a => a.Amount));
        Assert.True(returned + paidToInvoice <= InvoiceTotal, $"returned {returned} + allocated {paidToInvoice}");
        await AssertBalancesReconcileAsync(shop, customerId);
    }

    [Fact]
    public async Task PaymentWithoutAllocationOrTender_LeavesInvoiceDueButBalanceCorrect()
    {
        using var shop = await OpenShopAsync();
        var customerId = await AddCustomerAsync(shop);
        var saleId = await SellServiceOnCreditAsync(shop, customerId);

        // No tender recorded: the receipt says so instead of guessing cash.
        await AssertOkAsync(await PayCustomerAsync(shop, customerId, 50m));

        var receipt = await QueryAsync(db => db.PaymentReceipts.AsNoTracking().SingleAsync(r => r.PartyId == customerId));
        Assert.Equal(ReceiptTenderMethod.UnknownRecordedMethod, receipt.Method);
        var account = await GetAccountAsync(shop, customerId);
        Assert.Equal(68m, account.GetProperty("outstandingDue").GetDecimal());
        Assert.Equal(InvoiceTotal, SaleOf(account, saleId).GetProperty("currentOutstandingAmount").GetDecimal());
        Assert.Equal(50m, account.GetProperty("unallocatedCredit").GetDecimal());
        await AssertBalancesReconcileAsync(shop, customerId);
    }

    // ── Invariant ─────────────────────────────────────────────────────────────

    /// <summary>Ledger balance = Σ invoice outstanding − unallocated payment credit.</summary>
    private static async Task AssertBalancesReconcileAsync(Shop shop, Guid customerId)
    {
        var account = await GetAccountAsync(shop, customerId);
        var outstanding = account.GetProperty("sales").EnumerateArray().Sum(s => s.GetProperty("currentOutstandingAmount").GetDecimal());
        var credit = account.GetProperty("unallocatedCredit").GetDecimal();
        Assert.Equal(account.GetProperty("outstandingDue").GetDecimal(), outstanding - credit);
    }

    private sealed class Shop(HttpClient client, string token) : IDisposable
    {
        public HttpClient Client { get; } = client;
        public string Token { get; } = token;

        public Task<Shop> CloneAsync(ApiWebApplicationFactory factory) =>
            Task.FromResult(new Shop(factory.CreateClient(ClientOptions), Token));

        public void Dispose() => Client.Dispose();
    }

    private static object Allocate(Guid targetId, decimal amount) => new { targetId, amount };

    private async Task<Shop> OpenShopAsync()
    {
        var client = _factory.CreateClient(ClientOptions);
        var enrolled = await client.EnrollAsync(new
        {
            email = $"payments-{Guid.NewGuid():N}@test.com",
            password = "Pass123!Aa",
            firstName = "Pay",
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

    private static async Task<HttpResponseMessage> SendAsync(Shop shop, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", shop.Token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await shop.Client.SendAsync(request);
    }

    private static async Task<Guid> AddCustomerAsync(Shop shop)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/customers", new
        {
            name = "Credit Customer",
            phoneNumber = $"+9198{Random.Shared.Next(10_000_000, 99_999_999)}",
            address = (string?)null,
            isActive = true,
            creditLimit = 1_000_000m,
            creditPolicyMode = "Enforced",
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
        return JsonSerializer.Deserialize<JsonElement>(content).GetProperty("customerId").GetGuid();
    }

    private static async Task<Guid> AddSupplierAsync(Shop shop)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/suppliers", new
        {
            name = $"Supplier {Guid.NewGuid():N}"[..20],
            contactPersonName = (string?)null,
            contactPersonPhone = (string?)null,
            address = "42 MG Road",
            city = "Bengaluru",
            stateCode = "29",
            pin = "560001",
            isActive = true,
            isPreferred = false,
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
        var body = JsonSerializer.Deserialize<JsonElement>(content);
        return (body.TryGetProperty("supplierId", out var id) ? id : body.GetProperty("id")).GetGuid();
    }

    private async Task<Guid> ReceiveStockAsync(Shop shop, Guid supplierId, decimal totalCost)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/inventory/inbound", new
        {
            itemName = "Payable Item",
            barcode = $"PAY-{Guid.NewGuid():N}",
            itemDescription = (string?)null,
            hsnCode = (string?)null,
            uom = "pcs",
            batchNumber = "B-001",
            quantity = 10m,
            totalPurchaseCost = totalCost,
            mrp = 120m,
            salesPrice = 100m,
            taxRatePercent = 18m,
            taxIncluded = false,
            purchaseTaxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId,
            referenceNumber = (string?)null,
            notes = (string?)null,
            performedAt = (DateTimeOffset?)null,
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
        var batchId = JsonSerializer.Deserialize<JsonElement>(content).GetProperty("inventoryBatchId").GetGuid();
        return await QueryAsync(db => db.PurchaseReceiptValues.Where(r => r.InventoryBatchId == batchId).Select(r => r.Id).SingleAsync());
    }

    private static async Task<Guid> AddServiceAsync(Shop shop)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/services", new
        {
            name = $"Service {Guid.NewGuid():N}"[..20],
            description = "Payment test service",
            price = 100m,
            hsnCode = "9987",
            taxRatePercent = 18m,
            taxIncluded = false,
            isActive = true,
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("serviceId").GetGuid();
    }

    private static async Task<Guid> SellServiceOnCreditAsync(Shop shop, Guid customerId)
    {
        var serviceId = await AddServiceAsync(shop);
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/sales", new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId,
            customerName = "Credit Customer",
            customerPhone = "+919812345678",
            paymentMethod = (int)PaymentMethod.Credit,
            paidAmount = 0m,
            dueAmount = InvoiceTotal,
            items = new[]
            {
                new
                {
                    barcode = "SVC-PAY",
                    batchNumber = string.Empty,
                    itemName = "Payment Service",
                    quantity = 1m,
                    costPrice = 0m,
                    salesPrice = 100m,
                    mrp = 0m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = Guid.Empty,
                    lineType = "Service",
                    serviceId,
                },
            },
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, content);
        return JsonSerializer.Deserialize<JsonElement>(content).GetProperty("saleId").GetGuid();
    }

    private async Task<HttpResponseMessage> ReturnServiceAsync(Shop shop, Guid saleId)
    {
        var lineId = await QueryAsync(db => db.SaleItems.Where(i => i.SaleId == saleId).Select(i => i.Id).SingleAsync());
        return await SendAsync(shop, HttpMethod.Post, $"/api/sales/{saleId}/returns", new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Payment race return",
            items = new[]
            {
                new
                {
                    saleItemId = lineId,
                    quantity = 1m,
                    lineType = (int)SaleLineType.Service,
                    condition = (int?)null,
                    approvedRefundAmount = InvoiceTotal,
                    notes = (string?)null,
                },
            },
        });
    }

    private static Task<HttpResponseMessage> PayCustomerAsync(
        Shop shop,
        Guid customerId,
        decimal amount,
        params object[] allocations) =>
        PayCustomerAsync(shop, customerId, amount, allocations, method: null, reference: null);

    private static Task<HttpResponseMessage> PayCustomerAsync(
        Shop shop,
        Guid customerId,
        decimal amount,
        object allocation,
        string? method,
        string? reference = null) =>
        PayCustomerAsync(shop, customerId, amount, [allocation], method, reference);

    private static Task<HttpResponseMessage> PayCustomerAsync(
        Shop shop,
        Guid customerId,
        decimal amount,
        object[] allocations,
        string? method,
        string? reference) =>
        SendAsync(shop, HttpMethod.Post, $"/api/customers/{customerId}/payments", new
        {
            amount,
            paymentDate = Today,
            notes = "Collected",
            operationKey = $"pay-{Guid.NewGuid():N}",
            method,
            externalReference = reference,
            allocations,
        });

    private static Task<HttpResponseMessage> ReverseAsync(Shop shop, Guid receiptId, string reason, string key) =>
        SendAsync(shop, HttpMethod.Post, $"/api/payments/{receiptId}/reversal", new { reason, operationKey = key });

    private static async Task<JsonElement> GetAccountAsync(Shop shop, Guid customerId)
    {
        using var response = await SendAsync(shop, HttpMethod.Get, $"/api/customers/{customerId}/account");
        return await ReadAsync(response);
    }

    private static async Task<JsonElement> GetReceiptAsync(Shop shop, Guid receiptId)
    {
        using var response = await SendAsync(shop, HttpMethod.Get, $"/api/payments/{receiptId}");
        return await ReadAsync(response);
    }

    private static async Task<JsonElement> GetBalancesAsync(Shop shop, string partyType, Guid partyId)
    {
        using var response = await SendAsync(shop, HttpMethod.Get, $"/api/payments/balances?partyType={partyType}&partyId={partyId}");
        return await ReadAsync(response);
    }

    private static JsonElement SaleOf(JsonElement account, Guid saleId) =>
        account.GetProperty("sales").EnumerateArray().Single(s => s.GetProperty("saleId").GetGuid() == saleId);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {content}");
        return JsonSerializer.Deserialize<JsonElement>(content);
    }

    private static async Task AssertOkAsync(HttpResponseMessage response)
    {
        using (response)
        {
            await ReadAsync(response);
        }
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        using (response)
        {
            var content = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == status, $"{response.StatusCode}: {content}");
            Assert.Contains(code, content, StringComparison.Ordinal);
        }
    }

    private async Task<T> QueryAsync<T>(Func<ApplicationDbContext, Task<T>> query)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private Task<int> CountAsync(Func<ApplicationDbContext, Task<int>> query) => QueryAsync(query);
}
