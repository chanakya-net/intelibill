using System.Diagnostics.Metrics;
using System.Text;
using System.Text.Json;
using Intelibill.Api.Filters.Audit;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Events;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Data.Audit;
using Intelibill.Infrastructure.Data.Interceptors;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Repositories;
using Intelibill.Infrastructure.Services.Audit;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Intelibill.Api.Unit.Tests.Infrastructure;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed class AuditSlice5Tests : IDisposable
#pragma warning restore CA1506
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid AccountId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid OrderId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid DocumentId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private readonly Meter _meter = new("Test.Audit.Slice5");
    private readonly AuditMetrics _metrics;

    public AuditSlice5Tests()
    {
        _metrics = new AuditMetrics(_meter);
    }

    public void Dispose() => _meter.Dispose();

    [Fact]
    public async Task AuditedReadFilter_RecordsReportViewedWithSafeNonPersonalContextOnly()
    {
        var auditContext = CreateAuditContext(ShopId, UserId, "Owner");
        var shopWriter = Substitute.For<IAuditOutboxWriter>();
        var identityWriter = Substitute.For<IIdentityAuditOutboxWriter>();
        SerializedAuditEvent? captured = null;
        shopWriter.WriteAsync(Arg.Do<SerializedAuditEvent>(e => captured = e), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var sut = CreateFilter(auditContext, shopWriter, identityWriter);
        var attr = new AuditedReadAttribute(AuditActions.ReportViewed, "Report") { ReportKind = "ProfitLoss" };
        var context = CreateContext(
            new OkObjectResult(new { netProfit = 500m }),
            [attr],
            queryString: "?from=2026-12-01&to=2026-12-08&search=PersonalCustomerName9876543210");

        var nextCalled = false;
        await sut.OnResultExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult(CreateExecutedContext(context));
        });

        Assert.True(nextCalled);
        Assert.NotNull(captured);
        Assert.Equal(ShopId, captured.ShopId);
        await identityWriter.DidNotReceiveWithAnyArgs().WriteAsync(default!, default);

        using var doc = JsonDocument.Parse(captured.PayloadJson);
        Assert.Equal(AuditActions.ReportViewed, doc.RootElement.GetProperty("action").GetString());
        Assert.Equal("Read", doc.RootElement.GetProperty("category").GetString());
        var eventContext = doc.RootElement.GetProperty("context");
        Assert.Equal("ProfitLoss", eventContext.GetProperty("report").GetString());
        Assert.Equal("2026-12-01", eventContext.GetProperty("from").GetString());
        Assert.Equal("2026-12-08", eventContext.GetProperty("to").GetString());
        Assert.DoesNotContain("PersonalCustomerName", captured.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("9876543210", captured.PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AuditedReadFilter_SkipsNon2xxReportResults()
    {
        var auditContext = CreateAuditContext(ShopId, UserId, "Owner");
        var shopWriter = Substitute.For<IAuditOutboxWriter>();
        var identityWriter = Substitute.For<IIdentityAuditOutboxWriter>();
        var sut = CreateFilter(auditContext, shopWriter, identityWriter);
        var attr = new AuditedReadAttribute(AuditActions.ReportViewed, "Report") { ReportKind = "Gstr1Summary" };
        var context = CreateContext(new BadRequestObjectResult("invalid period"), [attr]);

        var nextCalled = false;
        await sut.OnResultExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult(CreateExecutedContext(context));
        });

        Assert.True(nextCalled);
        await shopWriter.DidNotReceiveWithAnyArgs().WriteAsync(default!, default);
    }

    [Fact]
    public async Task AuditedReadFilter_RecordsAccountScopedBillingDownloadWithoutActiveShop()
    {
        var auditContext = CreateAuditContext(activeShopId: null, userId: UserId, role: null);
        var shopWriter = Substitute.For<IAuditOutboxWriter>();
        var identityWriter = Substitute.For<IIdentityAuditOutboxWriter>();
        SerializedIdentityAuditEvent? captured = null;
        identityWriter.WriteAsync(Arg.Do<SerializedIdentityAuditEvent>(e => captured = e), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var sut = CreateFilter(auditContext, shopWriter, identityWriter);
        var attr = new AuditedReadAttribute(AuditActions.BillingDocumentDownloaded, "BillingDocument")
        {
            EntityIdRouteKey = "versionId",
            Scope = AuditReadScope.Account,
        };
        var routeValues = new RouteValueDictionary
        {
            ["accountId"] = AccountId.ToString("D"),
            ["orderId"] = OrderId.ToString("D"),
            ["versionId"] = DocumentId.ToString("D"),
        };
        var fileResult = new FileContentResult(Encoding.UTF8.GetBytes("%PDF-1.4"), "application/pdf");
        var context = CreateContext(fileResult, [attr], routeValues);

        var nextCalled = false;
        await sut.OnResultExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult(CreateExecutedContext(context));
        });

        Assert.True(nextCalled);
        Assert.NotNull(captured);
        Assert.Equal(UserId, captured.UserId);
        await shopWriter.DidNotReceiveWithAnyArgs().WriteAsync(default!, default);

        using var doc = JsonDocument.Parse(captured.PayloadJson);
        Assert.Equal(AuditActions.BillingDocumentDownloaded, doc.RootElement.GetProperty("action").GetString());
        Assert.Equal(UserId.ToString("D"), doc.RootElement.GetProperty("userId").GetString());
        Assert.False(doc.RootElement.TryGetProperty("shopId", out _));
        Assert.Equal(DocumentId.ToString("D"), doc.RootElement.GetProperty("entity").GetProperty("id").GetString());
        var ctx = doc.RootElement.GetProperty("context");
        Assert.Equal(AccountId.ToString("D"), ctx.GetProperty("accountId").GetString());
        Assert.Equal(OrderId.ToString("D"), ctx.GetProperty("orderId").GetString());
    }

    [Fact]
    public async Task AuditedReadFilter_FailsClosedWith503AndDisposesStreamWhenAccountDownloadWriteFails()
    {
        var auditContext = CreateAuditContext(activeShopId: null, userId: UserId, role: null);
        var shopWriter = Substitute.For<IAuditOutboxWriter>();
        var identityWriter = Substitute.For<IIdentityAuditOutboxWriter>();
        identityWriter.WriteAsync(Arg.Any<SerializedIdentityAuditEvent>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException("identity outbox unavailable")));

        var sut = CreateFilter(auditContext, shopWriter, identityWriter);
        var stream = new TrackingMemoryStream(Encoding.UTF8.GetBytes("pdf-bytes"));
        var attr = new AuditedReadAttribute(AuditActions.PaymentConfirmationDownloaded, "PaymentConfirmation")
        {
            EntityIdRouteKey = "id",
            Scope = AuditReadScope.Account,
        };
        var context = CreateContext(new FileStreamResult(stream, "application/pdf"), [attr]);

        IActionResult? finalResult = null;
        await sut.OnResultExecutionAsync(context, () =>
        {
            finalResult = context.Result;
            return Task.FromResult(CreateExecutedContext(context));
        });

        Assert.True(stream.WasDisposed);
        var objectResult = Assert.IsType<ObjectResult>(finalResult);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, objectResult.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(Errors.Audit.RecordingUnavailable.Code, problem.Title);
    }

    [Fact]
    public async Task IdentityAuditShipper_AppendsToAccountBlobPathAndRetainsRowsOnBlobFailure()
    {
        var day = new DateOnly(2026, 12, 8);
        Assert.Equal(
            $"accounts/{UserId:N}/2026/12/08.ndjson.gz",
            AuditBlobFormat.AccountBlobPath(UserId, day));

        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var items = new List<IdentityAuditOutboxItem>
        {
            new(1, Guid.CreateVersion7(now), UserId, now, "{\"action\":\"Shop.Switched\"}"),
            new(2, Guid.CreateVersion7(now), UserId, now, "{\"action\":\"User.SignedIn\"}"),
        };

        var store = new FakeIdentityAuditOutboxStore(UserId, now, items);
        var archive = Substitute.For<IIdentityAuditArchive>();

        var options = Microsoft.Extensions.Options.Options.Create(
            new AuditOptions { MaxBatchEvents = 50, MaxBatchesPerShopPerRun = 5 });
        var sut = new IdentityAuditShipper(store, archive, options, _metrics, NullLogger<IdentityAuditShipper>.Instance);

        var shipped = await sut.ShipPendingAsync(now, CancellationToken.None);

        Assert.Equal(2, shipped);
        await archive.Received(1).AppendAccountAsync(
            UserId,
            day,
            Arg.Is<IReadOnlyList<IdentityAuditOutboxItem>>(list => list.Count == 2),
            Arg.Any<CancellationToken>());
        var deletedBatch = Assert.Single(store.DeletedBatches);
        Assert.Equal(new long[] { 1, 2 }, deletedBatch);

        // When Blob append fails, rows MUST NOT be deleted.
        store.DeletedBatches.Clear();
        archive.ClearReceivedCalls();
        archive.AppendAccountAsync(UserId, day, Arg.Any<IReadOnlyList<IdentityAuditOutboxItem>>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException("blob down")));

        var shippedOnFailure = await sut.ShipPendingAsync(now, CancellationToken.None);
        Assert.Equal(0, shippedOnFailure);
        Assert.Empty(store.DeletedBatches);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task IdentityAuditCapture_MapsDomainEventsWithoutPiiOrResetLinksAndWritesStagedEvents()
#pragma warning restore CA1506
    {
        var services = new ServiceCollection();
        services.AddAuditCapture();
        await using var provider = services.BuildServiceProvider();

        var manifest = provider.GetRequiredService<AuditManifest>();
        var actionMap = provider.GetRequiredService<AuditActionMap>();
        var classifier = provider.GetRequiredService<IAuditFieldClassifier>();
        var buffer = new AuditStagingBuffer();
        var auditContext = CreateAuditContext(null, UserId, null);

        var interceptor = new AuditCaptureInterceptor(
            auditContext,
            buffer,
            new AuditEventWriter(fieldClassifier: classifier),
            TimeProvider.System,
            manifest,
            actionMap);

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"audit-slice5-{Guid.NewGuid():N}")
            .AddInterceptors(interceptor)
            .Options;

        await using var context = new ApplicationDbContext(options, auditStagingBuffer: buffer);

        // Domain event mapping: UserRegisteredEvent & PasswordResetRequestedEvent carry sensitive values on the event,
        // but IdentityAuditActionMapProvider must strip email and resetLink completely.
        var user = User.CreateWithEmail("secret@example.com", "hashed-pw", "Asha", "Rao");
        context.Users.Add(user);

        // Also directly verify PasswordResetRequestedEvent mapping strips email and ResetLink.
        var resetMapped = Assert.Single(actionMap.MapIdentity(
            new PasswordResetRequestedEvent(user.Id, "secret@example.com", "https://reset.example/secret-token-123")));
        buffer.Stage(resetMapped);

        buffer.Stage(new StagedIdentityAuditEvent(
            user.Id,
            AuditActions.ShopSwitched,
            AuditCategory.Access,
            new AuditEntityRef("AuthSession", Guid.NewGuid().ToString("D")),
            Summary: new Dictionary<string, string?> { ["targetShopId"] = ShopId.ToString("D") },
            ActorOverride: new AuditActor(AuditActorKind.User, user.Id, "Owner", null)));

        await context.SaveChangesAsync();

        var rows = await context.IdentityAuditOutboxEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(3, rows.Count);
        Assert.Contains(rows, r => r.Payload.Contains(AuditActions.UserRegistered, StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Payload.Contains(AuditActions.UserPasswordResetRequested, StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Payload.Contains(AuditActions.ShopSwitched, StringComparison.Ordinal));
        Assert.All(rows, r =>
        {
            Assert.Equal(user.Id, r.UserId);
            Assert.DoesNotContain("secret@example.com", r.Payload, StringComparison.Ordinal);
            Assert.DoesNotContain("secret-token-123", r.Payload, StringComparison.Ordinal);
            Assert.DoesNotContain("hashed-pw", r.Payload, StringComparison.Ordinal);
        });
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task LicensingCallbacks_RecordEntitlementAppliedAndEnforcementActivatedWithServiceActor()
#pragma warning restore CA1506
    {
        var actorScope = new AuditActorScope();
        var buffer = new AuditStagingBuffer();
        var session = Substitute.For<Intelibill.Application.Common.Interfaces.ICurrentSessionContext>();
        var httpAccessor = Substitute.For<IHttpContextAccessor>();
        var auditContext = new Intelibill.Api.Services.Audit.HttpAuditContext(session, httpAccessor, actorScope);
        var interceptor = new AuditCaptureInterceptor(
            auditContext,
            buffer,
            new AuditEventWriter(fieldClassifier: new LogEventRedactorFieldClassifier()),
            TimeProvider.System);

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"audit-slice5-lic-{Guid.NewGuid():N}")
            .AddInterceptors(interceptor)
            .Options;

        await using var context = new ApplicationDbContext(options, auditStagingBuffer: buffer);

        using (actorScope.UseService("licensing"))
        {
            buffer.Stage(new StagedAuditEvent(
                ShopId,
                AuditActions.EntitlementApplied,
                AuditCategory.Fact,
                new AuditEntityRef("ShopLicenseState", ShopId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["accountId"] = AccountId.ToString("D"),
                    ["outcome"] = "Applied",
                    ["state"] = "Active",
                }));
            buffer.Stage(new StagedAuditEvent(
                ShopId,
                AuditActions.ShopEnforcementActivated,
                AuditCategory.Settings,
                new AuditEntityRef("ShopLicenseState", ShopId.ToString("D")),
                Summary: new Dictionary<string, string?>
                {
                    ["accountId"] = AccountId.ToString("D"),
                    ["trigger"] = "EntitlementSnapshot",
                }));

            await context.SaveChangesAsync();
        }

        var rows = await context.AuditOutboxEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(2, rows.Count);

        using var entitlementDoc = JsonDocument.Parse(rows[0].Payload);
        Assert.Equal(AuditActions.EntitlementApplied, entitlementDoc.RootElement.GetProperty("action").GetString());
        Assert.Equal("Service", entitlementDoc.RootElement.GetProperty("actor").GetProperty("kind").GetString());
        Assert.Equal("licensing", entitlementDoc.RootElement.GetProperty("actor").GetProperty("role").GetString());

        using var activationDoc = JsonDocument.Parse(rows[1].Payload);
        Assert.Equal(AuditActions.ShopEnforcementActivated, activationDoc.RootElement.GetProperty("action").GetString());
        Assert.Equal("Service", activationDoc.RootElement.GetProperty("actor").GetProperty("kind").GetString());
        Assert.Equal("licensing", activationDoc.RootElement.GetProperty("actor").GetProperty("role").GetString());
    }

    [Fact]
    public void AuditRegistration_RespectsDisabledProviderForIdentityShipper()
    {
        var disabledConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Audit:Provider"] = AuditOptions.DisabledProvider })
            .Build();
        var disabledServices = new ServiceCollection();
        disabledServices.AddAuditTrail(disabledConfig);

        Assert.DoesNotContain(disabledServices, d => d.ServiceType == typeof(IdentityAuditShipper));
        Assert.DoesNotContain(disabledServices, d => d.ImplementationType == typeof(AuditShipperWorker));
        Assert.Contains(disabledServices, d => d.ServiceType == typeof(IIdentityAuditOutboxWriter));

        var azureConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Audit:Provider"] = AuditOptions.AzureProvider,
                ["Audit:BlobServiceUri"] = "https://example.blob.core.windows.net",
                ["Audit:TableServiceUri"] = "https://example.table.core.windows.net",
            })
            .Build();
        var azureServices = new ServiceCollection();
        azureServices.AddAuditTrail(azureConfig);

        Assert.Contains(azureServices, d => d.ServiceType == typeof(IdentityAuditShipper));
        Assert.Contains(azureServices, d => d.ServiceType == typeof(IIdentityAuditArchive));
        Assert.Contains(azureServices, d =>
            d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(AuditShipperWorker));
    }

    private AuditedReadFilter CreateFilter(
        IAuditContext auditContext,
        IAuditOutboxWriter shopWriter,
        IIdentityAuditOutboxWriter identityWriter) =>
        new(
            auditContext,
            shopWriter,
            identityWriter,
            new AuditEventWriter(_metrics, new LogEventRedactorFieldClassifier()),
            TimeProvider.System,
            _metrics,
            NullLogger<AuditedReadFilter>.Instance);

    private static IAuditContext CreateAuditContext(Guid? activeShopId, Guid? userId, string? role)
    {
        var context = Substitute.For<IAuditContext>();
        context.ActiveShopId.Returns(activeShopId);
        context.UserId.Returns(userId);
        context.ActorKind.Returns(AuditActorKind.User);
        context.Role.Returns(role);
        context.ResolveActor(Arg.Any<AuditActor?>())
            .Returns(call => call.ArgAt<AuditActor?>(0)
                ?? new AuditActor(AuditActorKind.User, userId, role, null));
        return context;
    }

    private static ResultExecutingContext CreateContext(
        IActionResult result,
        IList<object> endpointMetadata,
        RouteValueDictionary? routeValues = null,
        string? queryString = null)
    {
        var httpContext = new DefaultHttpContext();
        if (!string.IsNullOrEmpty(queryString))
        {
            httpContext.Request.QueryString = new QueryString(queryString);
        }

        var actionDescriptor = new ActionDescriptor
        {
            DisplayName = "Slice5TestController.Action",
            EndpointMetadata = endpointMetadata,
        };
        var routeData = new RouteData(routeValues ?? []);
        var actionContext = new ActionContext(httpContext, routeData, actionDescriptor);
        return new ResultExecutingContext(actionContext, [], result, controller: new object());
    }

    private static ResultExecutedContext CreateExecutedContext(ResultExecutingContext context) =>
        new(context, [], context.Result, context.Controller);

    private sealed class TrackingMemoryStream(byte[] data) : MemoryStream(data)
    {
        public bool WasDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync()
        {
            WasDisposed = true;
            return base.DisposeAsync();
        }
    }

    private sealed class FakeIdentityAuditOutboxStore(
        Guid userId,
        DateTimeOffset oldest,
        IReadOnlyList<IdentityAuditOutboxItem> items) : IIdentityAuditOutboxStore
    {
        public List<long[]> DeletedBatches { get; } = [];

        public Task<IReadOnlyList<PendingIdentityAuditUser>> ReadPendingUserPageAsync(
            Guid afterUserId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PendingIdentityAuditUser>>(
                afterUserId == Guid.Empty ? [new PendingIdentityAuditUser(userId, oldest)] : []);

        public Task<IReadOnlyList<IdentityAuditOutboxItem>> ReadBatchAsync(
            Guid requestedUserId,
            int maxBatchEvents,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<IdentityAuditOutboxItem>>(
                requestedUserId == userId ? items.Take(maxBatchEvents).ToArray() : []);

        public Task DeleteShippedAsync(
            Guid requestedUserId,
            IReadOnlyCollection<long> ids,
            CancellationToken cancellationToken)
        {
            DeletedBatches.Add([.. ids]);
            return Task.CompletedTask;
        }
    }
}
