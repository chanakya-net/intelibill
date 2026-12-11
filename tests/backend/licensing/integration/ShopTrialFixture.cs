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

internal sealed partial class ShopTrialFixture(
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

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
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
            var context = new TrialHostContext(leasedSlot, businessClock, browser, publishEntitlements, setup);

            var created = await CreateCatalogueAsync(database, publish, context);
            catalogue = created.Catalogue;
            manager = created.Manager;

#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            var signing = new BillingDelegationFixture(database, catalogue.Runtime.Database!, leasedSlot);
#pragma warning restore CA2000
            signing.Clock.Now = BillingAccountsFixture.WholeSecondNow();
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            key = TestRsaKeys.Create(TestRsaKeyPurpose.ShopTrial);
#pragma warning restore CA2000
            var settings = LicensingSettings(signing, catalogue, key, approve, browser, setup);

            var (licensing, ownsLicensing, clearLicensing) = CreateLicensingHost(signing, settings, context);
            using var client = licensing.CreateClient();
            var (merchant, ownsMerchant, clearMerchant) = CreateMerchantHost(
                signing, licensing, client.BaseAddress!.AbsoluteUri, key, transport, context);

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
            await DisposeFailedStartupAsync(ownsSlot, leasedSlot, catalogue, manager, key, hosts);
            throw;
        }
    }
#pragma warning restore IB1004

    private static async Task DisposeFailedStartupAsync(
        bool ownsSlot,
        LicensingSlotLease leasedSlot,
        CatalogueAdminFixture? catalogue,
        SessionRefreshCookieBrowser? manager,
        RSA? key,
        AccessStatusFixture.Hosts? hosts)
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
    }

    private sealed record TrialHostContext(
        LicensingSlotLease Slot,
        BillingDelegationClock BusinessClock,
        bool Browser,
        bool PublishEntitlements,
        ShopTrialHostSetup? Setup)
    {
        public bool PrepareProvider { get; } = Setup?.PrepareProvider != false;
        public bool UseDelivery { get; } = Setup?.Transport is not null;
        public bool LiveDelivery { get; } = Setup?.LiveDelivery == true;
    }

#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
    private static async Task<CreatedCatalogue> CreateCatalogueAsync(
        LicensingPostgreSqlFixture database,
        bool publish,
        TrialHostContext context)
    {
        var (slot, businessClock, browser, publishEntitlements, setup) = context;
        var prepareProvider = context.PrepareProvider;
        var useDelivery = context.UseDelivery;
        var liveDelivery = context.LiveDelivery;
        var catalogueSettings = CreateCatalogueSettings(setup);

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
                new LicensingHostOptions(
                    publishEntitlements,
                    setup?.UseDeliveryOnCatalogue == true ? setup.CheckoutClock : null,
                    setup?.UseDeliveryOnCatalogue == true && useDelivery,
                    setup?.Transport,
                    setup?.LicensingTraffic,
                    setup?.UseDeliveryOnCatalogue == true ? setup.RazorpayHandler : null)
                {
                    LiveDelivery = liveDelivery,
                },
                setup?.UseDeliveryOnCatalogue == true ? setup.ConfigureLicensing : null);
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
#pragma warning restore CA2000

    private static Dictionary<string, string?> CreateCatalogueSettings(ShopTrialHostSetup? setup)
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
        return catalogueSettings;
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
