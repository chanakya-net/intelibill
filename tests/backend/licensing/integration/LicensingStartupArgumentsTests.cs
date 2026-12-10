using System.Globalization;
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
        var origin = $"http://127.0.0.1:{FreePort().ToString(CultureInfo.InvariantCulture)}";
        var environment = LicensingApiFactory.DatabaseSettings("LicensingDatabase", DispatchHosts.Unreachable())
            .ToDictionary(setting => setting.Key.Replace(":", "__", StringComparison.Ordinal), setting => setting.Value!);
        environment["DOTNET_ENVIRONMENT"] = "Development";
        await using var api = LicensingApiProcess.Start(["--urls", origin], environment);
        using var client = new HttpClient { BaseAddress = new Uri(origin) };

        var live = await WaitForLiveAsync(api, client);
        var outcome = await api.StopAsync();

        Assert.True(live == HttpStatusCode.OK, $"live: {live}\n{outcome.Errors}");
        Assert.DoesNotContain("Licensing host failed", outcome.Errors, StringComparison.Ordinal);
    }

    private static async Task<HttpStatusCode?> WaitForLiveAsync(LicensingApiProcess.Running api, HttpClient client)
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

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
