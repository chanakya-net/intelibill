using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class DiscountPricingIntegrationTests
{
    [Fact]
    public async Task PreviewSale_WhenClientPriceMismatch_ReturnsWarning()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(
            client,
            ownerToken,
            barcode,
            batchNumber: "B-MISMATCH-001",
            quantity: 5m,
            costPrice: 80m,
            salesPrice: 100m,
            taxRatePercent: 0m,
            taxIncluded: false);
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        var preview = await PreviewSaleAsync(client, ownerToken, new
        {
            saleDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
            items = new[]
            {
                new
                {
                    inventoryBatchId = batchId,
                    barcode,
                    batchNumber = "B-MISMATCH-001",
                    itemName = "Test Item",
                    quantity = 1m,
                    costPrice = 70m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    itemDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
                    clientLineKey = "line-1",
                },
            },
        });

        var warnings = preview.GetProperty("warnings").EnumerateArray().ToList();
        Assert.Contains(warnings, w => w.GetProperty("code").GetString() == "sale_preview.warning.client_price_mismatch"
            && w.GetProperty("clientLineKey").GetString() == "line-1");
    }

    [Fact]
    public async Task PreviewSale_WhenConfiguredSaleRuleButNoEligibleLines_ReturnsInfoAndDoesNotApplyRule()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(
            client,
            ownerToken,
            barcode,
            batchNumber: "B-NOELIG-001",
            quantity: 5m,
            costPrice: 80m,
            salesPrice: 100m,
            taxRatePercent: 0m,
            taxIncluded: false);
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        await CreateDiscountRuleAsync(client, ownerToken, new
        {
            ruleType = "SalePercentage",
            name = "10% configured",
            description = (string?)null,
            percentage = 10m,
            thresholdAmount = (decimal?)null,
            inventoryBatchId = (Guid?)null,
            startsAt = (DateTimeOffset?)null,
            endsAt = (DateTimeOffset?)null,
            belowCostConfirmed = false,
            belowCostConfirmationReason = (string?)null,
        });

        var preview = await PreviewSaleAsync(client, ownerToken, new
        {
            saleDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
            items = new[]
            {
                new
                {
                    inventoryBatchId = batchId,
                    barcode,
                    batchNumber = "B-NOELIG-001",
                    itemName = "Test Item",
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    itemDiscount = new { type = (int)InstantDiscountType.Flat, value = 20m },
                    clientLineKey = (string?)null,
                },
            },
        });

        Assert.Equal(JsonValueKind.Null, preview.GetProperty("configuredSaleRule").ValueKind);

        var line = preview.GetProperty("lines").EnumerateArray().Single();
        Assert.Equal(20m, line.GetProperty("itemDiscountAmount").GetDecimal());
        Assert.Equal(0m, line.GetProperty("saleDiscountAmount").GetDecimal());

        var infos = preview.GetProperty("infos").EnumerateArray().ToList();
        Assert.Contains(
            infos,
            i => i.GetProperty("code").GetString() == "sale_pricing.info.no_eligible_lines_for_configured_sale_discount");
    }

    [Fact]
    public async Task PreviewSale_WhenSaleDiscountRequestedButNoEligibleLines_ReturnsNoEligibleLinesError()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(
            client,
            ownerToken,
            barcode,
            batchNumber: "B-NOELIG-ERR-001",
            quantity: 5m,
            costPrice: 80m,
            salesPrice: 100m,
            taxRatePercent: 0m,
            taxIncluded: false);
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        var problem = await PreviewSaleExpectingBodyAsync(client, ownerToken, new
        {
            saleDiscount = new { type = (int)InstantDiscountType.Percentage, value = 10m },
            items = new[]
            {
                new
                {
                    inventoryBatchId = batchId,
                    barcode,
                    batchNumber = "B-NOELIG-ERR-001",
                    itemName = "Test Item",
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    itemDiscount = new { type = (int)InstantDiscountType.Flat, value = 20m },
                    clientLineKey = (string?)null,
                },
            },
        }, HttpStatusCode.BadRequest);

        Assert.Equal("SalePricing.NoEligibleLines", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task PreviewSale_WhenInstantItemDiscountWouldBeBelowCost_ReturnsError()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(
            client,
            ownerToken,
            barcode,
            batchNumber: "B-BELOWCOST-ITEM-001",
            quantity: 5m,
            costPrice: 80m,
            salesPrice: 100m,
            taxRatePercent: 0m,
            taxIncluded: false);
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        var problem = await PreviewSaleExpectingBodyAsync(client, ownerToken, new
        {
            saleDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
            items = new[]
            {
                new
                {
                    inventoryBatchId = batchId,
                    barcode,
                    batchNumber = "B-BELOWCOST-ITEM-001",
                    itemName = "Test Item",
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    itemDiscount = new { type = (int)InstantDiscountType.Flat, value = 999m },
                    clientLineKey = (string?)null,
                },
            },
        }, HttpStatusCode.BadRequest);

        Assert.Equal("SalePricing.ItemDiscountBelowCost", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task PreviewSale_WhenSaleDiscountWouldGoBelowCost_ReturnsError()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(
            client,
            ownerToken,
            barcode,
            batchNumber: "B-BELOWCOST-SALE-001",
            quantity: 5m,
            costPrice: 80m,
            salesPrice: 100m,
            taxRatePercent: 0m,
            taxIncluded: false);
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        var problem = await PreviewSaleExpectingBodyAsync(client, ownerToken, new
        {
            saleDiscount = new { type = (int)InstantDiscountType.Flat, value = 30m },
            items = new[]
            {
                new
                {
                    inventoryBatchId = batchId,
                    barcode,
                    batchNumber = "B-BELOWCOST-SALE-001",
                    itemName = "Test Item",
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    itemDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
                    clientLineKey = (string?)null,
                },
            },
        }, HttpStatusCode.BadRequest);

        Assert.Equal("SalePricing.SaleDiscountBelowCost", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task PreviewSale_DoesNotApplyDiscountRuleFromOtherShop()
    {
        using var client = CreateClient();
        var (email, token) = await RegisterWithEmailAsync(client);

        var shopAToken = await CreateShopAsync(client, token);
        await CreateDiscountRuleAsync(client, shopAToken, new
        {
            ruleType = "SalePercentage",
            name = "10% shop A",
            description = (string?)null,
            percentage = 10m,
            thresholdAmount = (decimal?)null,
            inventoryBatchId = (Guid?)null,
            startsAt = (DateTimeOffset?)null,
            endsAt = (DateTimeOffset?)null,
            belowCostConfirmed = false,
            belowCostConfirmationReason = (string?)null,
        });

        // Shop B belongs to a second device: one session is scoped to one shop, so the shop-A token
        // cannot also open shop B.
        var shopBToken = await CreateShopAsync(client, await SignInAsync(client, email));
        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(
            client,
            shopBToken,
            barcode,
            batchNumber: "B-SHOPB-001",
            quantity: 5m,
            costPrice: 80m,
            salesPrice: 100m,
            taxRatePercent: 0m,
            taxIncluded: false);
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        var preview = await PreviewSaleAsync(client, shopBToken, new
        {
            saleDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
            items = new[]
            {
                new
                {
                    inventoryBatchId = batchId,
                    barcode,
                    batchNumber = "B-SHOPB-001",
                    itemName = "Test Item",
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    itemDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
                    clientLineKey = (string?)null,
                },
            },
        });

        Assert.Equal(JsonValueKind.Null, preview.GetProperty("configuredSaleRule").ValueKind);
        Assert.Equal(0m, preview.GetProperty("totalDiscountAmount").GetDecimal());
        Assert.Equal(100m, preview.GetProperty("totalAmount").GetDecimal());
    }
}
