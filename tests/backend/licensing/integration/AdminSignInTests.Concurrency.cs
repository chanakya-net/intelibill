using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class AdminSignInTests
{
    [Fact]
    public async Task PasswordChangedDuringVerification_RejectsOldPasswordWithoutConsumingOtp()
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        var clock = new OwnerBootstrapTests.TestClock();
        await using var api = new LicensingApiFactory(runtime, clock: clock, settings: Settings());
        var (browser, password, seed) = await MfaEnrollmentTests.EnrollSignInOwnerAsync(api, clock);
        using var owner = browser;
        using var signIn = api.Services.CreateScope();
        var store = signIn.ServiceProvider.GetRequiredService<IAdminSessionStore>();
        var hashing = signIn.ServiceProvider.GetRequiredService<IPasswordHashing>();
        var newPassword = "Replacement-" + Guid.NewGuid().ToString("N");
        var replacement = hashing.Hash(newPassword);
        var otp = MfaEnrollmentTests.SignInOtp(seed, clock.GetUtcNow());
        var checkedOriginal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var changed = new ManualResetEventSlim();
        var checks = 0;
        bool Verify(string? hash)
        {
            var matches = hash is not null && hashing.Verify(password, hash);
            if (++checks == 1)
            {
                checkedOriginal.SetResult();
                Assert.True(changed.Wait(TimeSpan.FromSeconds(10)));
            }

            return matches;
        }

        const string email = "MFA-ENROLLMENT.OWNER@EXAMPLE.TEST";
        var attempt = Task.Run(() => store.OpenAsync(email, Verify, otp, CancellationToken.None));
        try
        {
            await checkedOriginal.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await SignInIdentities.ReplacePasswordAsync(api, email, replacement);
        }
        finally
        {
            changed.Set();
        }

        var refused = await attempt;
        Assert.Equal("Admin.InvalidSignIn", refused.FirstError.Code);
        Assert.Equal(2, checks);
        SignInIdentities.AssertTrackedPassword(signIn, replacement);
        Assert.Equal(0L, await LicensingPostgreSqlFixture.ReadScalarAsync(runtime, "SELECT count(*) FROM admin_sessions"));
        var csrf = await ReadCsrfAsync(owner);
        using var accepted = await PostAsync(owner, newPassword, otp, csrf);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task AbsentAccountsAndMalformedIdentifiersReceiveTheSameSignInRejection()
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        var clock = new OwnerBootstrapTests.TestClock();
        await using var api = new LicensingApiFactory(runtime, clock: clock, settings: Settings());
        var (browser, password, _) = await MfaEnrollmentTests.EnrollSignInOwnerAsync(api, clock);
        using var owner = browser;
        var csrf = await ReadCsrfAsync(browser);
        foreach (var email in new[] { "absent@example.test", "invalid-email" })
        {
            using var response = await PostAsync(browser, password, "000000", csrf, email: email);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Equal(0L, await LicensingPostgreSqlFixture.ReadScalarAsync(runtime, "SELECT count(*) FROM admin_sessions"));
    }

    [Fact]
    public async Task ReplicasConsumeTheSameAuthenticatorStepOnlyOnceAndPersistOneSession()
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        var settings = Settings();
        var clock = new OwnerBootstrapTests.TestClock();
        await using var api = new LicensingApiFactory(runtime, clock: clock, settings: settings);
        await using var replica = new LicensingApiFactory(runtime, clock: clock, settings: settings);
        var (browser, password, seed) = await MfaEnrollmentTests.EnrollSignInOwnerAsync(api, clock);
        using var owner = browser;
        using var second = replica.CreateClient(new() { BaseAddress = new Uri(Origin) });
        var csrf = await ReadCsrfAsync(browser);
        var secondCsrf = await ReadCsrfAsync(second);
        var otp = MfaEnrollmentTests.SignInOtp(seed, clock.GetUtcNow());

        var responses = await Task.WhenAll(PostAsync(browser, password, otp, csrf), PostAsync(second, password, otp, secondCsrf));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Unauthorized);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        Assert.Equal(1L, await LicensingPostgreSqlFixture.ReadScalarAsync(runtime, "SELECT count(*) FROM admin_sessions"));
        Assert.Equal(1L, await LicensingPostgreSqlFixture.ReadScalarAsync(runtime,
            "SELECT count(*) FROM provider_audit_events WHERE action = 14"));
    }

    [Fact]
    public async Task PasswordBudgetIsSharedAcrossReplicasAndResetsAtTheBoundary()
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        var clock = new OwnerBootstrapTests.TestClock();
        var settings = Settings();
        await using var api = new LicensingApiFactory(runtime, clock: clock, settings: settings);
        await using var replica = new LicensingApiFactory(runtime, clock: clock, settings: settings);
        var (browser, password, seed) = await MfaEnrollmentTests.EnrollSignInOwnerAsync(api, clock);
        using var owner = browser;
        using var second = replica.CreateClient(new() { BaseAddress = new Uri(Origin) });
        var clients = new[] { (browser, await ReadCsrfAsync(browser)), (second, await ReadCsrfAsync(second)) };
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var (client, csrf) = clients[attempt % 2];
            using var refused = await PostAsync(client, "Wrong-fixture-password", "000000", csrf);
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        clock.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
        using var limited = await PostAsync(second, password, MfaEnrollmentTests.SignInOtp(seed, clock.GetUtcNow()), clients[1].Item2);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(1), limited.Headers.RetryAfter?.Delta);
        clock.Advance(TimeSpan.FromSeconds(1));
        using var accepted = await PostAsync(second, password, MfaEnrollmentTests.SignInOtp(seed, clock.GetUtcNow()), clients[1].Item2);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }
}

file static class SignInIdentities
{
    public static void AssertTrackedPassword(IServiceScope signIn, string expected)
    {
        var db = signIn.ServiceProvider.GetRequiredService<LicensingDbContext>();
        var locked = Assert.Single(db.Set<AdminIdentity>().Local);
        Assert.True(locked.PasswordHash == expected);
    }

    public static async Task ReplacePasswordAsync(LicensingApiFactory api, string email, string replacement)
    {
        using var writer = api.Services.CreateScope();
        var db = writer.ServiceProvider.GetRequiredService<LicensingDbContext>();
        var updated = await db.Set<AdminIdentity>()
            .Where(admin => admin.Email == email)
            .ExecuteUpdateAsync(update => update.SetProperty(admin => admin.PasswordHash, replacement));
        Assert.Equal(1, updated);
    }
}
