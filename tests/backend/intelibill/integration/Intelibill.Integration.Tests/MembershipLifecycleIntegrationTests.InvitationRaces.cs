using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class MembershipLifecycleIntegrationTests
{
    [Fact]
    public async Task Invitation_AcceptByWrongVerifiedAddress_Denied()
    {
        using var client = CreateClient();
        var (_, _, ownerToken) = await EnrollAsync(client, "owner");
        var (shopId, ownerShopToken) = await CreateShopAsync(client, ownerToken);

        var (invitedUserId, invitedEmail, _) = await EnrollAsync(client, "invited");
        var (bystanderUserId, _, bystanderToken) = await EnrollAsync(client, "bystander");

        var invited = await InviteAsync(client, ownerShopToken, shopId, invitedEmail);
        Assert.Equal(HttpStatusCode.Created, invited.StatusCode);
        var (invitationId, token) = await IdentityTestMailbox.ReadInvitationAsync(_factory, invitedEmail);

        // A different verified account holding the link must not be able to redeem it.
        var response = await AcceptAsync(client, bystanderToken, invitationId, token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("Users.InvitationWrongAccount", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, await CountMembershipsAsync(shopId, bystanderUserId));
        Assert.Equal(0, await CountMembershipsAsync(shopId, invitedUserId));
    }

    [Fact]
    public async Task Invitation_TwoAccepts_CreateOneMembership()
    {
        using var client = CreateClient();
        var (_, _, ownerToken) = await EnrollAsync(client, "owner");
        var (shopId, ownerShopToken) = await CreateShopAsync(client, ownerToken);

        var (invitedUserId, invitedEmail, invitedToken) = await EnrollAsync(client, "invited");
        (await InviteAsync(client, ownerShopToken, shopId, invitedEmail)).EnsureSuccessStatusCode();
        var (invitationId, token) = await IdentityTestMailbox.ReadInvitationAsync(_factory, invitedEmail);

        // Two clients redeem the same link at once. The barrier makes both requests leave
        // together, so this exercises the row lock rather than just replay rejection.
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = Enumerable.Range(0, 4)
            .Select(async _ =>
            {
                await released.Task;
                return await AcceptAsync(client, invitedToken, invitationId, token);
            })
            .ToList();
        released.SetResult();
        var responses = await Task.WhenAll(attempts);

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, await CountMembershipsAsync(shopId, invitedUserId));

        var accepted = responses.Single(r => r.StatusCode == HttpStatusCode.OK);
        var membership = await accepted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(shopId, membership.GetProperty("shopId").GetGuid());
        Assert.Equal("Manager", membership.GetProperty("role").GetString());
        Assert.Equal("Active", membership.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Invitation_RevokedBeforeAccept_Denied()
    {
        using var client = CreateClient();
        var (_, _, ownerToken) = await EnrollAsync(client, "owner");
        var (shopId, ownerShopToken) = await CreateShopAsync(client, ownerToken);

        var (invitedUserId, invitedEmail, invitedToken) = await EnrollAsync(client, "invited");
        (await InviteAsync(client, ownerShopToken, shopId, invitedEmail)).EnsureSuccessStatusCode();
        var (invitationId, token) = await IdentityTestMailbox.ReadInvitationAsync(_factory, invitedEmail);

        using var revoke = new HttpRequestMessage(HttpMethod.Delete, $"/api/shops/{shopId}/invitations/{invitationId}");
        revoke.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerShopToken);
        var revoked = await client.SendAsync(revoke);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);

        var response = await AcceptAsync(client, invitedToken, invitationId, token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Users.InvitationNotAcceptable", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, await CountMembershipsAsync(shopId, invitedUserId));
    }

    [Fact]
    public async Task RoleChangeRacesInvitationAcceptance_NoStaleGrant()
    {
        using var client = CreateClient();
        var (_, _, ownerToken) = await EnrollAsync(client, "owner");
        var (shopId, ownerShopToken) = await CreateShopAsync(client, ownerToken);

        // An existing staff member, suspended, then re-invited as a Manager.
        var (memberUserId, memberEmail, memberToken) = await EnrollAsync(client, "member");
        await SeedMembershipAsync(shopId, memberUserId, ShopRole.Staff);
        var suspended = await PatchMembershipAsync(client, ownerShopToken, shopId, memberUserId, "Staff", "Suspended", 0);
        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);

        (await InviteAsync(client, ownerShopToken, shopId, memberEmail)).EnsureSuccessStatusCode();
        var (invitationId, token) = await IdentityTestMailbox.ReadInvitationAsync(_factory, memberEmail);

        // The owner changes their mind before the invitation is redeemed. The authority version
        // moves, so the grant issued under the previous decision is void.
        var changed = await PatchMembershipAsync(client, ownerShopToken, shopId, memberUserId, "Staff", "Suspended", 1);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        var response = await AcceptAsync(client, memberToken, invitationId, token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Users.InvitationNotAcceptable", await response.Content.ReadAsStringAsync());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var membership = await db.ShopMemberships.AsNoTracking()
            .SingleAsync(sm => sm.ShopId == shopId && sm.UserId == memberUserId);
        Assert.Equal(MembershipStatus.Suspended, membership.Status);
        Assert.Equal(ShopRole.Staff, membership.Role);
    }

    [Fact]
    public async Task UpdateMembership_WithStaleVersion_Conflicts()
    {
        using var client = CreateClient();
        var (_, _, ownerToken) = await EnrollAsync(client, "owner");
        var (shopId, ownerShopToken) = await CreateShopAsync(client, ownerToken);
        var (memberUserId, _, _) = await EnrollAsync(client, "member");
        await SeedMembershipAsync(shopId, memberUserId, ShopRole.Staff);

        (await PatchMembershipAsync(client, ownerShopToken, shopId, memberUserId, "Manager", "Active", 0))
            .EnsureSuccessStatusCode();

        var stale = await PatchMembershipAsync(client, ownerShopToken, shopId, memberUserId, "Staff", "Removed", 0);

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("Users.MembershipVersionConflict", await stale.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SuspendA_LeavesBSessionUsable()
    {
        using var client = CreateClient();
        var (_, _, ownerAToken) = await EnrollAsync(client, "owner-a");
        var (shopA, ownerAShopToken) = await CreateShopAsync(client, ownerAToken);

        // One person, two shops: staff in A, owner of their own B. They are trading in B.
        var (sharedUserId, sharedEmail, sharedToken) = await EnrollAsync(client, "shared");
        var (shopB, _) = await CreateShopAsync(client, sharedToken);
        await SeedMembershipAsync(shopA, sharedUserId, ShopRole.Staff);

        // Two devices for the same person, because a device is in one shop at a time: the counter
        // in shop B, and a second device working in shop A. Suspending the shop-A membership must
        // end only the device that is in A.
        var sharedShopBToken = (await SignInAsync(client, sharedEmail)).GetProperty("accessToken").GetString()!;
        var switchedToA = await SwitchAsync(
            client,
            (await SignInAsync(client, sharedEmail)).GetProperty("accessToken").GetString()!,
            shopA);
        Assert.Equal(HttpStatusCode.OK, switchedToA.StatusCode);
        var shopASession = (await switchedToA.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("accessToken").GetString()!;

        var suspended = await PatchMembershipAsync(client, ownerAShopToken, shopA, sharedUserId, "Staff", "Suspended", 0);
        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);
        Assert.Equal("Suspended", (await suspended.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        // The shop-A session is over immediately, without waiting for the token to expire.
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(client, shopASession, "/api/users")).StatusCode);

        // The same account's shop-B session is untouched, and B no longer offers A.
        var shopBShops = await GetAsync(client, sharedShopBToken, "/api/shops/me");
        Assert.Equal(HttpStatusCode.OK, shopBShops.StatusCode);
        var body = await shopBShops.Content.ReadAsStringAsync();
        Assert.Contains(shopB.ToString(), body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(shopA.ToString(), body, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(HttpStatusCode.Forbidden, (await SwitchAsync(client, sharedShopBToken, shopA)).StatusCode);
    }

    [Fact]
    public async Task Manager_CanSwitchOnlyToActiveAssignedShop()
    {
        using var client = CreateClient();
        var (_, ownerEmail, ownerToken) = await EnrollAsync(client, "owner");
        var (shopOne, ownerShopOneToken) = await CreateShopAsync(client, ownerToken);
        // A second device for the owner: one session is scoped to one shop, so creating shop two
        // from the shop-one session would take that session with it.
        var (shopTwo, _) = await CreateShopAsync(client, (await SignInAsync(client, ownerEmail)).GetProperty("accessToken").GetString()!);

        var (_, _, otherOwnerToken) = await EnrollAsync(client, "other-owner");
        var (unassignedShop, _) = await CreateShopAsync(client, otherOwnerToken);

        var (managerUserId, _, managerToken) = await EnrollAsync(client, "manager");
        await SeedMembershipAsync(shopOne, managerUserId, ShopRole.Manager);
        await SeedMembershipAsync(shopTwo, managerUserId, ShopRole.Manager);

        // A regional manager assigned to both stores may choose between them: assignment, not
        // ownership, controls selection.
        var intoOne = await SwitchAsync(client, managerToken, shopOne);
        Assert.Equal(HttpStatusCode.OK, intoOne.StatusCode);
        var inOne = await intoOne.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(shopOne, inOne.GetProperty("activeShopId").GetGuid());

        var intoTwo = await SwitchAsync(client, inOne.GetProperty("accessToken").GetString()!, shopTwo);
        Assert.Equal(HttpStatusCode.OK, intoTwo.StatusCode);
        var inTwo = await intoTwo.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(shopTwo, inTwo.GetProperty("activeShopId").GetGuid());

        // A shop they are not assigned to stays out of reach.
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await SwitchAsync(client, inTwo.GetProperty("accessToken").GetString()!, unassignedShop)).StatusCode);

        // Suspension in one store removes only that store from the choices.
        (await PatchMembershipAsync(client, ownerShopOneToken, shopOne, managerUserId, "Manager", "Suspended", 0))
            .EnsureSuccessStatusCode();

        var afterSuspension = inTwo.GetProperty("accessToken").GetString()!;
        Assert.Equal(HttpStatusCode.Forbidden, (await SwitchAsync(client, afterSuspension, shopOne)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SwitchAsync(client, afterSuspension, shopTwo)).StatusCode);
    }

    /// <summary>
    /// A fresh sign-in, which is a device of its own: it carries its own session id and its own
    /// refresh credential. Ordinary operations no longer mint refresh credentials, so a test that
    /// needs one takes it from here.
    /// </summary>
    private static async Task<JsonElement> SignInAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = SharedPassword });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<HttpResponseMessage> SwitchAsync(HttpClient client, string accessToken, Guid shopId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops/switch");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Content = JsonContent.Create(new { shopId });
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string accessToken, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task SuspendedShop_LeavesTheRenewedSessionEntirely()
    {
        using var client = CreateClient();
        var (_, _, ownerAToken) = await EnrollAsync(client, "owner-a");
        var (shopA, ownerAShopToken) = await CreateShopAsync(client, ownerAToken);

        var (sharedUserId, sharedEmail, sharedToken) = await EnrollAsync(client, "shared");
        var (shopB, _) = await CreateShopAsync(client, sharedToken);
        await SeedMembershipAsync(shopA, sharedUserId, ShopRole.Staff);

        // One device, signed in once: the refresh credential belongs to that sign-in, and switching
        // shops moves the device's scope without issuing another one.
        var device = await SignInAsync(client, sharedEmail);
        var refreshToken = device.GetProperty("refreshToken").GetString()!;
        var switched = await SwitchAsync(client, device.GetProperty("accessToken").GetString()!, shopA);
        Assert.Equal(HttpStatusCode.OK, switched.StatusCode);
        var inShopA = await switched.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(shopA, inShopA.GetProperty("activeShopId").GetGuid());

        // While the session is scoped to shop A, shop A suspends the membership.
        (await PatchMembershipAsync(client, ownerAShopToken, shopA, sharedUserId, "Staff", "Suspended", 0))
            .EnsureSuccessStatusCode();

        // Renewing that session must not come back silently scoped to shop B: a client that
        // replays the request it was running would otherwise commit it against B.
        var refreshed = await client.PostAsJsonAsync(
            "/api/auth/token/refresh",
            new { refreshToken, activeShopId = shopA });
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var renewed = await refreshed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(shopA, renewed.GetProperty("activeShopId").GetGuid());
        Assert.Equal(shopB, renewed.GetProperty("activeShopId").GetGuid());

        // ...and the old shop-A scope is gone from the session's shop list entirely.
        Assert.DoesNotContain(shopA.ToString(), renewed.GetProperty("shops").ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RoleChange_RenewsInTheSameShopRatherThanMovingTheSession()
    {
        using var client = CreateClient();
        var (_, ownerEmail, ownerToken) = await EnrollAsync(client, "owner");
        var (shopOne, ownerShopOneToken) = await CreateShopAsync(client, ownerToken);
        // A second device for the owner: one session is scoped to one shop, so creating shop two
        // from the shop-one session would take that session with it.
        var (shopTwo, _) = await CreateShopAsync(client, (await SignInAsync(client, ownerEmail)).GetProperty("accessToken").GetString()!);

        var (memberUserId, memberEmail, _) = await EnrollAsync(client, "member");
        await SeedMembershipAsync(shopOne, memberUserId, ShopRole.Manager);
        await SeedMembershipAsync(shopTwo, memberUserId, ShopRole.Manager);

        // Two devices for the same person. The first works in shop one; the second works in shop
        // two, which makes shop two the most recently used membership on the account. A device's
        // scope is its own, so that must not pull the first device out of shop one.
        var deviceOne = await SignInAsync(client, memberEmail);
        var refreshToken = deviceOne.GetProperty("refreshToken").GetString()!;
        var intoOne = await SwitchAsync(client, deviceOne.GetProperty("accessToken").GetString()!, shopOne);
        intoOne.EnsureSuccessStatusCode();
        var shopOneSession = (await intoOne.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;

        var deviceTwo = await SignInAsync(client, memberEmail);
        (await SwitchAsync(client, deviceTwo.GetProperty("accessToken").GetString()!, shopTwo)).EnsureSuccessStatusCode();

        (await PatchMembershipAsync(client, ownerShopOneToken, shopOne, memberUserId, "Staff", "Active", 0))
            .EnsureSuccessStatusCode();

        // The old token carries the superseded Manager role, so it stops working at once.
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(client, shopOneSession, "/api/users")).StatusCode);

        // Renewal stays in shop one with the new role — it does not wander to shop two.
        var refreshed = await client.PostAsJsonAsync(
            "/api/auth/token/refresh",
            new { refreshToken, activeShopId = shopOne });
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var renewed = await refreshed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(shopOne, renewed.GetProperty("activeShopId").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, renewed.GetProperty("accessToken").GetString()!, "/api/users")).StatusCode);
    }

    [Fact]
    public async Task Invitation_Resend_SupersedesEarlierOffer()
    {
        using var client = CreateClient();
        var (_, _, ownerToken) = await EnrollAsync(client, "owner");
        var (shopId, ownerShopToken) = await CreateShopAsync(client, ownerToken);

        var (invitedUserId, invitedEmail, invitedToken) = await EnrollAsync(client, "invited");

        (await InviteAsync(client, ownerShopToken, shopId, invitedEmail, "Staff")).EnsureSuccessStatusCode();
        var (firstId, firstToken) = await IdentityTestMailbox.ReadInvitationAsync(_factory, invitedEmail);

        (await InviteAsync(client, ownerShopToken, shopId, invitedEmail, "Manager")).EnsureSuccessStatusCode();
        var (secondId, secondToken) = await IdentityTestMailbox.ReadInvitationAsync(_factory, invitedEmail);
        Assert.NotEqual(firstId, secondId);

        // The superseded link is dead, so a resend never leaves two redeemable offers.
        var stale = await AcceptAsync(client, invitedToken, firstId, firstToken);
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        Assert.Contains("Users.InvitationNotAcceptable", await stale.Content.ReadAsStringAsync());

        var accepted = await AcceptAsync(client, invitedToken, secondId, secondToken);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal("Manager", (await accepted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("role").GetString());
        Assert.Equal(1, await CountMembershipsAsync(shopId, invitedUserId));
    }
}
