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

public sealed partial class PurchaseCostLineageTests
{
    private async Task<decimal> SoldCostAsync(Guid saleId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (await db.Sales.Include(s => s.Items).SingleAsync(s => s.Id == saleId)).Items.Single().CostPrice;
    }

    private async Task AssertPayableAsync(Guid batchId, decimal expected)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var entries = await db.SupplierLedgerEntries.Where(e => e.BatchId == batchId).ToListAsync();
        Assert.Equal(expected, entries.Sum(e => e.Amount));
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    });

    private static HttpRequestMessage Authorized(HttpMethod method, string path, string token)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static async Task<string?> TitleAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString();

    private static async Task<HttpResponseMessage> UpdatePricesAsync(
        HttpClient client, string token, Guid batchId, uint expectedVersion, decimal salesPrice)
    {
        using var request = Authorized(HttpMethod.Put, $"/api/inventory/batches/{batchId}/prices", token);
        request.Content = JsonContent.Create(new
        {
            expectedVersion,
            mrp = 150m,
            salesPrice,
            taxRatePercent = 0m,
            taxIncluded = false,
            batchNumber = (string?)null,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            reason = "Price change",
        });
        return await client.SendAsync(request);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task<HttpResponseMessage> CorrectCostAsync(
        HttpClient client,
        string token,
        Guid receiptValueId,
        uint expectedVersion,
        decimal revisedTotalCost,
        string reason,
        string? operationKey = null)
#pragma warning restore IB1004
    {
        using var request = Authorized(HttpMethod.Post, $"/api/inventory/receipts/{receiptValueId}/cost-corrections", token);
        request.Content = JsonContent.Create(new { expectedVersion, revisedTotalCost, reason, operationKey });
        return await client.SendAsync(request);
    }

    private static async Task<BatchView> BatchAsync(HttpClient client, string token, Guid batchId)
    {
        using var request = Authorized(HttpMethod.Get, "/api/inventory/batches", token);
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var batches = await response.Content.ReadFromJsonAsync<JsonElement>();
        var batch = batches.EnumerateArray().Single(b => b.GetProperty("id").GetGuid() == batchId);
        return new BatchView(
            batch.GetProperty("version").GetUInt32(),
            batch.GetProperty("receiptValueId").ValueKind == JsonValueKind.Null ? null : batch.GetProperty("receiptValueId").GetGuid(),
            batch.GetProperty(
                "receiptTotalCost").ValueKind == JsonValueKind.Null ? null : batch.GetProperty("receiptTotalCost").GetDecimal(),
            batch.GetProperty("receiptVersion").ValueKind == JsonValueKind.Null ? null : batch.GetProperty("receiptVersion").GetUInt32());
    }

    private sealed record BatchView(uint Version, Guid? ReceiptValueId, decimal? ReceiptTotalCost, uint? ReceiptVersion);

    private sealed record ShopContext(Guid ShopId, Guid OwnerId, string OwnerToken);

    private sealed record Receipt(Guid ItemId, Guid BatchId, string Barcode, string BatchNumber, Guid SupplierId);

    private static async Task<ShopContext> CreateShopAsync(HttpClient client)
    {
        var enrollment = await client.EnrollAsync(new
        {
            email = $"lineage-{Guid.NewGuid():N}@test.com",
            password = "Pass123!Aa",
            firstName = "Lineage",
            lastName = "Owner",
            phoneNumber = UniquePhone(),
        });
        enrollment.EnsureSuccessStatusCode();
        var enrollmentBody = await enrollment.Content.ReadFromJsonAsync<JsonElement>();
        var ownerId = enrollmentBody.GetProperty("user").GetProperty("id").GetGuid();

        using var request = Authorized(HttpMethod.Post, "/api/shops", enrollmentBody.GetProperty("accessToken").GetString()!);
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
        return new ShopContext(body.GetProperty("activeShopId").GetGuid(), ownerId, body.GetProperty("accessToken").GetString()!);
    }

    private static async Task<Receipt> ReceiveAsync(HttpClient client, string token, decimal quantity, decimal totalPurchaseCost)
    {
        using var supplierRequest = Authorized(HttpMethod.Post, "/api/suppliers", token);
        supplierRequest.Content = JsonContent.Create(new
        {
            name = $"Supplier {Guid.NewGuid():N}",
            contactPersonName = "Supplier Contact",
            contactPersonPhone = "+919999999999",
            address = "42 MG Road",
            city = "Bengaluru",
            stateCode = "29",
            pin = "560001",
            amount = 0m,
            status = 0,
            isActive = true,
            isPreferred = false,
        });
        var supplierResponse = await client.SendAsync(supplierRequest);
        supplierResponse.EnsureSuccessStatusCode();
        var supplierId = (await supplierResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("supplierId").GetGuid();

        var barcode = $"LIN-{Guid.NewGuid():N}";
        var batchNumber = $"B-{Guid.NewGuid():N}"[..20];
        using var request = Authorized(HttpMethod.Post, "/api/inventory/inbound", token);
        request.Content = JsonContent.Create(new
        {
            itemName = $"Item {barcode}",
            barcode,
            itemDescription = (string?)null,
            hsnCode = "1006",
            uom = "pcs",
            batchNumber,
            quantity,
            totalPurchaseCost,
            mrp = 150m,
            salesPrice = 140m,
            taxRatePercent = 0m,
            taxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId,
            referenceNumber = "GRN-1",
            notes = (string?)null,
            performedAt = (DateTimeOffset?)null,
        });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var itemId = body.GetProperty("itemId").GetGuid();
        using var patch = Authorized(HttpMethod.Patch, $"/api/items/{itemId}", token);
        patch.Content = JsonContent.Create(new
        {
            name = $"Item {barcode}",
            barcode,
            description = (string?)null,
            uom = "pcs",
            hsnCode = "1006",
            defaultTaxRatePercent = 0m,
            supplyClass = "Exempt",
        });
        (await client.SendAsync(patch)).EnsureSuccessStatusCode();
        return new Receipt(itemId, body.GetProperty("inventoryBatchId").GetGuid(), barcode, batchNumber, supplierId);
    }

    private static async Task<Guid> SellAsync(HttpClient client, string token, Receipt receipt, decimal quantity)
    {
        using var request = Authorized(HttpMethod.Post, "/api/sales", token);
        request.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Walk-in",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 140m * quantity,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode = receipt.Barcode,
                    batchNumber = receipt.BatchNumber,
                    itemName = $"Item {receipt.Barcode}",
                    quantity,
                    costPrice = 100m,
                    salesPrice = 140m,
                    mrp = 150m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = receipt.BatchId,
                },
            },
        });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();
    }

    private async Task<HttpResponseMessage> ReturnAsync(HttpClient client, string token, Guid saleId, decimal quantity)
    {
        Guid saleItemId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            saleItemId = (await db.Sales.Include(s => s.Items).SingleAsync(s => s.Id == saleId)).Items.Single().Id;
        }

        using var request = Authorized(HttpMethod.Post, $"/api/sales/{saleId}/returns", token);
        request.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Customer returned one",
            items = new[]
            {
                new
                {
                    saleItemId,
                    quantity,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = 140m * quantity,
                    notes = (string?)null,
                },
            },
        });
        return await client.SendAsync(request);
    }

    private static async Task<string> AddMemberAndLoginAsync(HttpClient client, string ownerToken, Guid shopId, string role)
    {
        var email = $"lineage-{role.ToLowerInvariant()}-{Guid.NewGuid():N}@test.com";
        const string password = "StaffPass1!";

        using var request = Authorized(HttpMethod.Post, "/api/users", ownerToken);
        request.Content = JsonContent.Create(new
        {
            shopIds = new[] { shopId },
            email,
            firstName = role,
            lastName = "Member",
            phoneNumber = UniquePhone(),
            password,
            confirmPassword = password,
            role,
        });
        using var response = await client.SeedVerifiedStaffAsync(request);
        response.EnsureSuccessStatusCode();

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password });
        loginResponse.EnsureSuccessStatusCode();
        return (await loginResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }

    private static string UniquePhone() => $"+91{Random.Shared.NextInt64(6_000_000_000, 9_999_999_999)}";
}
