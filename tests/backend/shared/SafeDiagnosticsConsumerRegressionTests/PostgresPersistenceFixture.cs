using System.Data.Common;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Testcontainers.PostgreSql;

namespace Intelibill.SafeDiagnosticsConsumerRegressionTests;

public sealed class PostgresPersistenceFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();

    internal string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = new PersistenceTestDb(ConnectionString);
        await db.Database.EnsureCreatedAsync();
        db.Rows.AddRange(Enumerable.Range(1, 3).Select(id => new PersistenceTestRow { Id = id, Value = "initial" }));
        await db.SaveChangesAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

internal sealed class PersistenceTestDb(string connectionString, params IInterceptor[] interceptors) : DbContext
{
    internal DbSet<PersistenceTestRow> Rows => Set<PersistenceTestRow>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.UseNpgsql(connectionString).AddInterceptors(interceptors);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var row = modelBuilder.Entity<PersistenceTestRow>();
        row.ToTable("persistence_rows");
        row.HasKey(entity => entity.Id);
        row.Property(entity => entity.Id).ValueGeneratedNever();
        row.Property(entity => entity.Value).IsRequired();
        row.Property(entity => entity.Version).IsRowVersion();
    }
}

internal sealed class PersistenceTestRow
{
    public int Id { get; set; }

    public string Value { get; set; } = "";

    public uint Version { get; set; }
}

internal sealed class PersistenceCommandCapture : DbCommandInterceptor
{
    internal List<string> Commands { get; } = [];

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }
}
