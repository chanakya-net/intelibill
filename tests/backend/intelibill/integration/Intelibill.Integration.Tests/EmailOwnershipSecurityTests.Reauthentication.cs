using System.Net;
using System.Linq.Expressions;
using Intelibill.Domain.Interfaces.Repositories;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Security;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Services.Auth;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
namespace Intelibill.Integration.Tests;

public sealed partial class EmailOwnershipSecurityTests
{
    [Fact]
    public async Task ReauthenticationProof_BelongsToActor()
    {
        using var first = Client();
        using var second = Client();
        Authenticate(first, await EnrollAsync(first, Email()));
        Authenticate(second, await EnrollAsync(second, Email()));
        var proof = await ReauthAsync(first);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await second.PostAsJsonAsync("/api/auth/email-change/request", new { email = Email(), reauthProof = proof })).StatusCode);
    }
    [Theory]
    [InlineData("profile")]
    [InlineData("create")]
    [InlineData("switch")]
    [InlineData("default")]
    public async Task AuthenticatedIssuer_InvalidatedBeforeUserLoad_CannotUpgradeBearer(string operation)
    {
        using var client = Client();
        var email = Email();
        Authenticate(client, await EnrollAsync(client, email));
        var shopRequest = new { name = "Shop", address = "Street", city = "City", state = "State", pincode = "560001" };
        var created = await client.PostAsJsonAsync("/api/shops", shopRequest);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var auth = await created.Content.ReadFromJsonAsync<JsonElement>();
        Authenticate(client, auth);
        var shopId = auth.GetProperty("activeShopId").GetGuid();
        var barrier = _factory.Services.GetRequiredService<ReadBarrier>();
        // Create now loads the user under its write lock. Pause after bearer validation but
        // before that lock, so the competing security-version update can commit first.
        if (operation == "create")
        {
            barrier.PauseBeforeCreateAuthorityCheck();
        }
        else
        {
            barrier.BeforeId = true;
        }

        var pending = operation switch
        {
            "profile" => client.PutAsJsonAsync(
                "/api/users/me",
                new { email, firstName = "Updated", lastName = "Owner", language = "en-IN" }),
            "create" => client.PostAsJsonAsync("/api/shops", shopRequest),
            "switch" => client.PostAsJsonAsync("/api/shops/switch", new { shopId }),
            _ => client.PostAsJsonAsync("/api/shops/default", new { shopId })
        };
        await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));
        using (var concurrent = _factory.Services.CreateScope())
        {
            await concurrent.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlRawAsync(
                "UPDATE users SET security_version = security_version + 1");
        }

        barrier.Release.TrySetResult();
        Assert.Equal(HttpStatusCode.Unauthorized, (await pending).StatusCode);
    }

    [Fact]
    public async Task ResetRequest_AfterConcurrentEmailChange_CannotIssueOldMailboxAuthority()
    {
        using var client = Client();
        var email = Email();
        var destination = Email();
        Authenticate(client, await EnrollAsync(client, email));
        var proof = await ReauthAsync(client);
        await client.PostAsJsonAsync("/api/auth/email-change/request", new { email = destination, reauthProof = proof });
        var challenge = await IdentityTestMailbox.ReadAsync(_factory, destination, "email-change");
        var barrier = _factory.Services.GetRequiredService<ReadBarrier>();
        barrier.AfterEmail = true;
        var pending = client.PostAsJsonAsync("/api/auth/password-reset/request", new { email });
        await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync(
                "/api/auth/email-change/confirm",
                new { challengeId = challenge.Id, token = challenge.Token })).StatusCode);
        barrier.Release.TrySetResult();
        Assert.Equal(HttpStatusCode.OK, (await pending).StatusCode);
        // The proof minted under the old address is either never issued or dropped by the email
        // change; if a link was queued, it must not redeem against the new address.
        var resetLink = await IdentityTestMailbox.ReadPasswordResetLinkAsync(_factory, email);
        if (resetLink is not null)
        {
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(resetLink).Query);
            var reset = await client.PostAsJsonAsync(
                "/api/auth/password-reset/confirm",
                new { email = destination, token = query["token"].ToString(), newPassword = "StolenPassword!1" });
            Assert.Equal(HttpStatusCode.Unauthorized, reset.StatusCode);
        }
        using var scope = _factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().PasswordResetTokens.AnyAsync(x => !x.IsUsed));
    }

    [Fact]
    public async Task BusinessHistory_StaleWholeEntityWrite_CannotEraseRecoveryMarker()
    {
        var email = Email();
        using var staleScope = _factory.Services.CreateScope();
        var staleDb = staleScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = User.CreateWithEmail(email, "untrusted", "Stale", "Owner");
        user.VerifyEmail(email);
        staleDb.Add(user);
        await staleDb.SaveChangesAsync();
        Assert.False(user.RequiresOperatorRecovery);
        using (var other = _factory.Services.CreateScope())
        {
            var db = other.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var shop = Shop.Create("History", "Address", "City", "State", "560001", null, null, null);
            var member = await db.Users.SingleAsync(x => x.Id == user.Id);
            var membership = ShopMembership.Create(shop.Id, user.Id, ShopRole.Owner, true);
            shop.AddMembership(membership);
            member.AddShopMembership(membership);
            db.Add(shop);
            await db.SaveChangesAsync();
            await db.ShopMemberships.Where(x => x.UserId == user.Id).ExecuteDeleteAsync();
        }
        user.UpdateProfile(email, null, "Stale", "Profile", "en-IN");
        staleDb.Update(user);
        await staleDb.SaveChangesAsync();
        using var verify = _factory.Services.CreateScope();
        Assert.True(
            (await verify.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.SingleAsync(
                x => x.Id == user.Id)).RequiresOperatorRecovery);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResetProof_MustMatchCurrentVersionAndDestination(bool staleVersion)
    {
        using var client = Client();
        var email = Email();
        await EnrollAsync(client, email);
        const string rawToken = "old-mailbox-proof";
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync();
            var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawToken)));
            db.Add(
                PasswordResetToken.Create(
                    user.Id,
                    hash,
                    securityVersion: staleVersion ? user.SecurityVersion - 1 : user.SecurityVersion,
                    destination: staleVersion ? email : "old@test.com"));
            await db.SaveChangesAsync();
        }
        var response = await client.PostAsJsonAsync(
            "/api/auth/password-reset/confirm",
            new { email, token = rawToken, newPassword = "StolenPassword!1" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = "OwnersPassword!1" })).StatusCode);
    }

    [Fact]
    public async Task ResetDeliveryFailure_KnownAndUnknownAddresses_KeepGenericResponse()
    {
        using var client = Client();
        var email = Email();
        await EnrollAsync(client, email);
        _factory.Services.GetRequiredService<FixtureEmailDelivery>().Fail = true;
        var known = await client.PostAsJsonAsync("/api/auth/password-reset/request", new { email });
        var unknown = await client.PostAsJsonAsync("/api/auth/password-reset/request", new { email = Email() });
        Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ResetProof_ConcurrentRedemption_OnlyOneCommitsAndRevokesSession()
    {
        using var client = Client();
        var email = Email();
        var auth = await EnrollAsync(client, email);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/password-reset/request", new { email })).StatusCode);
        var link = (await IdentityTestMailbox.ReadPasswordResetLinkAsync(_factory, email))!;
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(link).Query);
        var request = new { email, token = query["token"].ToString(), newPassword = "UpdatedPassword!1" };
        var responses = await Task.WhenAll(
            Enumerable.Range(0, 2).Select(_ => client.PostAsJsonAsync("/api/auth/password-reset/confirm", request)));
        Assert.Single(responses, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, x => x.StatusCode == HttpStatusCode.Unauthorized);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = "UpdatedPassword!1" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync(
                "/api/auth/token/refresh",
                new { refreshToken = auth.GetProperty("refreshToken").GetString() })).StatusCode);
    }

    public sealed class ReadBarrier
    {
        private int _remainingAuthorityChecks;
        public void PauseBeforeCreateAuthorityCheck() => Volatile.Write(ref _remainingAuthorityChecks, 2);
        public bool ReachedCreateAuthorityCheck() => Volatile.Read(ref _remainingAuthorityChecks) > 0 &&
            Interlocked.Decrement(ref _remainingAuthorityChecks) == 0;

        public bool BeforeId { get; set; }
        public bool AfterEmail { get; set; }
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task PauseAsync() { Reached.TrySetResult(); await Release.Task.WaitAsync(TimeSpan.FromSeconds(30)); }
    }
    private sealed class BarrierSessions(LiveSessionValidator inner, ReadBarrier barrier) : ILiveSessionAuthority
    {
        public async Task<bool> IsValidAsync(SessionClaims claims, CancellationToken cancellationToken = default)
        {
            if (barrier.ReachedCreateAuthorityCheck())
            {
                await barrier.PauseAsync();
            }

            return await inner.IsValidAsync(claims, cancellationToken);
        }
    }

    private sealed class BarrierUsers(IUserRepository inner, ReadBarrier barrier) : IUserRepository
    {
        public async Task<User?> GetByIdWithDetailsAsync(Guid id, CancellationToken ct = default)
        {
            if (barrier.BeforeId)
            {
                barrier.BeforeId = false;
                await barrier.PauseAsync();
            }
            return await inner.GetByIdWithDetailsAsync(id, ct);
        }
        public async Task<User?> GetByEmailAsync(string email, CancellationToken ct = default)
        {
            var user = await inner.GetByEmailAsync(email, ct);
            if (barrier.AfterEmail)
            {
                barrier.AfterEmail = false;
                await barrier.PauseAsync();
            }
            return user;
        }
        public Task<User?> GetByPhoneAsync(string phone, CancellationToken ct = default) => inner.GetByPhoneAsync(phone, ct);
        public Task<bool> ExistsByEmailAsync(string email, CancellationToken ct = default) => inner.ExistsByEmailAsync(email, ct);
        public Task<bool> ExistsByPhoneAsync(string phone, CancellationToken ct = default) => inner.ExistsByPhoneAsync(phone, ct);
        public Task<bool> ExistsByPhoneAsync(
            string phone,
            Guid id,
            CancellationToken ct = default) => inner.ExistsByPhoneAsync(phone, id, ct);
        public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
            Guid shopId,
            IReadOnlyCollection<Guid> userIds,
            CancellationToken ct = default) => inner.GetDisplayNamesAsync(shopId, userIds, ct);
        public Task<User?> GetByIdAsync(Guid id, CancellationToken ct = default) => inner.GetByIdAsync(id, ct);
        public Task<IReadOnlyList<User>> GetAllAsync(CancellationToken ct = default) => inner.GetAllAsync(ct);
        public Task<IReadOnlyList<User>> FindAsync(
            Expression<Func<User, bool>> predicate,
            CancellationToken ct = default) => inner.FindAsync(predicate, ct);
        public Task AddAsync(User user, CancellationToken ct = default) => inner.AddAsync(user, ct);
        public void Update(User user) => inner.Update(user);
        public void Remove(User user) => inner.Remove(user);
    }
    public sealed class FixtureEmailDelivery : IEmailService
    {
        public bool Fail { get; set; }
        public int Delivered { get; private set; }
        public Task SendIdentityAsync(string toEmail, string subject, string body, CancellationToken cancellationToken = default)
        {
            if (Fail)
            {
                throw new IOException("Simulated SMTP outage");
            }

            Delivered++;
            return Task.CompletedTask;
        }
    }
}
