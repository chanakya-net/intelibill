using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Repositories;

public sealed class InventoryBatchRepositoryTests
{
    [Fact]
    public async Task StockValue_ClampsEachCostBeforeSummingAndScopesToShop()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new ApplicationDbContext(options);
        var shop = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var first = Batch(shop, actor, 1.125m);
        first.SetRecoverableTaxPerUnit(1.2345m, actor);
        var second = Batch(shop, actor, 3m);
        second.SetRecoverableTaxPerUnit(15m, actor);
        var voided = Batch(shop, actor, 2m);
        voided.Void(actor);
        context.InventoryBatches.AddRange(first, second, voided, Batch(Guid.NewGuid(), actor, 5m));
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var repository = new InventoryBatchRepository(context);

        var value = await repository.GetStockValueAtCostByShopAsync(shop);

        Assert.Equal(first.Quantity * first.GetProfitCostPrice() + second.Quantity * second.GetProfitCostPrice(), value);
        Assert.Equal(0m, await repository.GetStockValueAtCostByShopAsync(Guid.NewGuid()));
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static InventoryBatch Batch(Guid shop, Guid actor, decimal quantity) =>
        InventoryBatch.Create(
            shop,
            Guid.NewGuid(),
            "LOT",
            quantity,
            10m,
            20m,
            15m,
            18m,
            false,
            null,
            null,
            null,
            actor,
            purchaseTaxIncluded: true).Value;
}
