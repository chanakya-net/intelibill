using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Tests.Integration;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class MappedEntitiesMatchPostgreSqlCatalogTests(LicensingPostgreSqlFixture fixture)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task EveryMappedColumnMatchesTheMigratedCatalogWithoutPendingModelChanges()
    {
        var name = "mapped_catalog_" + Guid.NewGuid().ToString("N");
        await fixture.CreateMigratedLicensingDatabaseAsync(name);
        try
        {
            var connectionString = fixture.Login(name, LicensingPostgreSqlFixture.MigratorRole).ConnectionString;
            await using var db = CreateSut(connectionString);
            await RelationalSchemaAssertions.MatchPostgreSqlCatalogAsync(db, connectionString);
            Assert.False(db.Database.HasPendingModelChanges());
        }
        finally
        {
            await fixture.DropDatabaseAsync(name);
        }
    }

    private static LicensingDbContext CreateSut(string connectionString) => new(
        new DbContextOptionsBuilder<LicensingDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .Options);
}
