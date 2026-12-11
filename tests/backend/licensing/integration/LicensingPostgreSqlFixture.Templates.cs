using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Intelibill.Licensing.Integration.Tests;

public partial class LicensingPostgreSqlFixture
{
    private const string OwnerTemplate = "licensing_owner_template";
    private const string TrialTemplate = "licensing_trial_template";
    private const string BillingDelegationTemplate = "billing_delegation_template";
    private const string SignInTemplate = "licensing_signin_template";

    internal const string SignInRuntimeGrants = """
        REVOKE ALL ON SCHEMA public FROM PUBLIC;
        GRANT USAGE ON SCHEMA public TO licensing_runtime;
        GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.claim_entitlement_delivery(timestamptz,uuid) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.finish_entitlement_delivery(uuid,uuid,timestamptz,boolean,boolean,text) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.due_entitlement_verification(timestamptz) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.due_transfer_applications(timestamptz) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.due_scheduled_capacity_reductions(timestamptz) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.notification_planner_context(uuid) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.due_notice_email_candidates(timestamptz,timestamptz,integer) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.due_notification_planning(timestamptz,uuid,integer) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.account_notification_billing_members(uuid,uuid,integer) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.billing_money_facts(uuid,uuid,uuid,text,timestamptz,timestamptz,timestamptz)
            TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.billing_finance_change_revision(uuid,uuid) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.provider_billing_lookup(uuid,uuid,text,uuid,text,text,text,timestamptz,
            uuid,bigint,date,text,timestamptz)
            TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.finance_attention_facts(uuid,uuid,uuid,text,timestamptz,text,interval)
            TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.access_attention_facts(uuid,uuid,uuid,text,uuid,timestamptz,integer,integer)
            TO licensing_runtime;
        """;

    private static readonly Lazy<Task<SeededProviderTemplate>> SharedOwnerTemplate =
        new(() => PrepareOwnerTemplateAsync(SharedContainer));
    private static readonly Lazy<Task<SeededProviderTemplate>> SharedTrialTemplate =
        new(() => PrepareTrialTemplateAsync(SharedContainer));
    private static readonly Lazy<Task> SharedBillingDelegationTemplate =
        new(() => PrepareBillingDelegationTemplateAsync(SharedContainer));
    private static readonly Lazy<Task> SharedSignInTemplate =
        new(() => PrepareSignInTemplateAsync(SharedContainer));

    internal async Task<(NpgsqlConnectionStringBuilder Runtime, SeededProviderTemplate Template)> CreateOwnerDatabaseAsync(
        string name,
        LicensingSlotLease? slot = null)
    {
        var template = await SharedOwnerTemplate.Value;
        await CloneFromTemplateWithSlotAsync(name, template.TemplateDatabase, slot);
        return (Login(name, RuntimeRole), template);
    }

    internal async Task<(NpgsqlConnectionStringBuilder Runtime, SeededProviderTemplate Template)> CreateTrialDatabaseAsync(
        string name,
        LicensingSlotLease? slot = null)
    {
        var template = await SharedTrialTemplate.Value;
        await CloneFromTemplateWithSlotAsync(name, template.TemplateDatabase, slot);
        return (Login(name, RuntimeRole), template);
    }

    internal async Task CreateBillingDelegationDatabaseAsync(string name, LicensingSlotLease? slot = null)
    {
        if (IsIsolated)
        {
            await CreateMigratedLicensingDatabaseAsync(name, slot);
            await ExecuteAsync(Login(name, MigratorRole), BillingDelegationFixture.MembershipFixtureSql);
            return;
        }

        await SharedBillingDelegationTemplate.Value;
        await CloneFromTemplateWithSlotAsync(name, BillingDelegationTemplate, slot);
    }

    internal async Task<NpgsqlConnectionStringBuilder> CreateSignInDatabaseAsync(string name, LicensingSlotLease? slot = null)
    {
        if (IsIsolated)
        {
            await CreateMigratedLicensingDatabaseAsync(name, slot);
            await ExecuteAsync(Login(name, MigratorRole), SignInRuntimeGrants);
            return Login(name, RuntimeRole);
        }

        await SharedSignInTemplate.Value;
        await CloneFromTemplateWithSlotAsync(name, SignInTemplate, slot);
        return Login(name, RuntimeRole);
    }

    private async Task CloneFromTemplateWithSlotAsync(string name, string masterTemplate, LicensingSlotLease? slot)
    {
        if (IsIsolated)
        {
            await CloneTemplateDatabaseAsync(name, masterTemplate);
            return;
        }

        if (slot is { Slot: { } executionSlot })
        {
            var source = await EnsureSlotTemplateAsync(masterTemplate, executionSlot);
            await CloneTemplateDatabaseAsync(name, source);
            return;
        }

        using var transient = await AcquireSlotAsync();
        var transientSource = await EnsureSlotTemplateAsync(masterTemplate, transient.RequireSharedSlot());
        await CloneTemplateDatabaseAsync(name, transientSource);
    }

    private Task<string> EnsureSlotTemplateAsync(string masterTemplate, LicensingExecutionSlot slot) =>
        slot.EnsureTemplateAsync(
            masterTemplate,
            slotTemplate => CloneAsSlotTemplateAsync(_container, masterTemplate, slotTemplate));

    private static Task CloneAsSlotTemplateAsync(
        PostgreSqlContainer container,
        string masterTemplate,
        string slotTemplate) =>
        WithMasterTemplateLockAsync(masterTemplate, async () =>
        {
            var admin = Bootstrap(container, "bootstrap");
            await ExecuteAsync(admin, $"CREATE DATABASE {slotTemplate} OWNER licensing_migrator TEMPLATE {masterTemplate}");
            await ExecuteAsync(admin, $"REVOKE ALL ON DATABASE {slotTemplate} FROM PUBLIC");
            await ExecuteAsync(admin, $"ALTER DATABASE {slotTemplate} WITH ALLOW_CONNECTIONS false IS_TEMPLATE true");
        });

    private async Task CloneTemplateDatabaseAsync(string name, string sourceTemplate)
    {
        var identifier = await CreateDatabaseAsync(name, $"OWNER licensing_migrator TEMPLATE {sourceTemplate}");
        await ExecuteAsync(Bootstrap(), $"""
            REVOKE ALL ON DATABASE {identifier} FROM PUBLIC;
            GRANT CONNECT ON DATABASE {identifier} TO licensing_runtime;
            """);
    }

    private static async Task CreateWritableTemplateCopyAsync(
        PostgreSqlContainer container,
        string targetTemplate,
        string sourceTemplate)
    {
        await WithMasterTemplateLockAsync(sourceTemplate, async () =>
        {
            var admin = Bootstrap(container, "bootstrap");
            await ExecuteAsync(admin, $"CREATE DATABASE {targetTemplate} OWNER licensing_migrator TEMPLATE {sourceTemplate}");
            await ExecuteAsync(admin, $"""
                REVOKE ALL ON DATABASE {targetTemplate} FROM PUBLIC;
                GRANT CONNECT ON DATABASE {targetTemplate} TO licensing_runtime;
                """);
        });
    }

    private static async Task PrepareSignInTemplateAsync(PostgreSqlContainer container)
    {
        await SharedTemplate.Value;
        await CreateWritableTemplateCopyAsync(container, SignInTemplate, LicensingTemplate);
        var migrator = Bootstrap(container, SignInTemplate);
        migrator.Username = MigratorRole;
        await ExecuteAsync(migrator, SignInRuntimeGrants);
        await FreezeTemplateDatabaseAsync(Bootstrap(container, "bootstrap"), SignInTemplate);
    }

    private static async Task PrepareBillingDelegationTemplateAsync(PostgreSqlContainer container)
    {
        await SharedTemplate.Value;
        await CreateWritableTemplateCopyAsync(container, BillingDelegationTemplate, LicensingTemplate);
        var migrator = Bootstrap(container, BillingDelegationTemplate);
        migrator.Username = MigratorRole;
        await ExecuteAsync(migrator, BillingDelegationFixture.MembershipFixtureSql);
        await FreezeTemplateDatabaseAsync(Bootstrap(container, "bootstrap"), BillingDelegationTemplate);
    }

    private static async Task<SeededProviderTemplate> PrepareOwnerTemplateAsync(PostgreSqlContainer container)
    {
        await SharedSignInTemplate.Value;
        await CreateWritableTemplateCopyAsync(container, OwnerTemplate, SignInTemplate);

        var runtime = Bootstrap(container, OwnerTemplate);
        runtime.Username = RuntimeRole;
        var mfaKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var clock = new OwnerBootstrapTests.TestClock();
        var settings = BuildTemplateProviderSettings(mfaKey, signingKey);

        string password;
        string seed;
        await using (var api = new LicensingApiFactory(runtime, clock: clock, settings: settings))
        {
            (password, seed, _) = await MfaEnrollmentTests.EnrollOwnerWithCodesAsync(api, clock);
        }

        await FreezeTemplateDatabaseAsync(Bootstrap(container, "bootstrap"), OwnerTemplate);
        return new SeededProviderTemplate(
            OwnerTemplate,
            mfaKey,
            signingKey,
            password,
            seed,
            clock.GetUtcNow());
    }

    private static async Task<SeededProviderTemplate> PrepareTrialTemplateAsync(PostgreSqlContainer container)
    {
        var owner = await SharedOwnerTemplate.Value;
        await CreateWritableTemplateCopyAsync(container, TrialTemplate, OwnerTemplate);

        var migrator = Bootstrap(container, TrialTemplate);
        migrator.Username = MigratorRole;
        await ExecuteAsync(migrator, SimulatorPurchaseFixture.RuntimeGrant);

        var runtime = Bootstrap(container, TrialTemplate);
        runtime.Username = RuntimeRole;
        var clock = new OwnerBootstrapTests.TestClock(owner.ReadyClockUtc);
        var mailer = new AuditHistoryTests.FixtureMailer();
        var settings = BuildTemplateProviderSettings(owner.MfaKey, owner.SessionSigningKey);
        foreach (var (key, value) in CataloguePublicationTests.LocalSettings())
        {
            settings[key] = value;
        }

        var seeded = await SeedTrialTemplateCatalogueAsync(container, runtime, clock, mailer, settings, owner);
        await FreezeTemplateDatabaseAsync(Bootstrap(container, "bootstrap"), TrialTemplate);
        return new SeededProviderTemplate(
            TrialTemplate,
            owner.MfaKey,
            owner.SessionSigningKey,
            owner.OwnerPassword,
            owner.OwnerSeed,
            clock.GetUtcNow(),
            seeded.ManagerSeed,
            seeded.ManagerCookies,
            seeded.PolicyId,
            seeded.PolicyRevision,
            seeded.DefaultPlanVersionId);
    }

    private static async Task<(string ManagerSeed, IReadOnlyDictionary<string, string> ManagerCookies, Guid PolicyId,
        int PolicyRevision, Guid DefaultPlanVersionId)> SeedTrialTemplateCatalogueAsync(
        PostgreSqlContainer container,
        NpgsqlConnectionStringBuilder runtime,
        OwnerBootstrapTests.TestClock clock,
        AuditHistoryTests.FixtureMailer mailer,
        Dictionary<string, string?> settings,
        SeededProviderTemplate owner)
    {
        await using var api = new LicensingApiFactory(
            runtime,
            clock: clock,
            settings: settings,
            configure: services => services.AddSingleton<Application.AdminIdentities.IAdminInvitationMailer>(mailer));

        clock.Advance(TimeSpan.FromSeconds(30));
        using var ownerBrowser = await AuditHistoryTests.SignInAsync(
            api,
            clock,
            AdminRecoveryTests.OwnerEmail,
            owner.OwnerPassword,
            owner.OwnerSeed);

        await AuditHistoryTests.IssueAsync(ownerBrowser, AuditHistoryTests.Invitee);
        using var enrollment = AuditHistoryTests.EnrollmentClient(api);
        using var accepted = await CatalogueAdminFixture.PostEnrollmentAsync(
            enrollment,
            "/api/admin/auth/invitation/context",
            "/api/admin/auth/invitation/accept",
            new { invitationToken = mailer.Token, email = AuditHistoryTests.Invitee, password = AuditHistoryTests.InviteePassword });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var managerSeed = await AuditHistoryTests.CompleteEnrollmentAsync(enrollment, clock);

        clock.Advance(TimeSpan.FromSeconds(30));
        using (var grantor = await AuditHistoryTests.SignInAsync(
            api,
            clock,
            AdminRecoveryTests.OwnerEmail,
            owner.OwnerPassword,
            owner.OwnerSeed))
        {
            await CatalogueAdminFixture.GrantAsync(grantor, AuditHistoryTests.Invitee, CatalogueAdminFixture.Manager);
        }

        clock.Advance(TimeSpan.FromSeconds(30));
        using var managerBrowser = await AuditHistoryTests.SignInAsync(
            api,
            clock,
            AuditHistoryTests.Invitee,
            AuditHistoryTests.InviteePassword,
            managerSeed);

        var policyId = await CataloguePublicationTests.PublishTrialAsync(managerBrowser, 1);
        var policyRevision = (int)(await ReadScalarAsync(
            Bootstrap(container, TrialTemplate),
            $"SELECT revision FROM trial_policy_versions WHERE id = '{policyId:D}'"))!;
        var defaultPlanVersionId = await PublishDefaultPlanAsync(managerBrowser, policyId);
        return (managerSeed, managerBrowser.SnapshotCookies(), policyId, policyRevision, defaultPlanVersionId);
    }

    private static async Task<Guid> PublishDefaultPlanAsync(SessionRefreshCookieBrowser manager, Guid policyId)
    {
        var planId = Guid.NewGuid();
        var input = CataloguePublicationTests.PlanFacts(0);
        input["monthlyPricePaise"] = 12000L;
        input["membersPerShop"] = 5;
        var draft = await CataloguePublicationTests.SavePlanAsync(manager, planId, input, HttpStatusCode.Created);
        var versionId = draft.GetProperty("versionId").GetGuid();
        var path = $"/api/admin/plans/{planId:D}/versions/{versionId:D}";
        var prepared = await CataloguePublicationTests.PrepareAsync(manager, path, Guid.NewGuid(), 1, policyId);
        using var published = await CataloguePublicationTests.ConfirmAsync(manager, path, prepared);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        return versionId;
    }

    private static Dictionary<string, string?> BuildTemplateProviderSettings(string mfaKey, string signingKey) => new()
    {
        ["AdminMfa:ActiveKeyId"] = "fixture",
        ["AdminMfa:Keys:fixture"] = mfaKey,
        ["AdminSessions:SigningKey"] = signingKey,
        ["AdminFixtures:AdminId"] = "11111111-1111-1111-1111-111111111111",
        ["AdminFixtures:Capabilities"] = CatalogueAdminFixture.Manager,
        ["AdminFixtures:SessionDigest"] = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(CatalogueAdminFixture.FixtureToken))),
    };

    private static async Task FreezeTemplateDatabaseAsync(NpgsqlConnectionStringBuilder admin, string templateName)
    {
        NpgsqlConnection.ClearAllPools();
        await ExecuteAsync(admin, $"""
            ALTER DATABASE {templateName} WITH ALLOW_CONNECTIONS false;
            SELECT pg_terminate_backend(pid, 5000) FROM pg_stat_activity
            WHERE datname = '{templateName}' AND pid <> pg_backend_pid();
            ALTER DATABASE {templateName} WITH IS_TEMPLATE true;
            """);
    }
}
