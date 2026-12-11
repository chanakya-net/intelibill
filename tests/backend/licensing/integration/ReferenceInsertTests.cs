using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class ReferenceInsertTests(LicensingPostgreSqlFixture fixture) : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task TrackedReferenceCollisionDetachesOnlyFailedInsertAndRetriesUnderTheSameTransaction()
    {
        var name = "reference_retry_" + Guid.NewGuid().ToString("N");
        await fixture.CreateMigratedLicensingDatabaseAsync(name);
        try
        {
            await using var db = CreateSut(name);
            await using var tx = await db.Database.BeginTransactionAsync();
            var existing = NewAccount();
            db.Add(existing);
            await db.SaveChangesAsync();
            var reference = db.Entry(existing).Property<string>("BusinessReference").CurrentValue;
            var attempts = 0;
            var inserted = await ReferenceInsert.RunAsync(db, "billing_accounts", async () =>
            {
                attempts++;
                var candidate = NewAccount();
                db.Add(candidate);
                if (attempts == 1)
                {
                    db.Entry(candidate).Property<string>("BusinessReference").CurrentValue = reference;
                }

                await db.SaveChangesAsync();
                return candidate;
            }, CancellationToken.None);

            Assert.Equal(2, attempts);
            Assert.Equal(EntityState.Unchanged, db.Entry(existing).State);
            Assert.Equal(EntityState.Unchanged, db.Entry(inserted).State);
            Assert.DoesNotContain(db.ChangeTracker.Entries(), entry => entry.State == EntityState.Added);
            Assert.NotEqual(reference, db.Entry(inserted).Property<string>("BusinessReference").CurrentValue);
            Assert.Equal(2, await db.Set<BillingAccount>().CountAsync());
            Assert.Same(tx, db.Database.CurrentTransaction);
        }
        finally
        {
            await fixture.DropDatabaseAsync(name);
        }
    }

    [Fact]
    public async Task TrackedCreationReplayReturnsDefaultAndLeavesTheOuterTransactionUsable()
    {
        var name = "reference_replay_" + Guid.NewGuid().ToString("N");
        await fixture.CreateMigratedLicensingDatabaseAsync(name);
        try
        {
            await using var db = CreateSut(name);
            await using var tx = await db.Database.BeginTransactionAsync();
            var existing = NewAccount();
            db.Add(existing);
            await db.SaveChangesAsync();
            var replay = BillingAccount.Create(Guid.NewGuid(), "Replay", existing.CreatedByMerchantUserId,
                existing.CreationKey, new byte[32], existing.CreatedAt).Account;
            var result = await ReferenceInsert.RunAsync<BillingAccount>(db, "billing_accounts", async () =>
            {
                db.Add(replay);
                await db.SaveChangesAsync();
                return replay;
            }, CancellationToken.None, ["ix_billing_accounts_created_by_merchant_user_id_creation_key"]);

            Assert.Null(result);
            Assert.Equal(EntityState.Detached, db.Entry(replay).State);
            Assert.Equal(EntityState.Unchanged, db.Entry(existing).State);
            Assert.Single(await db.Set<BillingAccount>().ToListAsync());
        }
        finally
        {
            await fixture.DropDatabaseAsync(name);
        }
    }

    [Fact]
    public async Task BareProviderReferenceCollisionsStillStopAfterEightAttempts()
    {
        var name = "reference_limit_" + Guid.NewGuid().ToString("N");
        await fixture.CreateMigratedLicensingDatabaseAsync(name);
        try
        {
            await using var db = CreateSut(name);
            await using var tx = await db.Database.BeginTransactionAsync();
            var attempts = 0;
            await Assert.ThrowsAsync<PostgresException>(() => ReferenceInsert.RunAsync<int>(db, "billing_accounts", () =>
            {
                attempts++;
                throw new PostgresException("Synthetic reference collision", "ERROR", "ERROR",
                    PostgresErrorCodes.UniqueViolation, constraintName: "billing_accounts_business_reference_key");
            }, CancellationToken.None));
            Assert.Equal(8, attempts);
        }
        finally
        {
            await fixture.DropDatabaseAsync(name);
        }
    }

    [Fact]
    public async Task ReferenceAllocationRefusesAnAbsentTransactionBeforeCallingTheInsert()
    {
        await using var db = CreateSut("unused_reference_test");
        var called = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReferenceInsert.RunAsync(db, "billing_accounts", () =>
        {
            called = true;
            return Task.FromResult(1);
        }, CancellationToken.None));
        Assert.False(called);
    }

    private LicensingDbContext CreateSut(string database) => new(
        new DbContextOptionsBuilder<LicensingDbContext>()
            .UseNpgsql(fixture.Bootstrap(database).ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options);

    private static BillingAccount NewAccount() => BillingAccount.Create(Guid.NewGuid(), "Reference allocation",
        Guid.NewGuid(), Guid.NewGuid(), new byte[32], new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)).Account;
}
