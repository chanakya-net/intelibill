using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace Intelibill.Integration.Tests;

public sealed partial class SessionLifecycleIntegrationTests
{
    // ── A security change ends every device ─────────────────────────────────────

    /// <summary>
    /// Changing a password shares one code path with recovery: it ends every device, the one that
    /// asked included. The cost is a single sign-in the person is already at the keyboard for.
    /// </summary>
    [Fact]
    public async Task ChangePassword_EndsEveryDeviceIncludingTheCaller()
    {
        using var deviceA = Client();
        using var deviceB = Client();
        var email = Email();
        var authA = await EnrollAsync(deviceA, email);
        var accessA = authA.GetProperty("accessToken").GetString()!;
        var userId = authA.GetProperty("user").GetProperty("id").GetGuid();
        var authB = await LoginAsync(deviceB, email);
        var accessB = authB.GetProperty("accessToken").GetString()!;
        var refreshB = authB.GetProperty("refreshToken").GetString()!;

        var changed = await SendAsync(deviceA, HttpMethod.Post, "/api/users/me/change-password", accessA, new
        {
            currentPassword = Password,
            newPassword = "ChangedPassword!1",
        });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(deviceA, HttpMethod.Get, "/api/shops/me", accessA)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(deviceB, HttpMethod.Get, "/api/shops/me", accessB)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await deviceB.PostAsJsonAsync("/api/auth/token/refresh", new { refreshToken = refreshB })).StatusCode);
        Assert.Equal(0, await LiveSessionCountAsync(userId));

        Assert.Equal(
            HttpStatusCode.OK,
            (await deviceA.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = "ChangedPassword!1" })).StatusCode);
    }

    /// <summary>
    /// The new password and the end of every device commit together, so a refresh arriving after
    /// recovery cannot leave a live session behind.
    /// </summary>
    [Fact]
    public async Task ResetPassword_RacingRefresh_LeavesNoLiveSession()
    {
        using var client = Client();
        var email = Email();
        var auth = await EnrollAsync(client, email);
        var userId = auth.GetProperty("user").GetProperty("id").GetGuid();
        var staleRefresh = auth.GetProperty("refreshToken").GetString()!;

        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/password-reset/request", new { email })).StatusCode);
        var link = await IdentityTestMailbox.ReadPasswordResetLinkAsync(_factory, email);
        Assert.NotNull(link);
        var token = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(link).Query)["token"].ToString();

        var reset = client.PostAsJsonAsync(
            "/api/auth/password-reset/confirm",
            new { email, token, newPassword = "RecoveredPassword!1" });
        var refresh = client.PostAsJsonAsync("/api/auth/token/refresh", new { refreshToken = staleRefresh });
        await Task.WhenAll(reset, refresh);

        Assert.Equal(HttpStatusCode.OK, (await reset).StatusCode);
        Assert.Equal(0, await LiveSessionCountAsync(userId));
        Assert.Equal(0, await ActiveRefreshCountAsync(userId));
    }

    /// <summary>
    /// Re-enabling a suspended account restores the ability to sign in, not the devices that were
    /// signed in when it was suspended.
    /// </summary>
    [Fact]
    public async Task Reenable_DoesNotReviveRevokedSession()
    {
        using var client = Client();
        var email = Email();
        var auth = await EnrollAsync(client, email);
        var userId = auth.GetProperty("user").GetProperty("id").GetGuid();
        var accessToken = auth.GetProperty("accessToken").GetString()!;
        var refreshToken = auth.GetProperty("refreshToken").GetString()!;

        await WithUserAsync(userId, user => user.SetLoginEnabled(false));
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(client, HttpMethod.Get, "/api/shops/me", accessToken)).StatusCode);

        await WithUserAsync(userId, user => user.SetLoginEnabled(true));

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(client, HttpMethod.Get, "/api/shops/me", accessToken)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/token/refresh", new { refreshToken })).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = Password })).StatusCode);
    }

    [Fact]
    public async Task DisabledAccount_PasswordAndRefreshDenied()
    {
        using var client = Client();
        var email = Email();
        var auth = await EnrollAsync(client, email);
        var userId = auth.GetProperty("user").GetProperty("id").GetGuid();
        var refreshToken = auth.GetProperty("refreshToken").GetString()!;

        await WithUserAsync(userId, user => user.SetLoginEnabled(false));

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = Password })).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/token/refresh", new { refreshToken })).StatusCode);
    }

    /// <summary>
    /// A database restored from before a recovery-epoch change hands back the sessions it held. They
    /// name the old epoch, so neither the access token nor the refresh credential is honoured and
    /// everyone authenticates again.
    /// </summary>
    [Fact]
    public async Task RestoredSession_FromAnotherRecoveryEpoch_IsRefused()
    {
        using var client = Client();
        var email = Email();
        var auth = await EnrollAsync(client, email);
        var userId = auth.GetProperty("user").GetProperty("id").GetGuid();
        var accessToken = auth.GetProperty("accessToken").GetString()!;
        var refreshToken = auth.GetProperty("refreshToken").GetString()!;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.AuthSessions
                .Where(x => x.UserId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RecoveryEpoch, "0"));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(client, HttpMethod.Get, "/api/shops/me", accessToken)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/token/refresh", new { refreshToken })).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = Password })).StatusCode);
    }

    private async Task<int> SessionRowCountAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.AuthSessions.CountAsync(x => x.UserId == userId);
    }

    private async Task<int> LiveSessionCountAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.AuthSessions.CountAsync(x => x.UserId == userId && x.RevokedAt == null);
    }

    private async Task WithUserAsync(Guid userId, Action<Intelibill.Domain.Entities.User> change)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(x => x.Id == userId);
        change(user);
        await db.SaveChangesAsync();
    }

    // ── Credential verification does not survive a security change ──────────────

    /// <summary>
    /// Password verification is deliberately slow, so a reset can commit while it runs. The proof
    /// names the version it was checked against, and session creation re-reads that version under
    /// the account lock — so a password that was correct a moment ago cannot be relabelled as
    /// current authority once recovery has moved the account on.
    /// </summary>
    [Fact]
    public async Task PasswordLoginRacesReset_OldProofCannotStartSession()
    {
        using var client = Client();
        var email = Email();
        var auth = await EnrollAsync(client, email);
        var userId = auth.GetProperty("user").GetProperty("id").GetGuid();

        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/password-reset/request", new { email })).StatusCode);
        var link = await IdentityTestMailbox.ReadPasswordResetLinkAsync(_factory, email);
        Assert.NotNull(link);
        var token = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(link).Query)["token"].ToString();

        var barrier = _factory.Services.GetRequiredService<VerifyBarrier>();
        barrier.Arm();
        var signIn = client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = Password });
        await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));

        // The sign-in has verified the old password and has not yet created its session: the only
        // session on the account is the one enrollment left.
        var before = await SessionRowCountAsync(userId);
        Assert.Equal(1, before);

        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync(
                "/api/auth/password-reset/confirm",
                new { email, token, newPassword = "RecoveredPassword!1" })).StatusCode);
        barrier.Release.TrySetResult();

        Assert.Equal(HttpStatusCode.Unauthorized, (await signIn).StatusCode);
        // No session was written for the overtaken proof, and recovery left none behind.
        Assert.Equal(before, await SessionRowCountAsync(userId));
        Assert.Equal(0, await LiveSessionCountAsync(userId));
        Assert.Equal(0, await ActiveRefreshCountAsync(userId));
    }

    /// <summary>
    /// Two redemptions of one reset link: exactly one may commit, and the password it set is the
    /// one that works. Otherwise whichever request finished last would silently own the account.
    /// </summary>
    [Fact]
    public async Task ResetToken_ConcurrentUse_OnlyOnePasswordWins()
    {
        using var client = Client();
        var email = Email();
        await EnrollAsync(client, email);

        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/password-reset/request", new { email })).StatusCode);
        var link = await IdentityTestMailbox.ReadPasswordResetLinkAsync(_factory, email);
        Assert.NotNull(link);
        var token = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(link).Query)["token"].ToString();

        var first = client.PostAsJsonAsync("/api/auth/password-reset/confirm", new { email, token, newPassword = "FirstWins!1" });
        var second = client.PostAsJsonAsync("/api/auth/password-reset/confirm", new { email, token, newPassword = "SecondWins!1" });
        await Task.WhenAll(first, second);

        var winner = (await first).IsSuccessStatusCode ? "FirstWins!1" : "SecondWins!1";
        var loser = winner == "FirstWins!1" ? "SecondWins!1" : "FirstWins!1";
        Assert.Single(new[] { await first, await second }, x => x.StatusCode == HttpStatusCode.OK);

        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = winner })).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = loser })).StatusCode);
    }

    // ── Ordinary sign-out ends the device ───────────────────────────────────────

    /// <summary>
    /// Signing out ends the device, not just the credential that renews it. Otherwise the owner's
    /// device list would fill with devices nobody is signed in on, and the token already in hand
    /// would keep working — which is exactly what someone leaving a shared terminal is avoiding.
    /// </summary>
    [Fact]
    public async Task SignOut_EndsTheDeviceSessionNotJustItsCredential()
    {
        using var deviceA = Client();
        using var deviceB = Client();
        var email = Email();
        var authA = await EnrollAsync(deviceA, email);
        var accessA = authA.GetProperty("accessToken").GetString()!;
        var authB = await LoginAsync(deviceB, email);
        var accessB = authB.GetProperty("accessToken").GetString()!;

        var signedOut = await deviceB.PostAsJsonAsync(
            "/api/auth/token/revoke",
            new { refreshToken = authB.GetProperty("refreshToken").GetString() });
        Assert.Equal(HttpStatusCode.NoContent, signedOut.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(deviceB, HttpMethod.Get, "/api/shops/me", accessB)).StatusCode);

        // Device A's own list no longer offers a device nobody is signed in on.
        var listed = await SendAsync(deviceA, HttpMethod.Get, "/api/users/me/sessions", accessA);
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        var sessions = (await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        var currentSession = Assert.Single(sessions);
        Assert.True(currentSession.GetProperty("isCurrent").GetBoolean());
    }

    // ── The default shop decides which shop opens next ──────────────────────────

    /// <summary>
    /// Saving a default has to change something: shop selection ranks most-recently-used above the
    /// default flag, so unless saving marks the chosen shop the preference would be a star next to
    /// a setting that never decides anything.
    /// </summary>
    [Fact]
    public async Task SetDefaultShop_DecidesWhichShopOpensOnTheNextSignIn()
    {
        using var client = Client();
        var email = Email();
        var auth = await EnrollAsync(client, email);
        var (firstShop, afterFirst) = await CreateShopAsync(client, auth.GetProperty("accessToken").GetString()!);
        var (secondShop, afterSecond) = await CreateShopAsync(client, await SignInAsync(client, email));
        Assert.NotEqual(firstShop, secondShop);

        // The device that created shop two is working there; the owner nominates shop one instead.
        var saved = await SendAsync(client, HttpMethod.Post, "/api/shops/default", afterSecond, new { shopId = firstShop });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var preference = await saved.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(secondShop, preference.GetProperty("activeShopId").GetGuid());
        Assert.Equal(
            firstShop,
            preference.GetProperty(
                "shops").EnumerateArray().Single(x => x.GetProperty("isDefault").GetBoolean()).GetProperty("shopId").GetGuid());

        var next = await LoginAsync(client, email);
        Assert.Equal(firstShop, next.GetProperty("activeShopId").GetGuid());

        // The device that saved it is still working in shop two.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Get, "/api/shops/me", afterSecond)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Get, "/api/shops/me", afterFirst)).StatusCode);
    }

    private static async Task<string> SignInAsync(HttpClient client, string email) =>
        (await LoginAsync(client, email)).GetProperty("accessToken").GetString()!;

    /// <summary>
    /// Pauses the next password verification once armed, so a test can commit a competing security
    /// change in the gap between a correct password and the session it would otherwise earn.
    /// </summary>
    internal sealed class VerifyBarrier
    {
        private bool _armed;

        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Arm() => _armed = true;

        public async Task PauseIfArmedAsync()
        {
            if (!_armed)
            {
                return;
            }

            _armed = false;
            Reached.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    private sealed class BarrierPasswordHasher(IPasswordHasher inner, VerifyBarrier barrier) : IPasswordHasher
    {
        public string Hash(string password) => inner.Hash(password);

        public bool Verify(string password, string hash)
        {
            var verified = inner.Verify(password, hash);
            if (verified)
            {
                barrier.PauseIfArmedAsync().GetAwaiter().GetResult();
            }

            return verified;
        }
    }
}
