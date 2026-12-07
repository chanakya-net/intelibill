using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Services.Exports;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class TallyInventoryOpeningReadTests
{
    [Fact]
    public async Task AccountsOnlySwitchCancelsTheTrackedStockJournalOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var shopId = await CreateShopAsync(client, ct);
        var received = await ReceiveStockAsync(client, ct);
        await SetProfileAsync(client, shopId, "ItemInvoice", 0, ct);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var batchId = received.GetProperty("inventoryBatchId").GetGuid();
        var batch = await db.InventoryBatches.SingleAsync(row => row.Id == batchId, ct);
        var day = BusinessDates.Today.AddDays(-1);
        var adjustment = await SeedAdjustmentAsync(db, batch, TallyBusinessDates.StartUtc(day, ShopTimeZone).AddHours(12), ct);

        var original = Assert.Single(await ExportVouchersAsync(client, day, ct));
        Assert.Equal("Create", original.Attribute("ACTION")?.Value);
        Assert.Single(original.Elements("INVENTORYENTRIESOUT.LIST"));

        await SetProfileAsync(client, shopId, "AccountsOnly", 1, ct);
        var cancelled = Assert.Single(await ExportVouchersAsync(client, day, ct));

        Assert.Equal(adjustment.Id.ToString("D"), cancelled.Attribute("REMOTEID")?.Value);
        Assert.Equal(original.Element("DATE")?.Value, cancelled.Element("DATE")?.Value);
        Assert.Equal("Stock Journal", cancelled.Attribute("VCHTYPE")?.Value);
        Assert.Equal("Cancel", cancelled.Attribute("ACTION")?.Value);
        Assert.Empty(await ExportVouchersAsync(client, day, ct));
    }
}
