using Intelibill.Application.Common.Time;
using Intelibill.Infrastructure.Services.Time;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class OfflineReconciliationControllerTests
{
    // I2: whatever held the envelope first decides it; recovery never files a second, differently-reasoned case.
    [Fact]
    public async Task EnvelopeHeldForAnotherIssuer_BundleReusesThatCase()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 10m);
        var lease = await ReserveInvoiceLeaseAsync(client, owner.Token);
        var staff = await AddStaffAsync(client, owner);

        // The owner issued it on the till; the cashier's session sent it.
        var clientSaleId = NewClientSaleId();
        var payload = Payload(clientSaleId, InvoiceAt(lease, 0), stock, 1m, DateTimeOffset.UtcNow, owner.UserId);
        var held = await SyncAsync(client, staff.Token, payload);
        Assert.Equal(Errors.OfflineReconciliation.IssuerNotSubmitter.Code, held.GetProperty("errors")[0].GetProperty("code").GetString());
        var caseId = held.GetProperty("reviewCaseId").GetGuid();

        using var submitted = await SubmitBundleAsync(client, owner.Token, owner.ShopId, InvoicesJson(payload));
        var row = Assert.Single((await ReadRecoveryAsync(submitted)).GetProperty("results").EnumerateArray());
        Assert.Equal("ReviewOpened", row.GetProperty("status").GetString());
        Assert.Equal(caseId, row.GetProperty("caseId").GetGuid());
        Assert.Equal(Errors.OfflineReconciliation.IssuerNotSubmitter.Code, row.GetProperty("errors")[0].GetProperty("code").GetString());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var issue = Assert.Single(await db.ReconciliationIssues.Where(i => i.ShopId == owner.ShopId).ToListAsync());
        Assert.Equal(caseId, issue.Id);
        Assert.Equal(ReconciliationCaseStatus.Open, issue.Status);
        Assert.Equal(1, await db.OfflineSubmissions.CountAsync(s => s.ShopId == owner.ShopId));
    }

    [Fact]
    public async Task List_RejectsUnknownStatusFilter()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);

        using var response = await SendAsync(client, HttpMethod.Get, $"{Route}?status=pending", owner.Token);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, Errors.Reconciliation.InvalidStatusFilter.Code);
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

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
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

    private static async Task<StaffContext> AddStaffAsync(HttpClient client, OwnerContext owner)
    {
        var email = $"recon-staff-{Guid.NewGuid():N}@test.com";
        const string password = "StaffPass1!";
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner.Token);
        request.Content = JsonContent.Create(new
        {
            shopIds = new[] { owner.ShopId },
            email,
            firstName = "Sam",
            lastName = "Staff",
            phoneNumber = $"+91{Random.Shared.NextInt64(6_000_000_000, 9_999_999_999)}",
            password,
            confirmPassword = password,
            role = "Staff",
        });
        using var seeded = await client.SeedVerifiedStaffAsync(request);
        seeded.EnsureSuccessStatusCode();

        var login = await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        return new StaffContext(token, Guid.Parse(new JwtSecurityTokenHandler().ReadJwtToken(token).Subject));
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

    /// <summary>
    /// Moves the lease into the past (reserved nine days ago, expired two days ago) through the owner
    /// connection, which bypasses row-level security. The fiscal year follows the claimed issue time
    /// so the test means the same thing on every calendar day.
    /// </summary>
    private async Task ExpireLeaseAsync(Guid leaseId, DateTimeOffset claimedSoldAt)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var now = DateTimeOffset.UtcNow;
        var fiscalYearStart = FiscalYear.ForDate(claimedSoldAt).StartYear;
        var updated = await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE invoice_leases
            SET reserved_at = {now.AddDays(-9)}, expires_at = {now.AddDays(-2)}, fiscal_year_start = {fiscalYearStart}
            WHERE id = {leaseId}
            """);
        Assert.Equal(1, updated);
    }

    private static object Payload(
        string clientSaleId,
        string invoiceNumber,
        StockContext stock,
        decimal quantity,
        DateTimeOffset soldAt,
        Guid? issuedByUserId)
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

    private static async Task<JsonElement> ListAsync(HttpClient client, string token, string status)
    {
        using var response = await SendAsync(client, HttpMethod.Get, $"{Route}?status={status}&page=1&pageSize=20", token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<Guid> FindCaseIdAsync(HttpClient client, string token, string clientSaleId, string issueType)
    {
        var page = await ListAsync(client, token, "open");
        return page.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("clientSaleId").GetString() == clientSaleId && i.GetProperty("issueType").GetString() == issueType)
            .GetProperty("caseId").GetGuid();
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

    private static async Task<AdjustmentContext> CreateAdjustmentAsync(
        HttpClient client,
        string token,
        Guid batchId,
        InventoryAdjustmentReason reason,
        decimal quantity,
        string notes)
    {
        using var response = await SendAsync(client, HttpMethod.Post, $"/api/inventory/batches/{batchId}/adjust", token, new
        {
            direction = InventoryAdjustmentDirection.Increase,
            reason,
            quantity,
            performedAt = (DateTimeOffset?)null,
            notes,
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return new AdjustmentContext(body.GetProperty("adjustmentId").GetGuid(), body.GetProperty("adjustmentNumber").GetString()!);
    }

    private static async Task VoidAdjustmentAsync(HttpClient client, string token, Guid adjustmentId, string reason)
    {
        using var response = await SendAsync(
            client,
            HttpMethod.Post,
            $"/api/inventory/adjustments/{adjustmentId}/void",
            token,
            new { reason });
        response.EnsureSuccessStatusCode();
    }

    private async Task RemoveMembershipAsync(HttpClient client, OwnerContext owner, Guid userId)
    {
        long version;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            version = (await db.ShopMemberships.AsNoTracking().SingleAsync(
                m => m.ShopId == owner.ShopId && m.UserId == userId)).AuthorityVersion;
        }

        using var response = await SendAsync(client, HttpMethod.Patch, $"/api/shops/{owner.ShopId}/members/{userId}", owner.Token, new
        {
            role = "Staff",
            status = "Removed",
            expectedVersion = version,
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>The bundle's invoices exactly as the web client builds them: each element is one sync request.</summary>
    private static string InvoicesJson(params object[] invoices) =>
        JsonSerializer.Serialize(invoices, WebJsonOptions);

    private static string Checksum(string invoicesJson) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(invoicesJson)));

    /// <summary>
    /// Splices the invoices text into the request unchanged, so the server reads the very bytes the
    /// checksum was computed over.
    /// </summary>
    private static Task<HttpResponseMessage> SubmitBundleAsync(
        HttpClient client,
        string token,
        Guid shopId,
        string invoicesJson,
        string? operationId = null,
        string? checksum = null) =>
        PostRecoveryAsync(
            client,
            token,
            $"{{\"operationId\":\"{operationId ?? $"recovery-{Guid.NewGuid():N}"}\"," +
            $"\"bundle\":{{\"format\":\"intelibill.offline-recovery\",\"version\":1,\"shopId\":\"{shopId}\"," +
            $"\"deviceId\":\"{Device}\",\"exportedAt\":\"{DateTimeOffset.UtcNow:O}\"," +
            $"\"checksum\":\"{checksum ?? Checksum(invoicesJson)}\",\"invoices\":{invoicesJson}}}}}");

    private static async Task<HttpResponseMessage> PostRecoveryAsync(HttpClient client, string token, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Route}/recovery-submissions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> ReadRecoveryAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Expected 200 but got {response.StatusCode}: {content}");
        using var document = JsonDocument.Parse(content);
        return document.RootElement.Clone();
    }

    private sealed record OwnerContext(string Token, Guid ShopId, Guid UserId);

    private sealed record StaffContext(string Token, Guid UserId);

    private sealed record StockContext(string Barcode, Guid ItemId, Guid BatchId);

    private sealed record AdjustmentContext(Guid Id, string Number);
}
