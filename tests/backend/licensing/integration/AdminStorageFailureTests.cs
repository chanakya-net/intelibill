using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Licensing.Application.Bootstrap;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class AdminStorageFailureTests
{
    [Theory]
    [InlineData(PostgresErrorCodes.SerializationFailure, HttpStatusCode.InternalServerError)]
    [InlineData(PostgresErrorCodes.DeadlockDetected, HttpStatusCode.InternalServerError)]
    [InlineData(PostgresErrorCodes.LockNotAvailable, HttpStatusCode.InternalServerError)]
    [InlineData(PostgresErrorCodes.ObjectNotInPrerequisiteState, HttpStatusCode.InternalServerError)]
    [InlineData(PostgresErrorCodes.CheckViolation, HttpStatusCode.ServiceUnavailable)]
    public Task FailedWritePreservesTheProviderResponse(string sqlState, HttpStatusCode status)
    {
        var failure = new PostgresException("fixture failure", "ERROR", "ERROR", sqlState);
        return AssertProblemAsync(new DbUpdateException("fixture write", failure), status);
    }

    [Theory]
    [InlineData(false, HttpStatusCode.ServiceUnavailable)]
    [InlineData(true, HttpStatusCode.InternalServerError)]
    public async Task ConnectionAndTimeoutFailuresPreserveTheProviderResponse(bool wrapped, HttpStatusCode status)
    {
        var connection = new NpgsqlException("fixture connection", new IOException());
        var timeout = new TimeoutException();
        await AssertProblemAsync(wrapped ? new DbUpdateException("fixture write", connection) : connection, status);
        await AssertProblemAsync(wrapped ? new DbUpdateException("fixture write", timeout) : timeout, status);
    }

    private static async Task AssertProblemAsync(Exception failure, HttpStatusCode status)
    {
        var database = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = 1,
            Database = "fixture",
            Username = "fixture",
            Password = "fixture",
        };
        await using var api = new LicensingApiFactory(
            database,
            configure: services => services.AddScoped<IBootstrapStore>(_ => throw failure));
        using var client = api.CreateClient();
        using var response = await client.GetAsync(new Uri("/api/admin/auth/bootstrap/context", UriKind.Relative));
        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var code = status == HttpStatusCode.InternalServerError ? "Internal.Unexpected" : "Bootstrap.StorageUnavailable";
        Assert.Equal(code, problem.GetProperty("code").GetString());
    }
}
