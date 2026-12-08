using System.Diagnostics.Metrics;
using System.Text;
using Intelibill.Api.Filters.Audit;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Infrastructure.Services.Audit;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Intelibill.Api.Unit.Tests.Filters;

public sealed class AuditedReadFilterTests : IDisposable
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly Meter _meter = new("Test.Audit.ReadFilter");
    private readonly IAuditContext _auditContext = Substitute.For<IAuditContext>();
    private readonly IAuditOutboxWriter _outboxWriter = Substitute.For<IAuditOutboxWriter>();
    private readonly IIdentityAuditOutboxWriter _identityOutboxWriter = Substitute.For<IIdentityAuditOutboxWriter>();
    private readonly AuditMetrics _metrics;

    public AuditedReadFilterTests()
    {
        _metrics = new AuditMetrics(_meter);
        _auditContext.ActiveShopId.Returns(ShopId);
        _auditContext.UserId.Returns(UserId);
        _auditContext.ActorKind.Returns(AuditActorKind.User);
        _auditContext.Role.Returns("Owner");
        _auditContext.ResolveActor(Arg.Any<AuditActor?>())
            .Returns(new AuditActor(AuditActorKind.User, UserId, "Owner", null));
    }

    public void Dispose() => _meter.Dispose();

    [Fact]
    public async Task OnResultExecution_PassesNonFileResultsWithoutWriting()
    {
        var sut = CreateSut();
        var context = CreateContext(new OkObjectResult("ok"), []);
        var nextCalled = false;

        await sut.OnResultExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult(CreateExecutedContext(context));
        });

        Assert.True(nextCalled);
        await _outboxWriter.DidNotReceive().WriteAsync(Arg.Any<SerializedAuditEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnResultExecution_PassesNotAuditedReadWithoutWriting()
    {
        var sut = CreateSut();
        var fileResult = new FileContentResult(Encoding.UTF8.GetBytes("labels"), "application/pdf");
        var context = CreateContext(fileResult, [new NotAuditedReadAttribute("Non-sensitive print")]);
        var nextCalled = false;

        await sut.OnResultExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult(CreateExecutedContext(context));
        });

        Assert.True(nextCalled);
        await _outboxWriter.DidNotReceive().WriteAsync(Arg.Any<SerializedAuditEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnResultExecution_RecordsExactlyOneEventForAuditedDownloadBeforeServing()
    {
        var sut = CreateSut();
        var jobId = Guid.NewGuid();
        var fileResult = new FileContentResult(Encoding.UTF8.GetBytes("data"), "application/json");
        var attr = new AuditedReadAttribute(AuditActions.ExportJobFileDownloaded, "ExportJob")
        {
            EntityIdRouteKey = "id",
            ExportKind = "ExportJob",
        };
        var context = CreateContext(fileResult, [attr], new RouteValueDictionary { ["id"] = jobId.ToString("D") });

        SerializedAuditEvent? captured = null;
        _outboxWriter.WriteAsync(Arg.Do<SerializedAuditEvent>(e => captured = e), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var nextCalled = false;
        await sut.OnResultExecutionAsync(context, () =>
        {
            nextCalled = true;
            Assert.NotNull(captured);
            return Task.FromResult(CreateExecutedContext(context));
        });

        Assert.True(nextCalled);
        Assert.NotNull(captured);
        Assert.Equal(ShopId, captured.ShopId);
        Assert.Contains(AuditActions.ExportJobFileDownloaded, captured.PayloadJson, StringComparison.Ordinal);
        Assert.Contains(jobId.ToString("D"), captured.PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnResultExecution_FailsClosedWith503AndDisposesStreamWhenOutboxWriteFails()
    {
        var sut = CreateSut();
        var stream = new TrackingMemoryStream(Encoding.UTF8.GetBytes("secret-export"));
        var fileResult = new FileStreamResult(stream, "application/octet-stream");
        var attr = new AuditedReadAttribute(AuditActions.ExportJobFileDownloaded, "ExportJob");
        var context = CreateContext(fileResult, [attr]);

        _outboxWriter.WriteAsync(Arg.Any<SerializedAuditEvent>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new InvalidOperationException("DB down")));

        var nextCalled = false;
        IActionResult? executedResult = null;
        await sut.OnResultExecutionAsync(context, () =>
        {
            nextCalled = true;
            executedResult = context.Result;
            Assert.True(stream.WasDisposed);
            return Task.FromResult(CreateExecutedContext(context));
        });

        Assert.True(nextCalled);
        Assert.True(stream.WasDisposed);
        var objectResult = Assert.IsType<ObjectResult>(executedResult);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, objectResult.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(Errors.Audit.RecordingUnavailable.Code, problem.Title);
    }

    [Fact]
    public async Task OnResultExecution_RefusesUnmarkedFileResultAndDisposesStream()
    {
        var sut = CreateSut();
        var stream = new TrackingMemoryStream(Encoding.UTF8.GetBytes("unmarked"));
        var fileResult = new FileStreamResult(stream, "application/pdf");
        var context = CreateContext(fileResult, []);

        var nextCalled = false;
        IActionResult? executedResult = null;
        await sut.OnResultExecutionAsync(context, () =>
        {
            nextCalled = true;
            executedResult = context.Result;
            Assert.True(stream.WasDisposed);
            return Task.FromResult(CreateExecutedContext(context));
        });

        Assert.True(nextCalled);
        Assert.True(stream.WasDisposed);
        var objectResult = Assert.IsType<ObjectResult>(executedResult);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, objectResult.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(Errors.Audit.RecordingUnavailable.Code, problem.Title);
    }

    private AuditedReadFilter CreateSut() => new(
        _auditContext,
        _outboxWriter,
        _identityOutboxWriter,
        new AuditEventWriter(_metrics),
        TimeProvider.System,
        _metrics,
        NullLogger<AuditedReadFilter>.Instance);

    private static ResultExecutingContext CreateContext(
        IActionResult result,
        IList<object> endpointMetadata,
        RouteValueDictionary? routeValues = null)
    {
        var httpContext = new DefaultHttpContext();
        var actionDescriptor = new ActionDescriptor
        {
            DisplayName = "TestController.Download",
            EndpointMetadata = endpointMetadata,
        };
        var routeData = new RouteData(routeValues ?? new RouteValueDictionary());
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
}
