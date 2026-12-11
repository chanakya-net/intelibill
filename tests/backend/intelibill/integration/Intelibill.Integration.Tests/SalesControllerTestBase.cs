using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public abstract partial class SalesControllerTestBase(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private protected readonly ApiWebApplicationFactory _factory = new(fixture);

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private protected HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    });

    private protected static string UniqueEmail() => $"sales-{Guid.NewGuid():N}@test.com";

    private protected static string UniqueBarcode() => $"SALE-{Guid.NewGuid():N}";

    private protected static async Task<string> RegisterAsync(HttpClient client)
    {
        var response = await client.EnrollAsync(new
        {
            email = UniqueEmail(),
            password = "Pass123!Aa",
            firstName = "Test",
            lastName = "User",
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}"
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private protected static async Task<string> CreateShopAsync(
        HttpClient client, string token, bool declareTaxProfile = true, string? gstin = null, string seriesCode = "A")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = declareTaxProfile
            ? JsonContent.Create(new
            {
                name = $"Shop {Guid.NewGuid():N}",
                address = "42 MG Road",
                city = "Bengaluru",
                state = "Karnataka",
                pincode = "560001",
                gstNumber = gstin ?? TestTaxProfile.NewGstin(),
                taxProfile = new
                {
                    stateCode = "29",
                    taxRegime = "Regular",
                    eInvoiceStatus = "BelowThreshold",
                    invoiceSeriesCode = seriesCode
                },
            })
            : JsonContent.Create(new
            {
                name = $"Shop {Guid.NewGuid():N}",
                address = "42 MG Road",
                city = "Bengaluru",
                state = "Karnataka",
                pincode = "560001",
            });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private protected static async Task<JsonElement> AddInventoryAsync(
        HttpClient client,
        string token,
        string barcode,
        string batchNumber,
        decimal quantity,
        string? hsnCode = "1006",
        decimal taxRatePercent = 18m,
        string itemName = "Test Item")
#pragma warning restore IB1004
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            itemName,
            barcode,
            itemDescription = (string?)null,
            hsnCode,
            uom = "kg",
            batchNumber,
            quantity,
            totalPurchaseCost = 80m * quantity,
            mrp = 120m,
            salesPrice = 100m,
            taxRatePercent,
            taxIncluded = false,
            purchaseTaxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId = (Guid?)null,
            referenceNumber = (string?)null,
            notes = (string?)null,
            performedAt = (DateTimeOffset?)null,
        });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private protected static async Task<Guid> AddServiceAsync(HttpClient client, string token, string name, decimal price = 100m)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/services");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name,
            description = "Test service",
            price,
            hsnCode = "9987",
            taxRatePercent = 18m,
            taxIncluded = false,
            isActive = true,
        });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("serviceId").GetGuid();
    }

    private protected static async Task AddInventoryBatchAsync(HttpClient client, string token, int count)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound/batch");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var items = Enumerable.Range(0, count)
            .Select(i => new
            {
                clientRowId = $"row-{i}",
                itemName = $"Bulk Item {i}",
                barcode = $"BULK-{Guid.NewGuid():N}",
                itemDescription = (string?)null,
                uom = "kg",
                batchNumber = $"BATCH-{i:000}",
                quantity = 1m,
                totalPurchaseCost = 80m,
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
                hsnCode = (string?)null,
            })
            .ToList();

        request.Content = JsonContent.Create(new { operationKey = $"intake-{Guid.NewGuid():N}", items });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    private protected async Task VoidBatchDirectlyAsync(string ownerToken, Guid batchId)
    {
        var handler = new JwtSecurityTokenHandler();
        var jwt = handler.ReadJwtToken(ownerToken);
        var userId = Guid.Parse(jwt.Subject);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var batch = await db.InventoryBatches.SingleAsync(b => b.Id == batchId);
        batch.Void(userId);
        await db.SaveChangesAsync();
    }

    private protected static async Task<Guid> AddCustomerAsync(
        HttpClient client,
        string token,
        string name,
        string phoneNumber,
        bool isActive)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/customers");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name,
            phoneNumber,
            address = (string?)null,
            isActive,
            creditLimit = 1_000_000m,
            creditPolicyMode = "Enforced",
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("customerId").GetGuid();
    }

    private protected static async Task<Guid> CreateDiscountRuleAsync(HttpClient client, string token, Guid? inventoryBatchId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/discounts");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            ruleType = (inventoryBatchId is null ? DiscountRuleType.SalePercentage : DiscountRuleType.BatchPercentage).ToString(),
            name = "Offline 5% Rule",
            description = (string?)null,
            inventoryBatchId,
            percentage = 5m,
            thresholdAmount = (decimal?)null,
            startsAt = (DateTimeOffset?)null,
            endsAt = (DateTimeOffset?)null,
            belowCostConfirmed = true,
            belowCostConfirmationReason = "Test",
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetGuid();
    }

    private protected static async Task DisableDiscountRuleAsync(HttpClient client, string token, Guid ruleId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/discounts/{ruleId}/disable");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new { reason = "Disabled for test" });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    private protected async Task<JsonElement> ReserveInvoiceLeaseAsync(HttpClient client, string token, string deviceId)
    {
        await LegacyOfflineExpiryHistory.SeedAsync(_factory, token);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sales/invoice-leases/reserve");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            deviceId,
            blockSize = 25,
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private protected static string FormatInvoiceNumber(string prefix, int number, int padding) =>
        $"{prefix}{number.ToString($"D{padding}", System.Globalization.CultureInfo.InvariantCulture)}";

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private protected static async Task<Guid> SyncOfflineSaleAsync(
        HttpClient client,
        string token,
        string deviceId,
        string invoiceNumber,
        DateTimeOffset soldAt,
        string barcode,
        Guid batchId)
#pragma warning restore IB1004
    {
        using var syncRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales/offline-sync");
        syncRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        syncRequest.Content = JsonContent.Create(new
        {
            deviceId,
            sales = new[]
            {
                new
                {
                    clientSaleId = $"offline-{Guid.NewGuid():N}",
                    invoiceNumber,
                    soldAt,
                    paymentMethod = (int)PaymentMethod.Cash,
                    paidAmount = 118m,
                    dueAmount = 0m,
                    subtotalBeforeDiscount = 100m,
                    totalBeforeDiscount = 118m,
                    totalDiscountAmount = 0m,
                    totalTaxAmount = 18m,
                    totalAmount = 118m,
                    saleDiscountOverrideType = (int)InstantDiscountType.None,
                    saleDiscountOverrideValue = 0m,
                    calculationVersion = 1,
                    issuedByUserId = OfflineIssuer.Of(token),
                    items = new[]
                    {
                        new
                        {
                            barcode,
                            batchNumber = "B-001",
                            itemName = "Test Item",
                            hsnCode = "1006",
                            quantity = 1m,
                            costPrice = 80m,
                            salesPrice = 100m,
                            mrp = 120m,
                            taxRatePercent = 18m,
                            isPriceIncludingTax = false,
                            inventoryBatchId = batchId,
                            preTaxAmountBeforeDiscount = 100m,
                            itemDiscountAmount = 0m,
                            saleDiscountAmount = 0m,
                            taxableAmount = 100m,
                            taxAmount = 18m,
                            totalAmount = 118m,
                            itemDiscountOverrideType = (int)InstantDiscountType.None,
                            itemDiscountOverrideValue = 0m,
                        },
                    },
                },
            },
        });

        var response = await client.SendAsync(syncRequest);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var result = body.GetProperty("results").EnumerateArray().Single();
        return result.GetProperty("saleId").GetGuid();
    }

    // How offline envelopes store their frozen payload (web defaults).
    private protected static readonly JsonSerializerOptions EnvelopeJsonOptions = new(JsonSerializerDefaults.Web);

    private protected async Task BackdateSaleAsync(Guid saleId, DateTimeOffset soldAt)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE sales SET sold_at = {soldAt.ToUniversalTime()}, business_date =
            {DateOnly.FromDateTime(soldAt.ToOffset(TimeSpan.FromHours(5.5)).DateTime)} WHERE id = {saleId}
            """);
    }
}
