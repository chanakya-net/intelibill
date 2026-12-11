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

[Collection("Integration Tests")]
public sealed partial class DiscountPricingIntegrationTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private readonly ApiWebApplicationFactory _factory = new(fixture);

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task RecordSale_AppliesConfiguredBatchPercentageDiscount_SnapshotsFields()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(
            client,
            ownerToken,
            barcode,
            batchNumber: "B-BATCH-DISC-001",
            quantity: 5m,
            costPrice: 80m,
            salesPrice: 100m,
            taxRatePercent: 0m,
            taxIncluded: false);
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        var ruleId = await CreateDiscountRuleAsync(client, ownerToken, new
        {
            ruleType = "BatchPercentage",
            name = "10% off batch",
            description = (string?)null,
            percentage = 10m,
            thresholdAmount = (decimal?)null,
            inventoryBatchId = batchId,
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
                    batchNumber = "B-BATCH-DISC-001",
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
        Assert.Equal(90m, preview.GetProperty("totalAmount").GetDecimal());

        await VerifyBatchDiscountSnapshotAsync(client, ownerToken, barcode, batchId, ruleId, preview);
    }

    private async Task VerifyBatchDiscountSnapshotAsync(
        HttpClient client,
        string ownerToken,
        string barcode,
        Guid batchId,
        Guid ruleId,
        JsonElement preview)
    {
        var saleId = await RecordSaleAsync(client, ownerToken, new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Configured Batch Discount",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = preview.GetProperty("totalAmount").GetDecimal(),
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-BATCH-DISC-001",
                    itemName = "Test Item",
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

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).SingleAsync(s => s.Id == saleId);
        var item = Assert.Single(sale.Items);

        Assert.Equal(100m, sale.TotalBeforeDiscount);
        Assert.Equal(10m, sale.TotalDiscountAmount);
        Assert.Equal(90m, sale.TotalAmount);

        Assert.Equal(100m, item.PreTaxAmountBeforeDiscount);
        Assert.Equal(10m, item.ItemDiscountAmount);
        Assert.Equal(0m, item.SaleDiscountAmount);
        Assert.Equal(90m, item.TaxableAmount);
        Assert.Equal(90m, item.TotalAmount);

        Assert.Equal(InstantDiscountType.None, item.ItemDiscountOverrideType);
        Assert.Equal(0m, item.ItemDiscountOverrideValue);
        Assert.Equal(ruleId, item.ConfiguredBatchRuleId);
        Assert.Equal(10m, item.ConfiguredBatchRulePercentage);
    }

    [Fact]
    public async Task RecordSale_AppliesConfiguredSalePercentageDiscount_SnapshotsFields()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(
            client,
            ownerToken,
            barcode,
            batchNumber: "B-SALE-DISC-001",
            quantity: 5m,
            costPrice: 80m,
            salesPrice: 100m,
            taxRatePercent: 0m,
            taxIncluded: false);
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        var ruleId = await CreateDiscountRuleAsync(client, ownerToken, new
        {
            ruleType = "SalePercentage",
            name = "10% off sale",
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
                    batchNumber = "B-SALE-DISC-001",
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
        Assert.Equal(90m, preview.GetProperty("totalAmount").GetDecimal());
        Assert.NotEqual(JsonValueKind.Null, preview.GetProperty("configuredSaleRule").ValueKind);

        await VerifySalePercentageSnapshotAsync(client, ownerToken, barcode, batchId, ruleId, preview);
    }

    private async Task VerifySalePercentageSnapshotAsync(
        HttpClient client,
        string ownerToken,
        string barcode,
        Guid batchId,
        Guid ruleId,
        JsonElement preview)
    {
        var saleId = await RecordSaleAsync(client, ownerToken, new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Configured Sale Discount",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = preview.GetProperty("totalAmount").GetDecimal(),
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-SALE-DISC-001",
                    itemName = "Test Item",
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

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).SingleAsync(s => s.Id == saleId);
        var item = Assert.Single(sale.Items);

        Assert.Equal(100m, sale.TotalBeforeDiscount);
        Assert.Equal(10m, sale.TotalDiscountAmount);
        Assert.Equal(90m, sale.TotalAmount);

        Assert.Equal(ruleId, sale.ConfiguredSaleRuleId);
        Assert.Equal(DiscountRuleType.SalePercentage, sale.ConfiguredSaleRuleType);
        Assert.Equal(InstantDiscountType.None, sale.SaleDiscountOverrideType);
        Assert.Equal(0m, sale.SaleDiscountOverrideValue);

        Assert.Equal(0m, item.ItemDiscountAmount);
        Assert.Equal(10m, item.SaleDiscountAmount);
        Assert.Null(item.ConfiguredBatchRuleId);
        Assert.Null(item.ConfiguredBatchRulePercentage);
    }

    [Fact]
    public async Task PreviewAndRecordSale_CapsInstantSaleDiscountOverride_AtConfiguredPercentage()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(
            client,
            ownerToken,
            barcode,
            batchNumber: "B-CAP-001",
            quantity: 5m,
            costPrice: 80m,
            salesPrice: 100m,
            taxRatePercent: 0m,
            taxIncluded: false);
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        var ruleId = await CreateDiscountRuleAsync(client, ownerToken, new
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
            saleDiscount = new { type = (int)InstantDiscountType.Percentage, value = 50m },
            items = new[]
            {
                new
                {
                    inventoryBatchId = batchId,
                    barcode,
                    batchNumber = "B-CAP-001",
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

        Assert.Equal(10m, preview.GetProperty("totalDiscountAmount").GetDecimal());
        Assert.Equal(90m, preview.GetProperty("totalAmount").GetDecimal());

        await VerifyInstantDiscountLimitAsync(client, ownerToken, barcode, batchId, ruleId, preview);
    }

    private async Task VerifyInstantDiscountLimitAsync(
        HttpClient client,
        string ownerToken,
        string barcode,
        Guid batchId,
        Guid ruleId,
        JsonElement preview)
    {
        var saleId = await RecordSaleAsync(client, ownerToken, new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Capped override",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = preview.GetProperty("totalAmount").GetDecimal(),
            dueAmount = 0m,
            saleDiscount = new { type = (int)InstantDiscountType.Percentage, value = 50m },
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-CAP-001",
                    itemName = "Test Item",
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

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).SingleAsync(s => s.Id == saleId);
        var item = Assert.Single(sale.Items);

        Assert.Equal(ruleId, sale.ConfiguredSaleRuleId);
        Assert.Equal(DiscountRuleType.SalePercentage, sale.ConfiguredSaleRuleType);
        Assert.Equal(InstantDiscountType.Percentage, sale.SaleDiscountOverrideType);
        Assert.Equal(50m, sale.SaleDiscountOverrideValue);

        Assert.Equal(10m, sale.TotalDiscountAmount);
        Assert.Equal(10m, item.SaleDiscountAmount);
    }

    [Fact]
    public async Task RecordSale_AppliesConfiguredSaleThresholdPercentageDiscount_SnapshotsFields()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(
            client,
            ownerToken,
            barcode,
            batchNumber: "B-THRESH-001",
            quantity: 5m,
            costPrice: 80m,
            salesPrice: 100m,
            taxRatePercent: 0m,
            taxIncluded: false);
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        var ruleId = await CreateDiscountRuleAsync(client, ownerToken, new
        {
            ruleType = "SaleThresholdPercentage",
            name = "10% over 150",
            description = (string?)null,
            percentage = 10m,
            thresholdAmount = 150m,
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
                    batchNumber = "B-THRESH-001",
                    itemName = "Test Item",
                    quantity = 2m,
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

        Assert.Equal(20m, preview.GetProperty("totalDiscountAmount").GetDecimal());
        Assert.Equal(180m, preview.GetProperty("totalTaxableAmount").GetDecimal());
        Assert.Equal(180m, preview.GetProperty("totalAmount").GetDecimal());

        var line = preview.GetProperty("lines").EnumerateArray().Single();
        Assert.Equal(200m, line.GetProperty("preTaxAmountBeforeDiscount").GetDecimal());

        var previewRule = preview.GetProperty("configuredSaleRule");
        Assert.Equal(ruleId, previewRule.GetProperty("ruleId").GetGuid());
        Assert.Equal("SaleThresholdPercentage", previewRule.GetProperty("ruleType").GetString());
        Assert.Equal(10m, previewRule.GetProperty("percentage").GetDecimal());
        Assert.Equal(150m, previewRule.GetProperty("thresholdAmount").GetDecimal());

        await VerifyThresholdDiscountSnapshotAsync(client, ownerToken, barcode, batchId, ruleId, preview);
    }

    private async Task VerifyThresholdDiscountSnapshotAsync(
        HttpClient client,
        string ownerToken,
        string barcode,
        Guid batchId,
        Guid ruleId,
        JsonElement preview)
    {
        var saleId = await RecordSaleAsync(client, ownerToken, new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Threshold Discount",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = preview.GetProperty("totalAmount").GetDecimal(),
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-THRESH-001",
                    itemName = "Test Item",
                    quantity = 2m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            },
        });

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).SingleAsync(s => s.Id == saleId);
        var item = Assert.Single(sale.Items);

        Assert.Equal(200m, sale.TotalBeforeDiscount);
        Assert.Equal(20m, sale.TotalDiscountAmount);
        Assert.Equal(180m, sale.TotalAmount);

        Assert.Equal(ruleId, sale.ConfiguredSaleRuleId);
        Assert.Equal(DiscountRuleType.SaleThresholdPercentage, sale.ConfiguredSaleRuleType);
        Assert.Equal(10m, sale.ConfiguredSaleRulePercentage);
        Assert.Equal(150m, sale.ConfiguredSaleRuleThresholdAmount);

        Assert.Equal(20m, item.SaleDiscountAmount);
    }
}
