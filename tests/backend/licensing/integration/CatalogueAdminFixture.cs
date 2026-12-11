using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Shared.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// One licensing host on its own migrated database: the bootstrap platform owner, an invited operator and
/// (when asked) a second operator. Grants go through the real capability route; sign-in uses password + TOTP.
/// </summary>
internal sealed class CatalogueAdminFixture : IAsyncDisposable
{
    internal const string Plans = "/api/admin/plans";
    internal const string Trial = "/api/admin/trial-policy/draft";
    internal const string Users = "/api/admin/users";
    internal const string Manager = "licensing-manager";
    internal const string FixtureToken = "catalogue-admin-fixture-only";

    private readonly bool _ownsApi;
    private readonly string? _ownedDatabaseName;
    private readonly Func<ValueTask>? _onDispose;
    private readonly LicensingSlotLease? _slot;
    private readonly bool _ownsSlot;

    private CatalogueAdminFixture(
        LicensingPostgreSqlFixture database,
        NpgsqlConnectionStringBuilder runtime,
        OwnerBootstrapTests.TestClock clock,
        LicensingApiFactory api,
        AuditHistoryTests.FixtureMailer mailer,
        string password,
        string seed,
        bool ownsApi = true,
        string? ownedDatabaseName = null,
        Func<ValueTask>? onDispose = null,
        LicensingSlotLease? slot = null,
        bool ownsSlot = false)
    {
        Database = database;
        Runtime = runtime;
        Clock = clock;
        Api = api;
        Mailer = mailer;
        OwnerPassword = password;
        OwnerSeed = seed;
        _ownsApi = ownsApi;
        _ownedDatabaseName = ownedDatabaseName;
        _onDispose = onDispose;
        _slot = slot;
        _ownsSlot = ownsSlot;
    }

    internal LicensingPostgreSqlFixture Database { get; }
    internal NpgsqlConnectionStringBuilder Runtime { get; }
    internal OwnerBootstrapTests.TestClock Clock { get; }
    internal LicensingApiFactory Api { get; }
    internal AuditHistoryTests.FixtureMailer Mailer { get; }
    private string OwnerPassword { get; }
    private string OwnerSeed { get; }
    internal (string Password, string Seed) OwnerCredentials => (OwnerPassword, OwnerSeed);
    internal NpgsqlConnectionStringBuilder Superuser => Database.Bootstrap(Runtime.Database);

    internal static async Task<CatalogueAdminFixture> StartAsync(
        LicensingPostgreSqlFixture database,
        IReadOnlyDictionary<string, string?>? overrides = null,
        Action<IServiceCollection>? configure = null,
        bool prepareProvider = true,
        LicensingSlotLease? slot = null,
        TimeProvider? statusClock = null,
        bool publishEntitlements = true)
    {
        var ownsSlot = slot is null;
        var leasedSlot = slot ?? await database.AcquireSlotAsync();
        try
        {
            if (leasedSlot.CanUseHostPool
                && prepareProvider
                && configure is null
                && CanUseTemplateSettings(overrides)
                && !HasActiveBackgroundWorkers(overrides))
            {
                return await StartFromOwnerTemplateAsync(
                    database,
                    overrides,
                    leasedSlot,
                    ownsSlot,
                    statusClock,
                    publishEntitlements);
            }

            return await StartUnpooledAsync(
                database,
                overrides,
                configure,
                prepareProvider,
                leasedSlot,
                ownsSlot,
                statusClock,
                publishEntitlements);
        }
        catch
        {
            if (ownsSlot)
            {
                leasedSlot.Dispose();
            }

            throw;
        }
    }

    private static async Task<CatalogueAdminFixture> StartFromOwnerTemplateAsync(
        LicensingPostgreSqlFixture database,
        IReadOnlyDictionary<string, string?>? overrides,
        LicensingSlotLease leasedSlot,
        bool ownsSlot,
        TimeProvider? statusClock,
        bool publishEntitlements)
    {
        var name = "catalogue_admin_" + Guid.NewGuid().ToString("N");
        var (pooledRuntime, template) = await database.CreateOwnerDatabaseAsync(name, leasedSlot);
        var pooledClock = new OwnerBootstrapTests.TestClock(template.ReadyClockUtc);
        var pooledMailer = new AuditHistoryTests.FixtureMailer();
        var pooledSettings = BuildTemplateSettings(template, overrides);
        var hostPool = leasedSlot.HostPool;
        var pooled = hostPool.AcquireCatalogueHost(
            pooledRuntime,
            pooledSettings,
            pooledClock,
            pooledMailer,
            statusClock: statusClock,
            checkoutClock: null,
            useDelivery: false,
            publishEntitlements: publishEntitlements,
            transport: null,
            traffic: null);
        return new(
            database,
            pooledRuntime,
            pooledClock,
            pooled.Api,
            pooledMailer,
            template.OwnerPassword,
            template.OwnerSeed,
            ownsApi: false,
            ownedDatabaseName: name,
            onDispose: () => hostPool.ReleaseCatalogueHostAsync(pooled),
            slot: leasedSlot,
            ownsSlot: ownsSlot);
    }

    private static async Task<CatalogueAdminFixture> StartUnpooledAsync(
        LicensingPostgreSqlFixture database,
        IReadOnlyDictionary<string, string?>? overrides,
        Action<IServiceCollection>? configure,
        bool prepareProvider,
        LicensingSlotLease leasedSlot,
        bool ownsSlot,
        TimeProvider? statusClock,
        bool publishEntitlements)
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync(leasedSlot);
        var clock = new OwnerBootstrapTests.TestClock();
        var settings = MfaEnrollmentTests.SignInMfaSettings();
        settings["AdminSessions:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        settings["AdminFixtures:AdminId"] = Guid.NewGuid().ToString();
        settings["AdminFixtures:Capabilities"] = Manager;
        settings["AdminFixtures:SessionDigest"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FixtureToken)));
        if (overrides is not null)
        {
            foreach (var (key, value) in overrides)
            {
                settings[key] = value;
            }
        }

        var mailer = new AuditHistoryTests.FixtureMailer();
        var api = new LicensingApiFactory(
            runtime,
            clock: clock,
            settings: settings,
            configure: services =>
            {
                services.AddSingleton<IAdminInvitationMailer>(mailer);
                if (statusClock is not null)
                {
                    services.AddKeyedSingleton<TimeProvider>(AccessStatusFixture.StatusClockKey, statusClock);
                }

                if (!publishEntitlements)
                {
                    services.AddPreEntitlementPublisher();
                }

                configure?.Invoke(services);
            });
        var (password, seed, _) = prepareProvider ? await MfaEnrollmentTests.EnrollOwnerWithCodesAsync(api, clock) : ("", "", []);
        return new(
            database,
            runtime,
            clock,
            api,
            mailer,
            password,
            seed,
            ownsApi: true,
            ownedDatabaseName: runtime.Database,
            slot: leasedSlot,
            ownsSlot: ownsSlot);
    }

    internal static async Task<(CatalogueAdminFixture Fixture, SeededProviderTemplate Template)> StartFromTrialTemplateAsync(
        LicensingPostgreSqlFixture database,
        LicensingSlotLease slot,
        Dictionary<string, string?> overrides,
        TimeProvider statusClock,
        TimeProvider? checkoutClock,
        bool useDelivery,
        bool liveDelivery,
        bool publishEntitlements,
        EntitlementDeliveryTransport? transport,
        EntitlementDeliveryTraffic? traffic,
        Action<IServiceCollection>? customConfigure,
        HttpMessageHandler? razorpayHandler = null)
    {
        var name = "shop_trial_" + Guid.NewGuid().ToString("N");
        var (runtime, template) = await database.CreateTrialDatabaseAsync(name, slot);
        var clock = new OwnerBootstrapTests.TestClock(template.ReadyClockUtc);
        var mailer = new AuditHistoryTests.FixtureMailer();
        var settings = BuildTemplateSettings(template, overrides);

        if (slot.CanUseHostPool && customConfigure is null && !liveDelivery && !HasActiveBackgroundWorkers(overrides))
        {
            var hostPool = slot.HostPool;
            var pooled = hostPool.AcquireCatalogueHost(
                runtime,
                settings,
                clock,
                mailer,
                statusClock,
                checkoutClock,
                useDelivery,
                publishEntitlements,
                transport,
                traffic,
                razorpayHandler);
            var fixture = new CatalogueAdminFixture(
                database,
                runtime,
                clock,
                pooled.Api,
                mailer,
                template.OwnerPassword,
                template.OwnerSeed,
                ownsApi: false,
                ownedDatabaseName: name,
                onDispose: () => hostPool.ReleaseCatalogueHostAsync(pooled),
                slot: slot,
                ownsSlot: false);
            return (fixture, template);
        }

        var api = new LicensingApiFactory(
            runtime,
            clock: clock,
            settings: settings,
            configure: services =>
            {
                services.AddSingleton<IAdminInvitationMailer>(mailer);
                services.AddKeyedSingleton<TimeProvider>(AccessStatusFixture.StatusClockKey, statusClock);
                if (checkoutClock is not null)
                {
                    services.AddKeyedSingleton<TimeProvider>(CheckoutOrdersV1.Policy, checkoutClock);
                    services.AddKeyedSingleton<TimeProvider>("pending-payment-lease", checkoutClock);
                }
                if (!publishEntitlements)
                {
                    services.AddPreEntitlementPublisher();
                }

                if (useDelivery && transport is not null && traffic is not null)
                {
                    EntitlementDeliveryFixture.Configure(services, transport, traffic, licensing: true, liveDelivery);
                }

                if (razorpayHandler is not null)
                {
                    services.AddHttpClient("razorpay-gateway").ConfigurePrimaryHttpMessageHandler(() => razorpayHandler);
                }

                customConfigure?.Invoke(services);
            });
        return (new CatalogueAdminFixture(
            database,
            runtime,
            clock,
            api,
            mailer,
            template.OwnerPassword,
            template.OwnerSeed,
            ownsApi: true,
            ownedDatabaseName: name,
            slot: slot,
            ownsSlot: false), template);
    }

    internal static bool CanUseTemplateSettings(IReadOnlyDictionary<string, string?>? overrides) =>
        overrides is null
        || (!overrides.ContainsKey("AdminMfa:ActiveKeyId")
            && !overrides.ContainsKey("AdminSessions:SigningKey")
            && !overrides.Keys.Any(key => key.StartsWith("AdminMfa:Keys:", StringComparison.Ordinal)));

    private static bool HasActiveBackgroundWorkers(IReadOnlyDictionary<string, string?>? overrides) =>
        overrides is not null
        && (string.Equals(overrides.GetValueOrDefault("Notifications:PlanInBackground"), "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(overrides.GetValueOrDefault("Payments:ReconcileInBackground"), "true", StringComparison.OrdinalIgnoreCase));

    private static Dictionary<string, string?> BuildTemplateSettings(
        SeededProviderTemplate template,
        IReadOnlyDictionary<string, string?>? overrides)
    {
        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["AdminMfa:ActiveKeyId"] = "fixture",
            ["AdminMfa:Keys:fixture"] = template.MfaKey,
            ["AdminSessions:SigningKey"] = template.SessionSigningKey,
            ["AdminFixtures:AdminId"] = "11111111-1111-1111-1111-111111111111",
            ["AdminFixtures:Capabilities"] = Manager,
            ["AdminFixtures:SessionDigest"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FixtureToken))),
        };
        if (overrides is not null)
        {
            foreach (var (key, value) in overrides)
            {
                settings[key] = value;
            }
        }

        return settings;
    }

    internal Task<SessionRefreshCookieBrowser> SignInOwnerAsync()
    {
        Clock.Advance(TimeSpan.FromSeconds(30));
        return AuditHistoryTests.SignInAsync(Api, Clock, AdminRecoveryTests.OwnerEmail, OwnerPassword, OwnerSeed);
    }

    /// <summary>Invite, accept and enroll the operator; returns its TOTP seed.</summary>
    internal async Task<string> EnrollOperatorAsync(SessionRefreshCookieBrowser owner, string email = AuditHistoryTests.Invitee)
    {
        await AuditHistoryTests.IssueAsync(owner, email);
        using var enrollment = AuditHistoryTests.EnrollmentClient(Api);
        using var accepted = await PostEnrollmentAsync(
            enrollment,
            "/api/admin/auth/invitation/context",
            "/api/admin/auth/invitation/accept",
            new { invitationToken = Mailer.Token, email, password = AuditHistoryTests.InviteePassword });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        return await AuditHistoryTests.CompleteEnrollmentAsync(enrollment, Clock);
    }

    internal Task<SessionRefreshCookieBrowser> SignInOperatorAsync(string seed, string email = AuditHistoryTests.Invitee)
    {
        Clock.Advance(TimeSpan.FromSeconds(30));
        return AuditHistoryTests.SignInAsync(Api, Clock, email, AuditHistoryTests.InviteePassword, seed);
    }

    /// <summary>The owner (freshly signed in, so its MFA is recent) replaces the operator's grants.</summary>
    internal async Task GrantAsync(string email, params string[] capabilities)
    {
        using var owner = await SignInOwnerAsync();
        await GrantAsync(owner, email, capabilities);
    }

    internal static async Task GrantAsync(SessionRefreshCookieBrowser owner, string email, params string[] capabilities)
    {
        using var list = await owner.SendAsync(HttpMethod.Get, Users);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var body = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        var row = body.RootElement.GetProperty("items").EnumerateArray().Single(item =>
            string.Equals(item.GetProperty("email").GetString(), email, StringComparison.OrdinalIgnoreCase));
        using var saved = await owner.SendAsync(
            HttpMethod.Put,
            $"{Users}/{row.GetProperty("id").GetGuid()}/capabilities",
            new
            {
                capabilities,
                expectedVersion = row.GetProperty("version").GetUInt32(),
                reason = "responsibilities-changed",
                confirmed = true,
                disable = false,
            },
            await ProofAsync(owner));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
    }

    /// <summary>An operator who holds only the Licensing Manager grant, signed in after the grant.</summary>
    internal async Task<(SessionRefreshCookieBrowser Manager, string Seed)> ManagerAsync(string email = AuditHistoryTests.Invitee)
    {
        using (var owner = await SignInOwnerAsync())
        {
            var seed = await EnrollOperatorAsync(owner, email);
            await GrantAsync(email, Manager);
            return (await SignInOperatorAsync(seed, email), seed);
        }
    }

    internal static async Task<string?> ProofAsync(SessionRefreshCookieBrowser browser)
    {
        using var response = await browser.SendAsync(HttpMethod.Get, "/api/admin/auth/sign-in/context");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("requestToken").GetString();
    }

    internal static async Task<HttpResponseMessage> PutPlanAsync(
        SessionRefreshCookieBrowser browser,
        Guid planId,
        object body,
        string origin = SessionRefreshCookieBrowser.Origin) =>
        await browser.SendAsync(HttpMethod.Put, $"{Plans}/{planId}/draft", body, await ProofAsync(browser), origin);

    internal static async Task<HttpResponseMessage> PutRawAsync(SessionRefreshCookieBrowser browser, string path, string json)
    {
        var proof = await ProofAsync(browser);
        return await browser.SendAsync(HttpMethod.Put, path, new StringContent(json, Encoding.UTF8, "application/json"), proof);
    }

    internal static async Task<JsonElement> BodyAsync(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.Clone();
    }

    internal static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await BodyAsync(response)).GetProperty("code").GetString();

    internal Task<object?> ScalarAsync(string sql) => LicensingPostgreSqlFixture.ReadScalarAsync(Superuser, sql);

    internal Task ExecuteAsync(string sql) => LicensingPostgreSqlFixture.ExecuteAsync(Superuser, sql);

    internal static async Task<HttpResponseMessage> PostEnrollmentAsync(
        HttpClient client,
        string context,
        string path,
        object body)
    {
        using var source = await client.GetFromJsonAsync<JsonDocument>(new Uri(context, UriKind.Relative));
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("Origin", SessionRefreshCookieBrowser.Origin);
        request.Headers.Add("X-Bootstrap-CSRF", source!.RootElement.GetProperty("requestToken").GetString());
        return await client.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_onDispose is not null)
            {
                await _onDispose();
            }

            if (_ownsApi)
            {
                await Api.DisposeAsync();
            }

            if (_ownedDatabaseName is not null)
            {
                await Database.DropDatabaseAsync(_ownedDatabaseName);
            }
        }
        finally
        {
            if (_ownsSlot)
            {
                _slot?.Dispose();
            }
        }
    }
}
