using System.Text.Json.Nodes;
using Intelibill.Licensing.Application.Bootstrap;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Pins the <c>bootstrap-admin</c> command: usage errors, refused input, success, a repeated prepare and an
/// unreachable database, each with its exit code and output, and no secret in either stream. Recorded in
/// <c>wire-contracts/scenarios/BootstrapAdminCommand.json</c>.
/// </summary>
public sealed class BootstrapAdminCommandTests(LicensingPostgreSqlFixture database, BootstrapAdminCommandTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<BootstrapAdminCommandTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("BootstrapAdminCommand");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    private const string Email = "cli.owner@example.test";
    private const string Reference = "BootstrapAdminCommand-fixture-attestation";
    private const string Origin = "http://localhost:4001";

    [Fact]
    public async Task Usage_errors_exit_two_with_the_usage_line()
    {
        string[][] invocations =
        [
            ["bootstrap-admin"],
            ["bootstrap-admin", "status"],
            ["bootstrap-admin", "prepare", "--verified-email", Email],
            ["bootstrap-admin", "prepare", "--verification-reference", Reference, "--verified-email", Email,
                "--admin-origin", Origin],
            ["bootstrap-admin", "prepare", "--verified-email", Email, "--verification-reference", Reference,
                "--admin-origin", Origin, "--extra"],
        ];
        var index = 0;
        foreach (var arguments in invocations)
        {
            var outcome = await LicensingApiProcess.RunAsync(arguments, new Dictionary<string, string>());
            await goldens.Store.MatchAsync("usage-" + ++index, Record(outcome, secrets: []));
        }
    }

    [Fact]
    public async Task Prepare_refuses_bad_input_succeeds_once_and_never_prints_secrets()
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        var migrator = database.Login(runtime.Database!, LicensingPostgreSqlFixture.MigratorRole);
        var environment = LicensingApiProcess.MigratorEnvironment(migrator);
        string[] secrets = [migrator.Password!];

        await MatchPrepareAsync("invalid-email", environment, secrets, "not-an-email", Reference, Origin);
        await MatchPrepareAsync("invalid-reference", environment, secrets, Email, "", Origin);
        await MatchPrepareAsync("invalid-origin", environment, secrets, Email, Reference, "ftp://example.test");
        await MatchPrepareAsync("prepared", environment, secrets, Email, Reference, Origin);
        await MatchPrepareAsync("prepared-again", environment, secrets, Email, Reference, Origin);
    }

    [Fact]
    public async Task Prepare_against_an_unreachable_database_fails_without_its_configuration()
    {
        var unreachable = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = 1,
            Database = "fixture",
            Username = "fixture-user",
            Password = "fixture-unreachable-secret",
        };

        await MatchPrepareAsync("unreachable-database", LicensingApiProcess.MigratorEnvironment(unreachable),
            [unreachable.Password!, unreachable.Username!], Email, Reference, Origin);
    }

    private async Task MatchPrepareAsync(string caseName, Dictionary<string, string> environment, string[] secrets,
        string email, string reference, string origin)
    {
        var outcome = await LicensingApiProcess.RunAsync(
            ["bootstrap-admin", "prepare", "--verified-email", email, "--verification-reference", reference,
                "--admin-origin", origin],
            environment);
        await goldens.Store.MatchAsync(caseName, Record(outcome, secrets));
    }

    // The proof is a one-time secret: its shape is recorded, never its value.
    private static JsonObject Record(LicensingApiProcess.Outcome outcome, string[] secrets)
    {
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, outcome.Output, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, outcome.Errors, StringComparison.Ordinal);
        }

        var output = outcome.Output.TrimEnd('\n', '\r');
        return new JsonObject
        {
            ["exitCode"] = outcome.ExitCode,
            ["stdout"] = output.Length > 0 && BootstrapValidation.IsProofValid(output) ? "{setup-proof}" : output,
            ["stderr"] = outcome.Errors,
        };
    }
}
