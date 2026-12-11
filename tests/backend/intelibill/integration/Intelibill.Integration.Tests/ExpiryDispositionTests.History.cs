using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using ClosedXML.Excel;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Integration.Tests;

public sealed partial class ExpiryDispositionTests
{
    private Task<int> SetQuarantinedQuantityAsync(Guid batchId, decimal quantity) =>
        QueryAsync(
            db => db.Database.ExecuteSqlAsync($"UPDATE inventory_batches SET quarantined_quantity = {quantity} WHERE id = {batchId}"));

    [Fact]
    public async Task Disposition_ReplayRefusesLostOwnerAuthority()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var held = await RecoverAsync(shop, sale);
        var key = Guid.NewGuid().ToString();
        using (var posted = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version, key: key))
        {
            Assert.True(posted.IsSuccessStatusCode, await posted.Content.ReadAsStringAsync());
        }

        await QueryAsync(
            db => db.Database.ExecuteSqlAsync(
                $"""
                UPDATE shop_memberships SET role = 'Manager', authority_version = authority_version + 1 WHERE shop_id =
                {held.Batch.ShopId}
                """));
        using var replay = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version, key: key);
        Assert.False(replay.IsSuccessStatusCode);
        await using var scope = Factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<Intelibill.Application.Features.Expiry.BatchDispositionService>();
        var denied = await service.PostAsync(
            held.Batch.ShopId,
            held.Batch.CreatedBy,
            sale.BatchId,
            new(key, held.Batch.Version, held.Root, "Dispose", 2m, "Recovered goods disposal"),
            null,
            default);
        Assert.Equal("Auth.SessionInvalidated", denied.FirstError.Code);
    }

    [Fact]
    public async Task Disposition_ClosedPeriodRefusesNewMutationButRetainsPriorReplay()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var held = await RecoverAsync(shop, sale);
        var key = Guid.NewGuid().ToString();
        using (var posted = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version, 1m, key))
        {
            Assert.True(posted.IsSuccessStatusCode, await posted.Content.ReadAsStringAsync());
        }

        await QueryAsync(async db =>
        {
            var period = await db.PostingPeriods.SingleAsync(x => x.ShopId == held.Batch.ShopId);
            var closed = period.Close(held.Batch.CreatedBy, DateTimeOffset.UtcNow, period.EndDate.AddDays(1), "Closed fixture month");
            Assert.False(closed.IsError);
            db.Add(closed.Value);
            return await db.SaveChangesAsync();
        });
        using (var replay = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version, 1m, key))
        {
            Assert.True(replay.IsSuccessStatusCode, await replay.Content.ReadAsStringAsync());
        }

        var batch = await BatchAsync(sale);
        using var refused = await DisposeAsync(shop, sale.BatchId, held.Root, batch.Version, 1m);
        await AssertCodeAsync(refused, "PostingPeriod.Closed");
        Assert.Equal((6m, 1m), ((await BatchAsync(sale)).Quantity, (await BatchAsync(sale)).QuarantinedQuantity));
    }

    [Fact]
    public async Task PhysicalAndQuarantinedValuation_AreReportedSeparately()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        await RecoverAsync(shop, sale);
        using var response = await SendAsync(shop, HttpMethod.Get, "/api/inventory/batches");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var batch = Assert.Single(body.EnumerateArray(), x => x.GetProperty("id").GetGuid() == sale.BatchId);
        Assert.Equal(560m, batch.GetProperty("physicalRecordedValue").GetDecimal());
        Assert.Equal(160m, batch.GetProperty("quarantinedRecordedValue").GetDecimal());
        Assert.Equal(400m, batch.GetProperty("unquarantinedRecordedValue").GetDecimal());
        using var dashboard = await SendAsync(shop, HttpMethod.Get, "/api/dashboard");
        Assert.True(dashboard.IsSuccessStatusCode, await dashboard.Content.ReadAsStringAsync());
        var summary = await dashboard.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(560m, summary.GetProperty("stockValue").GetDecimal());
        Assert.Equal(2m, summary.GetProperty("quarantinedStockQuantity").GetDecimal());
        Assert.Equal(160m, summary.GetProperty("quarantinedStockValue").GetDecimal());
    }
    [Fact]
    public async Task ReturnAccountingAndExport_ReverseCogsOnce_AndRecognizeOnlyExplicitDisposal()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var held = await RecoverAsync(shop, sale);
        using (var report = await SendAsync(shop, HttpMethod.Get, $"/api/sales/profit-loss?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}"))
        {
            var e = (await report.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("summary").GetProperty("economics");
            Assert.Equal(240m, e.GetProperty("cogs").GetDecimal());
            Assert.Equal(0m, e.GetProperty("stockLoss").GetDecimal());
        }
        using (var posted = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version))
        {
            Assert.True(posted.IsSuccessStatusCode, await posted.Content.ReadAsStringAsync());
        }

        using (var report = await SendAsync(shop, HttpMethod.Get, $"/api/sales/profit-loss?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}"))
        {
            var e = (await report.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("summary").GetProperty("economics");
            Assert.Equal(240m, e.GetProperty("cogs").GetDecimal());
            Assert.Equal(160m, e.GetProperty("stockLoss").GetDecimal());
        }
        using var export = await SendAsync(
            shop,
            HttpMethod.Get,
            $"/api/exports/profit-loss?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}&format=xlsx");
        Assert.True(export.IsSuccessStatusCode, await export.Content.ReadAsStringAsync());
        using var stream = new MemoryStream(await export.Content.ReadAsByteArrayAsync());
        using var book = new XLWorkbook(stream);
        var sheet = book.Worksheet("Profit & Loss");
        Assert.Equal(240m, sheet.RowsUsed().Single(x => x.Cell(1).GetString() == "COGS").Cell(2).GetValue<decimal>());
        Assert.Equal(160m, sheet.RowsUsed().Single(x => x.Cell(1).GetString() == "Stock loss").Cell(2).GetValue<decimal>());
    }
    [Fact]
    public async Task FractionalDisposition_ConservesQuantityAndRecordedCostAcrossPartialDisposals()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m, fractional: true);
        var held = await RecoverAsync(shop, sale, 2.125m);
        using (var first = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version, .125m))
        {
            Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());
        }

        var batch = await BatchAsync(sale);
        Assert.Equal((7m, 2m), (batch.Quantity, batch.QuarantinedQuantity));
        using (var rest = await DisposeAsync(shop, sale.BatchId, held.Root, batch.Version))
        {
            Assert.True(rest.IsSuccessStatusCode, await rest.Content.ReadAsStringAsync());
        }

        batch = await BatchAsync(sale);
        Assert.Equal((5m, 0m), (batch.Quantity, batch.QuarantinedQuantity));
        var losses = await QueryAsync(db => db.InventoryAdjustments.Where(x => x.InventoryBatchId == batch.Id).ToListAsync());
        Assert.Equal(2, losses.Count);
        Assert.Equal(2.125m, losses.Sum(x => x.Quantity));
        Assert.Equal(170m, losses.Sum(x => x.CostImpact));
    }

    [Fact]
    public async Task OrdinaryCountAndAdjustmentVoids_PreserveOriginalQuarantinedSubset()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var held = await RecoverAsync(shop, sale);
        using (var counted = await SendAsync(
            shop,
            HttpMethod.Post,
            $"/api/inventory/batches/{sale.BatchId}/count",
            new { expectedVersion = held.Batch.Version, countedQuantity = 10m, reason = "Physical count includes held units" }))
        {
            Assert.True(counted.IsSuccessStatusCode, await counted.Content.ReadAsStringAsync());
        }

        foreach (var direction in new[] { 1, 2 })
        {
            using var adjustment = await SendAsync(
                shop,
                HttpMethod.Post,
                $"/api/inventory/batches/{sale.BatchId}/adjust",
                new { direction, reason = direction == 1 ? 9 : 6, quantity = 1m, notes = "Ordinary stock correction" });
            Assert.True(adjustment.IsSuccessStatusCode, await adjustment.Content.ReadAsStringAsync());
            var id = (await adjustment.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("adjustmentId").GetGuid();
            Assert.Equal(2m, (await BatchAsync(sale)).QuarantinedQuantity);
            using var reversed = await SendAsync(
                shop,
                HttpMethod.Post,
                $"/api/inventory/adjustments/{id}/void",
                new { reason = "Correction entered incorrectly" });
            Assert.True(reversed.IsSuccessStatusCode, await reversed.Content.ReadAsStringAsync());
            var batch = await BatchAsync(sale);
            Assert.Equal((10m, 2m), (batch.Quantity, batch.QuarantinedQuantity));
        }
    }
    [Fact]
    public async Task SourceLineInsert_CannotClaimAnotherShopsRoot()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var held = await RecoverAsync(shop, sale);
        using var other = await OpenShopAsync();
        var otherSale = await SellGoodsAsync(other, quantity: 5m);
        var claimedRoot = (await RecoverAsync(other, otherSale)).Root;
        await using var db = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(RuntimeConnectionString).UseSnakeCaseNamingConvention().Options);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT set_config('app.active_shop_id', {held.Batch.ShopId.ToString()}, true)");
        var exception = await Assert.ThrowsAsync<Npgsql.PostgresException>(async () =>
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO sale_return_items (id,sale_return_id,shop_id,sale_id,sale_item_id,quantity,condition,
                    original_cost_price,original_sales_price,
                    original_tax_rate_percent,original_is_price_including_tax,max_refund_amount,approved_refund_amount,
                        taxable_amount,tax_amount,notes,
                    adjustment_taxable_amount,adjustment_tax_amount,adjustment_non_tax_amount,quarantine_change_id,
                        quarantined_quantity,disposition_reason_code,created_at)
                SELECT {Guid.NewGuid()},sale_return_id,shop_id,sale_id,sale_item_id,quantity,condition,
                    original_cost_price,original_sales_price,
                    original_tax_rate_percent,original_is_price_including_tax,max_refund_amount,approved_refund_amount,
                        taxable_amount,tax_amount,notes,
                    adjustment_taxable_amount,adjustment_tax_amount,adjustment_non_tax_amount,{claimedRoot},
                        quarantined_quantity,disposition_reason_code,created_at
                FROM sale_return_items WHERE sale_return_id = {held.Return}
                """);
            await tx.CommitAsync();
        });
        Assert.Equal(Npgsql.PostgresErrorCodes.ForeignKeyViolation, exception.SqlState);
    }
    [Fact]
    public async Task MissingDateDisposal_DoesNotRelabelUnknownDatesAsExpired()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m, missingDate: true);
        using (var policy = await SendAsync(
            shop,
            HttpMethod.Put,
            "/api/expiry-policies",
            new
            {
                expectedCatalogVersion = 1,
                policy = new { mode = 0, expiryRequired = true, sellThroughExpiryDate = true, warningDays = 7, overrideAllowed = false },
                reason = "Require source dates"
            }))
        {
            Assert.True(policy.IsSuccessStatusCode, await policy.Content.ReadAsStringAsync());
        }

        var held = await RecoverAsync(shop, sale);
        using var disposed = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version, 1m);
        Assert.True(disposed.IsSuccessStatusCode, await disposed.Content.ReadAsStringAsync());
        var loss = await QueryAsync(db => db.InventoryAdjustments.SingleAsync(x => x.InventoryBatchId == sale.BatchId));
        Assert.Equal(InventoryAdjustmentReason.OtherLoss, loss.Reason);
        var root = await QueryAsync(db => db.BatchDispositionChanges.SingleAsync(x => x.Id == held.Root));
        Assert.Equal("Expiry.RequiredDateMissing", root.ReasonCode);
        Assert.Null(root.ExpiryDate);
        Assert.Equal(80m, loss.CostImpact);
    }
    [Fact]
    public async Task CleanReturnVoid_CannotTakeAnotherReturnsCurrentQuarantine()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        await CorrectDateAsync(shop, await BatchAsync(sale));
        var cleanReturn = await RecordReturnAsync(shop, sale, ReturnPayoutDestination.Refund, Line(sale.LineId, quantity: 1m));
        Assert.Null((await ReturnAsync(cleanReturn)).Items.Single().QuarantineChangeId);
        var b = await BatchAsync(sale);
        using (var dated = await SendAsync(shop, HttpMethod.Put, $"/api/inventory/batches/{b.Id}/prices", new
        {
            expectedVersion = b.Version,
            batchNumber = b.BatchNumber,
            b.Mrp,
            b.SalesPrice,
            b.TaxRatePercent,
            b.TaxIncluded,
            expiryDate = Today.AddDays(-1),
            manufacturingDate = (DateOnly?)null,
            reason = "Corrected original expiry evidence"
        }))
        {
            Assert.True(dated.IsSuccessStatusCode, await dated.Content.ReadAsStringAsync());
        }

        var held = await RecoverAsync(shop, sale);
        using (var sold = await SellCurrentAsync(shop, held.Batch, 6m))
        {
            Assert.True(sold.IsSuccessStatusCode, await sold.Content.ReadAsStringAsync());
        }

        using var refused = await SendAsync(
            shop,
            HttpMethod.Post,
            $"/api/sales/returns/{cleanReturn}/void",
            new { reason = "Wrong clean return" });
        await AssertCodeAsync(refused, "InventoryBatch.InsufficientStock");
        Assert.False((await ReturnAsync(cleanReturn)).IsVoided);
        var current = await BatchAsync(sale);
        Assert.Equal((2m, 2m), (current.Quantity, current.QuarantinedQuantity));
        Assert.Equal(1, await QueryAsync(db => db.BatchDispositionChanges.CountAsync(x => x.InventoryBatchId == current.Id)));
    }
}
