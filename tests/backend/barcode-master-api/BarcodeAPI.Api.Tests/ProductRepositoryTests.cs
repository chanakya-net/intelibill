using System.Diagnostics;
using BarcodeAPI.Domain.Entities;
using BarcodeAPI.Infrastructure.Data;
using BarcodeAPI.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BarcodeAPI.Api.Tests;

public sealed class ProductRepositoryTests(ProductDatabase database) : IClassFixture<ProductDatabase>
{
    private static ProductRepository CreateSut(ApplicationDbContext db) => new(db);

    [Fact]
    public async Task SingleLookup_ReturnsPersistedIdentityWithoutTracking()
    {
        await using var db = database.CreateContext();
        var sut = CreateSut(db);
        var product = new Product(Guid.NewGuid().ToString("N"), "Stored product");
        await sut.AddAsync(product);
        db.ChangeTracker.Clear();

        var found = await sut.GetByBarcodeAsync(product.Barcode);

        Assert.NotNull(found);
        Assert.Equal(product.Id, found.Id);
        Assert.Equal(product.Name, found.Name);
        Assert.Equal(product.CreatedAt.Ticks / 10, found.CreatedAt.Ticks / 10);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Null(await sut.GetByBarcodeAsync("missing"));
    }

    [Fact]
    public async Task BatchLookup_FindsOnlyRequestedBarcodesWithoutTracking()
    {
        await using var db = database.CreateContext();
        var sut = CreateSut(db);
        var first = new Product(Guid.NewGuid().ToString("N"), "First");
        var second = new Product(Guid.NewGuid().ToString("N"), "Second");
        await sut.AddAsync(first);
        await sut.AddAsync(second);
        db.ChangeTracker.Clear();

        var found = await sut.GetByBarcodesAsync([first.Barcode, first.Barcode, "missing"]);

        Assert.Equal(first.Id, Assert.Single(found).Id);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Empty(await sut.GetByBarcodesAsync([]));
    }

    [Fact]
    public async Task BatchInsert_FiltersStoredDuplicatesAndInsertsRemainingRows()
    {
        await using var db = database.CreateContext();
        var sut = CreateSut(db);
        var existing = new Product(Guid.NewGuid().ToString("N"), "Existing");
        var incoming = new Product(Guid.NewGuid().ToString("N"), "Incoming");
        await sut.AddAsync(existing);
        db.ChangeTracker.Clear();

        var failures = await sut.AddBatchAsync([new Product(existing.Barcode, "Duplicate"), incoming]);

        var failed = Assert.Single(failures);
        Assert.Equal(existing.Barcode, failed.Barcode);
        Assert.Equal("DUPLICATE: Barcode already exists", failed.Reason);
        Assert.Equal(incoming.Id, (await sut.GetByBarcodeAsync(incoming.Barcode))?.Id);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task DuplicateInsideBatch_ReportsEveryPendingRowAndInsertsNone()
    {
        await using var db = database.CreateContext();
        var sut = CreateSut(db);
        var barcode = Guid.NewGuid().ToString("N");
        var products = new List<Product> { new(barcode, "First"), new(barcode, "Second") };

        var failures = await sut.AddBatchAsync(products);

        Assert.Equal(2, failures.Count);
        Assert.All(failures, failure => Assert.StartsWith("INSERT_ERROR: ", failure.Reason));
        Assert.Null(await sut.GetByBarcodeAsync(barcode));
    }

    [Fact]
    public async Task EmptyBatch_DoesNotWriteRows()
    {
        await using var db = database.CreateContext();

        Assert.Empty(await CreateSut(db).AddBatchAsync([]));
    }

    [Fact]
    public async Task CompiledLookup_ForwardsCancellation()
    {
        await using var db = database.CreateContext();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateSut(db).GetByBarcodeAsync("missing", cancellation.Token));
    }
}

// The standalone barcode test project deliberately adds no package dependencies for its isolated PostgreSQL fixture.
public sealed class ProductDatabase : IAsyncLifetime
{
    private string? _container;
    private string _connectionString = "";

    public async ValueTask InitializeAsync()
    {
        _container = await DockerAsync("run", "--detach", "--rm", "--publish", "127.0.0.1::5432",
            "--env", "POSTGRES_HOST_AUTH_METHOD=trust", "postgres:17-alpine");
        try
        {
            var binding = await DockerAsync("port", _container, "5432/tcp");
            _connectionString = new NpgsqlConnectionStringBuilder
            {
                Host = "127.0.0.1",
                Port = int.Parse(binding[(binding.LastIndexOf(':') + 1)..], System.Globalization.CultureInfo.InvariantCulture),
                Database = "postgres",
                Username = "postgres",
                Pooling = false,
                Timeout = 1,
            }.ConnectionString;
            await WaitForDatabaseAsync();
            await using var db = CreateContext();
            await db.Database.EnsureCreatedAsync();
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    internal ApplicationDbContext CreateContext() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseNpgsql(_connectionString).Options);

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await DockerAsync("rm", "--force", _container);
        }
    }

    private async Task WaitForDatabaseAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (true)
        {
            try
            {
                await using var connection = new NpgsqlConnection(_connectionString);
                await connection.OpenAsync(timeout.Token);
                return;
            }
            catch (NpgsqlException) when (!timeout.IsCancellationRequested)
            {
                await Task.Delay(100, timeout.Token);
            }
        }
    }

    private static async Task<string> DockerAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Docker could not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("Docker command failed: " + await error);
        }

        return (await output).Trim();
    }
}
