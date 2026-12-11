using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using ErrorOr;
using Intelibill.Api.Filters.Audit;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Infrastructure.Billing;
using Intelibill.Infrastructure.Services.RateLimiting;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Intelibill.Integration.Tests;

public sealed partial class ProtectedHistoryAccessLicensingTests
{
    /// <summary>The merchant's signed service receivers: licensing calls them, never a merchant user.</summary>
    private static readonly string[] SignedReceiverPaths =
    [
        "/internal/licensing/v1/capacity-reductions/consume",
        "/internal/licensing/v1/capacity-reductions/manifest",
        "/internal/licensing/v1/capacity-reductions/reserve",
        "/internal/licensing/v1/capacity-reservations/consume",
        "/internal/licensing/v1/capacity-reservations/reserve",
        "/internal/licensing/v1/coverage-replacement-exceptions/abort",
        "/internal/licensing/v1/coverage-replacement-exceptions/consume",
        "/internal/licensing/v1/coverage-replacement-exceptions/prepare",
        "/internal/licensing/v1/coverage-transfers/apply",
        "/internal/licensing/v1/coverage-transfers/check-shop-authority",
        "/internal/licensing/v1/entitlements",
        "/internal/merchant/v1/capacity-reductions/observe",
        "/internal/merchant/v1/closures/validate",
        "/internal/merchant/v1/licensing/notice-recipients",
    ];

    /// <summary>
    /// A suspended owner's bearer token sent to a signed receiver is not the service's proof, so the receiver refuses it
    /// itself: the call spends none of the owner's rate budget, is not refused for the suspension and records no read.
    /// </summary>
    [Fact]
    public async Task Signed_receivers_answer_a_suspended_owner_without_charging_refusing_or_auditing_them()
    {
        using var key = RSA.Create(2048);
        using var host = CreateHost(key, services =>
        {
            services.RemoveAll<IAtomicRateLimitStore>();
            services.AddSingleton<IAtomicRateLimitStore, PostgresRateLimitStore>();
        });
        await host.InitializeAsync();
        using var client = CreateClient(host);
        using var delivery = CreateClient(host);
        var shop = await CreateShopAsync(client);
        var grant = await BindAsync(shop);
        await DeliverAsync(delivery, key, grant);
        await EnforceAsync(shop);
        var sale = await CreateSaleAsync(client);
        await DeliverAsync(delivery, key, grant with
        {
            EventId = Guid.NewGuid(),
            Account = grant.Account! with { Revision = 2, Restriction = "Security" },
        });
        await AssertSecurityDenialAsync(client, $"/api/sales/{sale:D}");
        var buckets = await ReadRowsAsync(host, "SELECT policy_id || ' ' || bucket_key FROM rate_limit_buckets");
        // The owner's own calls are charged to the shared store, so a charged receiver would show here too.
        Assert.Contains(buckets, row => row.StartsWith("req:POST api/shops ", StringComparison.Ordinal));
        var audits = await ReadRowsAsync(host,
            "SELECT event_id::text FROM audit_outbox UNION ALL SELECT event_id::text FROM identity_audit_outbox");

        foreach (var path in SignedReceiverPaths)
        {
            await AssertRefusedByReceiverAsync(client, path);
        }

        var after = await ReadRowsAsync(host, "SELECT policy_id || ' ' || bucket_key FROM rate_limit_buckets");
        Assert.Equal(buckets.Order(), after.Order());
        Assert.DoesNotContain(after, row => row.Contains("internal/", StringComparison.Ordinal));
        Assert.Equal(audits.Order(), (await ReadRowsAsync(host,
            "SELECT event_id::text FROM audit_outbox UNION ALL SELECT event_id::text FROM identity_audit_outbox")).Order());
        AssertSignedReceiverMetadata(host);
    }

    /// <summary>
    /// A bound parameter or property makes MVC build its value providers before the action, and the form provider reads
    /// a form body then: a signed receiver must read nothing before its bounded raw-body read and proof check.
    /// </summary>
    [Fact]
    public async Task Signed_receiver_actions_bind_nothing_before_the_raw_body_read()
    {
        using var key = RSA.Create(2048);
        using var host = CreateHost(key);
        await host.InitializeAsync();
        var actions = host.Services.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items
            .OfType<ControllerActionDescriptor>()
            .ToArray();
        var receivers = actions
            .Where(action => ("/" + action.AttributeRouteInfo?.Template?.TrimStart('/')).StartsWith("/internal/", StringComparison.Ordinal))
            .Select(action => action.ControllerTypeInfo)
            .ToHashSet();

        var receiverActions = actions.Where(action => receivers.Contains(action.ControllerTypeInfo)).ToArray();

        Assert.Equal(SignedReceiverPaths.Length, receiverActions.Length);
        foreach (var action in receiverActions)
        {
            Assert.True(action.Parameters.Count == 0 && action.BoundProperties.Count == 0,
                $"{action.DisplayName} binds {action.Parameters.Count} parameters and {action.BoundProperties.Count} properties.");
        }
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    /// <summary>
    /// Licensing reads a changed closure review by its 409 status, problem+json content type and code. The writer goes
    /// around MVC's problem details service, which would send an empty body for a controller without [ApiController].
    /// </summary>
    [Fact]
    public async Task Closure_validation_answers_a_changed_review_with_the_problem_licensing_reads()
#pragma warning restore CA1506
    {
        using var key = RSA.Create(2048);
        using var host = CreateHost(key, services =>
        {
            services.RemoveAll<IMerchantClosureValidationReceiver>();
            services.AddScoped<IMerchantClosureValidationReceiver, ChangedClosureReview>();
        });
        await host.InitializeAsync();
        using var client = CreateClient(host);
        const string path = ShopClosuresV1.ValidationPath;
        var request = new ClosureValidationV1(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), _clock.Now.AddMinutes(5),
            new string('0', 64), [], null, false);
        var body = JsonSerializer.SerializeToUtf8Bytes(request, EntitlementSnapshotsV1.Json);
        var token = await SignedServiceAssertion.SignAsync(SignedServiceAssertion.LicensingDelivery, "protected-history-access-source",
            path, body, _clock,
            (input, _) => ValueTask.FromResult(key.SignData(input, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)), Ct);

        using var response = await LeasedHttpDeliveryPump.PostAsync(client, client.BaseAddress!, path, body, token, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.False(response.Headers.Contains(ShopClosuresV1.ProofHeader));
        var text = await response.Content.ReadAsStringAsync(Ct);
        using var problem = JsonDocument.Parse(text);
        Assert.Equal(ShopClosuresV1.ReviewChangedCode, problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(
            """{"type":"https:""" +
            """//tools.ietf.org/html/rfc9110#section-15.5.10","title":"Conflict","status":409,"code":"Closure.ReviewChanged"}""",
            text);
    }

    private static async Task AssertRefusedByReceiverAsync(HttpClient client, string path)
    {
        // Three calls, so a receiver charged to the owner's budget would show a falling remainder.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var content = new ByteArrayContent("{\"schemaVersion\":1}"u8.ToArray());
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var response = await client.PostAsync(path, content, Ct);
            Assert.True(HttpStatusCode.Unauthorized == response.StatusCode, $"{path} answered {(int)response.StatusCode}.");
            Assert.DoesNotContain(response.Headers, header => header.Key.StartsWith("X-RateLimit-", StringComparison.Ordinal));
        }
    }

    private static void AssertSignedReceiverMetadata(ApiWebApplicationFactory host)
    {
        var endpoints = host.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => RouteOf(endpoint).StartsWith("/internal/", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(SignedReceiverPaths.Order(), endpoints.Select(RouteOf).Order());
        foreach (var endpoint in endpoints)
        {
            var actions = endpoint.Metadata.OfType<LicenceActionAttribute>().ToArray();
            Assert.Equal(LicenceAction.InternalService, Assert.Single(actions).Action);
            Assert.NotNull(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
            Assert.Null(endpoint.Metadata.GetMetadata<AuditedReadAttribute>());
        }
    }

    // MVC keeps an absolute attribute route without its leading slash; a mapped route keeps it.
    private static string RouteOf(RouteEndpoint endpoint) => "/" + endpoint.RoutePattern.RawText?.TrimStart('/');

    private static async Task<List<string>> ReadRowsAsync(ApiWebApplicationFactory host, string sql)
    {
        await using var connection = new NpgsqlConnection(host.MigratorConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var rows = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    private sealed class ChangedClosureReview : IMerchantClosureValidationReceiver
    {
        public Task<ErrorOr<ClosureValidatedV1>> ValidateAsync(
            ClosureValidationV1 request,
            VerifiedServiceAssertion proof,
            CancellationToken ct) =>
            Task.FromResult<ErrorOr<ClosureValidatedV1>>(
                Error.Conflict(ShopClosuresV1.ReviewChangedCode, "The closure review changed."));
    }
}
