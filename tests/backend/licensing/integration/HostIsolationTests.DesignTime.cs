using Intelibill.Licensing.Infrastructure;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class HostIsolationTests
{
    [Fact]
    public async Task DesignTime_RequiresExplicitMigratorInBothWorkingDirectories()
    {
        var runtime = database.Login(LicensingPostgreSqlFixture.LicensingDatabase, LicensingPostgreSqlFixture.RuntimeRole);
        var migrator = database.Login(LicensingPostgreSqlFixture.LicensingDatabase, LicensingPostgreSqlFixture.MigratorRole);
        var runtimeSettings = LicensingApiFactory.DatabaseSettings("LicensingDatabase", runtime);
        var migratorSettings = LicensingApiFactory.DatabaseSettings("LicensingMigrationDatabase", migrator);
        var saved = runtimeSettings.Keys.Concat(migratorSettings.Keys)
            .Select(EnvironmentKey).ToDictionary(key => key, Environment.GetEnvironmentVariable);
        var originalDirectory = Directory.GetCurrentDirectory();
        try
        {
            SetEnvironment(runtimeSettings);
            foreach (var key in migratorSettings.Keys)
            {
                Environment.SetEnvironmentVariable(EnvironmentKey(key), null);
            }

            var factory = new LicensingDbContextFactory();
            var error = Assert.Throws<InvalidOperationException>(() => factory.CreateDbContext([]));
            Assert.Contains("LicensingMigrationDatabase", error.Message, StringComparison.Ordinal);
            SetEnvironment(migratorSettings);
            await AssertMigratorIdentityAsync(factory, ProjectPaths.Root);
            await AssertMigratorIdentityAsync(factory, Path.Combine(ProjectPaths.Root, "src/backend/licensing/Intelibill.Licensing.Api"));
            output.WriteLine(
                "Design-time factory selected licensing:licensing_migrator from both directories and refused runtime-only settings.");
        }
        finally
        {
            Directory.SetCurrentDirectory(originalDirectory);
            foreach (var (key, value) in saved)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("local-password")]
    public async Task RuntimeEntraSettings_SelectAuthenticationWithoutStaticCredentials(string? password)
    {
        var settings = EntraSettings("LicensingDatabase", "id-licensing-app-dev", password);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection().AddLogging().AddLicensingInfrastructure(configuration);
        await using var provider = services.BuildServiceProvider();

        if (password is not null)
        {
            var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<NpgsqlDataSource>());
            Assert.DoesNotContain(password, error.Message, StringComparison.Ordinal);
            return;
        }

        var source = provider.GetRequiredService<NpgsqlDataSource>();
        AssertEntraConnection(source.ConnectionString, "id-licensing-app-dev");
        Assert.Equal(5, new NpgsqlConnectionStringBuilder(source.ConnectionString).CommandTimeout);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("local-password")]
    public async Task DesignTimeEntraSettings_RequireTheMigrationIdentityWithoutAStaticPassword(string? password)
    {
        var settings = EntraSettings("LicensingMigrationDatabase", "id-licensing-migrator-dev", password);
        var saved = settings.Keys.Select(EnvironmentKey).ToDictionary(key => key, Environment.GetEnvironmentVariable);
        try
        {
            SetEnvironment(settings);
            var factory = new LicensingDbContextFactory();
            if (password is not null)
            {
                var error = Assert.Throws<InvalidOperationException>(() => factory.CreateDbContext([]));
                Assert.Contains("LicensingMigrationDatabase", error.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(password, error.Message, StringComparison.Ordinal);
                return;
            }

            await using var context = factory.CreateDbContext([]);
            AssertEntraConnection(context.Database.GetConnectionString(), "id-licensing-migrator-dev");
            Assert.Equal(300, context.Database.GetCommandTimeout());
            Assert.Equal(5, new NpgsqlConnectionStringBuilder(context.Database.GetConnectionString()).Timeout);
        }
        finally
        {
            foreach (var (key, value) in saved)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    private static Dictionary<string, string?> EntraSettings(string section, string username, string? password) => new()
    {
        [$"{section}:Host"] = "licensing-test.postgres.database.azure.com",
        [$"{section}:Database"] = "intelibill_licensing_dev",
        [$"{section}:Username"] = username,
        [$"{section}:UseEntraAuth"] = "true",
        [$"{section}:ManagedIdentityClientId"] = "00000000-0000-0000-0000-000000000001",
        [$"{section}:Password"] = password,
    };

    private static void AssertEntraConnection(string? connectionString, string username)
    {
        var connection = new NpgsqlConnectionStringBuilder(connectionString);
        Assert.Equal("intelibill_licensing_dev", connection.Database);
        Assert.Equal(username, connection.Username);
        Assert.Equal(SslMode.VerifyFull, connection.SslMode);
        Assert.True(string.IsNullOrEmpty(connection.Password));
    }

    private static void SetEnvironment(Dictionary<string, string?> settings)
    {
        foreach (var (key, value) in settings)
        {
            Environment.SetEnvironmentVariable(EnvironmentKey(key), value);
        }
    }

    private static string EnvironmentKey(string key) => key.Replace(":", "__", StringComparison.Ordinal);

    private static async Task AssertMigratorIdentityAsync(LicensingDbContextFactory factory, string workingDirectory)
    {
        Directory.SetCurrentDirectory(workingDirectory);
        await using var context = factory.CreateDbContext([]);
        Assert.Contains(context.Model.GetEntityTypes(), entity => entity.GetTableName() == "initial_admin_bootstrap");
        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT current_database() || ':' || current_user";
        Assert.Equal("licensing:licensing_migrator", await command.ExecuteScalarAsync());
    }
}
