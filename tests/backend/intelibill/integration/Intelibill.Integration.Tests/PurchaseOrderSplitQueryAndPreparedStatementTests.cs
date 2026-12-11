using System.Data.Common;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Interceptors;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Repositories;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class PurchaseOrderSplitQueryAndPreparedStatementTests(PostgreSqlTestFixture fixture)
{
    [Fact]
    public async Task PurchaseOrderDetailLoads_UseSplitQueriesAndEnforceTenantIsolation()
    {
        await using var database = await fixture.AcquireDatabaseAsync();
        var (shopA, userA, poId, shopB, userB) = await SeedPurchaseOrderWithReceiptsAsync(database.MigratorConnectionString);

        var connectionString = new NpgsqlConnectionStringBuilder(database.RuntimeConnectionString)
        {
            MaxPoolSize = 1,
            MaxAutoPrepare = DatabaseOptions.DefaultMaxAutoPrepare,
        }.ConnectionString;

        await using var dataSource = new NpgsqlDataSourceBuilder(connectionString).Build();

        await AssertSplitDetailLoadAsync(dataSource, userA, shopA, repo => repo.GetByShopAndIdAsync(shopA, poId));
        await AssertSplitDetailLoadAsync(dataSource, userA, shopA, repo => repo.GetDetailAsync(poId));
        await AssertSplitDetailLoadAsync(dataSource, userA, shopA, repo => repo.GetReceiptDetailAsync(shopA, poId));

        await using (var foreignDb = CreateRuntimeContext(dataSource, userB, shopB))
        {
            var foreignRepo = new PurchaseOrderRepository(foreignDb);
            Assert.Null(await foreignRepo.GetByShopAndIdAsync(shopA, poId));
            Assert.Null(await foreignRepo.GetDetailAsync(poId));
            Assert.Null(await foreignRepo.GetReceiptDetailAsync(shopA, poId));
        }

        await using (var lockDb = CreateRuntimeContext(dataSource, userA, shopA))
        await using (var tx = await lockDb.Database.BeginTransactionAsync())
        {
            var lockRepo = new PurchaseOrderRepository(lockDb);
            var locked = await lockRepo.GetReceiptDetailForUpdateAsync(shopA, poId);
            AssertCompleteGraph(locked);
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task MaxAutoPrepare_PreparesMultiStatementTenantQueriesWithoutCrossTenantLeakage()
    {
        await using var database = await fixture.AcquireDatabaseAsync();
        var (shopA, userA, itemAId, shopB, userB, itemBId) = await SeedTwoShopsWithItemsAsync(database.MigratorConnectionString);

        var connectionString = new NpgsqlConnectionStringBuilder(database.RuntimeConnectionString)
        {
            MaxPoolSize = 1,
            MaxAutoPrepare = DatabaseOptions.DefaultMaxAutoPrepare,
        }.ConnectionString;

        await using var dataSource = new NpgsqlDataSourceBuilder(connectionString).Build();

        for (var i = 0; i < 20; i++)
        {
            var isA = i % 2 == 0;
            var expectedShop = isA ? shopA : shopB;
            var expectedUser = isA ? userA : userB;
            var expectedItem = isA ? itemAId : itemBId;

            await using var db = CreateRuntimeContext(dataSource, expectedUser, expectedShop);
            var items = await db.Items.AsNoTracking().ToListAsync();
            var item = Assert.Single(items);
            Assert.Equal(expectedItem, item.Id);
            Assert.Equal(expectedShop, item.ShopId);
            Assert.Equal(1, await db.Items.CountAsync());
        }

        var prepared = await ReadPreparedStatementsAsync(dataSource);
        Assert.Contains(prepared, sql => sql.Contains("set_config", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(prepared, sql => sql.Contains("FROM items", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task AssertSplitDetailLoadAsync(
        NpgsqlDataSource dataSource,
        Guid userId,
        Guid shopId,
        Func<PurchaseOrderRepository, Task<PurchaseOrder?>> load)
    {
        var counter = new ReaderCommandCounter();
        await using var db = CreateRuntimeContext(dataSource, userId, shopId, counter);
        var repository = new PurchaseOrderRepository(db);
        var po = await load(repository);

        AssertCompleteGraph(po);
        Assert.Equal(4, counter.Count);
    }

    private static void AssertCompleteGraph(PurchaseOrder? po)
    {
        Assert.NotNull(po);
        Assert.Equal(3, po.Lines.Count);
        Assert.Equal(2, po.Receipts.Count);
        Assert.Equal(6, po.Receipts.Sum(r => r.Lines.Count));
        Assert.All(po.Receipts.SelectMany(r => r.Lines), line => Assert.NotNull(line.InventoryBatch));
    }

    private static ApplicationDbContext CreateRuntimeContext(
        NpgsqlDataSource dataSource,
        Guid userId,
        Guid shopId,
        params IInterceptor[] extra)
    {
        var session = new FixedSessionContext(userId, shopId);
        var interceptors = new List<IInterceptor>
        {
            RowLockCommandInterceptor.Instance,
            new TenantContextCommandInterceptor(session),
            new TenantContextTransactionInterceptor(session),
        };
        interceptors.AddRange(extra);

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(dataSource)
            .AddInterceptors(interceptors)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new ApplicationDbContext(options, session);
    }

    private static async Task<List<string>> ReadPreparedStatementsAsync(NpgsqlDataSource dataSource)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("SELECT statement FROM pg_prepared_statements", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var statements = new List<string>();
        while (await reader.ReadAsync())
        {
            statements.Add(reader.GetString(0));
        }

        return statements;
    }

    private static async Task<(Guid ShopA, Guid UserA, Guid PurchaseOrderId, Guid ShopB, Guid UserB)>
        SeedPurchaseOrderWithReceiptsAsync(string migratorConnectionString)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(migratorConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        await using var db = new ApplicationDbContext(options);
        var userA = User.CreateWithEmail($"po-a-{Guid.NewGuid():N}@split.test", "hash", "Owner", "A");
        var userB = User.CreateWithEmail($"po-b-{Guid.NewGuid():N}@split.test", "hash", "Owner", "B");
        var shopA = Shop.Create("Split Shop A", "Addr", "City", "Karnataka", "560001", null, null, null);
        var shopB = Shop.Create("Split Shop B", "Addr", "City", "Karnataka", "560001", null, null, null);
        var supplier = Supplier.CreateUnknownSystemSupplier(shopA.Id);
        var items = Enumerable.Range(0, 3)
            .Select(i => Item.Create(shopA.Id, $"Item {i}", null, "pcs", $"SP-{i}-{Guid.NewGuid():N}"[..18], true, userA.Id))
            .ToArray();

        db.AddRange(
            userA,
            userB,
            shopA,
            shopB,
            ShopMembership.Create(shopA.Id, userA.Id, ShopRole.Owner, true),
            ShopMembership.Create(shopB.Id, userB.Id, ShopRole.Owner, true),
            supplier);
        db.AddRange(items);

        var po = PurchaseOrder.CreateDraft(
            shopA.Id,
            $"PO-2026-{Random.Shared.Next(100000, 999999)}",
            supplier.Id,
            new DateOnly(2026, 6, 1),
            new DateOnly(2026, 6, 15),
            null,
            null,
            supplier.Name,
            null);
        var lines = items.Select(item => po.AddLine(item.Id, item.Name, 20, 15m)).ToArray();
        po.Place(supplier.Id);
        db.PurchaseOrders.Add(po);
        await db.SaveChangesAsync();

        var now = DateTimeOffset.UtcNow;
        for (var receiptIndex = 0; receiptIndex < 2; receiptIndex++)
        {
            AddReceiptWithBatches(db, shopA.Id, userA.Id, supplier.Id, po, items, lines, receiptIndex, now);
        }

        await db.SaveChangesAsync();
        return (shopA.Id, userA.Id, po.Id, shopB.Id, userB.Id);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static void AddReceiptWithBatches(
        ApplicationDbContext db,
        Guid shopId,
        Guid userId,
        Guid supplierId,
        PurchaseOrder po,
        Item[] items,
        PurchaseOrderLine[] lines,
        int receiptIndex,
        DateTimeOffset now)
#pragma warning restore IB1004
    {
        var receivedAt = now.AddMinutes(receiptIndex);
        var receipt = PurchaseOrderReceipt.Create(
            shopId,
            po.Id,
            $"GRN-2026-{receiptIndex + 1:D4}-{Random.Shared.Next(1000, 9999)}",
            receivedAt,
            null,
            null,
            userId);

        for (var i = 0; i < items.Length; i++)
        {
            var batchResult = InventoryBatch.Create(
                shopId,
                items[i].Id,
                $"BATCH-{receiptIndex}-{i}",
                5m,
                15m,
                25m,
                20m,
                0m,
                false,
                null,
                null,
                supplierId,
                userId);
            Assert.False(batchResult.IsError);
            var batch = batchResult.Value;

            var stockTxResult = StockTransaction.Create(
                shopId,
                items[i].Id,
                batch.Id,
                StockTransactionType.In,
                5m,
                receipt.ReceiptNumber,
                null,
                receivedAt,
                userId,
                userId);
            Assert.False(stockTxResult.IsError);
            var stockTx = stockTxResult.Value;

            db.InventoryBatches.Add(batch);
            db.StockTransactions.Add(stockTx);
            receipt.AddLine(lines[i].Id, items[i].Id, batch.Id, stockTx.Id, 5m, 75m, 25m, 20m, 0m, false, false);
            po.ApplyReceipt(lines[i].Id, 5);
        }

        db.PurchaseOrderReceipts.Add(receipt);
    }

    private static async Task<(Guid ShopA, Guid UserA, Guid ItemA, Guid ShopB, Guid UserB, Guid ItemB)>
        SeedTwoShopsWithItemsAsync(string migratorConnectionString)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(migratorConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        await using var db = new ApplicationDbContext(options);
        var userA = User.CreateWithEmail($"prep-a-{Guid.NewGuid():N}@split.test", "hash", "Prep", "A");
        var userB = User.CreateWithEmail($"prep-b-{Guid.NewGuid():N}@split.test", "hash", "Prep", "B");
        var shopA = Shop.Create("Prep Shop A", "Addr", "City", "Karnataka", "560001", null, null, null);
        var shopB = Shop.Create("Prep Shop B", "Addr", "City", "Karnataka", "560001", null, null, null);
        var itemA = Item.Create(shopA.Id, "Prep Item A", null, "pcs", $"PA-{Guid.NewGuid():N}"[..16], true, userA.Id);
        var itemB = Item.Create(shopB.Id, "Prep Item B", null, "pcs", $"PB-{Guid.NewGuid():N}"[..16], true, userB.Id);
        db.AddRange(
            userA,
            userB,
            shopA,
            shopB,
            ShopMembership.Create(shopA.Id, userA.Id, ShopRole.Owner, true),
            ShopMembership.Create(shopB.Id, userB.Id, ShopRole.Owner, true),
            itemA,
            itemB);
        await db.SaveChangesAsync();
        return (shopA.Id, userA.Id, itemA.Id, shopB.Id, userB.Id, itemB.Id);
    }

    private sealed class FixedSessionContext(Guid userId, Guid shopId) : ICurrentSessionContext
    {
        public Guid? UserId => userId;
        public Guid? ActiveShopId => shopId;
    }

    private sealed class ReaderCommandCounter : DbCommandInterceptor
    {
        public int Count { get; private set; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            Count++;
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }
    }
}
