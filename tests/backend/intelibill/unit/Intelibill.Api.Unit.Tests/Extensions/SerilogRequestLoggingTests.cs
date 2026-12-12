using Intelibill.Api.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Serilog.AspNetCore;
using Serilog.Events;

namespace Intelibill.Api.Unit.Tests.Extensions;

public class SerilogRequestLoggingTests
{
    [Fact]
    public void CallerCancellation_IsNotAnErrorRequest()
    {
        using var aborted = new CancellationTokenSource();
        aborted.Cancel();
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpRequestLifetimeFeature>(new HttpRequestLifetimeFeature { RequestAborted = aborted.Token });

        var level = LevelFor(context, new OperationCanceledException(aborted.Token));

        Assert.Equal(LogEventLevel.Information, level);
    }

    [Fact]
    public void ExceptionWhileTheCallerIsConnected_IsAnErrorRequest()
    {
        var level = LevelFor(new DefaultHttpContext(), new InvalidOperationException("boom"));

        Assert.Equal(LogEventLevel.Error, level);
    }

    [Theory]
    [InlineData("/health/live", 200, LogEventLevel.Debug)]
    [InlineData("/health/ready", 200, LogEventLevel.Debug)]
    [InlineData("/health/ready", 307, LogEventLevel.Information)]
    [InlineData("/health/unknown", 404, LogEventLevel.Warning)]
    [InlineData("/health/ready", 503, LogEventLevel.Error)]
    [InlineData("/healthcare", 200, LogEventLevel.Information)]
    public void OnlySuccessfulHealthChecksAreDemoted(string path, int status, LogEventLevel expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Response.StatusCode = status;

        Assert.Equal(expected, LevelFor(context, null));
    }

    [Fact]
    public void ProbeFailureWithDefaultStatusIsAnError()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/health/ready";

        Assert.Equal(LogEventLevel.Error, LevelFor(context, new InvalidOperationException()));
    }

    private static LogEventLevel LevelFor(HttpContext context, Exception? exception)
    {
        var options = new RequestLoggingOptions();
        SerilogExtensions.RequestLoggingOptions(options);
        return options.GetLevel(context, 1, exception);
    }
}
