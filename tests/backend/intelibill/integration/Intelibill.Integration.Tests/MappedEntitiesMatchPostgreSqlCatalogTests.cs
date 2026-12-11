using Intelibill.Infrastructure.Data;
using Intelibill.Tests.Integration;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class MappedEntitiesMatchPostgreSqlCatalogTests(PostgreSqlTestFixture fixture)
{
    [Fact]
    public async Task EveryMappedColumnMatchesTheMigratedCatalogWithoutPendingModelChanges()
    {
        await using var lease = await fixture.AcquireDatabaseAsync();
        await using var db = CreateSut(lease.MigratorConnectionString);
        await RelationalSchemaAssertions.MatchPostgreSqlCatalogAsync(db, lease.MigratorConnectionString);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    private static ApplicationDbContext CreateSut(string connectionString) => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .Options);
}
