using System.Diagnostics.Metrics;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Azure.Storage.Blobs;
using DotNet.Testcontainers.Builders;
using ErrorOr;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Billing;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Repositories;
using Intelibill.Infrastructure.Services.Audit;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
[Collection("Integration Tests")]
public sealed class AuditSlice5IntegrationTests(PostgreSqlTestFixture fixture)
#pragma warning restore CA1506
{
    private const string AzuriteImage = "mcr.microsoft.com/azure-storage/azurite:3.34.0";
    private const string AzuriteAccountKey =
        "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==";

    [Fact]
    public async Task ModelSnapshot_HasNoPendingModelChangesAndIdentityOutboxEnforcesAppendOnlyGrants()
    {
        await using var dbLease = await fixture.AcquireDatabaseAsync();
        var dbOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(dbLease.MigratorConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        await using (var dbContext = new ApplicationDbContext(dbOptions))
        {
            Assert.False(dbContext.Database.HasPendingModelChanges());
        }

        var userId = Guid.NewGuid();
        var eventId = Guid.CreateVersion7();
        var payload = $$"""{"v":1,"id":"{{eventId:D}}","userId":"{{userId:D}}","action":"Shop.Switched"}""";

        await using var runtimeConn = new NpgsqlConnection(dbLease.RuntimeConnectionString);
        await runtimeConn.OpenAsync();

        // 1. GlobalIdentityData: INSERT and SELECT work with NO app.active_shop_id set.
        await ExecuteNonQueryAsync(
            runtimeConn,
            "INSERT INTO public.identity_audit_outbox (event_id, user_id, occurred_at, payload) VALUES (@eid, @uid, @at, @payload);",
            ("eid", eventId),
            ("uid", userId),
            ("at", DateTimeOffset.UtcNow),
            ("payload", payload));

        var count = await ExecuteScalarLongAsync(
            runtimeConn,
            "SELECT count(*) FROM public.identity_audit_outbox WHERE user_id = @uid;",
            ("uid", userId));
        Assert.Equal(1L, count);

        // 2. UPDATE and TRUNCATE are refused (42501) for the restricted runtime role.
        var updateEx = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteNonQueryAsync(
                runtimeConn,
                "UPDATE public.identity_audit_outbox SET payload = '{}' WHERE user_id = @uid;",
                ("uid", userId)));
        Assert.Equal("42501", updateEx.SqlState);

        var truncateEx = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteNonQueryAsync(runtimeConn, "TRUNCATE public.identity_audit_outbox;"));
        Assert.Equal("42501", truncateEx.SqlState);

        // 3. Grant check passes when identity_audit_outbox lacks UPDATE and fails if UPDATE is granted.
        await using var ownerConn = new NpgsqlConnection(dbLease.MigratorConnectionString);
        await ownerConn.OpenAsync();
        Assert.Empty(await RunGrantCheckQueryAsync(ownerConn, RestrictedRuntimeRole.Name));

        await ExecuteNonQueryAsync(
            ownerConn,
            $"GRANT UPDATE ON public.identity_audit_outbox TO {RestrictedRuntimeRole.Name};");
        Assert.Contains("identity_audit_outbox", await RunGrantCheckQueryAsync(ownerConn, RestrictedRuntimeRole.Name));

        await ExecuteNonQueryAsync(
            ownerConn,
            $"REVOKE UPDATE ON public.identity_audit_outbox FROM {RestrictedRuntimeRole.Name};");

        // 4. DELETE succeeds for draining shipped rows.
        await ExecuteNonQueryAsync(
            runtimeConn,
            "DELETE FROM public.identity_audit_outbox WHERE user_id = @uid;",
            ("uid", userId));
    }

    [Fact]
    public async Task BillingDownloadReportViewAndShopSwitch_RecordAuditsAndShipIdentityOutboxToAzurite()
    {
        await using var azurite = new ContainerBuilder(AzuriteImage)
            .WithCommand("azurite", "--blobHost", "0.0.0.0", "--tableHost", "0.0.0.0", "--skipApiVersionCheck")
            .WithPortBinding(10000, true)
            .WithPortBinding(10002, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(10000).UntilInternalTcpPortIsAvailable(10002))
            .Build();
        await azurite.StartAsync();

        var blobPort = azurite.GetMappedPublicPort(10000);
        var tablePort = azurite.GetMappedPublicPort(10002);
        var connectionString = string.Create(
            CultureInfo.InvariantCulture,
            $"DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey={AzuriteAccountKey};" +
            $"BlobEndpoint=http://{azurite.Hostname}:{blobPort}/devstoreaccount1;" +
            $"TableEndpoint=http://{azurite.Hostname}:{tablePort}/devstoreaccount1;");

        await using var factory = new ApiWebApplicationFactory(
            fixture,
            configureTestServices: services =>
            {
                services.RemoveAll<IMerchantBillingDocuments>();
                services.RemoveAll<IMerchantPaymentConfirmations>();
                services.AddScoped<IMerchantBillingDocuments, StubBillingDocuments>();
                services.AddScoped<IMerchantPaymentConfirmations, StubPaymentConfirmations>();
            },
            runtimeIdentityOutsideRequests: true);
        await factory.InitializeAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "audit-slice5");
        var userId = ExtractUserIdFromJwt(token);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 1. Report GET records Report.Viewed in shop audit_outbox with non-personal context only.
        using var reportResp = await client.GetAsync("/api/sales/profit-loss?from=2026-12-01&to=2026-12-08&search=SecretCustomerPhone");
        reportResp.EnsureSuccessStatusCode();

        // 2. Account-scoped billing downloads record in identity_audit_outbox.
        var accountId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var docVersionId = Guid.NewGuid();
        var confirmationId = Guid.NewGuid();

        using var billingDoc = await client.GetAsync(
            $"/api/billing/accounts/{accountId}/orders/{orderId}/billing-documents/{docVersionId}/content");
        billingDoc.EnsureSuccessStatusCode();

        using var confirmationDoc = await client.GetAsync(
            $"/api/billing/accounts/{accountId}/orders/{orderId}/payment/confirmations/{confirmationId}/document");
        confirmationDoc.EnsureSuccessStatusCode();

        // 3. Shop switch & default-shop preference record Shop.Switched in identity_audit_outbox.
        using var switchResp = await client.PostAsJsonAsync("/api/shops/switch", new { shopId });
        switchResp.EnsureSuccessStatusCode();

        using var defaultResp = await client.PostAsJsonAsync("/api/shops/default", new { shopId });
        defaultResp.EnsureSuccessStatusCode();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Verify Report.Viewed in shop audit_outbox (via migrator or scoped query).
        await using (var ownerConn = new NpgsqlConnection(factory.MigratorConnectionString))
        {
            await VerifyOwnerAuditRowsAsync(shopId, ownerConn);
        }

        await VerifyIdentityOutboxAsync(connectionString, userId, db);
    }

    private static async Task VerifyOwnerAuditRowsAsync(Guid shopId, NpgsqlConnection ownerConn)
    {
        await ownerConn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT payload FROM public.audit_outbox WHERE shop_id = @shop ORDER BY id;",
            ownerConn);
        cmd.Parameters.AddWithValue("shop", shopId);
        var shopPayloads = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            shopPayloads.Add(reader.GetString(0));
        }

        var reportEvent = Assert.Single(shopPayloads, p => p.Contains(AuditActions.ReportViewed, StringComparison.Ordinal));
        Assert.Contains("\"report\":\"ProfitLoss\"", reportEvent, StringComparison.Ordinal);
        Assert.DoesNotContain("SecretCustomerPhone", reportEvent, StringComparison.Ordinal);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    private static async Task VerifyIdentityOutboxAsync(
        string connectionString,
        Guid userId,
        ApplicationDbContext db)
#pragma warning restore CA1506
    {
        // Verify identity_audit_outbox rows exist before shipping.
        var pendingIdentity = await db.IdentityAuditOutboxEntries
            .AsNoTracking()
            .Where(e => e.UserId == userId)
            .OrderBy(e => e.Id)
            .ToListAsync();

        Assert.Contains(pendingIdentity, r => r.Payload.Contains(AuditActions.UserSignedIn, StringComparison.Ordinal));
        Assert.Contains(pendingIdentity, r => r.Payload.Contains(AuditActions.BillingDocumentDownloaded, StringComparison.Ordinal));
        Assert.Contains(pendingIdentity, r => r.Payload.Contains(AuditActions.PaymentConfirmationDownloaded, StringComparison.Ordinal));
        Assert.Contains(pendingIdentity, r => r.Payload.Contains(AuditActions.ShopSwitched, StringComparison.Ordinal));

        // 4. Ship identity_audit_outbox to Azurite under audit/accounts/{userId:N}/{yyyy}/{MM}/{dd}.ndjson.gz.
        var auditOptions = Microsoft.Extensions.Options.Options.Create(new AuditOptions
        {
            Provider = AuditOptions.AzureProvider,
            ConnectionString = connectionString,
            CreateIfNotExists = true,
            ContainerName = "audit",
            TableNamePrefix = "audit",
        });

        using var meter = new Meter("Integration.Audit.Slice5Shipper");
        var metrics = new AuditMetrics(meter);
        using var blobArchive = new AuditBlobArchive(auditOptions);
        var identityRepo = new IdentityAuditOutboxRepository(db);
        var identityStore = new PostgresIdentityAuditOutboxStore(db, identityRepo);
        var shipper = new IdentityAuditShipper(
            identityStore,
            blobArchive,
            auditOptions,
            metrics,
            NullLogger<IdentityAuditShipper>.Instance);

        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var shipped = await shipper.ShipPendingAsync(now, CancellationToken.None);
        Assert.Equal(pendingIdentity.Count, shipped);

        Assert.Empty(await db.IdentityAuditOutboxEntries.AsNoTracking().Where(e => e.UserId == userId).ToListAsync());

        var blobClient = new BlobServiceClient(connectionString)
            .GetBlobContainerClient("audit")
            .GetBlobClient(AuditBlobFormat.AccountBlobPath(userId, today));
        var download = await blobClient.DownloadStreamingAsync();
        await using var blobStream = download.Value.Content;
        var lines = AuditBlobFormat.DecompressGzipMembers(blobStream);

        Assert.Equal(pendingIdentity.Count, lines.Count);
        Assert.Contains(lines, l => l.Contains(AuditActions.BillingDocumentDownloaded, StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains(AuditActions.PaymentConfirmationDownloaded, StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains(AuditActions.ShopSwitched, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AccountScopedBillingDownload_FailsClosedWith503WhenIdentityOutboxWriterThrows()
    {
        await using var factory = new ApiWebApplicationFactory(
            fixture,
            configureTestServices: services =>
            {
                services.RemoveAll<IMerchantBillingDocuments>();
                services.AddScoped<IMerchantBillingDocuments, StubBillingDocuments>();
                services.RemoveAll<IIdentityAuditOutboxWriter>();
                services.AddScoped<IIdentityAuditOutboxWriter, FailingIdentityAuditOutboxWriter>();
            });
        await factory.InitializeAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (_, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "audit-s5-503");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.GetAsync(
            $"/api/billing/accounts/{Guid.NewGuid()}/orders/{Guid.NewGuid()}/billing-documents/{Guid.NewGuid()}/content");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(Errors.Audit.RecordingUnavailable.Code, body, StringComparison.Ordinal);
        Assert.DoesNotContain("simulated-identity-outbox-failure", body, StringComparison.Ordinal);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task AuthLifecycle_RecordsSignInSignOutPasswordChangeAndSessionRevocationWithoutPii()
#pragma warning restore CA1506
    {
        await using var factory = new ApiWebApplicationFactory(fixture);
        await factory.InitializeAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"audit-auth-{Guid.NewGuid():N}@example.com";
        const string initialPassword = "InitialSecret#Password1";
        const string updatedPassword = "UpdatedSecret#Password2";

        using var enrolled = await client.EnrollAsync(new
        {
            email,
            password = initialPassword,
            firstName = "Audit",
            lastName = "Tester",
        });
        enrolled.EnsureSuccessStatusCode();
        var enrolledJson = await enrolled.Content.ReadFromJsonAsync<JsonElement>();
        var enrollRefreshToken = enrolledJson.GetProperty("refreshToken").GetString()!;
        var enrollAccessToken = enrolledJson.GetProperty("accessToken").GetString()!;
        var userId = ExtractUserIdFromJwt(enrollAccessToken);

        // Sign out first session.
        using var signOutResp = await client.PostAsJsonAsync("/api/auth/token/revoke", new { refreshToken = enrollRefreshToken });
        Assert.Equal(HttpStatusCode.NoContent, signOutResp.StatusCode);

        // Sign in again with password.
        using var loginResp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { identifier = email, password = initialPassword });
        loginResp.EnsureSuccessStatusCode();
        var loginJson = await loginResp.Content.ReadFromJsonAsync<JsonElement>();
        var loginToken = loginJson.GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginToken);

        // Change password -> User.CredentialChanged.
        using var changePwResp = await client.PostAsJsonAsync(
            "/api/users/me/change-password",
            new { currentPassword = initialPassword, newPassword = updatedPassword });
        changePwResp.EnsureSuccessStatusCode();

        // Sign in with new password and revoke all sessions -> Session.Revoked.
        using var login2Resp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { identifier = email, password = updatedPassword });
        login2Resp.EnsureSuccessStatusCode();
        var login2Token = (await login2Resp.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login2Token);

        using var revokeAllResp = await client.PostAsync("/api/users/me/sessions/revoke-all", content: null);
        Assert.Equal(HttpStatusCode.NoContent, revokeAllResp.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = await db.IdentityAuditOutboxEntries
            .AsNoTracking()
            .Where(e => e.UserId == userId)
            .OrderBy(e => e.Id)
            .ToListAsync();

        Assert.Contains(rows, r => r.Payload.Contains(AuditActions.UserRegistered, StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Payload.Contains(AuditActions.UserSignedIn, StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Payload.Contains(AuditActions.UserSignedOut, StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Payload.Contains(AuditActions.UserCredentialChanged, StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Payload.Contains(AuditActions.SessionRevoked, StringComparison.Ordinal));

        Assert.All(rows, row =>
        {
            Assert.DoesNotContain(email, row.Payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(initialPassword, row.Payload, StringComparison.Ordinal);
            Assert.DoesNotContain(updatedPassword, row.Payload, StringComparison.Ordinal);
            Assert.DoesNotContain(enrollRefreshToken, row.Payload, StringComparison.Ordinal);
        });
    }

    private static Guid ExtractUserIdFromJwt(string token)
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        var sub = jwt.Claims.First(c => c.Type is "sub" or "nameid" or System.Security.Claims.ClaimTypes.NameIdentifier).Value;
        return Guid.Parse(sub);
    }

    private static async Task ExecuteNonQueryAsync(
        NpgsqlConnection connection,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var cmd = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<long> ExecuteScalarLongAsync(
        NpgsqlConnection connection,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var cmd = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task<List<string>> RunGrantCheckQueryAsync(NpgsqlConnection connection, string roleName)
    {
        await using var cmd = new NpgsqlCommand(
            """
            SELECT c.relname AS table_name
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public'
              AND c.relkind = 'r'
              AND c.relname <> '__EFMigrationsHistory'
              AND NOT (has_table_privilege(@role, c.oid, 'SELECT')
                   AND has_table_privilege(@role, c.oid, 'INSERT')
                   AND (CASE WHEN c.relname IN ('audit_outbox', 'identity_audit_outbox')
                             THEN NOT has_table_privilege(@role, c.oid, 'UPDATE')
                             ELSE has_table_privilege(@role, c.oid, 'UPDATE')
                        END)
                   AND has_table_privilege(@role, c.oid, 'DELETE'))
            ORDER BY c.relname;
            """,
            connection);
        cmd.Parameters.AddWithValue("role", roleName);

        var rows = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    private sealed class StubBillingDocuments : IMerchantBillingDocuments
    {
        public Task<ErrorOr<BillingDocumentListV1>> ListDocumentsAsync(
            MerchantBillingCaller caller,
            Guid account,
            Guid order,
            CancellationToken ct,
            int? beforeVersion = null) =>
            Task.FromResult<ErrorOr<BillingDocumentListV1>>(new BillingDocumentListV1(account, order, []));

        public Task<ErrorOr<MerchantBillingDocument>> DownloadDocumentAsync(
            MerchantBillingCaller caller,
            Guid account,
            Guid order,
            Guid version,
            CancellationToken ct) =>
            Task.FromResult<ErrorOr<MerchantBillingDocument>>(
                new MerchantBillingDocument(Encoding.UTF8.GetBytes("%PDF-1.4"), "invoice.pdf"));
    }

    private sealed class StubPaymentConfirmations : IMerchantPaymentConfirmations
    {
        public Task<ErrorOr<PaymentConfirmationV1[]>> ListConfirmationsAsync(
            MerchantBillingCaller caller,
            Guid account,
            Guid order,
            Guid? after,
            CancellationToken ct) =>
            Task.FromResult<ErrorOr<PaymentConfirmationV1[]>>([]);

        public Task<ErrorOr<MerchantBillingDocument>> DownloadConfirmationAsync(
            MerchantBillingCaller caller,
            Guid account,
            Guid order,
            Guid id,
            CancellationToken ct) =>
            Task.FromResult<ErrorOr<MerchantBillingDocument>>(
                new MerchantBillingDocument(Encoding.UTF8.GetBytes("%PDF-1.4"), "receipt.pdf"));
    }

    private sealed class FailingIdentityAuditOutboxWriter : IIdentityAuditOutboxWriter
    {
        public Task WriteAsync(SerializedIdentityAuditEvent auditEvent, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("simulated-identity-outbox-failure");
    }
}
