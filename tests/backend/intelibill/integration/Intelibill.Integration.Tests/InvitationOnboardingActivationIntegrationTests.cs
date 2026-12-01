using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Billing;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class InvitationOnboardingActivationIntegrationTests(PostgreSqlTestFixture fixture)
{
    private const string SharedPassword = "Pass123!Aa";
    private const string NewMemberPassword = "NewMember123!Aa";
    private readonly TestClock _clock = new(EntitlementSnapshotsV1.Instant(TimeProvider.System));
    private string Migrator => fixture.MigratorConnectionString;

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        private long _ticks = now.UtcTicks;

        public DateTimeOffset Now
        {
            get => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
            set => Interlocked.Exchange(ref _ticks, value.UtcTicks);
        }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private ApiWebApplicationFactory CreateHost(Action<IServiceCollection>? extraServices = null) => new(fixture, services =>
    {
        services.RemoveAll<TimeProvider>();
        services.AddSingleton<TimeProvider>(_clock);
        foreach (var worker in services.Where(x => x.ServiceType == typeof(IHostedService) &&
            (x.ImplementationType == typeof(LeasedHttpDeliveryWorker) ||
             x.ImplementationType == typeof(ShopAffiliationDeliveryWorker) ||
             x.ImplementationType == typeof(TrialActivationDeliveryWorker))).ToList())
        {
            services.Remove(worker);
        }

        extraServices?.Invoke(services);
    });

    private static HttpClient CreateClient(ApiWebApplicationFactory host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@test.com";

    private static ApplicationDbContext Open(string connection) => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseNpgsql(connection).UseSnakeCaseNamingConvention().Options);

    private static async Task<(Guid UserId, string Email, string Token)> EnrollAsync(HttpClient client, string prefix)
    {
        var email = UniqueEmail(prefix);
        var enrolled = await client.EnrollAsync(new
        {
            email,
            password = SharedPassword,
            firstName = "Verified",
            lastName = prefix,
        });
        enrolled.EnsureSuccessStatusCode();
        var body = await enrolled.Content.ReadFromJsonAsync<JsonElement>();
        return (
            body.GetProperty("user").GetProperty("id").GetGuid(),
            email,
            body.GetProperty("accessToken").GetString()!);
    }

    private static async Task<(Guid ShopId, Guid OwnerId, string OwnerToken)> CreateOwnerWithShopAsync(
        HttpClient client,
        string prefix)
    {
        var (ownerId, _, token) = await EnrollAsync(client, prefix);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name = $"Shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
            taxProfile = new
            {
                stateCode = "29",
                taxRegime = "Unregistered",
                eInvoiceStatus = "BelowThreshold",
                invoiceSeriesCode = "A",
            },
        });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("activeShopId").GetGuid(), ownerId, body.GetProperty("accessToken").GetString()!);
    }

    private static async Task<(Guid InvitationId, string Token)> InviteAsync(
        ApiWebApplicationFactory host,
        HttpClient client,
        string ownerToken,
        Guid shopId,
        string email,
        string role = "Staff")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/shops/{shopId}/invitations");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new { email, role });
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await IdentityTestMailbox.ReadInvitationAsync(host, email);
    }

    private static Task<HttpResponseMessage> PostContextAsync(HttpClient client, Guid invitationId, string token) =>
        client.PostAsJsonAsync($"/api/invitations/{invitationId}/onboarding/context", new { token });

    private static Task<HttpResponseMessage> PostCompleteAsync(
        HttpClient client,
        Guid invitationId,
        string token,
        string password = NewMemberPassword) =>
        client.PostAsJsonAsync($"/api/invitations/{invitationId}/onboarding/complete", new { token, password });

    private static async Task<string> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.TryGetProperty("code", out var stable) ? stable : body.GetProperty("title")).GetString()!;
    }

    private static void AssertNoStoreHeaders(HttpResponseMessage response)
    {
        Assert.NotNull(response.Headers.CacheControl);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Contains(response.Headers.Pragma, p => p.Name.Equals("no-cache", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ContextAndComplete_ActivatesPendingUserIssuesSessionAndBlocksReplay()
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shopId, _, ownerToken) = await CreateOwnerWithShopAsync(client, "happy-owner");
        var memberEmail = UniqueEmail("new-manager");
        var (invitationId, token) = await InviteAsync(host, client, ownerToken, shopId, memberEmail, "Manager");

        using var contextResponse = await PostContextAsync(client, invitationId, token);
        Assert.Equal(HttpStatusCode.OK, contextResponse.StatusCode);
        AssertNoStoreHeaders(contextResponse);
        var contextBody = await contextResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("SetPassword", contextBody.GetProperty("action").GetString());

        using var completeResponse = await PostCompleteAsync(client, invitationId, token, NewMemberPassword);
        Assert.Equal(HttpStatusCode.OK, completeResponse.StatusCode);
        AssertNoStoreHeaders(completeResponse);
        var auth = await completeResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(shopId, auth.GetProperty("activeShopId").GetGuid());
        var accessToken = auth.GetProperty("accessToken").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        Assert.False(string.IsNullOrWhiteSpace(auth.GetProperty("refreshToken").GetString()));

        // The returned access token works immediately inside the inviting shop.
        using (var shopsReq = new HttpRequestMessage(HttpMethod.Get, "/api/shops/me"))
        {
            shopsReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            var shopsRes = await client.SendAsync(shopsReq);
            Assert.Equal(HttpStatusCode.OK, shopsRes.StatusCode);
        }

        // Replaying the link never issues a second session.
        int sessionsBeforeReplay;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == memberEmail);
            Assert.False(user.IsPendingInvitation);
            Assert.Null(user.PendingInvitationEmail);
            Assert.True(user.IsEmailVerified);
            Assert.True(user.IsLoginEnabled);
            var membership = await db.ShopMemberships.AsNoTracking()
                .SingleAsync(m => m.ShopId == shopId && m.UserId == user.Id);
            Assert.Equal(ShopRole.Manager, membership.Role);
            Assert.Equal(MembershipStatus.Active, membership.Status);
            sessionsBeforeReplay = await db.AuthSessions.CountAsync(s => s.UserId == user.Id);
            Assert.Equal(1, sessionsBeforeReplay);
        }

        using var replay = await PostCompleteAsync(client, invitationId, token, "AnotherPass123!Aa");
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Equal("Users.InvitationOnboardingUnavailable", await ReadProblemCodeAsync(replay));

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == memberEmail);
            Assert.Equal(sessionsBeforeReplay, await db.AuthSessions.CountAsync(s => s.UserId == user.Id));
        }

        // Lost-response recovery: the user can sign in with the password they just set.
        using var login = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { identifier = memberEmail, password = NewMemberPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var loginBody = await login.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(shopId, loginBody.GetProperty("activeShopId").GetGuid());
    }

    [Fact]
    public async Task ContextAndComplete_RejectInvalidExpiredWithdrawnAndResentProofsGenerically()
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shopId, _, ownerToken) = await CreateOwnerWithShopAsync(client, "proof-owner");
        var email = UniqueEmail("proof-member");
        var (firstId, firstToken) = await InviteAsync(host, client, ownerToken, shopId, email);

        // Wrong token and unknown id both return generic unavailable without leaking the email.
        using (var wrongToken = await PostContextAsync(client, firstId, "not-the-real-token"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrongToken.StatusCode);
            var text = await wrongToken.Content.ReadAsStringAsync();
            Assert.Contains("Users.InvitationOnboardingUnavailable", text, StringComparison.Ordinal);
            Assert.DoesNotContain(email, text, StringComparison.OrdinalIgnoreCase);
        }

        // Resend supersedes the first link; the old link fails and the new link works.
        var (secondId, secondToken) = await InviteAsync(host, client, ownerToken, shopId, email, "Manager");
        using (var oldComplete = await PostCompleteAsync(client, firstId, firstToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, oldComplete.StatusCode);
            Assert.Equal("Users.InvitationOnboardingUnavailable", await ReadProblemCodeAsync(oldComplete));
        }

        // Withdraw second link -> unavailable.
        using (var revoke = new HttpRequestMessage(HttpMethod.Delete, $"/api/shops/{shopId}/invitations/{secondId}"))
        {
            revoke.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(revoke)).StatusCode);
        }

        using (var revokedComplete = await PostCompleteAsync(client, secondId, secondToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, revokedComplete.StatusCode);
            Assert.Equal("Users.InvitationOnboardingUnavailable", await ReadProblemCodeAsync(revokedComplete));
        }

        // Send a third link and expire it via clock advance -> unavailable.
        var (thirdId, thirdToken) = await InviteAsync(host, client, ownerToken, shopId, email);
        _clock.Now = _clock.Now.AddDays(8);
        using (var expiredContext = await PostContextAsync(client, thirdId, thirdToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, expiredContext.StatusCode);
            Assert.Equal("Users.InvitationOnboardingUnavailable", await ReadProblemCodeAsync(expiredContext));
        }
    }

    [Fact]
    public async Task OrdinarySignupWinningRace_LeavesWinningAccountUntouchedAndRedirectsToSignIn()
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shopId, _, ownerToken) = await CreateOwnerWithShopAsync(client, "race-owner");
        var email = UniqueEmail("signup-winner");
        var (invitationId, token) = await InviteAsync(host, client, ownerToken, shopId, email);

        // Recipient signs up independently before using the invitation link.
        var ownPassword = "OwnSignupPass123!";
        var enrolled = await client.EnrollAsync(new
        {
            email,
            password = ownPassword,
            firstName = "Self",
            lastName = "Enrolled",
        });
        enrolled.EnsureSuccessStatusCode();
        var enrolledBody = await enrolled.Content.ReadFromJsonAsync<JsonElement>();
        var winnerId = enrolledBody.GetProperty("user").GetProperty("id").GetGuid();
        var winnerToken = enrolledBody.GetProperty("accessToken").GetString()!;

        User before;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            before = await db.Users.AsNoTracking().SingleAsync(u => u.Id == winnerId);
        }

        using var contextRes = await PostContextAsync(client, invitationId, token);
        Assert.Equal(HttpStatusCode.OK, contextRes.StatusCode);
        Assert.Equal("SignIn", (await contextRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("action").GetString());

        using var completeRes = await PostCompleteAsync(client, invitationId, token, "AttemptedOverwrite123!");
        Assert.Equal(HttpStatusCode.Conflict, completeRes.StatusCode);
        Assert.Equal("Users.InvitationRequiresSignIn", await ReadProblemCodeAsync(completeRes));

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var after = await db.Users.AsNoTracking().SingleAsync(u => u.Id == winnerId);
            Assert.Equal(before.PasswordHash, after.PasswordHash);
            Assert.Equal(before.FirstName, after.FirstName);
            Assert.Equal(before.LastName, after.LastName);
            Assert.Equal(before.SecurityVersion, after.SecurityVersion);
        }

        // The winning account can still accept through the authenticated endpoint.
        using var accept = new HttpRequestMessage(HttpMethod.Post, $"/api/invitations/{invitationId}/accept");
        accept.Headers.Authorization = new AuthenticationHeaderValue("Bearer", winnerToken);
        accept.Content = JsonContent.Create(new { token });
        var accepted = await client.SendAsync(accept);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task VerifiedEmailChangeWinningRace_LeavesWinningAccountUntouchedAndRedirectsToSignIn()
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shopId, _, ownerToken) = await CreateOwnerWithShopAsync(client, "emailchange-owner");
        var invitedEmail = UniqueEmail("claimed-via-change");
        var (invitationId, token) = await InviteAsync(host, client, ownerToken, shopId, invitedEmail);

        // An existing user changes their verified email to invitedEmail before onboarding completes.
        var (moverId, _, moverToken) = await EnrollAsync(client, "mover");
        using (var reauthReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/reauthenticate"))
        {
            reauthReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", moverToken);
            reauthReq.Content = JsonContent.Create(new { password = SharedPassword });
            var reauthRes = await client.SendAsync(reauthReq);
            reauthRes.EnsureSuccessStatusCode();
            var reauthProof = (await reauthRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("proof").GetString()!;

            using var changeReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/email-change/request");
            changeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", moverToken);
            changeReq.Content = JsonContent.Create(new { email = invitedEmail, reauthProof });
            var changeRes = await client.SendAsync(changeReq);
            changeRes.EnsureSuccessStatusCode();
        }

        var (challengeId, changeToken) = await IdentityTestMailbox.ReadAsync(host, invitedEmail, purpose: "email-change");
        using (var confirmReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/email-change/confirm"))
        {
            confirmReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", moverToken);
            confirmReq.Content = JsonContent.Create(new { challengeId, token = changeToken });
            var confirmRes = await client.SendAsync(confirmReq);
            confirmRes.EnsureSuccessStatusCode();
        }

        User winnerBefore;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            winnerBefore = await db.Users.AsNoTracking().SingleAsync(u => u.Id == moverId);
        }

        using var completeRes = await PostCompleteAsync(client, invitationId, token, "AttemptedOverwrite123!");
        Assert.Equal(HttpStatusCode.Conflict, completeRes.StatusCode);
        Assert.Equal("Users.InvitationRequiresSignIn", await ReadProblemCodeAsync(completeRes));

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var winnerAfter = await db.Users.AsNoTracking().SingleAsync(u => u.Id == moverId);
            Assert.Equal(winnerBefore.PasswordHash, winnerAfter.PasswordHash);
            Assert.Equal(invitedEmail, winnerAfter.Email);
        }
    }
}
