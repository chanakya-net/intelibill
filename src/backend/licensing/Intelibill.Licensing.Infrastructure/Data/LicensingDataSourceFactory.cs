using Azure.Core;
using Azure.Identity;
using Intelibill.Licensing.Infrastructure.Options;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Data;

internal static class LicensingDataSourceFactory
{
    private static readonly TokenRequestContext TokenContext = new(["https://ossrdbms-aad.database.windows.net/.default"]);

    internal static NpgsqlDataSource Create(LicensingDatabaseOptions settings)
    {
        var builder = new NpgsqlDataSourceBuilder(settings.ToConnectionString());
        if (settings.UseEntraAuth)
        {
            var clientId = string.IsNullOrWhiteSpace(settings.ManagedIdentityClientId)
                ? Environment.GetEnvironmentVariable("AZURE_CLIENT_ID")
                : settings.ManagedIdentityClientId;
            var identity = string.IsNullOrWhiteSpace(clientId)
                ? ManagedIdentityId.SystemAssigned
                : ManagedIdentityId.FromUserAssignedClientId(clientId);
            var credential = new ManagedIdentityCredential(identity);

            // The credential caches tokens and refreshes them as needed for new connections.
            // EF migration tooling can open connections synchronously.
            builder.UsePasswordProvider(
                _ => credential.GetToken(TokenContext).Token,
                async (_, cancellationToken) =>
                    (await credential.GetTokenAsync(TokenContext, cancellationToken).ConfigureAwait(false)).Token);
        }

        return builder.Build();
    }
}
