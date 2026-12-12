using System.Text.Json;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using static Intelibill.Integration.Tests.TillTestContext;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class TillSessionListTests(PostgreSqlTestFixture fixture)
{
    [Fact]
    public async Task SessionList_MatchesDetailAndKeepsCashierAndPageScope()
    {
        await using var database = await fixture.AcquireDatabaseAsync();
        var connection = database.MigratorConnectionString;
        var (shop, owner, cashier, other) = await SeedAsync(connection);
        await using var app = new TillTestContext(connection);
        var till = await app.CreateAsync(shop, owner);
        var first = await app.OpenAsync(shop, cashier, till.Id);
        var closed = Success(await app.Lifecycle.CloseAsync(
            new(shop, cashier, first.Id, 990m, "short ten", first.Version, "count"),
            default));
        var reviewed = Success(await app.Lifecycle.ReviewAsync(
            new(shop, owner, first.Id, "count acknowledged", closed.Version, "review"),
            default));
        app.Time.Now = app.Time.Now.AddMinutes(1);
        var second = await app.OpenAsync(shop, other, till.Id);
        var moved = Success(await app.Lifecycle.MoveAsync(
            new(shop, other, second.Id, -1m, 300m, "bank drop", second.Version, "move"),
            default));
        app.Db.ChangeTracker.Clear();

        var page = Success(await app.Reads.SessionsAsync(shop, owner, null, null, (1, 20), default));
        var staff = Success(await app.Reads.SessionsAsync(shop, cashier, null, null, (1, 20), default));
        var older = Success(await app.Reads.SessionsAsync(shop, owner, null, null, (2, 1), default));

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(moved.Id, page.Items[0].Id);
        Assert.Equal(700m, page.Items[0].ExpectedCash);
        Assert.Null(page.Items[0].Close);
        Assert.Equal(reviewed.Review, page.Items[1].Review);
        Assert.Equal(first.Id, Assert.Single(staff.Items).Id);
        Assert.Equal(first.Id, Assert.Single(older.Items).Id);
        foreach (var row in page.Items)
        {
            var detail = Success(await app.Reads.SessionAsync(shop, owner, row.Id, 1, 20, default));
            Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(detail.Session), JsonSerializer.SerializeToElement(row)));
        }
    }

    [Fact]
    public async Task SessionListFacts_ReadLiveLedgersInFourQueriesAndSkipEmptyPages()
    {
        await using var database = await fixture.AcquireDatabaseAsync();
        var connection = database.MigratorConnectionString;
        var (shop, owner, cashier, other) = await SeedAsync(connection);
        await using var app = new TillTestContext(connection);
        var first = await app.OpenAsync(shop, cashier, (await app.CreateAsync(shop, owner)).Id);
        var second = await app.OpenAsync(shop, other, (await app.CreateAsync(shop, owner, "Back")).Id);
        var commands = 0;
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(connection)
            .UseSnakeCaseNamingConvention()
            .LogTo((id, _) => id == RelationalEventId.CommandExecuted, _ => commands++)
            .Options;
        await using var db = new ApplicationDbContext(options);
        var repository = new TillRepository(db);

        Assert.Empty(await repository.GetSessionListFactsAsync(shop, [], default));
        Assert.Equal(0, commands);
        var facts = await repository.GetSessionListFactsAsync(shop, [first.Id, second.Id], default);

        Assert.Equal(4, commands);
        Assert.Equal(2, facts.Count);
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
