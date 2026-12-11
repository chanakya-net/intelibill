using System.Linq.Expressions;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.SafeDiagnosticsConsumerRegressionTests;

public sealed class SingleValueQueryTests(PostgresPersistenceFixture database) : IClassFixture<PostgresPersistenceFixture>
{
    [Fact]
    public async Task NativeScalarFunctionUsesOneInlineRowAndDoesNotReadAnApplicationTable()
    {
        var capture = new PersistenceCommandCapture();
        await using var db = CreateSut(capture);
        var result = await db.Project(() => new ScalarResult { Number = ScalarQueryDb.Absolute(-7) })
            .Select(row => row.Number).SingleAsync();

        Assert.Equal(7, result);
        var sql = Assert.Single(capture.Commands);
        Assert.Contains("VALUES", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("persistence_rows", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("._ord", sql, StringComparison.Ordinal);
        Assert.Null(db.Database.CurrentTransaction);
    }

    [Fact]
    public async Task CapturedArgumentsAreParameterizedAndNullResultsRemainNull()
    {
        var capture = new PersistenceCommandCapture();
        await using var db = CreateSut(capture);
        var text = "payload'; SELECT 1; --";
        var upper = await db.Project(() => ScalarQueryDb.Upper(text)).SingleAsync();
        int? number = null;
        var missing = await db.Project(() => ScalarQueryDb.Absolute(number)).SingleAsync();

        Assert.Equal("PAYLOAD'; SELECT 1; --", upper);
        Assert.Null(missing);
        Assert.Equal(2, capture.Commands.Count);
        Assert.DoesNotContain(text, capture.Commands[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ScalarProjectionHonorsCallerCancellation()
    {
        await using var db = CreateSut();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.Project(() => ScalarQueryDb.Absolute(-1))
            .SingleAsync(cancellation.Token));
    }

    [Fact]
    public async Task VoidFunctionExecutesOnceOnTheServerAndKeepsItsTransactionLock()
    {
        var capture = new PersistenceCommandCapture();
        await using var owner = CreateSut(capture);
        await using var contender = CreateSut();
        await using var transaction = await owner.Database.BeginTransactionAsync();
        await using var competingTransaction = await contender.Database.BeginTransactionAsync();
        var key = BitConverter.ToInt64(Guid.NewGuid().ToByteArray());

        var result = await owner.Project(() => ScalarQueryDb.AcquireTransactionLock(key) == null).SingleAsync();
        var blocked = await contender.Project(() => ScalarQueryDb.TryTransactionLock(key)).SingleAsync();

        Assert.False(result);
        Assert.False(blocked);
        var sql = Assert.Single(capture.Commands);
        Assert.Contains("pg_advisory_xact_lock", sql, StringComparison.Ordinal);
        Assert.Contains("IS NULL", sql, StringComparison.Ordinal);
        await transaction.RollbackAsync();
        Assert.True(await contender.Project(() => ScalarQueryDb.TryTransactionLock(key)).SingleAsync());
    }

    [Fact]
    public async Task JsonExtractionPreservesMissingJsonNullSqlNullAndServerCasts()
    {
        var capture = new PersistenceCommandCapture();
        await using var db = CreateSut(capture);
        var json = "{\"nested\":{\"number\":7,\"empty\":null},\"flag\":true}";
        var result = await db.Project(() => new JsonResult
        {
            Number = PostgresJsonFunctions.Number(PostgresJsonFunctions.Text(json, "nested", "number")),
            Flag = PostgresJsonFunctions.Boolean(PostgresJsonFunctions.Text(json, "flag")),
            Missing = PostgresJsonFunctions.Text(json, "missing"),
            JsonNull = PostgresJsonFunctions.Json(json, "nested", "empty"),
            SqlNull = PostgresJsonFunctions.Text(null, "missing"),
            Serialized = PostgresJsonFunctions.Text(json)
        }).SingleAsync();

        Assert.Equal(7, result.Number);
        Assert.True(result.Flag);
        Assert.Null(result.Missing);
        Assert.Equal("null", result.JsonNull);
        Assert.Null(result.SqlNull);
        Assert.Equal("{\"flag\": true, \"nested\": {\"empty\": null, \"number\": 7}}", result.Serialized);
        var sql = Assert.Single(capture.Commands);
        Assert.DoesNotContain(json, sql, StringComparison.Ordinal);
        Assert.Contains("jsonb_extract_path", sql, StringComparison.Ordinal);
    }

    private sealed class JsonResult
    {
        public int? Number { get; init; }
        public bool? Flag { get; init; }
        public string? Missing { get; init; }
        public string? JsonNull { get; init; }
        public string? SqlNull { get; init; }
        public string? Serialized { get; init; }
    }

    [Fact]
    public async Task NonNullableBooleanProjectionDoesNotTurnDatabaseNullIntoFalse()
    {
        var capture = new PersistenceCommandCapture();
        await using var db = CreateSut(capture);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            db.Project(() => (bool)ScalarQueryDb.NullBoolean(true, true)!).SingleAsync());

        Assert.Contains("nullif", Assert.Single(capture.Commands), StringComparison.Ordinal);
    }

    private ScalarQueryDb CreateSut(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(database.ConnectionString, interceptors);

    private sealed class ScalarResult
    {
        public int? Number { get; init; }
    }

    private sealed class ScalarQueryDb(
        string connectionString,
        params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) : DbContext
    {
        [DbFunction("nullif", IsBuiltIn = true)]
        internal static bool? NullBoolean(bool left, bool right) =>
            throw new InvalidOperationException("Use only in database queries.");

        [DbFunction("abs", IsBuiltIn = true)]
        internal static int? Absolute(int? value) => throw new InvalidOperationException("Use only in database queries.");

        [DbFunction("upper", IsBuiltIn = true)]
        internal static string? Upper(string? value) => throw new InvalidOperationException("Use only in database queries.");

        [DbFunction("pg_advisory_xact_lock", IsBuiltIn = true)]
        internal static string? AcquireTransactionLock(long key) => throw new InvalidOperationException("Use only in queries.");

        [DbFunction("pg_try_advisory_xact_lock", IsBuiltIn = true)]
        internal static bool TryTransactionLock(long key) => throw new InvalidOperationException("Use only in queries.");

        internal IQueryable<T> Project<T>(Expression<Func<T>> value) => FromExpression(SingleValueQuery.Select(value));

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.ConfigurePostgresJsonFunctions();

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
            optionsBuilder.UseNpgsql(connectionString).AddInterceptors(interceptors);
    }
}
