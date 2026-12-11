using System.Net;
using System.Text.Json;
using Intelibill.Integration.Tests;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

using var offline = new OfflineReceiptBrowserHost();
var factory = offline.CreateFactory();
try
{
    factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
    await factory.InitializeAsync();
    factory.StartServer();
    var origin = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
    Reply(new { origin, keyId = offline.KeyId, publicKey = offline.PublicKey });

    while (await Console.In.ReadLineAsync() is { } line)
    {
        using var message = JsonDocument.Parse(line);
        var request = message.RootElement;
        switch (request.GetProperty("command").GetString())
        {
            case "mailbox":
                Reply(await OnboardingBrowserProbe.ReadEnrollmentAsync(factory, request.GetProperty("email").GetString()!));
                break;
            case "snapshot":
                Reply(
                    await OnboardingBrowserProbe.ReadSnapshotAsync(
                        factory.MigratorConnectionString,
                        request.GetProperty("shopId").GetGuid()));
                break;
            case "seed-legacy-batch-rate":
                await SeedLegacyBatchRateAsync(factory.MigratorConnectionString,
                    request.GetProperty("shopId").GetGuid(), request.GetProperty("batchId").GetGuid());
                Reply(new { seeded = true });
                break;
            case "enable-offline-authority":
                await offline.EnableOfflineAuthorityAsync(request.GetProperty("shopId").GetGuid());
                Reply(new { enabled = true });
                break;
            case "stop":
                return;
            default:
                throw new InvalidOperationException("Unknown onboarding fixture command.");
        }
    }
}
finally
{
    await factory.DisposeAsync();
    await ((IAsyncLifetime)factory).DisposeAsync();
}

static void Reply<T>(T value) =>
    Console.WriteLine($"ONBOARDING {JsonSerializer.Serialize(value)}");

// Recreate a lot received before unregistered intake started storing zero sales GST.
static async Task SeedLegacyBatchRateAsync(string connectionString, Guid shopId, Guid batchId)
{
    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(
        "UPDATE inventory_batches SET tax_rate_percent = 18 WHERE shop_id = @shop AND id = @batch", connection);
    command.Parameters.AddWithValue("shop", shopId);
    command.Parameters.AddWithValue("batch", batchId);
    if (await command.ExecuteNonQueryAsync() != 1)
    {
        throw new InvalidOperationException("The browser lot was not found.");
    }
}
