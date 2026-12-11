using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

internal sealed class ShopTrialFixture(
    CatalogueAdminFixture catalogue,
    RSA deliveryKey,
    AccessStatusFixture.Hosts hosts,
    Guid policyId,
    int policyRevision,
    SessionRefreshCookieBrowser? manager,
    string? managerSeed,
    LicensingSlotLease slot,
    bool ownsSlot,
    bool hasPreappliedCheckoutGrants = false,
    Guid defaultPlanVersionId = default) : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static readonly DateTimeOffset Start = AccessStatusFixture.Utc("2027-02-10T00:00:00.123456Z");
    internal AccessStatusFixture.Hosts Hosts { get; } = hosts;
    internal Guid PolicyId { get; } = policyId;
    internal int PolicyRevision { get; } = policyRevision;
    internal NpgsqlConnectionStringBuilder LicensingOwner => Hosts.LicensingOwner;
    internal CatalogueAdminFixture Catalogue => catalogue;
    internal string? CatalogueManagerSeed => managerSeed;
    internal SessionRefreshCookieBrowser? CatalogueManager => manager;
    internal bool HasPreappliedCheckoutGrants { get; } = hasPreappliedCheckoutGrants;
    internal Guid DefaultPlanVersionId { get; } = defaultPlanVersionId;
    internal bool DefaultPlanRetired { get; set; }
    internal bool DefaultPlanConsumed { get; set; }

    internal static async Task<ShopTrialFixture> StartAsync(
        LicensingPostgreSqlFixture database,
        bool publish = true,
        bool browser = false,
        Func<HttpMessageHandler, HttpMessageHandler>? transport = null,
        bool approve = true,
        ShopTrialHostSetup? setup = null,
        bool publishEntitlements = true,
        LicensingSlotLease? slot = null)
    {
        var ownsSlot = slot is null;
        var leasedSlot = slot ?? await database.AcquireSlotAsync();
        CatalogueAdminFixture? catalogue = null;
        SessionRefreshCookieBrowser? manager = null;
        RSA? key = null;
        AccessStatusFixture.Hosts? hosts = null;
        try
        {
            await database.PrepareMerchantAsync(leasedSlot);
            await LicensingPostgreSqlFixture.ExecuteAsync(
                database.Bootstrap(LicensingPostgreSqlFixture.MerchantDatabase, leasedSlot),
                "TRUNCATE public.rate_limit_buckets");
            var businessClock = setup?.BusinessClock ?? new BillingDelegationClock { Now = Start };
            var prepareProvider = setup?.PrepareProvider != false;
            var useDelivery = setup?.Transport is not null;
            var liveDelivery = setup?.LiveDelivery == true;

            var created = await CreateCatalogueAsync(
                database,
                leasedSlot,
                businessClock,
                publish,
                browser,
                prepareProvider,
                useDelivery,
                liveDelivery,
                publishEntitlements,
                setup);
            catalogue = created.Catalogue;
            manager = created.Manager;

            var signing = new BillingDelegationFixture(database, catalogue.Runtime.Database!, leasedSlot);
            signing.Clock.Now = BillingAccountsFixture.WholeSecondNow();
            key = TestRsaKeys.Create(TestRsaKeyPurpose.ShopTrial);
            var settings = LicensingSettings(signing, catalogue, key, approve, browser, setup);

            var (licensing, ownsLicensing, clearLicensing) = CreateLicensingHost(
                database,
                leasedSlot,
                signing,
                settings,
                businessClock,
                browser,
                prepareProvider,
                useDelivery,
                liveDelivery,
                publishEntitlements,
                setup);

            using var client = licensing.CreateClient();
            var (merchant, ownsMerchant, clearMerchant) = CreateMerchantHost(
                database,
                leasedSlot,
                signing,
                licensing,
                client.BaseAddress!.AbsoluteUri,
                key,
                businessClock,
                transport,
                browser,
                prepareProvider,
                useDelivery,
                liveDelivery,
                setup);

            hosts = new AccessStatusFixture.Hosts(
                signing,
                licensing,
                merchant,
                businessClock,
                database,
                Slot: leasedSlot,
                OwnsSlot: false,
                OwnsLicensing: ownsLicensing,
                OwnsMerchant: ownsMerchant,
                OnDispose: async () =>
                {
                    clearMerchant?.Invoke();
                    if (clearLicensing is not null)
                    {
                        await clearLicensing();
                    }
                });
            return new(
                catalogue,
                key,
                hosts,
                created.Policy,
                created.Revision,
                manager,
                created.Seed,
                leasedSlot,
                ownsSlot,
                hasPreappliedCheckoutGrants: created.UsedTrialTemplate,
                defaultPlanVersionId: created.DefaultPlanVersionId);
        }
        catch
        {
            if (hosts is not null)
            {
                await hosts.DisposeAsync();
            }

            manager?.Dispose();
            key?.Dispose();
            if (catalogue is not null)
            {
                await catalogue.DisposeAsync();
            }

            if (ownsSlot)
            {
                leasedSlot.Dispose();
            }

            throw;
        }
    }

    private static async Task<CreatedCatalogue> CreateCatalogueAsync(
        LicensingPostgreSqlFixture database,
        LicensingSlotLease slot,
        BillingDelegationClock businessClock,
        bool publish,
        bool browser,
        bool prepareProvider,
        bool useDelivery,
        bool liveDelivery,
        bool publishEntitlements,
        ShopTrialHostSetup? setup)
    {
        var catalogueSettings = CataloguePublicationTests.LocalSettings();
        if (setup?.UseDeliveryOnCatalogue == true)
        {
            foreach (var (name, value) in setup.LicensingSettings)
            {
                catalogueSettings[name] = value;
            }
        }

        // Each fixture host has its own ephemeral protection keys. The planner and SMTP worker share the licensing host.
        catalogueSettings["BillingEmail:RunInBackground"] = "false";
        QuietIdleWorkers(catalogueSettings);

        var useTrialTemplate = !database.IsIsolated
            && publish
            && prepareProvider
            && !browser
            && CatalogueAdminFixture.CanUseTemplateSettings(catalogueSettings);

        if (useTrialTemplate)
        {
            var (seededCatalogue, template) = await CatalogueAdminFixture.StartFromTrialTemplateAsync(
                database,
                slot,
                catalogueSettings,
                businessClock,
                setup?.UseDeliveryOnCatalogue == true ? setup.CheckoutClock : null,
                useDelivery: setup?.UseDeliveryOnCatalogue == true && useDelivery,
                liveDelivery: liveDelivery,
                publishEntitlements: publishEntitlements,
                transport: setup?.Transport,
                traffic: setup?.LicensingTraffic,
                customConfigure: setup?.UseDeliveryOnCatalogue == true ? setup.ConfigureLicensing : null,
                razorpayHandler: setup?.UseDeliveryOnCatalogue == true ? setup.RazorpayHandler : null);
            var managerClient = seededCatalogue.Api.CreateClient(new()
            {
                BaseAddress = new Uri(SessionRefreshCookieBrowser.Origin),
                HandleCookies = false,
            });
            var seededManager = SessionRefreshCookieBrowser.FromSnapshot(
                managerClient,
                template.ManagerCookies!,
                seededCatalogue.Clock,
                template.ManagerSeed);
            return new CreatedCatalogue(
                seededCatalogue,
                seededManager,
                template.ManagerSeed,
                template.TrialPolicyId,
                template.TrialPolicyRevision,
                UsedTrialTemplate: true,
                template.DefaultPlanVersionId);
        }

        var catalogue = await CatalogueAdminFixture.StartAsync(
            database,
            catalogueSettings,
            services =>
            {
                services.AddKeyedSingleton<TimeProvider>(AccessStatusFixture.StatusClockKey, businessClock);
                if (!publishEntitlements)
                {
                    services.AddPreEntitlementPublisher();
                }

                if (setup?.UseDeliveryOnCatalogue == true)
                {
                    ConfigureLicensingExtensions(services, setup, useDelivery, liveDelivery);
                }
            },
            prepareProvider: prepareProvider,
            slot: slot);
        var (manager, seed) = publish ? await catalogue.ManagerAsync() : (null, null);
        var policy = manager is not null ? await CataloguePublicationTests.PublishTrialAsync(manager, 1) : Guid.NewGuid();
        var revision = publish
            ? (int)(await catalogue.ScalarAsync($"SELECT revision FROM trial_policy_versions WHERE id = '{policy:D}'"))!
            : 2;
        return new CreatedCatalogue(catalogue, manager, seed, policy, revision, UsedTrialTemplate: false, Guid.Empty);
    }

    private static (LicensingApiFactory Api, bool Owns, Func<ValueTask>? Clear) CreateLicensingHost(
        LicensingPostgreSqlFixture database,
        LicensingSlotLease slot,
        BillingDelegationFixture signing,
        Dictionary<string, string?> settings,
        BillingDelegationClock businessClock,
        bool browser,
        bool prepareProvider,
        bool useDelivery,
        bool liveDelivery,
        bool publishEntitlements,
        ShopTrialHostSetup? setup)
    {
        var activeEmailWorker = settings.GetValueOrDefault("BillingEmail:Enabled") == "true"
            && !string.Equals(settings.GetValueOrDefault("BillingEmail:RunInBackground"), "false", StringComparison.OrdinalIgnoreCase);
        var activeNotificationPlanner = string.Equals(
            settings.GetValueOrDefault("Notifications:PlanInBackground"),
            "true",
            StringComparison.OrdinalIgnoreCase);
        var activePaymentReconciler = string.Equals(
            settings.GetValueOrDefault("Payments:ReconcileInBackground"),
            "true",
            StringComparison.OrdinalIgnoreCase);
        if (slot.CanUseHostPool
            && !browser
            && prepareProvider
            && setup?.ConfigureLicensing is null
            && !activeEmailWorker
            && !activeNotificationPlanner
            && !activePaymentReconciler
            && !liveDelivery)
        {
            var hostPool = slot.HostPool;
            var pooled = hostPool.AcquireLicensingHost(
                signing.Runtime,
                settings,
                signing.Clock,
                businessClock,
                setup?.CheckoutClock,
                useDelivery,
                publishEntitlements,
                setup?.Transport,
                setup?.LicensingTraffic,
                setup?.RazorpayHandler);
            return (pooled.Api, false, () => hostPool.ReleaseLicensingHostAsync(pooled));
        }

        var licensing = BillingAccountsFixture.LicensingApi(
            signing,
            configure: services =>
            {
                services.AddKeyedSingleton<TimeProvider>(AccessStatusFixture.StatusClockKey, businessClock);
                services.AddKeyedSingleton<TimeProvider>(ShopTrialsV1.DeliverySection, businessClock);
                if (!publishEntitlements)
                {
                    services.AddPreEntitlementPublisher();
                }

                if (setup is not null)
                {
                    ConfigureLicensingExtensions(services, setup, useDelivery, liveDelivery);
                }
            },
            clock: prepareProvider ? null : TimeProvider.System,
            settings: settings);
        if (browser)
        {
            licensing.UseKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 0));
        }

        return (licensing, true, null);
    }

    private static (MerchantStartupProbeFactory Api, bool Owns, Action? Clear) CreateMerchantHost(
        LicensingPostgreSqlFixture database,
        LicensingSlotLease slot,
        BillingDelegationFixture signing,
        LicensingApiFactory licensing,
        string browserOrigin,
        RSA key,
        BillingDelegationClock businessClock,
        Func<HttpMessageHandler, HttpMessageHandler>? transport,
        bool browser,
        bool prepareProvider,
        bool useDelivery,
        bool liveDelivery,
        ShopTrialHostSetup? setup)
    {
        var merchantSettings = new Dictionary<string, string?>
        {
            [$"{ShopTrialsV1.DeliverySection}:LocalPrivateKeyPem"] = key.ExportPkcs8PrivateKeyPem(),
            [$"{ShopTrialsV1.DeliverySection}:LocalKeyId"] = "trial-fixture",
        };
        if (setup is not null)
        {
            foreach (var (name, value) in setup.MerchantSettings)
            {
                merchantSettings[name] = value;
            }
        }

        var activeBillingHints = string.Equals(
            merchantSettings.GetValueOrDefault("BillingChangeHints:Enabled"),
            "true",
            StringComparison.OrdinalIgnoreCase);
        merchantSettings.TryAdd("BillingChangeHints:Enabled", "false");
        if (slot.CanUseHostPool && !browser && prepareProvider && setup?.ConfigureMerchant is null && !liveDelivery && !activeBillingHints)
        {
            var delegationHandler = transport?.Invoke(licensing.Server.CreateHandler()) ?? licensing.Server.CreateHandler();
            var pooled = slot.HostPool.AcquireMerchantHost(
                signing,
                merchantSettings,
                signing.Clock,
                businessClock,
                delegationHandler,
                useDelivery,
                setup?.Transport,
                setup?.MerchantTraffic);
            return (pooled.Api, false, () => LicensingClassHostPool.ReleaseMerchantHost(pooled));
        }

        var merchant = signing.MerchantApi(
            browser ? browserOrigin : "https://licensing.test",
            handler: browser
                ? null
                : () => transport?.Invoke(licensing.Server.CreateHandler()) ?? licensing.Server.CreateHandler(),
            configure: services =>
            {
                services.AddKeyedSingleton<TimeProvider>(ShopTrialsV1.DeliverySection, businessClock);
                if (useDelivery)
                {
                    EntitlementDeliveryFixture.Configure(
                        services, setup!.Transport!, setup.MerchantTraffic!, licensing: false, liveDelivery);
                }

                setup?.ConfigureMerchant?.Invoke(services);
                // Register the unkeyed TimeProvider after all keyed clock descriptors so Lamar resolves it as default.
                services.AddSingleton<TimeProvider>(prepareProvider ? signing.Clock : TimeProvider.System);
            },
            settings: merchantSettings);
        if (browser)
        {
            merchant.UseKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 0));
        }

        return (merchant, true, null);
    }

    private static void ConfigureLicensingExtensions(
        IServiceCollection services,
        ShopTrialHostSetup setup,
        bool useDelivery,
        bool liveDelivery)
    {
        if (setup.CheckoutClock is { } checkoutClock)
        {
            services.AddKeyedSingleton<TimeProvider>(CheckoutOrdersV1.Policy, checkoutClock);
            services.AddKeyedSingleton<TimeProvider>("pending-payment-lease", checkoutClock);
        }
        if (useDelivery)
        {
            EntitlementDeliveryFixture.Configure(services, setup.Transport!, setup.LicensingTraffic!, licensing: true, liveDelivery);
        }

        if (setup.RazorpayHandler is { } razorpayHandler)
        {
            services.AddHttpClient("razorpay-gateway").ConfigurePrimaryHttpMessageHandler(() => razorpayHandler);
        }

        setup.ConfigureLicensing?.Invoke(services);
    }

    private static Dictionary<string, string?> LicensingSettings(
        BillingDelegationFixture signing,
        CatalogueAdminFixture catalogue,
        RSA key,
        bool approve,
        bool browser,
        ShopTrialHostSetup? setup)
    {
        var settings = signing.LicensingSettings();
        if (approve)
        {
            foreach (var (name, value) in CataloguePublicationTests.LocalSettings())
            {
                settings[name] = value;
            }
        }

        settings[$"{ShopTrialsV1.DeliverySection}:PublicKeys:trial-fixture"] = key.ExportSubjectPublicKeyInfoPem();
        settings["LicensingDatabase:MaxPoolSize"] = "8";
        if (browser)
        {
            var admin = catalogue.Api.Services.GetRequiredService<IConfiguration>();
            settings["AdminMfa:ActiveKeyId"] = admin["AdminMfa:ActiveKeyId"];
            foreach (var material in admin.GetSection("AdminMfa:Keys").GetChildren())
            {
                settings[material.Path] = material.Value;
            }

            settings["AdminSessions:SigningKey"] = admin["AdminSessions:SigningKey"];
        }
        if (setup is not null)
        {
            foreach (var (name, value) in setup.LicensingSettings)
            {
                settings[name] = value;
            }
        }

        QuietIdleWorkers(settings);
        return settings;
    }

    // Pooled hosts outlive each test. Their payment workers can only fail here (fixture databases grant them no claim
    // functions), polling every two seconds for the whole class. A test that needs a worker sets the flag itself.
    private static void QuietIdleWorkers(Dictionary<string, string?> settings) =>
        settings.TryAdd("Payments:ReconcileInBackground", "false");

    internal async Task LinkAsync(Guid account, Guid payer, AccessStatusFixture.Merchant shop) =>
        await AccessStatusFixture.AffiliateAsync(Hosts, account, payer, shop.ShopId, shop.UserId, null, Start.AddDays(-1), null);

    internal async Task<long> CountAsync(string table) =>
        (long)(await LicensingPostgreSqlFixture.ReadScalarAsync(LicensingOwner, $"SELECT count(*) FROM public.{table}"))!;

    internal ShopTrialAcceptanceV1 Accept(Guid? key = null) =>
        new(key ?? Guid.NewGuid(), PolicyId, PolicyRevision, "trial-local-1", true);

    internal HttpRequestMessage Delivery(ShopTrialConsentV1 consent, Guid? replay = null)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(consent, Json);
        var now = Hosts.Fixture.Clock.GetUtcNow().ToUnixTimeSeconds();
        var header = Base64UrlEncoder.Encode(JsonSerializer.SerializeToUtf8Bytes(new
        {
            alg = "RS256",
            typ = ShopTrialsV1.DeliveryType,
            kid = "trial-fixture",
        }));
        var claims = Base64UrlEncoder.Encode(JsonSerializer.SerializeToUtf8Bytes(new
        {
            v = 1,
            iss = ShopTrialsV1.DeliveryIssuer,
            aud = ShopTrialsV1.DeliveryAudience,
            jti = replay ?? Guid.NewGuid(),
            iat = now,
            nbf = now,
            exp = now + 60,
            method = "POST",
            path = ShopTrialsV1.DeliveryPath,
            body_sha256 = Convert.ToHexStringLower(SHA256.HashData(body)),
        }));
        var input = $"{header}.{claims}";
        var signature = deliveryKey.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(ShopTrialsV1.DeliveryPath, UriKind.Relative))
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", $"{input}.{Base64UrlEncoder.Encode(signature)}");
        return request;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            // Keep host shutdown before catalogue.DisposeAsync() so live-delivery workers stop before the trial DB is dropped.
            await Hosts.DisposeAsync();
            manager?.Dispose();
            deliveryKey.Dispose();
            await catalogue.DisposeAsync();
            if (ownsSlot && slot.NestedMerchantDatabaseName is { } nestedMerchant)
            {
                await Hosts.Database.DropDatabaseAsync(nestedMerchant);
            }
        }
        finally
        {
            if (ownsSlot)
            {
                slot.Dispose();
            }
        }
    }

    private sealed record CreatedCatalogue(
        CatalogueAdminFixture Catalogue,
        SessionRefreshCookieBrowser? Manager,
        string? Seed,
        Guid Policy,
        int Revision,
        bool UsedTrialTemplate,
        Guid DefaultPlanVersionId);
}

internal sealed record ShopTrialHostSetup(
    IReadOnlyDictionary<string, string?> LicensingSettings,
    IReadOnlyDictionary<string, string?> MerchantSettings,
    Action<IServiceCollection>? ConfigureLicensing,
    Action<IServiceCollection>? ConfigureMerchant,
    bool PrepareProvider = true,
    bool UseDeliveryOnCatalogue = false,
    BillingDelegationClock? BusinessClock = null,
    EntitlementDeliveryTransport? Transport = null,
    EntitlementDeliveryTraffic? LicensingTraffic = null,
    EntitlementDeliveryTraffic? MerchantTraffic = null,
    bool LiveDelivery = false,
    BillingDelegationClock? CheckoutClock = null,
    HttpMessageHandler? RazorpayHandler = null);
