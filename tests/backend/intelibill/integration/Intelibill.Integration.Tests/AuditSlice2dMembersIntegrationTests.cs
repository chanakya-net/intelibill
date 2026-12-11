using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Audit;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class AuditSlice2dMembersIntegrationTests(PostgreSqlTestFixture fixture)
{
    private const string SharedPassword = "Pass123!Aa";
    private const string OnboardingPassword = "OnboardMember123!Aa";

    [Fact]
    public async Task CrossShopMemberAndInvitationWrites_CommitUnderForcedRlsWithTargetShopActorRoleAndNoPersonalData()
    {
        await using var factory = new ApiWebApplicationFactory(fixture);
        await factory.InitializeAsync();
        using var client = CreateClient(factory);

        // Shop A belongs to another owner; actor is only Staff in Shop A, but Owner of Shop B.
        var (shopA, _, _) = await CreateOwnerWithShopAsync(client, "other-owner-a");
        var (shopB, actorId, actorShopBToken) = await CreateOwnerWithShopAsync(client, "cross-shop-owner-b");
        await SeedMembershipAsync(factory, shopA, actorId, ShopRole.Staff);

        // Switch actor's active session to Shop A (JWT active_shop_id = Shop A, active_shop_role = "Staff").
        var actorStaffInShopAToken = await SwitchActiveShopAsync(client, actorShopBToken, shopA);

        // Invitee already owns Shop C (JWT active_shop_id = Shop C, active_shop_role = "Owner").
        var (shopC, inviteeId, inviteeEmail, inviteeOwnerOfShopCToken) = await CreateOwnerWithShopAndEmailAsync(
            client,
            "invitee-owner-c");

        // 1. InviteShopMember to Shop B while active in Shop A (Staff).
        var (firstInviteId, _) = await InviteAsync(factory, client, actorStaffInShopAToken, shopB, inviteeEmail, "Staff");

        // 2. Resend InviteShopMember to Shop B while active in Shop A -> supersedes firstInviteId.
        var (secondInviteId, _) = await InviteAsync(factory, client, actorStaffInShopAToken, shopB, inviteeEmail, "Staff");

        // 3. RevokeShopInvitation on Shop B while active in Shop A (Staff).
        await RevokeInvitationAsync(client, actorStaffInShopAToken, shopB, secondInviteId);

        // 4. Issue a fresh invitation to Shop B and have invitee accept while active in Shop C (Owner).
        var (acceptedInviteId, acceptedToken) = await InviteAsync(
            factory,
            client,
            actorStaffInShopAToken,
            shopB,
            inviteeEmail,
            "Staff");
        var acceptedVersion = await AcceptInvitationAsync(client, inviteeOwnerOfShopCToken, acceptedInviteId, acceptedToken);

        // 5. UpdateShopMembership on Shop B while actor is active in Shop A (Staff):
        //    RoleChanged (Staff -> Manager), Suspended, Reactivated, Removed.
        var v2 = await UpdateMembershipAsync(client, actorStaffInShopAToken, shopB, inviteeId, "Manager", "Active", acceptedVersion);
        var v3 = await UpdateMembershipAsync(client, actorStaffInShopAToken, shopB, inviteeId, "Manager", "Suspended", v2);
        var v4 = await UpdateMembershipAsync(client, actorStaffInShopAToken, shopB, inviteeId, "Manager", "Active", v3);
        _ = await UpdateMembershipAsync(client, actorStaffInShopAToken, shopB, inviteeId, "Manager", "Removed", v4);

        // 6. Cross-shop Shop.Updated on Shop B while actor is active in Shop A (Staff).
        await UpdateShopNameAsync(client, actorStaffInShopAToken, shopB, "Renamed Target Shop B");

        // 7. CreateShop while actor is active in Shop A (Staff) -> new shop audit rows record Owner role.
        var shopD = await CreateAdditionalShopAsync(client, actorStaffInShopAToken);

        var shopBRows = await ReadOutboxRowsAsync(factory, shopB);
        var shopARows = await ReadOutboxRowsAsync(factory, shopA);
        var shopCRows = await ReadOutboxRowsAsync(factory, shopC);
        var shopDRows = await ReadOutboxRowsAsync(factory, shopD);

        // No member/invitation events leaked into the caller's active shops (Shop A or Shop C).
        Assert.DoesNotContain(shopARows, row => IsAccessEvent(row.Payload));
        Assert.DoesNotContain(shopCRows, row => IsAccessEvent(row.Payload));

        AssertCrossShopInvitations(shopB, actorId, inviteeId, firstInviteId, secondInviteId, shopBRows);

        Assert.NotEmpty(shopDRows);
        Assert.All(shopDRows, row => AssertActorAndShop(row, shopD, actorId, "Owner"));

        // Change 6: zero personal data (email, name, token) anywhere in Shop B's outbox payloads.
        Assert.All(shopBRows, row =>
        {
            Assert.DoesNotContain(inviteeEmail, row.Payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Verified", row.Payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(acceptedToken, row.Payload, StringComparison.Ordinal);
        });
    }

    private static void AssertCrossShopInvitations(
        Guid shopB,
        Guid actorId,
        Guid inviteeId,
        Guid firstInviteId,
        Guid secondInviteId,
        List<AuditOutboxEntry> shopBRows)
    {
        // Verify InviteShopMember, supersede revoke, explicit revoke, AcceptShopInvitation, and membership transitions in Shop B.
        var invitedRows = FilterByAction(shopBRows, AuditActions.MemberInvited);
        Assert.Equal(3, invitedRows.Count);
        Assert.All(invitedRows, row => AssertActorAndShop(row, shopB, actorId, "Owner"));

        var revokedRows = FilterByAction(shopBRows, AuditActions.InvitationRevoked);
        Assert.Equal(2, revokedRows.Count);
        Assert.All(revokedRows, row => AssertActorAndShop(row, shopB, actorId, "Owner"));
        Assert.Contains(revokedRows, row => HasSummaryValue(row.Payload, "reason", "Superseded")
            && HasEntityId(row.Payload, firstInviteId));
        Assert.Contains(revokedRows, row => HasSummaryValue(row.Payload, "reason", "Revoked")
            && HasEntityId(row.Payload, secondInviteId));

        var acceptedRow = Assert.Single(FilterByAction(shopBRows, AuditActions.InvitationAccepted));
        AssertActorAndShop(acceptedRow, shopB, inviteeId, "Staff");
        Assert.True(HasSummaryValue(acceptedRow.Payload, "viaOnboarding", "false"));
        Assert.True(HasSummaryValue(acceptedRow.Payload, "reinstated", "false"));

        var roleChangedRow = Assert.Single(FilterByAction(shopBRows, AuditActions.MemberRoleChanged));
        AssertActorAndShop(roleChangedRow, shopB, actorId, "Owner");

        var suspendedRow = Assert.Single(FilterByAction(shopBRows, AuditActions.MemberSuspended));
        AssertActorAndShop(suspendedRow, shopB, actorId, "Owner");

        var reactivatedRow = Assert.Single(FilterByAction(shopBRows, AuditActions.MemberReactivated));
        AssertActorAndShop(reactivatedRow, shopB, actorId, "Owner");

        var removedRow = Assert.Single(FilterByAction(shopBRows, AuditActions.MemberRemoved));
        AssertActorAndShop(removedRow, shopB, actorId, "Owner");

        var shopUpdatedRow = Assert.Single(FilterByAction(shopBRows, AuditActions.ShopUpdated));
        AssertActorAndShop(shopUpdatedRow, shopB, actorId, "Owner");
    }

    [Fact]
    public async Task AnonymousInvitationOnboarding_CommitsWithPendingUserIdAndInvitedRoleAndNoPersonalData()
    {
        await using var factory = new ApiWebApplicationFactory(fixture);
        await factory.InitializeAsync();
        using var client = CreateClient(factory);

        var (shopId, ownerId, ownerToken) = await CreateOwnerWithShopAsync(client, "onboard-owner");
        var inviteeEmail = $"onboard-new-{Guid.NewGuid():N}@test.com";

        var (invitationId, invitationToken) = await InviteAsync(
            factory,
            client,
            ownerToken,
            shopId,
            inviteeEmail,
            "Manager");

        // Anonymous onboarding request: no Authorization header.
        using var completeRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/invitations/{invitationId:D}/onboarding/complete");
        completeRequest.Content = JsonContent.Create(new
        {
            token = invitationToken,
            password = OnboardingPassword,
        });
        using var completeResponse = await client.SendAsync(completeRequest);
        Assert.Equal(HttpStatusCode.OK, completeResponse.StatusCode);
        var authBody = await completeResponse.Content.ReadFromJsonAsync<JsonElement>();
        var pendingUserId = authBody.GetProperty("user").GetProperty("id").GetGuid();

        var rows = await ReadOutboxRowsAsync(factory, shopId);

        var invitedRow = Assert.Single(FilterByAction(rows, AuditActions.MemberInvited));
        AssertActorAndShop(invitedRow, shopId, ownerId, "Owner");
        Assert.True(HasSummaryValue(invitedRow.Payload, "provisionsPendingAccount", "true"));

        var acceptedRow = Assert.Single(FilterByAction(rows, AuditActions.InvitationAccepted));
        AssertActorAndShop(acceptedRow, shopId, pendingUserId, "Manager");
        Assert.True(HasSummaryValue(acceptedRow.Payload, "viaOnboarding", "true"));
        Assert.True(HasSummaryValue(acceptedRow.Payload, "memberUserId", pendingUserId.ToString("D")));

        Assert.All(rows, row =>
        {
            Assert.DoesNotContain(inviteeEmail, row.Payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(invitationToken, row.Payload, StringComparison.Ordinal);
            Assert.DoesNotContain(OnboardingPassword, row.Payload, StringComparison.Ordinal);
        });
    }

    private static HttpClient CreateClient(ApiWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

    private static async Task<(Guid ShopId, Guid OwnerId, string OwnerToken)> CreateOwnerWithShopAsync(
        HttpClient client,
        string prefix)
    {
        var (shopId, ownerId, _, token) = await CreateOwnerWithShopAndEmailAsync(client, prefix);
        return (shopId, ownerId, token);
    }

    private static async Task<(Guid ShopId, Guid OwnerId, string Email, string OwnerToken)> CreateOwnerWithShopAndEmailAsync(
        HttpClient client,
        string prefix)
    {
        var email = $"{prefix}-{Guid.NewGuid():N}@test.com";
        var enrolled = await client.EnrollAsync(new
        {
            email,
            password = SharedPassword,
            firstName = "Verified",
            lastName = prefix,
        });
        enrolled.EnsureSuccessStatusCode();
        var enrollBody = await enrolled.Content.ReadFromJsonAsync<JsonElement>();
        var userId = enrollBody.GetProperty("user").GetProperty("id").GetGuid();
        var accountToken = enrollBody.GetProperty("accessToken").GetString()!;

        var (shopId, shopToken) = await CreateShopCoreAsync(client, accountToken);
        return (shopId, userId, email, shopToken);
    }

    private static async Task<Guid> CreateAdditionalShopAsync(HttpClient client, string token)
    {
        var (shopId, _) = await CreateShopCoreAsync(client, token);
        return shopId;
    }

    private static async Task<(Guid ShopId, string AccessToken)> CreateShopCoreAsync(HttpClient client, string token)
    {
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
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("activeShopId").GetGuid(), body.GetProperty("accessToken").GetString()!);
    }

    private static async Task SeedMembershipAsync(
        ApiWebApplicationFactory factory,
        Guid shopId,
        Guid userId,
        ShopRole role)
    {
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(factory.MigratorConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options);
        db.Add(ShopMembership.Create(shopId, userId, role, isDefault: false));
        await db.SaveChangesAsync();
    }

    private static async Task<string> SwitchActiveShopAsync(HttpClient client, string token, Guid targetShopId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops/switch");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new { shopId = targetShopId });
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private static async Task<(Guid InvitationId, string Token)> InviteAsync(
        ApiWebApplicationFactory factory,
        HttpClient client,
        string bearerToken,
        Guid shopId,
        string email,
        string role)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/shops/{shopId:D}/invitations");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        request.Content = JsonContent.Create(new { email, role });
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await IdentityTestMailbox.ReadInvitationAsync(factory, email);
    }

    private static async Task RevokeInvitationAsync(
        HttpClient client,
        string bearerToken,
        Guid shopId,
        Guid invitationId)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"/api/shops/{shopId:D}/invitations/{invitationId:D}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<long> AcceptInvitationAsync(
        HttpClient client,
        string bearerToken,
        Guid invitationId,
        string invitationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/invitations/{invitationId:D}/accept");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        request.Content = JsonContent.Create(new { token = invitationToken });
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("version").GetInt64();
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task<long> UpdateMembershipAsync(
        HttpClient client,
        string bearerToken,
        Guid shopId,
        Guid targetUserId,
        string role,
        string status,
        long expectedVersion)
#pragma warning restore IB1004
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Patch,
            $"/api/shops/{shopId:D}/members/{targetUserId:D}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        request.Content = JsonContent.Create(new { role, status, expectedVersion });
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("version").GetInt64();
    }

    private static async Task UpdateShopNameAsync(
        HttpClient client,
        string bearerToken,
        Guid shopId,
        string newName)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{shopId:D}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        request.Content = JsonContent.Create(new
        {
            name = newName,
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
        });
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<List<AuditOutboxEntry>> ReadOutboxRowsAsync(ApiWebApplicationFactory factory, Guid shopId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var tenantScope = scope.ServiceProvider.GetRequiredService<ITenantWriteScope>();

        await uow.BeginTransactionAsync();
        await tenantScope.EnterAsync(shopId, CancellationToken.None);
        var rows = await db.AuditOutboxEntries
            .AsNoTracking()
            .Where(e => e.ShopId == shopId)
            .OrderBy(e => e.Id)
            .ToListAsync();
        await uow.CommitTransactionAsync();
        return rows;
    }

    private static List<AuditOutboxEntry> FilterByAction(List<AuditOutboxEntry> rows, string action) =>
        rows.Where(row =>
        {
            using var doc = JsonDocument.Parse(row.Payload);
            return string.Equals(doc.RootElement.GetProperty("action").GetString(), action, StringComparison.Ordinal);
        }).ToList();

    private static bool IsAccessEvent(string payload)
    {
        using var doc = JsonDocument.Parse(payload);
        return string.Equals(doc.RootElement.GetProperty("category").GetString(), "Access", StringComparison.Ordinal);
    }

    private static bool HasSummaryValue(string payload, string key, string expected)
    {
        using var doc = JsonDocument.Parse(payload);
        return doc.RootElement.TryGetProperty("summary", out var summary)
            && summary.TryGetProperty(key, out var value)
            && string.Equals(value.GetString(), expected, StringComparison.Ordinal);
    }

    private static bool HasEntityId(string payload, Guid expectedId)
    {
        using var doc = JsonDocument.Parse(payload);
        return string.Equals(
            doc.RootElement.GetProperty("entity").GetProperty("id").GetString(),
            expectedId.ToString("D"),
            StringComparison.Ordinal);
    }

    private static void AssertActorAndShop(
        AuditOutboxEntry row,
        Guid expectedShopId,
        Guid expectedActorUserId,
        string expectedActorRole)
    {
        Assert.Equal(expectedShopId, row.ShopId);
        using var doc = JsonDocument.Parse(row.Payload);
        Assert.Equal(expectedShopId.ToString("D"), doc.RootElement.GetProperty("shopId").GetString());
        var actor = doc.RootElement.GetProperty("actor");
        Assert.Equal("User", actor.GetProperty("kind").GetString());
        Assert.Equal(expectedActorUserId.ToString("D"), actor.GetProperty("userId").GetString());
        Assert.Equal(expectedActorRole, actor.GetProperty("role").GetString());
    }
}
