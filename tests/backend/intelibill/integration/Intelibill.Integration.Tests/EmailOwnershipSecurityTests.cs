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

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
[Collection("Integration Tests")]
public sealed partial class EmailOwnershipSecurityTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
#pragma warning restore CA1506
{
    private readonly ApiWebApplicationFactory _factory = new(fixture, services =>
    {
        var original = services.Single(x => x.ServiceType == typeof(IUserRepository));
        services.Remove(original);
        services.AddSingleton<ReadBarrier>();
        services.AddScoped<IUserRepository>(sp => new BarrierUsers(
            (IUserRepository)ActivatorUtilities.CreateInstance(sp, original.ImplementationType!), sp.GetRequiredService<ReadBarrier>()));
        services.RemoveAll<ILiveSessionAuthority>();
        services.AddScoped<ILiveSessionAuthority>(sp => new BarrierSessions(
            sp.GetRequiredService<LiveSessionValidator>(), sp.GetRequiredService<ReadBarrier>()));
        services.RemoveAll<IEmailService>();
        services.AddSingleton<FixtureEmailDelivery>();
        services.AddSingleton<IEmailService>(sp => sp.GetRequiredService<FixtureEmailDelivery>());
    });
    public ValueTask InitializeAsync() => _factory.InitializeAsync();
    public ValueTask DisposeAsync() => _factory.DisposeAsync();
    public void Dispose() { _factory.Dispose(); GC.SuppressFinalize(this); }
    private HttpClient Client() => _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
    private static string Email() => $"owner-{Guid.NewGuid():N}@test.com";
    private async Task<JsonElement> EnrollAsync(HttpClient client, string email)
    {
        var result = await _factory.EnrollAsync(
            client,
            new { email, password = "OwnersPassword!1", firstName = "Mailbox", lastName = "Owner" });
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        return await result.Content.ReadFromJsonAsync<JsonElement>();
    }
    private static void Authenticate(
        HttpClient client,
        JsonElement auth) => client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.GetProperty("accessToken").GetString());
    private static async Task<string> ReauthAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/auth/reauthenticate", new { password = "OwnersPassword!1" });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("proof").GetString()!;
    }
    [Fact]
    public async Task PendingEnrollment_CannotCreateShopOrReceiveSession()
    {
        using var client = Client();
        var email = Email();
        var response = await client.PostAsJsonAsync("/api/auth/enrollment/email/request", new { email });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.DoesNotContain("accessToken", await response.Content.ReadAsStringAsync());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Users.AnyAsync(x => x.Email == email));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/shops", new { name = "Unproved" })).StatusCode);
        var mail = await db.Set<IdentityMail>().SingleAsync(x => x.Destination == email);
        var proof = await IdentityTestMailbox.ReadAsync(_factory, email);
        Assert.DoesNotContain(proof.Token, mail.EncryptedContent);
    }
    [Fact]
    public async Task Confirmation_UsesPasswordChosenByMailboxOwner_AndRejectsReplay()
    {
        using var client = Client();
        var email = Email();
        var request = await client.PostAsJsonAsync("/api/auth/enrollment/email/request", new { email });
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        var (id, token) = await IdentityTestMailbox.ReadAsync(_factory, email);
        var confirmation = new { challengeId = id, token, password = "OwnersPassword!1", firstName = "Real", lastName = "Owner" };
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/enrollment/email/confirm", confirmation)).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/auth/enrollment/email/confirm", confirmation)).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = "OwnersPassword!1" })).StatusCode);
    }
    [Fact]
    public async Task ConcurrentConfirmation_OnlyOneCreatesSession()
    {
        using var client = Client();
        var email = Email();
        await client.PostAsJsonAsync("/api/auth/enrollment/email/request", new { email });
        var (id, token) = await IdentityTestMailbox.ReadAsync(_factory, email);
        var request = new { challengeId = id, token, password = "OwnersPassword!1", firstName = "Real", lastName = "Owner" };
        var responses = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => client.PostAsJsonAsync("/api/auth/enrollment/email/confirm", request)));
        Assert.Single(responses, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Equal(3, responses.Count(x => x.StatusCode == HttpStatusCode.BadRequest));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.Users.CountAsync(x => x.Email == email));
        Assert.Equal(1, await db.RefreshTokens.CountAsync());
    }
    [Fact]
    public async Task Resend_RacesShareDestinationBudget_AndSupersedeOldProof()
    {
        using var client = Client();
        var email = Email();
        var responses = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => client.PostAsJsonAsync("/api/auth/enrollment/email/request", new { email })));
        Assert.All(responses, x => Assert.Equal(HttpStatusCode.Accepted, x.StatusCode));
        var old = await IdentityTestMailbox.ReadAsync(_factory, email);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(1, await db.Set<IdentityMail>().CountAsync());
            await db.Database.ExecuteSqlRawAsync("UPDATE identity_mail SET created_at = created_at - interval '2 minutes'");
        }
        Assert.Equal(
            HttpStatusCode.Accepted,
            (await client.PostAsJsonAsync("/api/auth/enrollment/email/request", new { email })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                "/api/auth/enrollment/email/confirm",
                new
                {
                    challengeId = old.Id,
                    token = old.Token,
                    password = "OwnersPassword!1",
                    firstName = "Real",
                    lastName = "Owner"
                })).StatusCode);
    }
    [Fact]
    public async Task EmailChange_ConcurrentConfirm_OnlyOneWins_AndRevokesEverySession()
    {
        using var client = Client();
        var email = Email();
        var destination = Email();
        var auth = await EnrollAsync(client, email);
        Authenticate(client, auth);
        var proof = await ReauthAsync(client);
        Assert.Equal(
            HttpStatusCode.Accepted,
            (await client.PostAsJsonAsync("/api/auth/email-change/request", new { email = destination, reauthProof = proof })).StatusCode);
        using (var scope = _factory.Services.CreateScope())
        {
            Assert.True(
                await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.AnyAsync(
                    x => x.Email == email && x.IsEmailVerified));
        }

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/email-change/request", new { email = Email(), reauthProof = proof })).StatusCode);
        var challenge = await IdentityTestMailbox.ReadAsync(_factory, destination, "email-change");
        var results = await Task.WhenAll(
            Enumerable.Range(
                0,
                2).Select(
                    _ => client.PostAsJsonAsync(
                        "/api/auth/email-change/confirm",
                        new { challengeId = challenge.Id, token = challenge.Token })));
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, x => x.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/sign-in-methods")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync(
                "/api/auth/token/refresh",
                new { refreshToken = auth.GetProperty("refreshToken").GetString() })).StatusCode);
        using var verify = _factory.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(2, await db.Set<IdentityMail>().CountAsync(x => x.ChallengeId == null));
    }
    [Fact]
    public async Task PhoneOnlyAccount_CanEditProfileWithoutEmail()
    {
        using var client = Client();
        var phone = "+9199" + Random.Shared.Next(10000000, 99999999);
        var session = await IdentityTestPhone.SeedPhoneSessionAsync(_factory, phone);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        var profile = await client.PutAsJsonAsync(
            "/api/users/me",
            new { email = (string?)null, phoneNumber = phone, firstName = "Updated", lastName = "User", language = "en-IN" });
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
    }
    [Fact]
    public async Task ExpiredProof_CannotCreateUser()
    {
        using var client = Client();
        var email = Email();
        await client.PostAsJsonAsync("/api/auth/enrollment/email/request", new { email });
        var challenge = await IdentityTestMailbox.ReadAsync(_factory, email);
        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlRawAsync(
                "UPDATE email_ownership_challenges SET expires_at = CURRENT_TIMESTAMP - interval '1 second'");
        }

        var response = await client.PostAsJsonAsync(
            "/api/auth/enrollment/email/confirm",
            new
            {
                challengeId = challenge.Id,
                token = challenge.Token,
                password = "OwnersPassword!1",
                firstName = "Real",
                lastName = "Owner"
            });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
    [Fact]
    public async Task NormalizedUniqueEmail_ConcurrentDistinctChallenges_OnlyOneAccount()
    {
        using var client = Client();
        var email = Email();
        var requests = await Task.WhenAll(
            client.PostAsJsonAsync("/api/auth/enrollment/email/request", new { email }),
            client.PostAsJsonAsync("/api/auth/enrollment/email/request", new { email = email.ToUpperInvariant() }));
        Assert.All(requests, x => Assert.Equal(HttpStatusCode.Accepted, x.StatusCode));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.Set<EmailOwnershipChallenge>().CountAsync());
        var challenge = await IdentityTestMailbox.ReadAsync(_factory, email);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync(
                "/api/auth/enrollment/email/confirm",
                new
                {
                    challengeId = challenge.Id,
                    token = challenge.Token,
                    password = "OwnersPassword!1",
                    firstName = "Real",
                    lastName = "Owner"
                })).StatusCode);
        var duplicate = User.CreateWithEmail(email.ToUpperInvariant(), "hash", "Duplicate", "User");
        duplicate.VerifyEmail(email);
        db.Users.Add(duplicate);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task EmailChange_VictimClickAndDifferentActor_CannotActivateAttackerCredentials()
    {
        using var attacker = Client();
        using var victim = Client();
        using var anonymous = Client();
        var attackerEmail = Email();
        var victimMailbox = Email();
        Authenticate(attacker, await EnrollAsync(attacker, attackerEmail));
        Authenticate(victim, await EnrollAsync(victim, Email()));
        var proof = await ReauthAsync(attacker);
        Assert.Equal(
            HttpStatusCode.Accepted,
            (await attacker.PostAsJsonAsync(
                "/api/auth/email-change/request",
                new { email = victimMailbox, reauthProof = proof })).StatusCode);
        var challenge = await IdentityTestMailbox.ReadAsync(_factory, victimMailbox, "email-change");
        var confirmation = new { challengeId = challenge.Id, token = challenge.Token };
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync("/api/auth/email-change/confirm", confirmation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await victim.PostAsJsonAsync("/api/auth/email-change/confirm", confirmation)).StatusCode);
        using var verify = _factory.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Null((await db.Set<EmailOwnershipChallenge>().SingleAsync(x => x.Id == challenge.Id)).ConsumedAt);
        Assert.True(await db.Users.AnyAsync(x => x.Email == attackerEmail));
        Assert.False(await db.Users.AnyAsync(x => x.Email == victimMailbox));
    }

    [Fact]
    public async Task DurableOutbox_RetrySurvivesWorkerRestart_AndErasesCiphertextAfterDelivery()
    {
        using var client = Client();
        var email = Email();
        await client.PostAsJsonAsync("/api/auth/enrollment/email/request", new { email });
        var delivery = _factory.Services.GetRequiredService<FixtureEmailDelivery>();
        delivery.Fail = true;
        using var worker = new IdentityMailWorker(
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<IdentityMailWorker>.Instance);
        await Assert.ThrowsAsync<IOException>(() => worker.DeliverOneAsync(CancellationToken.None));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var queued = await db.Set<IdentityMail>().SingleAsync();
            Assert.Equal(1, queued.Attempts);
            Assert.Null(queued.CompletedAt);
            Assert.NotEmpty(queued.EncryptedContent);
            await db.Database.ExecuteSqlRawAsync("UPDATE identity_mail SET next_attempt_at = CURRENT_TIMESTAMP - interval '1 second'");
        }
        delivery.Fail = false;
        using var restarted = new IdentityMailWorker(
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<IdentityMailWorker>.Instance);
        await restarted.DeliverOneAsync(CancellationToken.None);
        using var verify = _factory.Services.CreateScope();
        var completed = await verify.ServiceProvider.GetRequiredService<ApplicationDbContext>().Set<IdentityMail>().SingleAsync();
        Assert.Equal(2, completed.Attempts);
        Assert.NotNull(completed.CompletedAt);
        Assert.Empty(completed.EncryptedContent);
        Assert.Equal(1, delivery.Delivered);
    }
    [Fact]
    public async Task StaleCredentialSnapshot_CannotMintCurrentVersionToken()
    {
        using var client = Client();
        var email = Email();
        await EnrollAsync(client, email);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var stale = await db.Users.SingleAsync();
        using (var concurrent = _factory.Services.CreateScope())
        {
            await concurrent.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlRawAsync(
                "UPDATE users SET security_version = security_version + 1");
        }

        var session = Intelibill.Domain.Entities.AuthSession.Start(
            stale.Id, stale.SecurityVersion, "1", null, Intelibill.Domain.ValueObjects.DeviceMetadata.Unknown,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(7));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => scope.ServiceProvider.GetRequiredService<ITokenService>().GenerateAccessTokenAsync(stale, session, null));
    }
}
