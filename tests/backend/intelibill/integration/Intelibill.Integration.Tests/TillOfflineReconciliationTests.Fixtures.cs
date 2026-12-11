using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static Intelibill.Integration.Tests.TillTestContext;

namespace Intelibill.Integration.Tests;

public sealed partial class TillOfflineReconciliationTests
{
    private static async Task<OwnerContext> AddManagerAsync(HttpClient client, OwnerContext owner, string role = "Manager")
    {
        var email = $"till-manager-{Guid.NewGuid():N}@test.com";
        const string password = "StaffPass1!";
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner.Token);
        request.Content = JsonContent.Create(new
        {
            shopIds = new[] { owner.ShopId },
            email,
            firstName = "Manager",
            lastName = "Two",
            phoneNumber = $"+91{Random.Shared.NextInt64(6_000_000_000, 9_999_999_999)}",
            password,
            confirmPassword = password,
            role
        });
        using var seeded = await client.SeedVerifiedStaffAsync(request);
        seeded.EnsureSuccessStatusCode();
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        return new(token, owner.ShopId, Guid.Parse(new JwtSecurityTokenHandler().ReadJwtToken(token).Subject));
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static Task<HttpResponseMessage> ResolveTillAsync(
        HttpClient client,
        OwnerContext owner,
        Guid caseId,
        uint version,
        JsonObject payload,
        string status = "Recorded", string? operation = null) =>
#pragma warning restore IB1004
        SendAsync(client, HttpMethod.Post, $"{Route}/{caseId}/resolve", owner.Token, new
        {
            operationId = operation ?? Guid.NewGuid().ToString(),
            expectedVersion = version,
            action = "ReconcileTillSale",
            reason = "Reviewed historical invoice",
            tillReconciliationEvidence = new
            {
                evidenceStatus = status,
                tenderLines = status == "Unknown" ? new JsonArray() : payload[
                "tenderLines"]?.DeepClone(),
                reason = "Verified payment evidence separately"
            }
        });

    private async Task<(OwnerContext Owner, JsonObject Payload, Intelibill.Application.Features.Tills.TillSessionDto Session)> ArrangeAsync(
        HttpClient client)
    {
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 10m);
        var invoice = await FirstLeasedInvoiceNumberAsync(client, owner.Token);
        _factory.Services.GetRequiredService<IOptions<TillSessionOptions>>().Value.Enabled = true;
        _factory.Services.GetRequiredService<IOptions<TillSessionOptions>>().Value.AllowedShopIds = [owner.ShopId];
        await TillTestContext.OptInAsync(_factory.MigratorConnectionString, owner.ShopId);
        await using var app = new TillTestContext(
            _factory.MigratorConnectionString,
            owner.ShopId,
            new() { Now = DateTimeOffset.UtcNow.AddSeconds(-2) });
        var till = await app.CreateAsync(owner.ShopId, owner.UserId);
        var session = await app.OpenAsync(owner.ShopId, owner.UserId, till.Id);
        var payload = JsonSerializer.SerializeToNode(
            Payload(NewClientSaleId(), invoice, stock, 1m, DateTimeOffset.UtcNow.AddSeconds(-1), owner.UserId))!.AsObject();
        payload["till"] = JsonSerializer.SerializeToNode(new { sessionId = session.Id });
        payload["tillBusinessDate"] = session.BusinessDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        payload["tillCashierId"] = owner.UserId;
        payload["tenderLines"] = JsonNode.Parse("""[{"method":2,"appliedAmount":118}]""");
        return (owner, payload, session);
    }

    private async Task CloseAsync(OwnerContext owner, Intelibill.Application.Features.Tills.TillSessionDto session)
    {
        await using var app = new TillTestContext(_factory.MigratorConnectionString, owner.ShopId, new() { Now = DateTimeOffset.UtcNow });
        var current = await app.Db.TillSessions.AsNoTracking().SingleAsync(x => x.Id == session.Id);
        Success(
            await app.Lifecycle.CloseAsync(
                new(owner.ShopId, owner.UserId, session.Id, 1000m, null, current.Version, Guid.NewGuid().ToString()),
                default));
    }
    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    });

    private static string NewClientSaleId() => $"offline-{Guid.NewGuid():N}";

    private static List<string> Strings(JsonElement array) =>
        array.EnumerateArray().Select(e => e.GetString()!).ToList();

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string uri,
        string token,
        object? body = null)
    {
        using var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request);
    }

    private static void AssertSameInstant(DateTimeOffset expected, DateTimeOffset actual) =>
        Assert.True(
            Math.Abs((expected - actual).TotalMilliseconds) < 1,
            $"Expected {expected:O} but got {actual:O}");

#pragma warning disable IDE0051 // Keep the existing fixture assertions and expected status checks.
    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
#pragma warning restore IDE0051
    {
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"Expected {status} {code} but got {response.StatusCode}: {content}");
        using var problem = JsonDocument.Parse(content);
        Assert.Equal(code, problem.RootElement.GetProperty("title").GetString());
    }

    private static async Task<OwnerContext> CreateOwnerAsync(HttpClient client)
    {
        var enrolled = await client.EnrollAsync(new
        {
            email = $"recon-{Guid.NewGuid():N}@test.com",
            password = "Pass123!Aa",
            firstName = "Olive",
            lastName = "Owner",
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
        });
        enrolled.EnsureSuccessStatusCode();
        var token = (await enrolled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;

        using var shop = await SendAsync(client, HttpMethod.Post, "/api/shops", token, new
        {
            name = $"Shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
            gstNumber = TestTaxProfile.NewGstin(),
            taxProfile = TestTaxProfile.Regular,
        });
        shop.EnsureSuccessStatusCode();
        var shopToken = (await shop.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(shopToken);
        return new OwnerContext(
            shopToken,
            Guid.Parse(jwt.Claims.Single(c => c.Type == "active_shop_id").Value),
            Guid.Parse(jwt.Subject));
    }

    private static async Task<StockContext> AddInventoryAsync(HttpClient client, string token, decimal quantity)
    {
        var barcode = $"RECON-{Guid.NewGuid():N}";
        using var response = await SendAsync(client, HttpMethod.Post, "/api/inventory/inbound", token, new
        {
            itemName = "Test Item",
            barcode,
            itemDescription = (string?)null,
            hsnCode = "1006",
            uom = "kg",
            batchNumber = "B-001",
            quantity,
            totalPurchaseCost = 80m * quantity,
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
        return new StockContext(barcode, body.GetProperty("itemId").GetGuid(), body.GetProperty("inventoryBatchId").GetGuid());
    }

    private async Task<JsonElement> ReserveInvoiceLeaseAsync(HttpClient client, string token, string deviceId = Device)
    {
        await LegacyOfflineExpiryHistory.SeedAsync(_factory, token);
        using var response = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/sales/invoice-leases/reserve",
            token,
            new { deviceId, blockSize = 25 });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string InvoiceAt(JsonElement lease, int offset) =>
        $"{lease.GetProperty("prefix").GetString()}{(lease.GetProperty("rangeStart").GetInt32() + offset).ToString(
            $"D{lease.GetProperty("numberPadding").GetInt32()}",
            System.Globalization.CultureInfo.InvariantCulture)}";

    private async Task<string> FirstLeasedInvoiceNumberAsync(HttpClient client, string token) =>
        InvoiceAt(await ReserveInvoiceLeaseAsync(client, token), 0);

    private static object Payload(
        string clientSaleId,
        string invoiceNumber,
        StockContext stock,
        decimal quantity,
        DateTimeOffset soldAt,
        Guid issuedByUserId)
    {
        var preTax = 100m * quantity;
        var tax = 18m * quantity;
        var total = preTax + tax;
        return new
        {
            clientSaleId,
            invoiceNumber,
            soldAt,
            issuedByUserId,
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = total,
            dueAmount = 0m,
            subtotalBeforeDiscount = preTax,
            totalBeforeDiscount = total,
            totalDiscountAmount = 0m,
            totalTaxAmount = tax,
            totalAmount = total,
            saleDiscountOverrideType = (int)InstantDiscountType.None,
            saleDiscountOverrideValue = 0m,
            calculationVersion = 1,
            items = new[]
            {
                new
                {
                    barcode = stock.Barcode,
                    batchNumber = "B-001",
                    itemName = "Test Item",
                    hsnCode = "1006",
                    quantity,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = stock.BatchId,
                    preTaxAmountBeforeDiscount = preTax,
                    itemDiscountAmount = 0m,
                    saleDiscountAmount = 0m,
                    taxableAmount = preTax,
                    taxAmount = tax,
                    totalAmount = total,
                    itemDiscountOverrideType = (int)InstantDiscountType.None,
                    itemDiscountOverrideValue = 0m,
                },
            },
        };
    }

    private static async Task<JsonElement> SyncAsync(HttpClient client, string token, object sale)
    {
        using var response = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/sales/offline-sync",
            token,
            new { deviceId = Device, sales = new[] { sale } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0];
    }

#pragma warning disable IDE0051 // Keep the existing fixture assertions and expected status checks.
    private static async Task<JsonElement> ListAsync(HttpClient client, string token, string status)
#pragma warning restore IDE0051
    {
        using var response = await SendAsync(client, HttpMethod.Get, $"{Route}?status={status}&page=1&pageSize=20", token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> GetCaseAsync(HttpClient client, string token, Guid caseId)
    {
        using var response = await SendAsync(client, HttpMethod.Get, $"{Route}/{caseId}", token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static Task<HttpResponseMessage> ResolveAsync(
        HttpClient client,
        string token,
        Guid caseId,
        uint expectedVersion,
        string action,
        string reason,
        Guid? linkedOperationId = null,
        string? operationId = null) =>
#pragma warning restore IB1004
        SendAsync(client, HttpMethod.Post, $"{Route}/{caseId}/resolve", token, new
        {
            operationId = operationId ?? $"resolve-{Guid.NewGuid():N}",
            expectedVersion,
            action,
            reason,
            linkedOperationId,
        });

    private sealed record OwnerContext(string Token, Guid ShopId, Guid UserId);
    private sealed record StockContext(string Barcode, Guid ItemId, Guid BatchId);
}
