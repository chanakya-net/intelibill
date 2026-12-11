using System.Net;
using System.Net.Sockets;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Only <c>codegen</c> reaches the JasperFx command line. <c>bootstrap-admin</c> is the API's own command and runs
/// first, whatever follows it, and every other argument (such as <c>--urls</c>) still configures an ordinary start.
/// </summary>
public sealed class LicensingStartupArgumentsTests
{
    private const string Usage =
        "Usage: bootstrap-admin prepare --verified-email EMAIL --verification-reference REFERENCE --admin-origin ORIGIN\n";

    [Theory]
    [InlineData("describe")]
    [InlineData("codegen")]
    [InlineData("help")]
    public async Task Bootstrap_admin_runs_before_the_JasperFx_command_line(string jasperFxCommand)
    {
        var outcome = await LicensingApiProcess.RunAsync(

            ["bootstrap-admin", jasperFxCommand],
            new Dictionary<string, string> { ["DOTNET_ENVIRONMENT"] = "Development" });

        Assert.Equal(2, outcome.ExitCode);
        Assert.Equal(string.Empty, outcome.Output);
        Assert.Equal(Usage, outcome.Errors.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task A_development_start_with_urls_serves_requests()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, "The process probe needs Unix domain sockets.");
        var directory = Directory.CreateTempSubdirectory("intelibill-urls-");
        try
        {
            var socket = Path.Combine(directory.FullName, "http.sock");
            await using var api = LicensingApiProcess.Start(
                ["--urls", "http://unix:" + socket],
                DispatchHosts.ProcessEnvironment("Development"));
            using var handler = new SocketsHttpHandler
            {
                ConnectCallback = (_, ct) => ConnectAsync(socket, ct),
            };
            using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };

            var live = await WaitForLiveAsync(api, client);
            var outcome = await api.StopAsync();

            Assert.True(live == HttpStatusCode.OK, $"live: {live}\n{outcome.Errors}");
            Assert.DoesNotContain("Licensing host failed", outcome.Errors, StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static async ValueTask<Stream> ConnectAsync(
        string path,
        CancellationToken ct)
    {
#pragma warning disable CA2000 // The consumer reads the returned resource after this call.
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
#pragma warning restore CA2000
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static async Task<HttpStatusCode?> WaitForLiveAsync(
        LicensingApiProcess.Running api,
        HttpClient client)
    {
        for (var attempt = 0; attempt < 240 && !api.HasExited; attempt++)
        {
            try
            {
                using var response = await client.GetAsync(new Uri("/health/live", UriKind.Relative));
                return response.StatusCode;
            }
            catch (HttpRequestException)
            {
                await Task.Delay(250);
            }
        }

        return null;
    }

}
