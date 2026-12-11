using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class SalesReturnAndCreditNoteTests(PostgreSqlTestFixture fixture) : SalesControllerTestBase(fixture)
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task RecordSale_WithCreditNoteRedemption_ConsumesBalanceAtomically()
#pragma warning restore CA1506
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Return Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 118m,
            dueAmount = 0m,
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
        var saleResponse = await client.SendAsync(saleRequest);
        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
        var saleBody = await saleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleId = saleBody.GetProperty("saleId").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItemId = sale.Items[0].Id;

        using var recordReturnRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        ConfigureRedemptionReturn(saleItemId, recordReturnRequest);

        var recordResponse = await client.SendAsync(recordReturnRequest);
        Assert.Equal(HttpStatusCode.OK, recordResponse.StatusCode);
        var recordBody = await recordResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleReturnId = recordBody.GetProperty("returns").EnumerateArray().Single().GetProperty("saleReturnId").GetGuid();

        var creditNoteResult = CreditNote.Issue(shopId, saleReturnId, 100m, "Issue credit note", $"CN-{Guid.NewGuid():N}", null);
        Assert.False(creditNoteResult.IsError);
        var creditNote = creditNoteResult.Value;
        await db.CreditNotes.AddAsync(creditNote);
        await db.SaveChangesAsync();
        Assert.Equal(100m, creditNote.AvailableBalance);

        await VerifyCreditNoteRedemptionAsync(client, ownerToken, barcode, batchId, creditNote);
    }

    private static void ConfigureRedemptionReturn(Guid saleItemId, HttpRequestMessage recordReturnRequest)
    {
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Issue credit note",
            items = new[]
            {
                new
                {
                    saleItemId,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = 118m,
                    notes = (string?)null,
                },
            },
        });
    }

    private async Task VerifyCreditNoteRedemptionAsync(
        HttpClient client,
        string ownerToken,
        string barcode,
        Guid batchId,
        CreditNote creditNote)
    {
        using var creditSaleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        creditSaleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        creditSaleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Credit Note Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 68m,
            dueAmount = 0m,
            creditNoteAppliedAmount = 50m,
            creditNoteRedemptions = new[]
            {
                new
                {
                    code = creditNote.Code,
                    amount = 50m,
                },
            },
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

        var creditSaleResponse = await client.SendAsync(creditSaleRequest);
        Assert.Equal(HttpStatusCode.Created, creditSaleResponse.StatusCode);
        var creditSaleBody = await creditSaleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var creditSaleId = creditSaleBody.GetProperty("saleId").GetGuid();

        await using var verificationScope = _factory.Services.CreateAsyncScope();
        var verificationDb = verificationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var persistedSale = await verificationDb.Sales.FirstAsync(s => s.Id == creditSaleId);
        var persistedCreditNote = await verificationDb.CreditNotes.Include(c => c.Redemptions).SingleAsync(c => c.Id == creditNote.Id);

        Assert.Equal(50m, persistedSale.CreditNoteAppliedAmount);
        Assert.Equal(50m, persistedCreditNote.AvailableBalance);
        var recordedRedemption = Assert.Single(persistedCreditNote.Redemptions);
        Assert.Equal(50m, recordedRedemption.Amount);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task RecordSale_WithClientAppliedAmountMismatch_UsesCreditNoteRedemptionTotal()
#pragma warning restore CA1506
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var barcode = UniqueBarcode();
        var batchId = (await AddInventoryAsync(client, ownerToken, barcode, "B-001", 1m))
            .GetProperty("inventoryBatchId").GetGuid();

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Return Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 118m,
            dueAmount = 0m,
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
        var saleResponse = await client.SendAsync(saleRequest);
        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
        var saleBody = await saleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleId = saleBody.GetProperty("saleId").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItemId = sale.Items[0].Id;

        using var recordReturnRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        ConfigureAppliedAmountReturn(saleItemId, recordReturnRequest);

        var recordResponse = await client.SendAsync(recordReturnRequest);
        Assert.Equal(HttpStatusCode.OK, recordResponse.StatusCode);
        var recordBody = await recordResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleReturnId = recordBody.GetProperty("returns").EnumerateArray().Single().GetProperty("saleReturnId").GetGuid();

        var shopId = await db.Shops.OrderByDescending(s => s.CreatedAt).Select(s => s.Id).FirstAsync();
        var creditNoteResult = CreditNote.Issue(shopId, saleReturnId, 100m, "Issue credit note", $"CN-{Guid.NewGuid():N}", null);
        Assert.False(creditNoteResult.IsError);
        var creditNote = creditNoteResult.Value;
        await db.CreditNotes.AddAsync(creditNote);
        await db.SaveChangesAsync();

        await VerifyClientAppliedAmountAsync(client, ownerToken, barcode, batchId, db, creditNote);
    }

    private static void ConfigureAppliedAmountReturn(Guid saleItemId, HttpRequestMessage recordReturnRequest)
    {
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Issue credit note",
            items = new[]
            {
                new
                {
                    saleItemId,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = 118m,
                    notes = (string?)null,
                },
            },
        });
    }

    private static async Task VerifyClientAppliedAmountAsync(
        HttpClient client,
        string ownerToken,
        string barcode,
        Guid batchId,
        ApplicationDbContext db,
        CreditNote creditNote)
    {
        using var creditSaleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        creditSaleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        creditSaleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Credit Note Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 108m,
            dueAmount = 0m,
            creditNoteAppliedAmount = 50m,
            creditNoteRedemptions = new[]
            {
                new
                {
                    code = creditNote.Code,
                    amount = 10m,
                },
            },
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

        var response = await client.SendAsync(creditSaleRequest);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(10m, body.GetProperty("creditNoteAppliedAmount").GetDecimal());
        var updatedCreditNote = await db.CreditNotes.AsNoTracking().SingleAsync(c => c.Id == creditNote.Id);
        Assert.Equal(90m, updatedCreditNote.AvailableBalance);
    }

    [Fact]
    public async Task PreviewSaleReturn_ReturnsPreviewWithLineDetails()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Return Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 236m,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-001",
                    itemName = "Test Item",
                    quantity = 2m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            },
        });
        var saleResponse = await client.SendAsync(saleRequest);
        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
        var saleBody = await saleResponse.Content.ReadFromJsonAsync<JsonElement>();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleBody.GetProperty("saleId").GetGuid());
        var saleItemId = sale.Items[0].Id;

        using var previewRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/sales/{sale.Id}/returns/preview");
        previewRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        previewRequest.Content = JsonContent.Create(new
        {
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            items = new[]
            {
                new
                {
                    saleItemId,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = (decimal?)null,
                    notes = (string?)null,
                },
            },
        });

        var previewResponse = await client.SendAsync(previewRequest);

        Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
        var preview = await previewResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(sale.Id, preview.GetProperty("saleId").GetGuid());
        Assert.True(preview.GetProperty("hasFinancialAccess").GetBoolean());
        Assert.Single(preview.GetProperty("lines").EnumerateArray());
        Assert.True(preview.GetProperty("warnings").GetArrayLength() >= 0);
    }
}
