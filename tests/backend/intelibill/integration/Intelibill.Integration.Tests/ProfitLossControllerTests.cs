using ClosedXML.Excel;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using System.Text;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class ProfitLossControllerTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private const string FiscalInvoiceNumber = "^A/[0-9]{4}/[0-9]{6}$";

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

    private static string UniqueEmail() => $"pl-{Guid.NewGuid():N}@test.com";
    private static string UniqueBarcode() => $"PL-{Guid.NewGuid():N}";

    private static async Task<(string AccessToken, string Email)> RegisterAsync(HttpClient client)
    {
        var email = UniqueEmail();
        var response = await client.EnrollAsync(new
        {
            email,
            password = "Pass123!Aa",
            firstName = "PL",
            lastName = "Tester",
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("accessToken").GetString()!, email);
    }

    private static async Task<(Guid ShopId, string OwnerToken)> CreateShopAsync(HttpClient client, string token, string? name = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name = name ?? $"Shop {Guid.NewGuid():N}",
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
        return (body.GetProperty("activeShopId").GetGuid(), body.GetProperty("accessToken").GetString()!);
    }

    private static async Task<(Guid UserId, string Email, string Password)> AddShopUserAsync(
        HttpClient client,
        string ownerToken,
        Guid shopId,
        string role)
    {
        var email = UniqueEmail();
        var password = "StaffPass1!";

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            shopIds = new[] { shopId },
            email,
            firstName = "Shop",
            lastName = role,
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
            password,
            confirmPassword = password,
            role,
        });

        using var response = await client.SeedVerifiedStaffAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("userId").GetGuid(), email, password);
    }

    private static async Task<string> LoginAsync(HttpClient client, string email, string password)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new
        {
            identifier = email,
            password,
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private static async Task<Guid> SetupInventoryAsync(HttpClient client, string token, string barcode)
    {
        const decimal quantity = 50m;

        using var supplierRequest = new HttpRequestMessage(HttpMethod.Post, "/api/suppliers");
        supplierRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        supplierRequest.Content = JsonContent.Create(new
        {
            name = "PL Supplier",
            contactPerson = "PL Contact",
            contactPhone = "+919876543211",
            address = "Supplier Street",
            city = "City",
            stateCode = "29",
            pin = "560002",
            isPreferred = true,
        });
        var supplierResponse = await client.SendAsync(supplierRequest);
        supplierResponse.EnsureSuccessStatusCode();
        var supplierBody = await supplierResponse.Content.ReadFromJsonAsync<JsonElement>();
        var supplierId = supplierBody.GetProperty("supplierId").GetGuid();

        using var itemRequest = new HttpRequestMessage(HttpMethod.Post, "/api/items");
        itemRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        itemRequest.Content = JsonContent.Create(new
        {
            name = "PL Item",
            barcode,
            uom = "PCS",
            hsnCode = "1006",
            supplyClass = "Exempt",
            supplierId,
            isActive = true,
        });
        var itemResponse = await client.SendAsync(itemRequest);
        itemResponse.EnsureSuccessStatusCode();

        using var inventoryRequest = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound");
        inventoryRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        inventoryRequest.Content = JsonContent.Create(new
        {
            itemName = "PL Item",
            barcode,
            itemDescription = "Test Item",
            hsnCode = "1006",
            uom = "PCS",
            batchNumber = "B-001",
            quantity,
            totalPurchaseCost = 80m * quantity,
            salesPrice = 100m,
            mrp = 120m,
            taxRatePercent = 0m,
            taxIncluded = false,
            expiryDate = (string?)null,
            manufacturingDate = (string?)null,
            supplierId,
            referenceNumber = "REF-001",
            notes = "Test Note",
            performedAt = DateTimeOffset.UtcNow,
        });
        var inventoryResponse = await client.SendAsync(inventoryRequest);
        inventoryResponse.EnsureSuccessStatusCode();
        var inventoryBody = await inventoryResponse.Content.ReadFromJsonAsync<JsonElement>();
        return inventoryBody.GetProperty("inventoryBatchId").GetGuid();
    }

    private static DateOnly IstDate(DateTimeOffset instant) =>
        DateOnly.FromDateTime(instant.ToOffset(TimeSpan.FromHours(5.5)).DateTime);

    private async Task SetSaleSoldAtAsync(Guid saleId, DateTimeOffset soldAt)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.SingleAsync(s => s.Id == saleId);
        db.Entry(sale).Property(nameof(Sale.SoldAt)).CurrentValue = soldAt;
        db.Entry(sale).Property(nameof(Sale.BusinessDate)).CurrentValue = IstDate(soldAt);
        await db.SaveChangesAsync();
    }

    private async Task<(Guid SaleId, string InvoiceNumber, Guid SaleItemId)> CreateSaleAsync(
        HttpClient client,
        string token,
        string barcode,
        Guid batchId,
        string customerName,
        DateTimeOffset? soldAt = null)
    {
        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName,
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 100m,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-001",
                    itemName = "PL Item",
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            },
        });

        var saleResponse = await client.SendAsync(saleRequest);
        saleResponse.EnsureSuccessStatusCode();
        var saleBody = await saleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleId = saleBody.GetProperty("saleId").GetGuid();

        if (soldAt is not null)
        {
            await SetSaleSoldAtAsync(saleId, soldAt.Value);
        }

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).SingleAsync(s => s.Id == saleId);
        return (sale.Id, sale.InvoiceNumber, sale.Items.Single().Id);
    }

    private async Task<string> CreateReturnAsync(
        HttpClient client,
        string token,
        Guid saleId,
        Guid saleItemId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Return note",
            items = new[]
            {
                new
                {
                    saleItemId,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = 100m,
                    notes = "Return note",
                },
            },
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.SaleReturns
            .Where(r => r.SaleId == saleId)
            .OrderByDescending(r => r.ProcessedAt)
            .Select(r => r.ReturnNumber)
            .FirstAsync();
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task<(Guid AdjustmentId, string AdjustmentNumber)> CreateAdjustmentAsync(
        HttpClient client,
        string token,
        Guid batchId,
        InventoryAdjustmentDirection direction,
        InventoryAdjustmentReason reason,
        decimal quantity,
        string notes)
#pragma warning restore IB1004
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/batches/{batchId}/adjust");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            direction,
            reason,
            quantity,
            performedAt = (DateTimeOffset?)null,
            notes,
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("adjustmentId").GetGuid(), body.GetProperty("adjustmentNumber").GetString()!);
    }

    private static async Task<JsonElement> GetReportAsync(HttpClient client, string token, string query = "")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/sales/profit-loss{query}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<HttpResponseMessage> ExportProfitLossAsync(HttpClient client, string token, string query = "")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/exports/profit-loss{query}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    private static string GetFileName(HttpResponseMessage response)
    {
        var contentDisposition = response.Content.Headers.ContentDisposition;
        return contentDisposition?.FileNameStar?.Trim('"') ?? contentDisposition?.FileName?.Trim('"') ?? string.Empty;
    }
}
