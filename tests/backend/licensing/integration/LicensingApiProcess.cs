using System.Diagnostics;
using System.Globalization;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>Runs the built licensing API entry point as its own process and captures exit code and output.</summary>
internal static class LicensingApiProcess
{
    internal sealed record Outcome(int ExitCode, string Output, string Errors);

    internal static async Task<Outcome> RunAsync(IEnumerable<string> arguments, IReadOnlyDictionary<string, string> environment)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Intelibill.Licensing.Api.dll"));
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        // Nothing from the test process's own configuration may reach the child: only what locates the runtime.
        foreach (var key in start.Environment.Keys.Where(key => !RuntimeVariables.Contains(key)).ToArray())
            start.Environment.Remove(key);
        foreach (var (key, value) in environment)
            start.Environment[key] = value;

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
        }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return new Outcome(process.ExitCode, await output, await errors);
    }

    internal static Dictionary<string, string> MigratorEnvironment(NpgsqlConnectionStringBuilder migrator) => new()
    {
        ["DOTNET_ENVIRONMENT"] = "Development",
        ["LicensingMigrationDatabase__Host"] = migrator.Host!,
        ["LicensingMigrationDatabase__Port"] = migrator.Port.ToString(CultureInfo.InvariantCulture),
        ["LicensingMigrationDatabase__Database"] = migrator.Database!,
        ["LicensingMigrationDatabase__Username"] = migrator.Username!,
        ["LicensingMigrationDatabase__Password"] = migrator.Password!,
    };

    private static readonly HashSet<string> RuntimeVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATH", "HOME", "TMPDIR", "TEMP", "TMP", "DOTNET_ROOT", "DOTNET_ROOT_ARM64", "DOTNET_ROOT_X64", "NUGET_PACKAGES",
    };
}
