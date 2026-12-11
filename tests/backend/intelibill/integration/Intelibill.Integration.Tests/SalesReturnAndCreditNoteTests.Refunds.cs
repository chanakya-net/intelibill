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

public sealed partial class SalesReturnAndCreditNoteTests
{
    [Fact]
    public async Task SaleReturn_UsesDiscountedPaidAmountForDefaultAndRequiresReasonForOverride()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-DISC-001", 10m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        using var previewSaleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales/preview");
        previewSaleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        ConfigureDiscountPreview(barcode, batchId, previewSaleRequest);

        var previewSaleResponse = await client.SendAsync(previewSaleRequest);
        Assert.Equal(HttpStatusCode.OK, previewSaleResponse.StatusCode);
        var previewSale = await previewSaleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var discountedTotal = previewSale.GetProperty("totalAmount").GetDecimal();

        using var recordSaleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        recordSaleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        ConfigureDiscountedSale(barcode, batchId, discountedTotal, recordSaleRequest);

        var saleResponse = await client.SendAsync(recordSaleRequest);
        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
        var saleBody = await saleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleId = saleBody.GetProperty("saleId").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItem = sale.Items.Single();

        var expectedMaxRefund = Math.Round(saleItem.TotalAmount / saleItem.Quantity, 2, MidpointRounding.AwayFromZero);
        var overrideRefundAmount = expectedMaxRefund + 1m;

        using var previewReturnRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns/preview");
        previewReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        await VerifyDiscountedRefundPreviewAsync(client, saleItem, expectedMaxRefund, previewReturnRequest);

        using var previewOverrideRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns/preview");
        previewOverrideRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        await VerifyRefundOverridePreviewAsync(client, saleItem, overrideRefundAmount, previewOverrideRequest);

        using var recordOverrideNoReasonRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordOverrideNoReasonRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        ConfigureUnjustifiedOverride(saleItem, overrideRefundAmount, recordOverrideNoReasonRequest);

        var recordNoReasonResponse = await client.SendAsync(recordOverrideNoReasonRequest);
        Assert.Equal(HttpStatusCode.BadRequest, recordNoReasonResponse.StatusCode);
        var problem = await recordNoReasonResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("SaleReturn.RefundOverrideReasonRequired", problem.GetProperty("title").GetString());

        using var recordOverrideWithReasonRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordOverrideWithReasonRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        await VerifyJustifiedOverrideAsync(client, saleItem, overrideRefundAmount, recordOverrideWithReasonRequest);

        var persistedReturn = await db.SaleReturns.Include(r => r.Items).SingleAsync(r => r.SaleId == saleId);
        var persistedItem = persistedReturn.Items.Single();
        Assert.Equal(expectedMaxRefund, persistedItem.MaxRefundAmount);
        Assert.Equal(overrideRefundAmount, persistedItem.ApprovedRefundAmount);
        Assert.Equal("Goodwill", persistedItem.Notes);
    }

    private static void ConfigureDiscountPreview(string barcode, Guid batchId, HttpRequestMessage previewSaleRequest)
    {
        previewSaleRequest.Content = JsonContent.Create(new
        {
            saleDiscount = new { type = (int)InstantDiscountType.Flat, value = 5m },
            items = new[]
            {
                new
                {
                    inventoryBatchId = batchId,
                    barcode,
                    batchNumber = "B-DISC-001",
                    itemName = "Discount Item",
                    quantity = 2m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    itemDiscount = new { type = (int)InstantDiscountType.Flat, value = 10m },
                    clientLineKey = (string?)null,
                },
            },
        });
    }

    private static void ConfigureDiscountedSale(
        string barcode,
        Guid batchId,
        decimal discountedTotal,
        HttpRequestMessage recordSaleRequest)
    {
        recordSaleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Discount Return Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = discountedTotal,
            dueAmount = 0m,
            saleDiscount = new { type = (int)InstantDiscountType.Flat, value = 5m },
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-DISC-001",
                    itemName = "Discount Item",
                    quantity = 2m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                    itemDiscount = new { type = (int)InstantDiscountType.Flat, value = 10m },
                },
            },
        });
    }

    private static async Task VerifyDiscountedRefundPreviewAsync(
        HttpClient client,
        SaleItem saleItem,
        decimal expectedMaxRefund,
        HttpRequestMessage previewReturnRequest)
    {
        previewReturnRequest.Content = JsonContent.Create(new
        {
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            items = new[]
            {
                new
                {
                    saleItemId = saleItem.Id,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = (decimal?)null,
                    notes = (string?)null,
                },
            },
        });

        var previewReturnResponse = await client.SendAsync(previewReturnRequest);
        Assert.Equal(HttpStatusCode.OK, previewReturnResponse.StatusCode);
        var previewReturn = await previewReturnResponse.Content.ReadFromJsonAsync<JsonElement>();
        var previewLine = previewReturn.GetProperty("lines").EnumerateArray().Single();
        var financial = previewLine.GetProperty("financial");
        Assert.Equal(expectedMaxRefund, financial.GetProperty("maxRefundAmount").GetDecimal());
        Assert.Equal(expectedMaxRefund, financial.GetProperty("approvedRefundAmount").GetDecimal());
    }

    private static async Task VerifyRefundOverridePreviewAsync(
        HttpClient client,
        SaleItem saleItem,
        decimal overrideRefundAmount,
        HttpRequestMessage previewOverrideRequest)
    {
        previewOverrideRequest.Content = JsonContent.Create(new
        {
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            items = new[]
            {
                new
                {
                    saleItemId = saleItem.Id,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = overrideRefundAmount,
                    notes = (string?)null,
                },
            },
        });

        var previewOverrideResponse = await client.SendAsync(previewOverrideRequest);
        Assert.Equal(HttpStatusCode.OK, previewOverrideResponse.StatusCode);
        var previewOverride = await previewOverrideResponse.Content.ReadFromJsonAsync<JsonElement>();
        var previewWarnings = previewOverride.GetProperty("warnings")
            .EnumerateArray()
            .Select(w => w.GetProperty("code").GetString()!)
            .ToList();
        Assert.Contains("sale_return.note_required.refund_override", previewWarnings);
    }

    private static void ConfigureUnjustifiedOverride(
        SaleItem saleItem,
        decimal overrideRefundAmount,
        HttpRequestMessage recordOverrideNoReasonRequest)
    {
        recordOverrideNoReasonRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Override refund",
            items = new[]
            {
                new
                {
                    saleItemId = saleItem.Id,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = overrideRefundAmount,
                    notes = (string?)null,
                },
            },
        });
    }

    private static async Task VerifyJustifiedOverrideAsync(
        HttpClient client,
        SaleItem saleItem,
        decimal overrideRefundAmount,
        HttpRequestMessage recordOverrideWithReasonRequest)
    {
        recordOverrideWithReasonRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Override refund",
            items = new[]
            {
                new
                {
                    saleItemId = saleItem.Id,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = overrideRefundAmount,
                    notes = "Goodwill",
                },
            },
        });

        var recordWithReasonResponse = await client.SendAsync(recordOverrideWithReasonRequest);
        Assert.Equal(HttpStatusCode.OK, recordWithReasonResponse.StatusCode);
        var recordedSale = await recordWithReasonResponse.Content.ReadFromJsonAsync<JsonElement>();
        var returnEntry = recordedSale.GetProperty("returns").EnumerateArray().Single();
        var returnItem = returnEntry.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(overrideRefundAmount, returnItem.GetProperty("approvedRefundAmount").GetDecimal());
    }

    [Fact]
    public async Task RecordSaleReturn_Restockable_UpdatesStockAndCreatesReturn()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var itemId = inboundBody.GetProperty("itemId").GetGuid();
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
        var saleId = saleBody.GetProperty("saleId").GetGuid();

        await VerifyRestockedReturnAsync(client, ownerToken, itemId, batchId, saleId);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    private async Task VerifyRestockedReturnAsync(
        HttpClient client,
        string ownerToken,
        Guid itemId,
        Guid batchId,
        Guid saleId)
#pragma warning restore CA1506
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItemId = sale.Items[0].Id;

        using var recordReturnRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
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
                    approvedRefundAmount = 118m,
                    notes = (string?)null,
                },
            },
        });

        var recordResponse = await client.SendAsync(recordReturnRequest);
        Assert.Equal(HttpStatusCode.OK, recordResponse.StatusCode);

        var recordBody = await recordResponse.Content.ReadFromJsonAsync<JsonElement>();

        var returns = recordBody.GetProperty("returns").EnumerateArray().ToList();
        var returnEntry = Assert.Single(returns);
        Assert.Equal(118m, returnEntry.GetProperty("totalRefundAmount").GetDecimal());

        var batch = await db.InventoryBatches.FirstAsync(b => b.Id == batchId);
        Assert.Equal(9m, batch.Quantity);

        var inv = await db.Inventory.FirstAsync(i => i.ItemId == itemId);
        Assert.Equal(9m, inv.Quantity);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task RecordSaleReturn_CreditNoteDestination_CreatesFetchableCreditNote()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var itemId = inboundBody.GetProperty("itemId").GetGuid();
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Credit Note Customer",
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
        var saleId = saleBody.GetProperty("saleId").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItemId = sale.Items[0].Id;
        var creditNoteExpiresAt = new DateTimeOffset(2026, 7, 19, 17, 17, 52, TimeSpan.Zero).AddTicks(8_385_152);

        using var recordReturnRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.CreditNote,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Return for store credit",
            creditNoteExpiresAt,
            creditNoteReason = "Store credit issued after return",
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

        var recordResponse = await client.SendAsync(recordReturnRequest);
        Assert.Equal(HttpStatusCode.OK, recordResponse.StatusCode);

        await VerifyCreditNoteDestinationAsync(client, ownerToken, creditNoteExpiresAt, recordResponse);
    }
#pragma warning restore CA1506

    private static async Task VerifyCreditNoteDestinationAsync(
        HttpClient client,
        string ownerToken,
        DateTimeOffset creditNoteExpiresAt,
        HttpResponseMessage recordResponse)
    {
        var recordBody = await recordResponse.Content.ReadFromJsonAsync<JsonElement>();
        var returnEntry = recordBody.GetProperty("returns").EnumerateArray().Single();
        var creditNote = returnEntry.GetProperty("creditNote");
        var code = creditNote.GetProperty("code").GetString();

        Assert.NotNull(code);
        Assert.Equal(118m, creditNote.GetProperty("originalAmount").GetDecimal());
        Assert.Equal(118m, creditNote.GetProperty("availableBalance").GetDecimal());
        Assert.Equal("Store credit issued after return", creditNote.GetProperty("reason").GetString());
        Assert.InRange(
            creditNote.GetProperty("expiresAt").GetDateTimeOffset().UtcDateTime,
            creditNoteExpiresAt.UtcDateTime.AddTicks(-9),
            creditNoteExpiresAt.UtcDateTime.AddTicks(9));

        var lookupCode = code.ToLowerInvariant();
        using var getCreditNoteRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/credit-notes/{lookupCode}");
        getCreditNoteRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var getCreditNoteResponse = await client.SendAsync(getCreditNoteRequest);
        Assert.Equal(HttpStatusCode.OK, getCreditNoteResponse.StatusCode);

        var fetchedCreditNote = await getCreditNoteResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, fetchedCreditNote!.GetProperty("code").GetString());
        Assert.Equal(118m, fetchedCreditNote.GetProperty("originalAmount").GetDecimal());
        Assert.Equal("Store credit issued after return", fetchedCreditNote.GetProperty("reason").GetString());
        Assert.InRange(
            fetchedCreditNote.GetProperty("expiresAt").GetDateTimeOffset().UtcDateTime,
            creditNoteExpiresAt.UtcDateTime.AddTicks(-9),
            creditNoteExpiresAt.UtcDateTime.AddTicks(9));

        var partialCode = Uri.EscapeDataString(code[^4..].ToLowerInvariant());
        using var searchByCodeRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/credit-notes?search={partialCode}");
        searchByCodeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var searchByCodeResponse = await client.SendAsync(searchByCodeRequest);
        Assert.Equal(HttpStatusCode.OK, searchByCodeResponse.StatusCode);
        var searchByCodeBody = await searchByCodeResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, searchByCodeBody.GetProperty("totalCount").GetInt32());
        Assert.Equal(code, searchByCodeBody.GetProperty("items")[0].GetProperty("code").GetString());

        using var searchByCustomerRequest = new HttpRequestMessage(HttpMethod.Get, "/api/credit-notes?search=credit%20note%20customer");
        searchByCustomerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var searchByCustomerResponse = await client.SendAsync(searchByCustomerRequest);
        Assert.Equal(HttpStatusCode.OK, searchByCustomerResponse.StatusCode);
        var searchByCustomerBody = await searchByCustomerResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, searchByCustomerBody.GetProperty("totalCount").GetInt32());
    }
}
