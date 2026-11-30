using System.Diagnostics;
using Intelibill.Shared.Web.Observability;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Observability;

public class SafeSpanProcessorTests
{
    private const string Sentinel = "invalid input syntax for type uuid: \"span-sentinel-77\"";

    [Fact]
    public void ErrorDescriptionAndExceptionTags_AreClearedBeforeExport()
    {
        using var activity = new Activity("db.query").Start();
        // What EF Core instrumentation does on a failed command.
        activity.SetStatus(ActivityStatusCode.Error, $"22P02: {Sentinel}");
        activity.SetTag("exception.message", Sentinel);
        activity.SetTag("exception.stacktrace", $"at Npgsql... {Sentinel}");
        activity.SetTag("exception.type", "Npgsql.PostgresException");
        activity.SetTag("db.statement", Sentinel);
        activity.SetTag("db.query.text", Sentinel);
        activity.SetTag("db.system", "postgresql");

        new SafeSpanProcessor().OnEnd(activity);

        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Null(activity.StatusDescription);
        Assert.Null(activity.GetTagItem("exception.message"));
        Assert.Null(activity.GetTagItem("exception.stacktrace"));
        Assert.Equal("Npgsql.PostgresException", activity.GetTagItem("exception.type"));
        Assert.Null(activity.GetTagItem("db.statement"));
        Assert.Null(activity.GetTagItem("db.query.text"));
        Assert.Equal("postgresql", activity.GetTagItem("db.system"));
    }

    [Fact]
    public void BoundDatabaseValues_AreClearedBeforeExport()
    {
        using var activity = new Activity("db.query").Start();
        activity.SetTag("db.query.parameter.customer", Sentinel);
        activity.SetTag("db.query.parameter.p0", Sentinel);
        activity.SetTag("db.system.name", "postgresql");

        new SafeSpanProcessor().OnEnd(activity);

        Assert.Null(activity.GetTagItem("db.query.parameter.customer"));
        Assert.Null(activity.GetTagItem("db.query.parameter.p0"));
        Assert.Equal("postgresql", activity.GetTagItem("db.system.name"));
    }

    [Fact]
    public void SuccessfulSpan_IsLeftAlone()
    {
        using var activity = new Activity("db.query").Start();
        activity.SetStatus(ActivityStatusCode.Ok);

        new SafeSpanProcessor().OnEnd(activity);

        Assert.Equal(ActivityStatusCode.Ok, activity.Status);
    }
}
