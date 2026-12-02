using System.Data;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Repositories;
using Intelibill.Shared.Web.PublicErrors;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class PostgresWriteConflictTests(PostgreSqlTestFixture fixture) : IAsyncLifetime
{
    private MerchantDatabaseLease? _database;

    public async ValueTask InitializeAsync() => _database = await fixture.AcquireDatabaseAsync();

    public ValueTask DisposeAsync() => _database?.DisposeAsync() ?? ValueTask.CompletedTask;
    [Theory]
    [InlineData(IsolationLevel.ReadCommitted)]
    [InlineData(IsolationLevel.RepeatableRead)]
    public async Task ConcurrentSave_DistinguishesRowTokenFromAbortedTransaction(IsolationLevel isolation)
    {
        await using var writer = CreateContext();
        var user = await CreateUserAsync(writer);
        await using var contender = CreateContext();
        await using var transaction = await contender.Database.BeginTransactionAsync(isolation);
        var stale = await contender.Users.SingleAsync(u => u.Id == user.Id);
        user.InvalidateSessions();
        await writer.SaveChangesAsync();
        stale.InvalidateSessions();

        var failure = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => contender.SaveChangesAsync());

        var unitOfWork = new UnitOfWork(contender);
        var error = new SafeErrorFactory().Create(failure, "test");
        if (isolation == IsolationLevel.ReadCommitted)
        {
            Assert.Null(failure.InnerException);
            Assert.True(unitOfWork.IsWriteFailure(failure));
            Assert.True(unitOfWork.IsConcurrencyConflict(failure));
            Assert.Same(stale, Assert.Single(unitOfWork.ConflictedEntities(failure)));
            Assert.Equal("Concurrency.Conflict", error.Code);
        }
        else
        {
            AssertTransactionFailure(failure, PostgresErrorCodes.SerializationFailure, unitOfWork);
            await unitOfWork.ReloadConflictedEntitiesAsync(failure);
            Assert.Equal(EntityState.Modified, contender.Entry(stale).State);
        }
        await transaction.RollbackAsync();
    }

    [Theory]
    [InlineData(nameof(AuthSessionRepository))]
    [InlineData(nameof(MembershipAuthorityRepository))]
    [InlineData(nameof(EmailOwnershipChallengeRepository))]
    [InlineData(nameof(PhoneChallengeRepository))]
    public async Task AuthorityCommit_PropagatesTransactionFailures(string repository)
    {
        await using var writer = CreateContext();
        var user = await CreateUserAsync(writer);
        await using var contender = CreateContext();
        var work = new UnitOfWork(contender);
        Func<CancellationToken, Task<bool>> commit = repository switch
        {
            nameof(AuthSessionRepository) => new AuthSessionRepository(contender, work).CommitAsync,
            nameof(MembershipAuthorityRepository) => new MembershipAuthorityRepository(contender, work).CommitAsync,
            nameof(EmailOwnershipChallengeRepository) => new EmailOwnershipChallengeRepository(contender, work).CommitAsync,
            nameof(PhoneChallengeRepository) => new PhoneChallengeRepository(contender, work).CommitAsync,
            _ => throw new ArgumentOutOfRangeException(nameof(repository))
        };
        await using var transaction = await contender.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        var stale = await contender.Users.SingleAsync(u => u.Id == user.Id);
        user.InvalidateSessions();
        await writer.SaveChangesAsync();
        stale.InvalidateSessions();

        var error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => commit(CancellationToken.None));

        AssertTransactionFailure(error, PostgresErrorCodes.SerializationFailure, work);
    }

    [Fact]
    public async Task Deadlock_DoesNotPermitRowReload()
    {
        await using var first = CreateContext();
        await using var second = CreateContext();
        var alice = await CreateUserAsync(first);
        var bob = await CreateUserAsync(second);
        var firstTarget = await first.Users.SingleAsync(u => u.Id == bob.Id);
        var secondTarget = await second.Users.SingleAsync(u => u.Id == alice.Id);
        await using var firstTransaction = await first.Database.BeginTransactionAsync();
        await using var secondTransaction = await second.Database.BeginTransactionAsync();
        await first.Database.ExecuteSqlAsync($"SELECT id FROM users WHERE id = {alice.Id} FOR UPDATE");
        await second.Database.ExecuteSqlAsync($"SELECT id FROM users WHERE id = {bob.Id} FOR UPDATE");

        var outcomes = await Task.WhenAll(
            SaveAndReleaseAsync(first, firstTarget),
            SaveAndReleaseAsync(second, secondTarget));

        var victim = Assert.Single(outcomes.OfType<DbUpdateConcurrencyException>());
        Assert.Single(outcomes, outcome => outcome is null);
        AssertTransactionFailure(victim, PostgresErrorCodes.DeadlockDetected, new UnitOfWork(first));
    }

    private ApplicationDbContext CreateContext() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseNpgsql(_database!.MigratorConnectionString)
        .UseSnakeCaseNamingConvention()
        .Options);

    private static async Task<User> CreateUserAsync(ApplicationDbContext db)
    {
        var user = User.CreateWithEmail($"{Guid.NewGuid():N}@example.test", "hash", "Test", "User");
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private static async Task<Exception?> SaveAndReleaseAsync(ApplicationDbContext db, User user)
    {
        user.InvalidateSessions();
        try
        {
            return await Record.ExceptionAsync(() => db.SaveChangesAsync());
        }
        finally
        {
            await db.Database.RollbackTransactionAsync();
        }
    }

    private static void AssertTransactionFailure(DbUpdateConcurrencyException error, string sqlState, UnitOfWork unitOfWork)
    {
        Assert.Equal(sqlState, Assert.IsType<PostgresException>(error.InnerException).SqlState);
        Assert.False(unitOfWork.IsWriteFailure(error));
        Assert.False(unitOfWork.IsConcurrencyConflict(error));
        Assert.Empty(unitOfWork.ConflictedEntities(error));
        var publicError = new SafeErrorFactory().Create(error, "test");
        Assert.Equal("Internal.Unexpected", publicError.Code);
        Assert.Equal(500, publicError.Status);
    }
}
