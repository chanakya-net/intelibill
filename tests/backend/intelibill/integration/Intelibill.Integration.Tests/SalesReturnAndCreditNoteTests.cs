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
public sealed class SalesReturnAndCreditNoteTests(PostgreSqlTestFixture fixture) : SalesControllerTestBase(fixture)
{
    [Fact]
    public async Task RecordSale_WithCreditNoteRedemption_ConsumesBalanceAtomically()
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
        Assert.Single(persistedCreditNote.Redemptions);
        Assert.Equal(50m, persistedCreditNote.Redemptions[0].Amount);
    }

    [Fact]
    public async Task RecordSale_WithClientAppliedAmountMismatch_UsesCreditNoteRedemptionTotal()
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

        var previewSaleResponse = await client.SendAsync(previewSaleRequest);
        Assert.Equal(HttpStatusCode.OK, previewSaleResponse.StatusCode);
        var previewSale = await previewSaleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var discountedTotal = previewSale.GetProperty("totalAmount").GetDecimal();

        using var recordSaleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        recordSaleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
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

        using var previewOverrideRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns/preview");
        previewOverrideRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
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

        using var recordOverrideNoReasonRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordOverrideNoReasonRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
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

        var recordNoReasonResponse = await client.SendAsync(recordOverrideNoReasonRequest);
        Assert.Equal(HttpStatusCode.BadRequest, recordNoReasonResponse.StatusCode);
        var problem = await recordNoReasonResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("SaleReturn.RefundOverrideReasonRequired", problem.GetProperty("title").GetString());

        using var recordOverrideWithReasonRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordOverrideWithReasonRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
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

        var persistedReturn = await db.SaleReturns.Include(r => r.Items).SingleAsync(r => r.SaleId == saleId);
        var persistedItem = persistedReturn.Items.Single();
        Assert.Equal(expectedMaxRefund, persistedItem.MaxRefundAmount);
        Assert.Equal(overrideRefundAmount, persistedItem.ApprovedRefundAmount);
        Assert.Equal("Goodwill", persistedItem.Notes);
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

    [Fact]
    public async Task RecordSale_WithCreditNoteAndConcurrentRequests_DoesNotOverRedeemCreditNote()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        using var seedSaleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        seedSaleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        seedSaleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Seed Customer",
            customerPhone = "+919876543211",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 236m,
            dueAmount = 0m,
            creditNoteAppliedAmount = 0m,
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
            }
        });

        using var makeSaleResponse = await client.SendAsync(seedSaleRequest);
        makeSaleResponse.EnsureSuccessStatusCode();
        var saleBody = await makeSaleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleId = saleBody.GetProperty("saleId").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItemId = sale.Items[0].Id;

        using var recordReturnRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.CreditNote,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Return for store credit",
            creditNoteExpiresAt = (DateTimeOffset?)null,
            creditNoteReason = "Concurrent redemption setup",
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
        var recordReturnResponse = await client.SendAsync(recordReturnRequest);
        var recordReturnContent = await recordReturnResponse.Content.ReadAsStringAsync();
        Assert.True(recordReturnResponse.StatusCode == HttpStatusCode.OK, recordReturnContent);

        var recordBody = JsonSerializer.Deserialize<JsonElement>(recordReturnContent);
        var returnEntry = recordBody.GetProperty("returns").EnumerateArray().Single();
        var creditNoteCode = returnEntry.GetProperty("creditNote").GetProperty("code").GetString();
        Assert.NotNull(creditNoteCode);
        var creditNoteServiceId = await AddServiceAsync(client, ownerToken, "Credit Test Service", 100m);
        var setupNote = await db.CreditNotes.SingleAsync(c => c.Code == creditNoteCode);
        Assert.Equal(118m, setupNote.AvailableBalance);

        async Task<HttpResponseMessage> sendConcurrentSale()
        {
            var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
            saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            saleRequest.Content = JsonContent.Create(new
            {
                idempotencyKey = $"sale-{Guid.NewGuid():N}",
                customerId = (Guid?)null,
                customerName = "Concurrent credit customer",
                customerPhone = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
                paymentMethod = (int)PaymentMethod.Cash,
                paidAmount = 18m,
                dueAmount = 0m,
                creditNoteAppliedAmount = 100m,
                creditNoteRedemptions = new[]
                {
                    new
                    {
                        code = creditNoteCode,
                        amount = 100m,
                    },
                },
                items = new[]
                {
                    new
                    {
                        barcode = "SVC-CRDT",
                        batchNumber = string.Empty,
                        itemName = "Credit Test Service",
                        quantity = 1m,
                        costPrice = 0m,
                        salesPrice = 100m,
                        mrp = 0m,
                        taxRatePercent = 18m,
                        isPriceIncludingTax = false,
                        inventoryBatchId = Guid.Empty,
                        lineType = "Service",
                        serviceId = creditNoteServiceId,
                    }
                }
            });

            return await client.SendAsync(saleRequest);
        }

        var first = Task.Run(sendConcurrentSale);
        var second = Task.Run(sendConcurrentSale);
        var responses = await Task.WhenAll(first, second);

        var responseBodies = await Task.WhenAll(responses.Select(async r =>
            $"{r.StatusCode}:{await r.Content.ReadAsStringAsync()}"));
        var statusSummary = string.Join(", ", responseBodies);
        Console.WriteLine(statusSummary);

        var statusCodes = responses.Select(r => r.StatusCode).ToList();
        Assert.True(statusCodes.Count(codeValue => codeValue == HttpStatusCode.Created) == 1, statusSummary);
        Assert.Contains(HttpStatusCode.Created, statusCodes);
        Assert.True(statusCodes.Count(codeValue => codeValue != HttpStatusCode.Created) == 1, statusSummary);

        var failedResponse = responses.First(r => r.StatusCode != HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.Conflict, failedResponse.StatusCode);
        var failedError = await failedResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(default, failedError);
        Assert.True(failedError.TryGetProperty("errors", out var failedErrors) && failedErrors.ValueKind == JsonValueKind.Array);
        var failedErrorCodes = failedErrors.EnumerateArray()
            .Select(error => error.GetProperty("code").GetString())
            .ToList();
        Assert.True(
            failedErrorCodes.Contains("CreditNote.RedeemConflict") || failedErrorCodes.Contains("CreditNote.InsufficientBalance"),
            "Expected redemption failure to be clearly reported.");
        Assert.DoesNotContain("CreditNote.NotFound", failedErrorCodes);

        await using var verificationScope = _factory.Services.CreateAsyncScope();
        var verificationDb = verificationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var dbNote = await verificationDb.CreditNotes.SingleAsync(c => c.Code == creditNoteCode);
        var dbRedemptions = await verificationDb.CreditNoteRedemptions
            .Where(r => r.CreditNoteId == dbNote.Id)
            .ToListAsync();

        Assert.Equal(18m, dbNote.AvailableBalance);
        Assert.Single(dbRedemptions);
    }

    [Fact]
    public async Task RecordSale_WithCreditNoteAndConcurrentRequestsWithSameIdempotency_DoesNotErrorAndReturnsSameSale()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();
        var idempotencyKey = $"sale-{Guid.NewGuid():N}";

        using var scope = _factory.Services.CreateScope();
        var setupDb = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        using var seedSaleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        seedSaleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        seedSaleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"seed-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Seed Customer",
            customerPhone = "+919876543211",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 236m,
            dueAmount = 0m,
            creditNoteAppliedAmount = 0m,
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
            }
        });

        var seedSaleResponse = await client.SendAsync(seedSaleRequest);
        seedSaleResponse.EnsureSuccessStatusCode();
        var seedSaleBody = await seedSaleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleId = seedSaleBody.GetProperty("saleId").GetGuid();

        var seededSale = await setupDb.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItemId = seededSale.Items[0].Id;
        using var returnRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        var creditNoteServiceId = await AddServiceAsync(client, ownerToken, "Credit Test Service", 100m);
        returnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        returnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.CreditNote,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Concurrent same-key credit setup",
            creditNoteExpiresAt = (DateTimeOffset?)null,
            creditNoteReason = "Concurrent same-key setup",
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
        var returnResponse = await client.SendAsync(returnRequest);
        var returnContent = await returnResponse.Content.ReadAsStringAsync();
        Assert.True(returnResponse.StatusCode == HttpStatusCode.OK, returnContent);

        var returnBody = JsonSerializer.Deserialize<JsonElement>(returnContent);
        var returnEntry = returnBody.GetProperty("returns").EnumerateArray().Single();
        var creditNoteCode = returnEntry.GetProperty("creditNote").GetProperty("code").GetString();
        Assert.NotNull(creditNoteCode);
        var customerPhone = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}";

        async Task<HttpResponseMessage> sendConcurrentSale()
        {
            var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
            saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            saleRequest.Content = JsonContent.Create(new
            {
                idempotencyKey,
                customerId = (Guid?)null,
                customerName = "Concurrent credit customer",
                customerPhone,
                paymentMethod = (int)PaymentMethod.Cash,
                paidAmount = 18m,
                dueAmount = 0m,
                creditNoteAppliedAmount = 100m,
                creditNoteRedemptions = new[]
                {
                    new
                    {
                        code = creditNoteCode,
                        amount = 100m,
                    },
                },
                items = new[]
                {
                    new
                    {
                        barcode = "SVC-CRDT",
                        batchNumber = string.Empty,
                        itemName = "Credit Test Service",
                        quantity = 1m,
                        costPrice = 0m,
                        salesPrice = 100m,
                        mrp = 0m,
                        taxRatePercent = 18m,
                        isPriceIncludingTax = false,
                        inventoryBatchId = Guid.Empty,
                        lineType = "Service",
                        serviceId = creditNoteServiceId,
                    }
                }
            });

            return await client.SendAsync(saleRequest);
        }

        var first = Task.Run(sendConcurrentSale);
        var second = Task.Run(sendConcurrentSale);
        var responses = await Task.WhenAll(first, second);

        var statusCodes = responses.Select(response => response.StatusCode).ToList();
        Assert.DoesNotContain(HttpStatusCode.InternalServerError, statusCodes);
        Assert.All(statusCodes, code => Assert.Equal(HttpStatusCode.Created, code));

        var saleIds = await Task.WhenAll(responses.Select(async response =>
        {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            return body.GetProperty("saleId").GetGuid();
        }));

        Assert.Single(saleIds.Distinct());

        using var verificationScope = _factory.Services.CreateAsyncScope();
        var verificationDb = verificationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var dbNote = await verificationDb.CreditNotes.SingleAsync(c => c.Code == creditNoteCode);
        var dbRedemptions = await verificationDb.CreditNoteRedemptions
            .Where(r => r.CreditNoteId == dbNote.Id)
            .ToListAsync();
        var saleCount = await verificationDb.Sales.CountAsync(s => s.IdempotencyKey == idempotencyKey);

        Assert.Equal(18m, dbNote.AvailableBalance);
        Assert.Single(dbRedemptions);
        Assert.Equal(1, saleCount);
    }

    [Fact]
    public async Task RecordSaleReturn_CreditNoteReasonTooLong_ReturnsValidationError()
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
            customerName = "Credit Note Customer",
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
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.CreditNote,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Return for store credit",
            creditNoteReason = new string('x', 1001),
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

        var response = await client.SendAsync(recordReturnRequest);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("One or more validation errors occurred.", problem.GetProperty("title").GetString());
        Assert.Contains(
            problem.GetProperty("errors").EnumerateArray(),
            error => error.GetProperty("code").GetString() == "CreditNoteReason");
    }

    [Fact]
    public async Task RecordSaleReturn_Wastage_DoesNotRestock()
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
            customerName = "Wastage Customer",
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

        using var recordReturnRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Return wastage",
            items = new[]
            {
                new
                {
                    saleItemId,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Wastage,
                    approvedRefundAmount = 100m,
                    notes = "Damaged packaging",
                },
            },
        });

        var recordResponse = await client.SendAsync(recordReturnRequest);
        Assert.Equal(HttpStatusCode.OK, recordResponse.StatusCode);

        var batch = await db.InventoryBatches.FirstAsync(b => b.Id == batchId);
        Assert.Equal(8m, batch.Quantity);

        var inv = await db.Inventory.FirstAsync(i => i.ItemId == itemId);
        Assert.Equal(8m, inv.Quantity);
    }

    [Fact]
    public async Task VoidSaleReturn_ReturnsNoContent()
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
            customerName = "Void Return Customer",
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

        using var recordReturnRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Return to void",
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
        var saleReturnId = returns[0].GetProperty("saleReturnId").GetGuid();

        using var voidRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/sales/returns/{saleReturnId}/void");
        voidRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        voidRequest.Content = JsonContent.Create(new
        {
            reason = "Customer changed mind",
        });

        var voidResponse = await client.SendAsync(voidRequest);
        Assert.Equal(HttpStatusCode.NoContent, voidResponse.StatusCode);
    }

    [Fact]
    public async Task GetSaleByReturnNumber_ReturnsSale()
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
            customerName = "Lookup Customer",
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

        using var recordReturnRequest = new HttpRequestMessage(
            HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Lookup return",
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
        var returnNumber = recordBody.GetProperty("returns")[0].GetProperty("returnNumber").GetString()!;

        using var lookupRequest = new HttpRequestMessage(
            HttpMethod.Get, $"/api/sales/returns/{returnNumber}");
        lookupRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var lookupResponse = await client.SendAsync(lookupRequest);

        Assert.Equal(HttpStatusCode.OK, lookupResponse.StatusCode);
        var lookup = await lookupResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(saleId, lookup.GetProperty("saleId").GetGuid());
    }

    [Fact]
    public async Task GetSaleByReturnNumber_NonExistent_ReturnsNoContent()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        using var request = new HttpRequestMessage(
            HttpMethod.Get, "/api/sales/returns/NONEXISTENT");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task RecordSaleReturn_StaffGetsForbidden()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var ownerScopedToken = await CreateShopAsync(client, ownerToken);

        var staffEmail = UniqueEmail();
        var staffPassword = "Pass123!Aa";
        using var addUserRequest = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        addUserRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerScopedToken);
        addUserRequest.Content = JsonContent.Create(new
        {
            shopIds = new[] { await GetShopIdFromTokenAsync(client, ownerScopedToken) },
            email = staffEmail,
            firstName = "Staff",
            lastName = "Returns",
            phoneNumber = "+919876543211",
            password = staffPassword,
            confirmPassword = staffPassword,
            role = "Staff",
        });
        var addUserResponse = await client.SeedVerifiedStaffAsync(addUserRequest);
        addUserResponse.EnsureSuccessStatusCode();

        var staffToken = await LoginAsync(client, staffEmail, staffPassword);

        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"/api/sales/{Guid.NewGuid()}/returns");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        request.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = (string?)null,
            items = Array.Empty<object>(),
        });
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task VoidSaleReturn_StaffGetsForbidden()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var ownerScopedToken = await CreateShopAsync(client, ownerToken);

        var staffEmail = UniqueEmail();
        var staffPassword = "Pass123!Aa";
        using var addUserRequest = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        addUserRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerScopedToken);
        addUserRequest.Content = JsonContent.Create(new
        {
            shopIds = new[] { await GetShopIdFromTokenAsync(client, ownerScopedToken) },
            email = staffEmail,
            firstName = "Staff",
            lastName = "Void",
            phoneNumber = "+919876543211",
            password = staffPassword,
            confirmPassword = staffPassword,
            role = "Staff",
        });
        var addUserResponse = await client.SeedVerifiedStaffAsync(addUserRequest);
        addUserResponse.EnsureSuccessStatusCode();

        var staffToken = await LoginAsync(client, staffEmail, staffPassword);

        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"/api/sales/returns/{Guid.NewGuid()}/void");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        request.Content = JsonContent.Create(new { reason = "Test" });
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task VoidSaleReturn_WithUnredeemedCreditNote_VoidsNoteAndReturn()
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
            customerName = "Credit Note Customer",
            customerPhone = (string?)null,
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
        var saleId = (await saleResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItemId = sale.Items[0].Id;
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        using var recordReturnRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Return for credit note void test",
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
        var saleReturnId = recordBody.GetProperty("returns").EnumerateArray().First().GetProperty("saleReturnId").GetGuid();

        var creditNote = CreditNote.Issue(shopId, saleReturnId, 118m, "Store credit", $"CN-{Guid.NewGuid():N}"[..16], null).Value;
        db.CreditNotes.Add(creditNote);
        await db.SaveChangesAsync();

        using var voidRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/returns/{saleReturnId}/void");
        voidRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        voidRequest.Content = JsonContent.Create(new { reason = "Issued credit note by mistake" });

        var voidResponse = await client.SendAsync(voidRequest);
        Assert.Equal(HttpStatusCode.NoContent, voidResponse.StatusCode);

        await using var verifyScope = _factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var voidedNote = await verifyDb.CreditNotes.FirstAsync(cn => cn.Id == creditNote.Id);
        Assert.True(voidedNote.IsVoided);
        Assert.Equal("Issued credit note by mistake", voidedNote.VoidReason);
    }

    [Fact]
    public async Task VoidSaleReturn_WithRedeemedCreditNote_ReturnsConflict()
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
            customerName = "Redeemed Note Customer",
            customerPhone = (string?)null,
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
        var saleId = (await saleResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItemId = sale.Items[0].Id;
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        using var recordReturnRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Return for redeemed note conflict test",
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
        var saleReturnId = recordBody.GetProperty("returns").EnumerateArray().First().GetProperty("saleReturnId").GetGuid();

        var creditNote = CreditNote.Issue(shopId, saleReturnId, 118m, "Store credit", $"CN-{Guid.NewGuid():N}"[..16], null).Value;
        creditNote.Redeem(shopId, saleId, 50m);
        db.CreditNotes.Add(creditNote);
        await db.SaveChangesAsync();

        using var voidRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/returns/{saleReturnId}/void");
        voidRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        voidRequest.Content = JsonContent.Create(new { reason = "Trying to void but note is redeemed" });

        var voidResponse = await client.SendAsync(voidRequest);
        Assert.Equal(HttpStatusCode.Conflict, voidResponse.StatusCode);
    }
}
