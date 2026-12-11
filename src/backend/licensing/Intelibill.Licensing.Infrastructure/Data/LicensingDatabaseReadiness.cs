using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed class LicensingDatabaseReadiness(NpgsqlDataSource dataSource)
{
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Raw SQL reason: A constant readiness query checks runtime connectivity and privileges without loading application entities.
            await using var command = dataSource.CreateCommand(LicensingRuntimeRolePolicy.Query);
            // Raw SQL reason: A constant readiness query checks runtime connectivity and privileges without loading application entities.
            return await command.ExecuteScalarAsync(cancellationToken) is true;
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
        {
            return false;
        }
    }
}
