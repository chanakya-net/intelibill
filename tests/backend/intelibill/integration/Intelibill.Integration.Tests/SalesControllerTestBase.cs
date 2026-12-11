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

public abstract class SalesControllerTestBase(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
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

    private protected static async Task<JsonElement> AddInventoryAsync(
        HttpClient client,
        string token,
        string barcode,
        string batchNumber,
        decimal quantity,
        string? hsnCode = "1006",
        decimal taxRatePercent = 18m,
        string itemName = "Test Item")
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

    private protected static async Task<Guid> SyncOfflineSaleAsync(
        HttpClient client,
        string token,
        string deviceId,
        string invoiceNumber,
        DateTimeOffset soldAt,
        string barcode,
        Guid batchId)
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
            $"UPDATE sales SET sold_at = {soldAt.ToUniversalTime()}, business_date = {DateOnly.FromDateTime(soldAt.ToOffset(TimeSpan.FromHours(5.5)).DateTime)} WHERE id = {saleId}");
    }

    private protected async Task RecordSimpleReturnAsync(HttpClient client, string token, Guid saleId, decimal refundAmount)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItemId = sale.Items[0].Id;

        using var recordReturnRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Return one unit restockable",
            items = new[]
            {
                new
                {
                    saleItemId,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = refundAmount,
                    notes = (string?)null,
                },
            },
        });

        var recordResponse = await client.SendAsync(recordReturnRequest);
        Assert.Equal(HttpStatusCode.OK, recordResponse.StatusCode);
    }

    private protected static async Task<(Guid UserId, string Email, string Password)> AddShopUserAsync(
        HttpClient client,
        string ownerToken,
        Guid shopId)
    {
        var email = $"member-{Guid.NewGuid():N}@test.com";
        var password = "Pass123!Aa";

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            shopIds = new[] { shopId },
            email,
            firstName = "Shop",
            lastName = "Member",
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
            password,
            confirmPassword = password,
            role = "Staff",
        });

        var response = await client.SeedVerifiedStaffAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("userId").GetGuid(), email, password);
    }

    private protected static async Task<IReadOnlyList<JsonElement>> ReadNdjsonAsync(HttpResponseMessage response)
    {
        await using var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        var lines = new List<JsonElement>();
        string? line;
        while ((line = await reader.ReadLineAsync()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            using var doc = JsonDocument.Parse(line);
            lines.Add(doc.RootElement.Clone());
        }

        return lines;
    }

    private protected static async Task<Guid> GetShopIdFromTokenAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/shops/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.EnumerateArray().First().GetProperty("shopId").GetGuid();
    }

    private protected static async Task<string> LoginAsync(HttpClient client, string email, string password)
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

    private protected static object BuildCheckoutPayload(
        string idempotencyKey,
        string barcode,
        Guid batchId,
        Guid? customerId,
        decimal quantity,
        decimal paidAmount,
        decimal dueAmount) => new
        {
            idempotencyKey,
            customerId,
            customerName = "Checkout Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)(dueAmount > 0 ? PaymentMethod.Credit : PaymentMethod.Cash),
            paidAmount,
            dueAmount,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-001",
                    itemName = "Test Item",
                    quantity,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            },
        };

    private protected static object SimpleSale(
        string barcode,
        Guid batchId,
        string? idempotencyKey = null,
        string? placeOfSupplyStateCode = null,
        Guid? customerId = null) => new
        {
            idempotencyKey = idempotencyKey ?? $"sale-{Guid.NewGuid():N}",
            customerId,
            customerName = "Walk-in Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 118m,
            dueAmount = 0m,
            placeOfSupplyStateCode,
            items = new[]
        {
            new
            {
                barcode,
                batchNumber = "B-001",
                itemName = "Test Item",
                quantity = 1m,
                costPrice = 80m,
                salesPrice = 100m,
                mrp = 120m,
                taxRatePercent = 18m,
                isPriceIncludingTax = false,
                inventoryBatchId = batchId,
            },
        },
        };

    private protected static async Task<string> GetDocumentTextAsync(HttpClient client, string token, Guid saleId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/sales/{saleId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("document").GetRawText();
    }

    private protected static async Task<HttpResponseMessage> PostSaleAsync(HttpClient client, string token, object payload)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(payload);
        return await client.SendAsync(request);
    }

    private protected static async Task<HttpResponseMessage> GetSaleByIdempotencyKeyAsync(
        HttpClient client,
        string token,
        string idempotencyKey)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/sales/by-idempotency-key/{Uri.EscapeDataString(idempotencyKey)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    private protected static async Task<Guid> RecordSaleAsync(
        HttpClient client,
        string token,
        string barcode,
        Guid batchId,
        decimal paidAmount,
        decimal dueAmount,
        string customerName = "Status Test Customer",
        string customerPhone = "+919000000001")
    {
        Guid? customerId = null;
        if (dueAmount > 0)
        {
            customerId = await AddCustomerAsync(
                client, token,
                $"Due Customer {Guid.NewGuid():N}",
                $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
                true);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId,
            customerName,
            customerPhone,
            paymentMethod = (int)(dueAmount > 0 ? PaymentMethod.Credit : PaymentMethod.Cash),
            paidAmount,
            dueAmount,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-001",
                    itemName = "Test Item",
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            },
        });
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("saleId").GetGuid();
    }

    private protected async Task<string> FirstLeasedInvoiceNumberAsync(HttpClient client, string token, string deviceId)
    {
        var lease = await ReserveInvoiceLeaseAsync(client, token, deviceId);
        return FormatInvoiceNumber(
            lease.GetProperty("prefix").GetString()!,
            lease.GetProperty("rangeStart").GetInt32(),
            lease.GetProperty("numberPadding").GetInt32());
    }

    private protected static async Task RepriceBatchAsync(HttpClient client, string token, Guid batchId, decimal salesPrice, decimal mrp)
    {
        using var listRequest = new HttpRequestMessage(HttpMethod.Get, "/api/inventory/batches");
        listRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var listResponse = await client.SendAsync(listRequest);
        listResponse.EnsureSuccessStatusCode();
        var batch = (await listResponse.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Single(b => b.GetProperty("id").GetGuid() == batchId);

        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/inventory/batches/{batchId}/prices");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            expectedVersion = batch.GetProperty("version").GetUInt32(),
            mrp,
            salesPrice,
            taxRatePercent = 18m,
            taxIncluded = false,
            batchNumber = (string?)null,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            reason = "Price change after offline issuance",
        });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    private protected static async Task<JsonElement> PostOfflineSaleAsync(HttpClient client, string token, object sale)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sales/offline-sync");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        // Each invoice names its issuer, as the web client stamps it: the signed-in user.
        var stamped = JsonSerializer.SerializeToNode(sale, JsonSerializerOptions.Web)!;
        stamped["issuedByUserId"] ??= OfflineIssuer.Of(token);
        request.Content = JsonContent.Create(new { deviceId = "device-1", sales = new[] { stamped } });
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0];
    }

    private protected static object OfflineSalePayload(
        string clientSaleId,
        string invoiceNumber,
        string barcode,
        Guid batchId,
        int? calculationVersion,
        decimal totalAmount = 118m,
        decimal totalTaxAmount = 18m,
        decimal subtotalBeforeDiscount = 100m) =>
        new
        {
            clientSaleId,
            invoiceNumber,
            soldAt = DateTimeOffset.UtcNow,
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = totalAmount,
            dueAmount = 0m,
            subtotalBeforeDiscount,
            totalBeforeDiscount = totalAmount,
            totalDiscountAmount = 0m,
            totalTaxAmount,
            totalAmount,
            saleDiscountOverrideType = (int)InstantDiscountType.None,
            saleDiscountOverrideValue = 0m,
            calculationVersion,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-001",
                    itemName = "Test Item",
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
        };
}
