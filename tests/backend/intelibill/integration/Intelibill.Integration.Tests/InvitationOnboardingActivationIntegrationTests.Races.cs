using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Auth.DTOs;
using Intelibill.Application.Features.Users.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Intelibill.Integration.Tests;

public sealed partial class InvitationOnboardingActivationIntegrationTests
{
    private sealed class FaultingAuthSessionService(IAuthSessionService inner, Func<bool> shouldFault)
        : IAuthSessionService
    {
        public Task<ErrorOr<AuthResult>> StartAsync(AuthenticationProof proof, Guid? preferredShopId, CancellationToken ct) =>
            inner.StartAsync(proof, preferredShopId, ct);

        public Task<AuthResult> IssueForProvedAccountAsync(
            User user,
            AuthenticationProof proof,
            Guid? preferredShopId,
            CancellationToken ct)
        {
            if (shouldFault())
            {
                throw new InvalidOperationException("Simulated pre-commit failure.");
            }

            return inner.IssueForProvedAccountAsync(user, proof, preferredShopId, ct);
        }

        public Task<ErrorOr<AuthResult>> RotateAsync(string refreshToken, Guid? preferredShopId, CancellationToken ct) =>
            inner.RotateAsync(refreshToken, preferredShopId, ct);

        public Task<ErrorOr<Success>> SignOutAsync(string refreshToken, CancellationToken ct) =>
            inner.SignOutAsync(refreshToken, ct);

        public Task<ErrorOr<AccessScopeResult>> RescopeAsync(Guid userId, Guid sessionId, Guid shopId, CancellationToken ct) =>
            inner.RescopeAsync(userId, sessionId, shopId, ct);

        public Task<ErrorOr<IReadOnlyList<AuthSessionDto>>> ListAsync(Guid userId, Guid currentSessionId, CancellationToken ct) =>
            inner.ListAsync(userId, currentSessionId, ct);

        public Task<ErrorOr<Success>> RevokeAsync(Guid userId, Guid sessionId, CancellationToken ct) =>
            inner.RevokeAsync(userId, sessionId, ct);

        public Task<ErrorOr<Success>> RevokeAllAsync(Guid userId, CancellationToken ct) =>
            inner.RevokeAllAsync(userId, ct);
    }

    private sealed class ShopRowLockHolder : IAsyncDisposable
    {
        private readonly string _connectionString;
        private readonly NpgsqlConnection _connection;
        private readonly NpgsqlTransaction _transaction;

        private ShopRowLockHolder(string connectionString, NpgsqlConnection connection, NpgsqlTransaction transaction)
        {
            _connectionString = connectionString;
            _connection = connection;
            _transaction = transaction;
        }

        public static async Task<ShopRowLockHolder> AcquireAsync(string connectionString, Guid shopId)
        {
            var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            var transaction = await connection.BeginTransactionAsync();
            await using var cmd = new NpgsqlCommand("SELECT id FROM shops WHERE id = @shopId FOR UPDATE", connection, transaction);
            cmd.Parameters.AddWithValue("shopId", shopId);
            await cmd.ExecuteScalarAsync();
            return new ShopRowLockHolder(connectionString, connection, transaction);
        }

        public async Task WaitForShopWaiterAsync()
        {
            await using var check = new NpgsqlConnection(_connectionString);
            await check.OpenAsync();
            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < deadline)
            {
                await using var cmd = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND state = 'active'",
                    check);
                var waiting = Convert.ToInt32(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
                if (waiting >= 1)
                {
                    return;
                }

                await Task.Delay(25);
            }

            throw new TimeoutException("Timed out waiting for onboarding request to block on shop lock.");
        }

        public async Task ReleaseAsync() => await _transaction.RollbackAsync();

        public async ValueTask DisposeAsync()
        {
            await _transaction.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }

    private async Task EnableSeatLimitAsync(Guid shopId, int allowance)
    {
        await using var ownerDb = Open(Migrator);
        var ownerMembership = await ownerDb.ShopMemberships.SingleAsync(x => x.ShopId == shopId);
        var accountId = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        var termId = Guid.NewGuid();
        var now = _clock.Now;

        foreach (var kind in new[] { "Granted", "Accepted" })
        {
            await ownerDb.Database.ExecuteSqlAsync($"""
                INSERT INTO public.shop_affiliation_consent_events (id, shop_id, account_id, request_id,
                    actor_id, membership_id, authority_version, operation_key, kind, recorded_at, term_id,
                    shop_name, owner_name, request_expires_at)
                VALUES ({Guid.NewGuid()}, {shopId}, {accountId}, {requestId},
                    {ownerMembership.UserId}, {ownerMembership.Id}, {ownerMembership.AuthorityVersion},
                    {Guid.NewGuid()}, {kind}, {now}, {termId}, {"Licensed Shop"}, {"Owner"}, {now.AddDays(15)})
                """);
        }

        await using var runtimeDb = Open(RestrictedRuntimeRole.ConnectionStringFor(Migrator));
        var snapshot = new EntitlementSnapshotV1(
            1,
            EntitlementSnapshotsV1.PolicyVersion,
            Guid.NewGuid(),
            accountId,
            shopId,
            requestId,
            new(1, now, "Unrestricted", null),
            new(1, now, "Active", termId, "Paid", now.AddDays(-1), now.AddDays(30), now.AddDays(30), 2, allowance));
        var body = JsonSerializer.SerializeToUtf8Bytes(snapshot, EntitlementSnapshotsV1.Json);
        var proof = new VerifiedServiceAssertion(
            Guid.NewGuid(),
            "test-key",
            "test-public-key",
            now,
            now.AddMinutes(1),
            SignedServiceAssertion.Digest(body),
            "fixture-verified-assertion");
        var fence = new ShopLicenceFence(runtimeDb, new LicenceActionPolicy(), _clock);
        var applied = await new EntitlementProjectionStore(runtimeDb, _clock, fence)
            .ApplyAsync(snapshot, body, proof, CancellationToken.None);
        Assert.False(applied.IsError, applied.IsError ? applied.FirstError.Code : null);

        Assert.Equal(1, await ownerDb.Database.ExecuteSqlAsync($"""
            UPDATE public.shop_license_states
            SET enforcement_activated_at = {now}
            WHERE shop_id = {shopId}
            """));
    }

    [Fact]
    public async Task ConcurrentSubmitsOnSameInvitation_ActivateOnceAndIssueSingleSession()
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shopId, _, ownerToken) = await CreateOwnerWithShopAsync(client, "concurrent-same");
        var email = UniqueEmail("same-invite");
        var (invitationId, token) = await InviteAsync(host, client, ownerToken, shopId, email);

        HttpResponseMessage[] responses;
        await using (var holder = await ShopRowLockHolder.AcquireAsync(Migrator, shopId))
        {
            var first = PostCompleteAsync(client, invitationId, token, "FirstPassword123!");
            var second = PostCompleteAsync(client, invitationId, token, "SecondPassword123!");
            await holder.WaitForShopWaiterAsync();
            await holder.ReleaseAsync();
            responses = await Task.WhenAll(first, second);
        }

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, responses.Count(r => r.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict));

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        Assert.Equal(1, await db.ShopMemberships.CountAsync(m => m.UserId == user.Id && m.ShopId == shopId));
        Assert.Equal(1, await db.AuthSessions.CountAsync(s => s.UserId == user.Id));
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task ConcurrentRedemptionOfTwoShopsInvitationsForSameEmail_ActivatesOnceAndAllowsSecondAccept()
#pragma warning restore CA1506
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shopA, _, ownerAToken) = await CreateOwnerWithShopAsync(client, "two-shop-a");
        var (shopB, _, ownerBToken) = await CreateOwnerWithShopAsync(client, "two-shop-b");
        var email = UniqueEmail("dual-invitee");
        var offerA = await InviteAsync(host, client, ownerAToken, shopA, email, "Staff");
        var offerB = await InviteAsync(host, client, ownerBToken, shopB, email, "Manager");

        var taskA = PostCompleteAsync(client, offerA.InvitationId, offerA.Token, "PasswordShopA123!");
        var taskB = PostCompleteAsync(client, offerB.InvitationId, offerB.Token, "PasswordShopB123!");
        var responses = await Task.WhenAll(taskA, taskB);

        var okCount = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        if (okCount != 1)
        {
            var details = await Task.WhenAll(responses.Select(async r => $"{(int)r.StatusCode}:{await r.Content.ReadAsStringAsync()}"));
            Assert.Fail($"Expected exactly 1 OK response, got [{string.Join(" | ", details)}]");
        }
        var winnerIndex = responses[0].StatusCode == HttpStatusCode.OK ? 0 : 1;
        var loserIndex = 1 - winnerIndex;

        Assert.Equal(HttpStatusCode.Conflict, responses[loserIndex].StatusCode);
        Assert.Equal("Users.InvitationRequiresSignIn", await ReadProblemCodeAsync(responses[loserIndex]));

        var winnerAuth = await responses[winnerIndex].Content.ReadFromJsonAsync<JsonElement>();
        var winnerAccessToken = winnerAuth.GetProperty("accessToken").GetString()!;
        var losingOffer = loserIndex == 0 ? offerA : offerB;

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var activeUsers = await db.Users.AsNoTracking().Where(u => u.Email == email).ToListAsync();
            var user = Assert.Single(activeUsers);
            Assert.Equal(1, await db.AuthSessions.CountAsync(s => s.UserId == user.Id));
            Assert.Equal(1, await db.ShopMemberships.CountAsync(m => m.UserId == user.Id));
        }

        // The newly activated account accepts the second shop's invitation individually.
        using var acceptSecond = new HttpRequestMessage(HttpMethod.Post, $"/api/invitations/{losingOffer.InvitationId}/accept");
        acceptSecond.Headers.Authorization = new AuthenticationHeaderValue("Bearer", winnerAccessToken);
        acceptSecond.Content = JsonContent.Create(new { token = losingOffer.Token });
        var secondAccepted = await client.SendAsync(acceptSecond);
        Assert.Equal(HttpStatusCode.OK, secondAccepted.StatusCode);

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
            Assert.Equal(2, await db.ShopMemberships.CountAsync(m => m.UserId == user.Id && m.Status == MembershipStatus.Active));
        }
    }

    [Fact]
    public async Task OwnerRemovalBeforeComplete_RefusesOnboardingAndLeavesPendingUserDisabled()
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shopId, ownerId, ownerToken) = await CreateOwnerWithShopAsync(client, "removed-owner");
        var email = UniqueEmail("orphan-invitee");
        var (invitationId, token) = await InviteAsync(host, client, ownerToken, shopId, email);

        // Simulate owner removal (authority revoked before redemption).
        await using (var db = Open(Migrator))
        {
            var ownerMembership = await db.ShopMemberships.SingleAsync(m => m.ShopId == shopId && m.UserId == ownerId);
            ownerMembership.ChangeAuthority(ShopRole.Owner, MembershipStatus.Removed);
            await db.SaveChangesAsync();
        }

        using var contextRes = await PostContextAsync(client, invitationId, token);
        Assert.Equal(HttpStatusCode.BadRequest, contextRes.StatusCode);
        Assert.Equal("Users.InvitationOnboardingUnavailable", await ReadProblemCodeAsync(contextRes));

        using var completeRes = await PostCompleteAsync(client, invitationId, token);
        Assert.Equal(HttpStatusCode.BadRequest, completeRes.StatusCode);
        Assert.Equal("Users.InvitationOnboardingUnavailable", await ReadProblemCodeAsync(completeRes));

        await using (var db = Open(Migrator))
        {
            var pending = await db.Users.AsNoTracking().SingleAsync(u => u.PendingInvitationEmail == email);
            Assert.True(pending.IsPendingInvitation);
            Assert.False(pending.IsLoginEnabled);
            Assert.Null(pending.PasswordHash);
        }
    }

    [Fact]
    public async Task ExpiryDuringLockWait_RefusesOnboardingAndLeavesPendingUserDisabled()
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shopId, _, ownerToken) = await CreateOwnerWithShopAsync(client, "expiry-owner");
        var email = UniqueEmail("expiry-lockwait");
        var (invitationId, token) = await InviteAsync(host, client, ownerToken, shopId, email);

        // Move clock to 1 second before expiry, hold shop lock, start complete, advance past expiry, release lock.
        _clock.Now = _clock.Now.AddDays(7).AddSeconds(-1);
        HttpResponseMessage response;
        await using (var holder = await ShopRowLockHolder.AcquireAsync(Migrator, shopId))
        {
            var pendingComplete = PostCompleteAsync(client, invitationId, token);
            await holder.WaitForShopWaiterAsync();
            _clock.Now = _clock.Now.AddSeconds(5);
            await holder.ReleaseAsync();
            response = await pendingComplete;
        }

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Users.InvitationOnboardingUnavailable", await ReadProblemCodeAsync(response));

        await using var db = Open(Migrator);
        var pending = await db.Users.AsNoTracking().SingleAsync(u => u.PendingInvitationEmail == email);
        Assert.True(pending.IsPendingInvitation);
        Assert.False(pending.IsLoginEnabled);
        Assert.False(await db.ShopMemberships.AnyAsync(m => m.UserId == pending.Id));
        Assert.False(await db.AuthSessions.AnyAsync(s => s.UserId == pending.Id));
    }

    [Fact]
    public async Task LastSeatContention_KeepsPendingUserDisabledAndRetryableWhenSeatFreed()
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shopId, _, ownerToken) = await CreateOwnerWithShopAsync(client, "seat-owner");
        await EnableSeatLimitAsync(shopId, allowance: 2);

        // Fill the second (and final) seat with an active staff member.
        var (existingStaffId, _, _) = await EnrollAsync(client, "existing-seat");
        long staffVersion;
        await using (var db = Open(Migrator))
        {
            var membership = ShopMembership.Create(shopId, existingStaffId, ShopRole.Staff, isDefault: false);
            db.ShopMemberships.Add(membership);
            await db.SaveChangesAsync();
            staffVersion = membership.AuthorityVersion;
        }

        // Inviting a new person succeeds because a pending user takes no seat.
        var email = UniqueEmail("seat-blocked");
        var (invitationId, token) = await InviteAsync(host, client, ownerToken, shopId, email);

        using var blocked = await PostCompleteAsync(client, invitationId, token);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        var blockedText = await blocked.Content.ReadAsStringAsync();
        Assert.Contains("Licence.MemberCapacityReached", blockedText, StringComparison.Ordinal);
        Assert.DoesNotContain("2 of 2", blockedText, StringComparison.OrdinalIgnoreCase);

        await using (var db = Open(Migrator))
        {
            var pending = await db.Users.AsNoTracking().SingleAsync(u => u.PendingInvitationEmail == email);
            Assert.True(pending.IsPendingInvitation);
            Assert.False(pending.IsLoginEnabled);
            Assert.Null(pending.PasswordHash);
            var invite = await db.Set<ShopInvitation>().AsNoTracking().SingleAsync(i => i.Id == invitationId);
            Assert.Null(invite.AcceptedAt);
        }

        // Owner suspends existing staff to free one seat, and the exact same link succeeds.
        using (var patch = new HttpRequestMessage(HttpMethod.Patch, $"/api/shops/{shopId}/members/{existingStaffId}"))
        {
            patch.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            patch.Content = JsonContent.Create(new { role = "Staff", status = "Suspended", expectedVersion = staffVersion });
            var patchRes = await client.SendAsync(patch);
            var patchBody = await patchRes.Content.ReadAsStringAsync();
            Assert.True(patchRes.StatusCode == HttpStatusCode.OK, $"Expected 200 on PATCH, got {(int)patchRes.StatusCode}: {patchBody}");
        }

        using var retried = await PostCompleteAsync(client, invitationId, token);
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
    }

    [Fact]
    public async Task ForcedFailureBeforeCommit_RollsBackCredentialsMembershipInvitationAndSession()
    {
        var shouldFault = false;
        using var host = CreateHost(services =>
        {
            var descriptor = services.Single(s => s.ServiceType == typeof(IAuthSessionService));
            services.Remove(descriptor);
            services.AddScoped<IAuthSessionService>(sp =>
            {
                var inner = (IAuthSessionService)ActivatorUtilities.CreateInstance(sp, descriptor.ImplementationType!);
                return new FaultingAuthSessionService(inner, () => shouldFault);
            });
        });
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shopId, _, ownerToken) = await CreateOwnerWithShopAsync(client, "rollback-owner");
        var email = UniqueEmail("rollback-member");
        var (invitationId, token) = await InviteAsync(host, client, ownerToken, shopId, email);

        shouldFault = true;
        using var failed = await PostCompleteAsync(client, invitationId, token);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);

        await using (var db = Open(Migrator))
        {
            var pending = await db.Users.AsNoTracking().SingleAsync(u => u.PendingInvitationEmail == email);
            Assert.True(pending.IsPendingInvitation);
            Assert.Null(pending.Email);
            Assert.Null(pending.PasswordHash);
            Assert.False(pending.IsLoginEnabled);
            Assert.False(await db.ShopMemberships.AnyAsync(m => m.UserId == pending.Id));
            Assert.False(await db.AuthSessions.AnyAsync(s => s.UserId == pending.Id));
            var invite = await db.Set<ShopInvitation>().AsNoTracking().SingleAsync(i => i.Id == invitationId);
            Assert.Null(invite.AcceptedAt);
        }

        // Clearing the fault lets the exact same link succeed cleanly.
        shouldFault = false;
        using var recovered = await PostCompleteAsync(client, invitationId, token);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
    }
}
