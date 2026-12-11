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

internal sealed partial class ShopTrialFixture
{
    private static (LicensingApiFactory Api, bool Owns, Func<ValueTask>? Clear) CreateLicensingHost(
        BillingDelegationFixture signing,
        Dictionary<string, string?> settings,
        TrialHostContext context)
    {
        var (slot, businessClock, browser, publishEntitlements, setup) = context;
        var prepareProvider = context.PrepareProvider;
        var useDelivery = context.UseDelivery;
        var liveDelivery = context.LiveDelivery;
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
                new LicensingHostOptions(
                    publishEntitlements, setup?.CheckoutClock, useDelivery,
                    setup?.Transport, setup?.LicensingTraffic, setup?.RazorpayHandler));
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
        BillingDelegationFixture signing,
        LicensingApiFactory licensing,
        string browserOrigin,
        RSA key,
        Func<HttpMessageHandler, HttpMessageHandler>? transport,
        TrialHostContext context)
    {
        var (slot, businessClock, browser, _, setup) = context;
        var prepareProvider = context.PrepareProvider;
        var useDelivery = context.UseDelivery;
        var liveDelivery = context.LiveDelivery;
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
                new MerchantHostDelivery(useDelivery, setup?.Transport, setup?.MerchantTraffic));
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

    private sealed record CreatedCatalogue(
        CatalogueAdminFixture Catalogue,
        SessionRefreshCookieBrowser? Manager,
        string? Seed,
        Guid Policy,
        int Revision,
        bool UsedTrialTemplate,
        Guid DefaultPlanVersionId);
}
