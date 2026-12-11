using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Intelibill.Application.Common.Errors;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class SalesOfflineSyncTests
{
    /// <summary>
    /// As with the snapshot stream, a removed membership invalidates the shop-scoped session, so
    /// the request never reaches the sync handler.
    /// </summary>
    [Fact]
    public async Task OfflineSync_WhenMembershipMissing_SessionIsRejected()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        var (memberUserId, email, password) = await AddShopUserAsync(client, ownerToken, shopId);
        var memberToken = await LoginAsync(client, email, password);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var memberships = await db.ShopMemberships
                .Where(sm => sm.UserId == memberUserId && sm.ShopId == shopId)
                .ToListAsync();
            db.ShopMemberships.RemoveRange(memberships);
            await db.SaveChangesAsync();
        }

        using var syncRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales/offline-sync");
        syncRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
        syncRequest.Content = JsonContent.Create(new
        {
            deviceId = "device-1",
            sales = new[]
            {
                new
                {
                    clientSaleId = $"offline-{Guid.NewGuid():N}",
                    invoiceNumber = "INV-TEST-0001",
                    soldAt = DateTimeOffset.UtcNow,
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
                    issuedByUserId = OfflineIssuer.Of(memberToken),
                    items = new[]
                    {
                        new
                        {
                            barcode = "BC-001",
                            batchNumber = "B-001",
                            itemName = "Test Item",
                            quantity = 1m,
                            costPrice = 80m,
                            salesPrice = 100m,
                            mrp = 120m,
                            taxRatePercent = 18m,
                            isPriceIncludingTax = false,
                            inventoryBatchId = Guid.NewGuid(),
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
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task OfflineSync_WhenBatchLimitExceeded_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var sales = Enumerable.Range(0, 51)
            .Select(i => new
            {
                clientSaleId = $"offline-{i}-{Guid.NewGuid():N}",
                invoiceNumber = $"INV-TEST-{i:0000}",
                soldAt = DateTimeOffset.UtcNow,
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
                items = new[]
                {
                    new
                    {
                        barcode = "BC-001",
                        batchNumber = "B-001",
                        itemName = "Test Item",
                        quantity = 1m,
                        costPrice = 80m,
                        salesPrice = 100m,
                        mrp = 120m,
                        taxRatePercent = 18m,
                        isPriceIncludingTax = false,
                        inventoryBatchId = Guid.NewGuid(),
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
            })
            .ToList();

        using var syncRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales/offline-sync");
        syncRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        syncRequest.Content = JsonContent.Create(new
        {
            deviceId = "device-1",
            sales,
        });

        var response = await client.SendAsync(syncRequest);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task OfflineSync_WhenHeaderDisagreesWithLines_HoldsForReviewWithoutPosting()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var itemId = inbound.GetProperty("itemId").GetGuid();
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();
        var invoiceNumber = await FirstLeasedInvoiceNumberAsync(client, ownerToken, "device-1");
        var clientSaleId = $"offline-{Guid.NewGuid():N}";

        var payload = OfflineSalePayload(
            clientSaleId,
            invoiceNumber,
            barcode,
            batchId,
            calculationVersion: 1,
            totalAmount: 1m,
            totalTaxAmount: 0m,
            subtotalBeforeDiscount: 1m);
        var result = await PostOfflineSaleAsync(client, ownerToken, payload);

        Assert.Equal("NeedsReview", result.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("saleId").ValueKind);
        Assert.Equal(Errors.Sale.OfflineArithmeticMismatch.Code, result.GetProperty("errors")[0].GetProperty("code").GetString());
        var total = result.GetProperty("mismatches").EnumerateArray().Single(m => m.GetProperty("path").GetString() == "totalAmount");
        Assert.Equal(1m, total.GetProperty("supplied").GetDecimal());
        Assert.Equal(118m, total.GetProperty("expected").GetDecimal());
        Assert.Equal("amount_mismatch", total.GetProperty("code").GetString());
        var caseId = result.GetProperty("reviewCaseId").GetGuid();
        var resent = await PostOfflineSaleAsync(client, ownerToken, payload);
        Assert.Equal("NeedsReview", resent.GetProperty("status").GetString());
        Assert.Equal(caseId, resent.GetProperty("reviewCaseId").GetGuid());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Sales.AnyAsync(s => s.ClientSaleId == clientSaleId));
        Assert.Equal(10m, (await db.InventoryBatches.SingleAsync(b => b.Id == batchId)).Quantity);
        Assert.Equal(10m, (await db.Inventory.SingleAsync(i => i.ItemId == itemId)).Quantity);
        Assert.False(
            await db.StockTransactions.AnyAsync(t => t.InventoryBatchId == batchId && t.TransactionType == StockTransactionType.Out));
        var shopId = Guid.Parse(
            new JwtSecurityTokenHandler().ReadJwtToken(ownerToken).Claims.Single(c => c.Type == "active_shop_id").Value);
        Assert.False(await db.CustomerLedgerEntries.AnyAsync(e => e.ShopId == shopId));
        var issue = await db.ReconciliationIssues.SingleAsync(i => i.ClientSaleId == clientSaleId);
        Assert.Equal(caseId, issue.Id);
        Assert.Equal(ReconciliationIssueType.ArithmeticConflict, issue.IssueType);
        Assert.Null(issue.SaleId);
        Assert.Contains("totalAmount supplied 1.00 expected 118.00", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OfflineSync_Version1_PreservesFrozenAmountsAfterCatalogPriceChange()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var barcode = UniqueBarcode();
        var batchId = (await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m)).GetProperty("inventoryBatchId").GetGuid();
        var invoiceNumber = await FirstLeasedInvoiceNumberAsync(client, ownerToken, "device-1");
        await RepriceBatchAsync(client, ownerToken, batchId, salesPrice: 200m, mrp: 250m);
        var clientSaleId = $"offline-{Guid.NewGuid():N}";

        var result = await PostOfflineSaleAsync(
            client,
            ownerToken,
            OfflineSalePayload(clientSaleId, invoiceNumber, barcode, batchId, calculationVersion: 1));

        Assert.Equal("SyncedWithWarnings", result.GetProperty("status").GetString());
        Assert.Empty(result.GetProperty("mismatches").EnumerateArray());
        Assert.Contains(
            result.GetProperty("warnings").EnumerateArray(),
            w => w.GetString()!.Contains("current 200", StringComparison.Ordinal));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).SingleAsync(s => s.ClientSaleId == clientSaleId);
        Assert.Equal(118m, sale.TotalAmount);
        Assert.Equal(18m, sale.TotalTaxAmount);
        Assert.Equal(100m, sale.Items[0].SalesPrice);
        Assert.Equal(118m, sale.Items[0].TotalAmount);
        Assert.Contains(
            await db.ReconciliationIssues.Where(i => i.ClientSaleId == clientSaleId).ToListAsync(),
            i => i.IssueType == ReconciliationIssueType.PricingVariance);
    }

    [Fact]
    public async Task OfflineSync_WhenCalculationVersionUnknown_HoldsForReviewWithoutPosting()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var barcode = UniqueBarcode();
        var batchId = (await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m)).GetProperty("inventoryBatchId").GetGuid();
        var invoiceNumber = await FirstLeasedInvoiceNumberAsync(client, ownerToken, "device-1");
        var clientSaleId = $"offline-{Guid.NewGuid():N}";

        var result = await PostOfflineSaleAsync(
            client,
            ownerToken,
            OfflineSalePayload(clientSaleId, invoiceNumber, barcode, batchId, calculationVersion: 9));

        Assert.Equal("NeedsReview", result.GetProperty("status").GetString());
        Assert.Equal(
            Errors.Sale.OfflineCalculationVersionUnsupported.Code,
            result.GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.Equal("calculationVersion", result.GetProperty("mismatches")[0].GetProperty("path").GetString());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Sales.AnyAsync(s => s.ClientSaleId == clientSaleId));
        Assert.Equal(10m, (await db.InventoryBatches.SingleAsync(b => b.Id == batchId)).Quantity);
    }
}
