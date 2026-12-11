using Intelibill.Application.Common.Interfaces;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Intelibill.Integration.Tests;

/// <summary>
/// Proves the harness itself is production-shaped: requests run as a role that
/// holds DML and nothing more, and the session context the policies read is set
/// on every connection the pool hands out. A green isolation suite proves
/// nothing if it was collected as a superuser, so these four assertions guard
/// every test that follows.
/// </summary>
[Collection("Integration Tests")]
public sealed class RestrictedRoleRlsTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private readonly ApiWebApplicationFactory _factory = new(fixture);

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<NpgsqlConnection> OpenRuntimeConnectionAsync()
    {
        var connection = new NpgsqlConnection(_factory.RuntimeConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    [Fact]
    public async Task RuntimeRole_IsNotSuperuserAndCannotBypassRls()
    {
        await using var connection = await OpenRuntimeConnectionAsync();

        await using var command = new NpgsqlCommand(
            "select current_user, rolsuper, rolbypassrls from pg_roles where rolname = current_user",
            connection);
        await using var reader = await command.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal(RestrictedRuntimeRole.Name, reader.GetString(0));
        Assert.False(reader.GetBoolean(1));
        Assert.False(reader.GetBoolean(2));
    }

    [Fact]
    public async Task RuntimeRole_DoesNotOwnTenantTables()
    {
        await using var connection = await OpenRuntimeConnectionAsync();

        await using var ownedCommand = new NpgsqlCommand(
            "select count(*) from pg_tables where schemaname = 'public' and tableowner = current_user",
            connection);
        var owned = (long)(await ownedCommand.ExecuteScalarAsync())!;

        await using var ownerCommand = new NpgsqlCommand(
            "select tableowner from pg_tables where schemaname = 'public' and tablename = 'items'",
            connection);
        var itemsOwner = (string)(await ownerCommand.ExecuteScalarAsync())!;

        Assert.Equal(0, owned);
        Assert.NotEqual(RestrictedRuntimeRole.Name, itemsOwner);
    }

    [Fact]
    public async Task RuntimeRole_CannotDisableRowLevelSecurity()
    {
        await using var connection = await OpenRuntimeConnectionAsync();

        await using var disable = new NpgsqlCommand(
            "alter table discount_rules disable row level security",
            connection);
        var error = await Assert.ThrowsAsync<PostgresException>(() => disable.ExecuteNonQueryAsync());

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task TenantContext_IsSetForEveryStatementOnAPooledConnection()
    {
        var session = new MutableSessionContext();
        await using var factory = new ApiWebApplicationFactory(
            fixture,
            services =>
            {
                services.RemoveAll<ICurrentSessionContext>();
                services.AddScoped<ICurrentSessionContext>(_ => session);
            },
            maxPoolSize: 1,
            databaseName: _factory.DatabaseName);
        await factory.InitializeAsync();

        // More iterations than the pool holds, so every read after the first is
        // served by a physical connection a previous iteration already used.
        for (var iteration = 0; iteration < 8; iteration++)
        {
            session.UserId = Guid.NewGuid();
            session.ActiveShopId = Guid.NewGuid();

            await using var scope = factory.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            // Read through EF, the way the application's own statements run.
            var seen = await context.Database
                .SqlQueryRaw<SeenContext>(
                    "select current_setting('app.active_shop_id', true) as shop, " +
                    "current_setting('app.current_user_id', true) as actor")
                .SingleAsync();

            Assert.Equal(session.ActiveShopId!.Value.ToString(), seen.Shop);
            Assert.Equal(session.UserId!.Value.ToString(), seen.Actor);
        }
    }

    private sealed record SeenContext(string Shop, string Actor);

    [Theory]
    [InlineData("supplier_returns")]
    [InlineData("supplier_return_lines")]
    [InlineData("supplier_return_credits")]
    [InlineData("supplier_return_credit_lines")]
    [InlineData("purchase_receipt_reversals")]
    public async Task SupplierReturnTables_ForceBothTenantPolicies(string table)
    {
        await using var connection = await OpenRuntimeConnectionAsync();
        await using var metadata = new NpgsqlCommand(
            "select c.relrowsecurity and c.relforcerowsecurity and exists(select 1 from pg_policies p where " +
            "p.tablename=c.relname and p.qual is not null and p.with_check is not null) from pg_class c where " +
            "c.relname=@table",
            connection);
        metadata.Parameters.AddWithValue("table", table);
        Assert.Equal(true, await metadata.ExecuteScalarAsync());
        await using var select = new NpgsqlCommand($"select count(*) from {table}", connection);
        Assert.Equal(0L, await select.ExecuteScalarAsync());
    }

    [Theory]
    [InlineData("sale_cancellations")]
    [InlineData("sale_cancellation_lines")]
    public async Task SaleCancellationTables_ForceRlsAndHideRowsWithoutShopContext(string table)
    {
        await using var connection = await OpenRuntimeConnectionAsync();
        await using var metadata = new NpgsqlCommand(
            """
            select c.relrowsecurity and c.relforcerowsecurity
                and exists(select 1 from pg_policies p
                    where p.schemaname = 'public' and p.tablename = c.relname
                        and p.qual is not null and p.with_check is not null)
            from pg_class c join pg_namespace n on n.oid = c.relnamespace
            where n.nspname = 'public' and c.relname = @table
            """, connection);
        metadata.Parameters.AddWithValue("table", table);
        Assert.Equal(true, await metadata.ExecuteScalarAsync());

        await using var select = new NpgsqlCommand($"select count(*) from {table}", connection);
        Assert.Equal(0L, await select.ExecuteScalarAsync());
    }
}
