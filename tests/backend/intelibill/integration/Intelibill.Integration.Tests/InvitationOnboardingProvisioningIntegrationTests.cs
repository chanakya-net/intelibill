using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Users;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Services.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class InvitationOnboardingProvisioningIntegrationTests(PostgreSqlTestFixture fixture)
{
    private const string SharedPassword = "Pass123!Aa";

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

    private ApiWebApplicationFactory CreateHost(
        RecordingEmailService? email = null,
        TimeProvider? clock = null,
        bool onboardingEnabled = true) => new(fixture, services =>
    {
        if (email is not null)
        {
            services.RemoveAll<IEmailService>();
            services.AddSingleton<IEmailService>(email);
        }

        if (clock is not null)
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton(clock);
        }

        services.PostConfigure<InvitationOnboardingOptions>(o => o.Enabled = onboardingEnabled);
    });

    private static HttpClient CreateClient(ApiWebApplicationFactory host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@test.com";

    private static async Task<(Guid UserId, string Email, string Token)> EnrollAsync(HttpClient client, string prefix)
    {
        var email = UniqueEmail(prefix);
        var enrolled = await client.EnrollAsync(new
        {
            email,
            password = SharedPassword,
            firstName = "Verified",
            lastName = "Account",
        });
        enrolled.EnsureSuccessStatusCode();
        var body = await enrolled.Content.ReadFromJsonAsync<JsonElement>();
        return (
            body.GetProperty("user").GetProperty("id").GetGuid(),
            email,
            body.GetProperty("accessToken").GetString()!);
    }

    private static async Task<(Guid ShopId, string OwnerEmail, string OwnerToken)> CreateOwnerWithShopAsync(
        HttpClient client,
        string prefix)
    {
        var (_, email, token) = await EnrollAsync(client, prefix);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name = $"Shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
        });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("activeShopId").GetGuid(), email, body.GetProperty("accessToken").GetString()!);
    }

    private static async Task<HttpResponseMessage> InviteAsync(
        HttpClient client,
        string ownerToken,
        Guid shopId,
        string email,
        string role = "Staff")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/shops/{shopId}/invitations");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new { email, role });
        return await client.SendAsync(request);
    }

    private static async Task DeliverAllMailAsync(ApiWebApplicationFactory host)
    {
        using var worker = new IdentityMailWorker(
            host.Services.GetRequiredService<IServiceScopeFactory>(),
            host.Services.GetRequiredService<ILogger<IdentityMailWorker>>());

        for (var i = 0; i < 30; i++)
        {
            using var scope = host.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var now = host.Services.GetRequiredService<TimeProvider>().GetUtcNow();
            var hasMore = await db.Set<IdentityMail>().AsNoTracking()
                .AnyAsync(x => x.CompletedAt == null && x.NextAttemptAt <= now && x.Attempts < 5);
            if (!hasMore)
            {
                break;
            }

            await worker.DeliverOneAsync(CancellationToken.None);
        }
    }

    private static (Guid InvitationId, string Token) ParseInvitationLink(string body)
    {
        var fragment = body.Split("/invitations/accept#", 2)[1].Split(['\r', '\n', ' '], 2)[0];
        var parts = fragment.Split('&')
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]), StringComparer.Ordinal);
        return (Guid.Parse(parts["invitationId"]), parts["token"]);
    }

    [Fact]
    public async Task SendToThreeAddressesAndSharedAddressAcrossTwoShops_ProvisionsPendingUsersAndDeliversPairedTokens()
    {
        var emailSink = new RecordingEmailService();
        using var host = CreateHost(email: emailSink);
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shop1, _, owner1Token) = await CreateOwnerWithShopAsync(client, "owner1");
        var (shop2, _, owner2Token) = await CreateOwnerWithShopAsync(client, "owner2");
        var (establishedId, establishedEmail, _) = await EnrollAsync(client, "existing");

        User establishedBefore;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            establishedBefore = await db.Users.AsNoTracking().SingleAsync(u => u.Id == establishedId);
        }

        var addr1 = UniqueEmail("new-one");
        var addr2 = UniqueEmail("new-two");
        var sharedAddr = UniqueEmail("shared-new");

        // Three addresses from shop 1 (two unseen + one existing), plus one unseen address from shop 2 too.
        var res1 = await InviteAsync(client, owner1Token, shop1, addr1, "Staff");
        var res2 = await InviteAsync(client, owner1Token, shop1, addr2, "Manager");
        var resExisting = await InviteAsync(client, owner1Token, shop1, establishedEmail, "Staff");
        var resSharedShop1 = await InviteAsync(client, owner1Token, shop1, sharedAddr, "Staff");
        var resSharedShop2 = await InviteAsync(client, owner2Token, shop2, sharedAddr, "Manager");

        Assert.Equal(HttpStatusCode.Created, res1.StatusCode);
        Assert.Equal(HttpStatusCode.Created, res2.StatusCode);
        Assert.Equal(HttpStatusCode.Created, resExisting.StatusCode);
        Assert.Equal(HttpStatusCode.Created, resSharedShop1.StatusCode);
        Assert.Equal(HttpStatusCode.Created, resSharedShop2.StatusCode);

        // Response shape is identical for unseen and existing accounts.
        var newPayload = await res1.Content.ReadFromJsonAsync<JsonElement>();
        var existingPayload = await resExisting.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            newPayload.EnumerateObject().Select(p => p.Name).OrderBy(n => n),
            existingPayload.EnumerateObject().Select(p => p.Name).OrderBy(n => n));

        await DeliverAllMailAsync(host);

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            // Exactly one pending user row per unseen address; sharedAddr is reused across both shops.
            var pending1 = await db.Users.AsNoTracking().SingleAsync(u => u.PendingInvitationEmail == addr1);
            var pending2 = await db.Users.AsNoTracking().SingleAsync(u => u.PendingInvitationEmail == addr2);
            var pendingShared = await db.Users.AsNoTracking().SingleAsync(u => u.PendingInvitationEmail == sharedAddr);

            foreach (var pending in new[] { pending1, pending2, pendingShared })
            {
                Assert.True(pending.IsPendingInvitation);
                Assert.Null(pending.Email);
                Assert.False(pending.IsEmailVerified);
                Assert.Null(pending.PasswordHash);
                Assert.False(pending.IsLoginEnabled);
                Assert.False(await db.ShopMemberships.AnyAsync(m => m.UserId == pending.Id));
                Assert.False(await db.AuthSessions.AnyAsync(s => s.UserId == pending.Id));
            }

            // Both shops' invitations for sharedAddr point to the same pending user row.
            var sharedInvites = await db.Set<ShopInvitation>().AsNoTracking()
                .Where(i => i.Email == sharedAddr)
                .ToListAsync();
            Assert.Equal(2, sharedInvites.Count);
            Assert.All(sharedInvites, invite => Assert.Equal(pendingShared.Id, invite.PendingUserId));

            await VerifySharedAddressInvitationsAsync(emailSink, shop1, establishedId, establishedEmail, establishedBefore, db);
        }

        await VerifyInvitationReplacementAsync(host, client, shop1, owner1Token, addr1);
    }

    private static async Task VerifySharedAddressInvitationsAsync(
        RecordingEmailService emailSink,
        Guid shop1,
        Guid establishedId,
        string establishedEmail,
        User establishedBefore,
        ApplicationDbContext db)
    {
        // Established account was not altered and received no pending row.
        Assert.False(await db.Users.AnyAsync(u => u.PendingInvitationEmail == establishedEmail));
        var establishedAfter = await db.Users.AsNoTracking().SingleAsync(u => u.Id == establishedId);
        Assert.Equal(establishedBefore.Email, establishedAfter.Email);
        Assert.Equal(establishedBefore.PasswordHash, establishedAfter.PasswordHash);
        Assert.Equal(establishedBefore.IsLoginEnabled, establishedAfter.IsLoginEnabled);
        Assert.Equal(establishedBefore.SecurityVersion, establishedAfter.SecurityVersion);

        var existingInvite = await db.Set<ShopInvitation>().AsNoTracking()
            .SingleAsync(i => i.ShopId == shop1 && i.Email == establishedEmail);
        Assert.Null(existingInvite.PendingUserId);

        // Verify every delivered invitation email pairs its recipient with the matching invitation hash.
        var deliveredInvites = emailSink.Sent
            .Where(m => m.Body.Contains("/invitations/accept#", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(5, deliveredInvites.Count);
        foreach (var delivered in deliveredInvites)
        {
            var (invitationId, token) = ParseInvitationLink(delivered.Body);
            var row = await db.Set<ShopInvitation>().AsNoTracking().SingleAsync(i => i.Id == invitationId);
            Assert.Equal(delivered.To, row.Email);
            Assert.True(InvitationTokens.Matches(row.TokenHash, token));
        }
    }

    private static async Task VerifyInvitationReplacementAsync(
        ApiWebApplicationFactory host,
        HttpClient client,
        Guid shop1,
        string owner1Token,
        string addr1)
    {
        // Resending addr1 supersedes the prior offer and reuses the same pending user row.
        var resend = await InviteAsync(client, owner1Token, shop1, addr1, "Manager");
        Assert.Equal(HttpStatusCode.Created, resend.StatusCode);

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var pendingRows = await db.Users.AsNoTracking().Where(u => u.PendingInvitationEmail == addr1).ToListAsync();
            var pending = Assert.Single(pendingRows);
            var offers = await db.Set<ShopInvitation>().AsNoTracking()
                .Where(i => i.ShopId == shop1 && i.Email == addr1)
                .ToListAsync();
            Assert.Equal(2, offers.Count);
            var surviving = Assert.Single(offers, o => o.RevokedAt == null && o.AcceptedAt == null);
            Assert.Equal(pending.Id, surviving.PendingUserId);
            Assert.Equal(1, offers.Count(o => o.RevokedAt != null));
        }
    }

    [Fact]
    public async Task RolloutDisabled_SkipsPendingProvisioningAndReturnsSignInContext()
    {
        using var host = CreateHost(onboardingEnabled: false);
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shopId, _, ownerToken) = await CreateOwnerWithShopAsync(client, "owner-disabled");
        var unseen = UniqueEmail("legacy-flag");

        var created = await InviteAsync(client, ownerToken, shopId, unseen, "Staff");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var (invitationId, token) = await IdentityTestMailbox.ReadInvitationAsync(host, unseen);

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.Users.AnyAsync(u => u.PendingInvitationEmail == unseen));
            var invite = await db.Set<ShopInvitation>().AsNoTracking().SingleAsync(i => i.Id == invitationId);
            Assert.Null(invite.PendingUserId);
        }

        var context = await client.PostAsJsonAsync($"/api/invitations/{invitationId}/onboarding/context", new { token });
        Assert.Equal(HttpStatusCode.OK, context.StatusCode);
        var body = await context.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("SignIn", body.GetProperty("action").GetString());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task AbandonedPendingUserCleanup_DeletesOnlyExpiredPlaceholdersPastRetentionAndPreservesHistory()
#pragma warning restore CA1506
    {
        var now = DateTimeOffset.UtcNow;
        var cleanupClock = new TestClock(now);
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);

        var (shop1, _, owner1Token) = await CreateOwnerWithShopAsync(client, "cleanup-owner1");
        var (shop2, _, owner2Token) = await CreateOwnerWithShopAsync(client, "cleanup-owner2");

        var expiredAddr = UniqueEmail("abandoned-expired");
        var revokedAddr = UniqueEmail("abandoned-revoked");
        var liveElsewhereAddr = UniqueEmail("still-live");

        Assert.Equal(HttpStatusCode.Created, (await InviteAsync(client, owner1Token, shop1, expiredAddr)).StatusCode);
        var revokedRes = await InviteAsync(client, owner1Token, shop1, revokedAddr);
        Assert.Equal(HttpStatusCode.Created, revokedRes.StatusCode);
        var revokedInviteId = (await revokedRes.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("invitationId").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await InviteAsync(client, owner1Token, shop1, liveElsewhereAddr)).StatusCode);
        var shop2Res = await InviteAsync(client, owner2Token, shop2, liveElsewhereAddr);
        Assert.Equal(HttpStatusCode.Created, shop2Res.StatusCode);
        var shop2InviteId = (await shop2Res.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("invitationId").GetGuid();

        using (var revoke = new HttpRequestMessage(HttpMethod.Delete, $"/api/shops/{shop1}/invitations/{revokedInviteId}"))
        {
            revoke.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner1Token);
            Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(revoke)).StatusCode);
        }

        // Keep shop 2's invitation live on Day 38 while shop 1's invitations expired on Day 7.
        using (var updateScope = host.Services.CreateScope())
        {
            var updateDb = updateScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var liveExpiry = now.AddDays(42);
            await updateDb.Database.ExecuteSqlAsync(
                $"UPDATE public.shop_invitations SET expires_at = {liveExpiry} WHERE id = {shop2InviteId}");
        }

        using var worker = new PendingInvitationUserCleanupWorker(
            host.Services.GetRequiredService<IServiceScopeFactory>(),
            host.Services.GetRequiredService<IOptions<InvitationOnboardingOptions>>(),
            cleanupClock,
            host.Services.GetRequiredService<ILogger<PendingInvitationUserCleanupWorker>>());

        // Day 25: inside the 30-day retention window after Day 7 expiry and Day 0 revocation.
        cleanupClock.Now = now.AddDays(25);
        Assert.Equal(0, await worker.CleanupBatchAsync(CancellationToken.None));

        // Day 38: ≥ 30 days since Day 7 expiry (31 days) and Day 0 revocation (38 days), while shop 2 is live.
        cleanupClock.Now = now.AddDays(38);
        var deleted = await worker.CleanupBatchAsync(CancellationToken.None);
        Assert.Equal(2, deleted);

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Users.AnyAsync(u => u.PendingInvitationEmail == expiredAddr));
        Assert.False(await db.Users.AnyAsync(u => u.PendingInvitationEmail == revokedAddr));
        Assert.True(await db.Users.AnyAsync(u => u.PendingInvitationEmail == liveElsewhereAddr));

        // Invitation audit rows are preserved with PendingUserId cleared.
        var expiredInvite = await db.Set<ShopInvitation>().AsNoTracking().SingleAsync(i => i.Email == expiredAddr);
        var revokedInvite = await db.Set<ShopInvitation>().AsNoTracking().SingleAsync(i => i.Id == revokedInviteId);
        Assert.Null(expiredInvite.PendingUserId);
        Assert.Null(revokedInvite.PendingUserId);
        Assert.NotNull(revokedInvite.RevokedAt);
    }
}
