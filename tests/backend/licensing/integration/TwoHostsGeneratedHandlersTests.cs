using System.Diagnostics;
using System.Reflection;
using System.Text;
using ErrorOr;
using Intelibill.Licensing.Application.Status;
using Intelibill.Tests.Integration;
using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Wolverine;
using Wolverine.Runtime.Handlers;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Both APIs run in this process, each with its own Wolverine. Each loads the handler classes <c>codegen write</c>
/// compiled into its own assembly, and a host whose generated class is missing refuses to start instead of compiling
/// one or running without it.
/// </summary>
public sealed class TwoHostsGeneratedHandlersTests(LicensingPostgreSqlFixture database)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task Each_host_loads_the_handlers_generated_into_its_own_assembly()
    {
        Assert.SkipUnless(PregeneratedHandlers.Enabled, "Only the integration script generates the handler classes.");
        // The merchant host's workers need its database to keep running; the licensing route bodies are not called.
        await using var fixture = await BillingDelegationFixture.CreateAsync(database);
        await database.PrepareMerchantAsync(fixture.Slot!);
        await using var merchant = new MerchantStartupProbeFactory(fixture.MerchantRuntime, "Testing");
        await using var licensing = DispatchHosts.Licensing();

        AssertGeneratedInto(typeof(global::Program).Assembly, merchant.Services);
        AssertGeneratedInto(typeof(Api.Program).Assembly, licensing.Services);
    }

    /// <summary>
    /// The entry point runs the host: it catches the failure and prints only the safe line, so the factory sees a host
    /// that is already gone. Runs on every path, CI's pre-generated one included: the probe handler is registered only
    /// here, so no build ever generated it. The redacted log names the exception type and nothing else.
    /// </summary>
    [Fact]
    public async Task A_missing_generated_handler_fails_startup_at_once()
    {
        var logs = new AdminInvitationTests.CapturedLogs();
#pragma warning disable CA2000 // The host must survive setup and remain available to the fixture.
        var api = DispatchHosts.Licensing(services =>
        {
            services.AddSingleton<ILogEventSink>(logs);
            services.ConfigureWolverine(options => options.Discovery.IncludeType<UngeneratedProbeHandler>());
            services.CritterStackDefaults(options =>
            {
                options.Production.GeneratedCodeMode = TypeLoadMode.Static;
                options.Production.AssertAllPreGeneratedTypesExist = true;
            });
        });
#pragma warning restore CA2000
        var started = Stopwatch.StartNew();
        var standardError = Console.Error;
        using var errors = new CopyingWriter(standardError);
        Console.SetError(errors);
        Exception? failure;
        try
        {
            failure = Record.Exception(() => api.Services);
        }
        finally
        {
            Console.SetError(standardError);
        }

        started.Stop();
        // The workers that started before Wolverine refused are cancelled while the half-started host is disposed.
        await Record.ExceptionAsync(() => api.DisposeAsync().AsTask());

        Assert.NotNull(failure);
        Assert.Contains("Licensing host failed (MissingPreBuiltTypesException).", errors.Copied, StringComparison.Ordinal);
        Assert.InRange(started.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(30));
        await logs.WaitForAsync(nameof(MissingPreBuiltTypesException));
        var refusal = Assert.Single(logs.Events, entry => entry.StartsWith("Hosting failed to start", StringComparison.Ordinal));
        Assert.Contains(typeof(MissingPreBuiltTypesException).FullName!, refusal, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(UngeneratedProbeHandler), string.Concat(logs.Events), StringComparison.Ordinal);
    }

    /// <summary>The whole process: exit code and nothing on stderr but the safe line. Needs a build without them.</summary>
    [Fact]
    public async Task Production_without_the_generated_handlers_exits_with_only_the_safe_line()
    {
        Assert.SkipWhen(PregeneratedHandlers.Enabled, "This build of the API holds the generated handler classes.");
        var environment = DispatchHosts.ProcessEnvironment("Production");
        environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";

        var outcome = await LicensingApiProcess.RunAsync([], environment);

        Assert.Equal(1, outcome.ExitCode);
        Assert.Equal("Licensing host failed (MissingPreBuiltTypesException).\n", outcome.Errors.ReplaceLineEndings("\n"));
        Assert.DoesNotContain(nameof(ReadAccountStatusQueryHandler), outcome.Output, StringComparison.Ordinal);
    }

    private static void AssertGeneratedInto(Assembly api, IServiceProvider services)
    {
        var graph = DispatchHosts.Graph(services);
        Assert.NotEmpty(graph.Chains);
        Assert.All(graph.Chains, chain =>
        {
            var handler = graph.HandlerFor(chain.MessageType);
            Assert.NotNull(handler);
            Assert.Equal(api, handler.GetType().Assembly);
        });
    }

    /// <summary>
    /// Passes everything to the real standard error (other tests' hosts write there too) and keeps a copy. Other
    /// writes made while it is installed are copied as well; the test looks only for its own line.
    /// </summary>
    private sealed class CopyingWriter(TextWriter inner) : TextWriter
    {
        private readonly StringBuilder _copy = new();

        public override Encoding Encoding => inner.Encoding;

        internal string Copied
        {
            get
            {
                lock (_copy)
                {
                    return _copy.ToString();
                }
            }
        }

        public override void Write(char value)
        {
            lock (_copy)
            {
                _copy.Append(value);
            }

            inner.Write(value);
        }

        public override void Write(string? value)
        {
            lock (_copy)
            {
                _copy.Append(value);
            }

            inner.Write(value);
        }
    }

    public sealed record UngeneratedProbe;

    /// <summary>Registered only by this test, so <c>codegen write</c> never generated a class for it.</summary>
    public sealed class UngeneratedProbeHandler
    {
#pragma warning disable IDE0060 // Retain the parameter for caller and signature compatibility.
        public static ErrorOr<Success> Handle(UngeneratedProbe probe) => Result.Success;
#pragma warning restore IDE0060
    }
}
