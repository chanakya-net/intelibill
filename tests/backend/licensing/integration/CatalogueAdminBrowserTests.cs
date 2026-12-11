using System.Diagnostics;
using System.Net;
using Intelibill.Licensing.Application.Bootstrap;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.BillingBrowserHarness;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Real Chromium against the shipping admin web and a real licensing API on a real migrated PostgreSQL database.
/// Nothing is intercepted; amounts are local INR fixture values only.
/// </summary>
public sealed class CatalogueAdminBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    private const string OwnerEmail = "admin-recovery-owner@example.test";

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [CatalogueAdminBrowserFact]
    [Trait("Category", "Browser")]
    public async Task LicensingManagerDraftsCatalogueThroughAdminConsole()
#pragma warning restore CA1506
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        var settings = MfaEnrollmentTests.SignInMfaSettings();
        settings["AdminSessions:SigningKey"] = Convert.ToBase64String(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        await using var licensing = new LicensingApiFactory(runtime, clock: TimeProvider.System, settings: settings);
        licensing.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var client = licensing.CreateClient();
        var adminRoot = Path.Combine(ProjectPaths.Root, "src/frontend/licensing");
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        await using var adminWeb = await StartAdminWebAsync(adminRoot, client.BaseAddress!, deadline.Token);

        var evidence = Directory.CreateTempSubdirectory("intelibill-catalogue-admin-").FullName;
        var proofFile = Path.Combine(evidence, "proof");
        await using (var scope = licensing.Services.CreateAsyncScope())
        {
            var proof = await scope.ServiceProvider.GetRequiredService<PrepareBootstrapAdminOperation>()
                .PrepareAsync(OwnerEmail, "catalogue-admin-local-fixture", adminWeb.Origin, true, CancellationToken.None);
            Assert.False(proof.IsError);
            await File.WriteAllTextAsync(proofFile, proof.Value.Value, deadline.Token);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(proofFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        try
        {
            await RunPlaywrightAsync(adminRoot, adminWeb.Origin, proofFile, evidence, deadline.Token);
        }
        finally
        {
            File.Delete(proofFile);
        }
        await AssertPersistedAsync(runtime);
        output.WriteLine($"Sanitized browser evidence (observations.json + screenshots): {evidence}");
    }

    private async Task AssertPersistedAsync(Npgsql.NpgsqlConnectionStringBuilder runtime)
    {
        var superuser = database.Bootstrap(runtime.Database);
        async Task<object?> Scalar(string sql) => await LicensingPostgreSqlFixture.ReadScalarAsync(superuser, sql);
        Assert.Equal(2L, await Scalar("SELECT count(*) FROM plan_versions WHERE status = 1"));
        Assert.Equal(0L, await Scalar("SELECT count(*) FROM plan_versions WHERE status <> 1"));
        Assert.Equal(1L, await Scalar("SELECT count(*) FROM trial_policy_versions WHERE status = 1 AND duration_days = 14"));
        Assert.Equal(1L, await Scalar("""
            SELECT count(*) FROM plan_versions v JOIN plans p ON p.id = v.plan_id
            WHERE p.kind = 3 AND v.negotiation_reason = 'Twelve-shop chain negotiated annual terms'
            """));
        Assert.Equal(1L, await Scalar("""
            SELECT count(*) FROM plan_versions WHERE name = 'Growth (local fixture)' AND monthly_price_paise = 149900
              AND annual_price_paise = 1499000 AND included_shops = 3 AND members_per_shop = 5
            """));
        var revisions = (long)(await Scalar("SELECT sum(revision) FROM plan_versions"))!
            + (long)(await Scalar("SELECT sum(revision) FROM trial_policy_versions"))!;
        Assert.Equal(revisions, await Scalar("SELECT count(*) FROM catalogue_draft_changes"));
    }

    private async Task RunPlaywrightAsync(string adminRoot, string adminWeb, string proofFile, string evidence,
        CancellationToken cancellationToken)
    {
        var playwright = new ProcessStartInfo("bun")
        {
            WorkingDirectory = adminRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] {
            "x",
            "playwright",
            "test",
            "--config",
            "../../../tests/backend/licensing/browser/playwright.catalogue-admin.config.ts" })
        {
            playwright.ArgumentList.Add(argument);
        }

        playwright.Environment["NODE_PATH"] = Path.Combine(adminRoot, "node_modules");
        playwright.Environment["ADMIN_RECOVERY_ADMIN_WEB"] = adminWeb;
        playwright.Environment["ADMIN_RECOVERY_PROOF_FILE"] = proofFile;
        playwright.Environment["CATALOGUE_ADMIN_EVIDENCE"] = evidence;

        await using var run = new OwnedProcess(playwright);
        var stdout = run.Process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = run.Process.StandardError.ReadToEndAsync(cancellationToken);
        await run.Process.WaitForExitAsync(cancellationToken);
        output.WriteLine(await stdout);
        var errors = await stderr;
        var raw = Path.Combine(evidence, "browser");
        if (Directory.Exists(raw))
        {
            Directory.Delete(raw, recursive: true);
        }

        Assert.True(run.Process.ExitCode == 0 && File.Exists(Path.Combine(evidence, "observations.json")), errors);
    }
}

internal sealed class CatalogueAdminBrowserFactAttribute : FactAttribute
{
    public CatalogueAdminBrowserFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (Environment.GetEnvironmentVariable("CATALOGUE_ADMIN_RUN_BROWSER") != "1")
        {
            Skip = "Set CATALOGUE_ADMIN_RUN_BROWSER=1 after building the shipping admin web application.";
        }
    }
}
