using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Data;

/// <summary>
/// Hears every committed billing change through PostgreSQL, whichever Licensing replica committed it, and hands it to
/// this replica's <see cref="IBillingChangeHintPublisher"/>. <see cref="BillingChangeVersions"/> sends the
/// notification inside the changing transaction, so PostgreSQL delivers it only if that transaction commits. The
/// listening connection is held only while a merchant is connected here.
/// </summary>
internal sealed partial class BillingChangeHintRelay(IServiceProvider services, ILogger<BillingChangeHintRelay> logger)
    : BackgroundService
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(1);
    private const int PollsPerProbe = 30;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (services.GetService<IBillingChangeHintPublisher>() is not { } publisher)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            if (publisher.HasListeners)
            {
                await ListenAsync(publisher, stoppingToken);
            }

            await Task.Delay(Poll, stoppingToken);
        }
    }

    private async Task ListenAsync(IBillingChangeHintPublisher publisher, CancellationToken ct)
    {
        try
        {
            // The context's own connection, so this listens on the database billing transactions commit to.
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LicensingDbContext>();
            await db.Database.OpenConnectionAsync(ct);
            var connection = (NpgsqlConnection)db.Database.GetDbConnection();
            connection.Notification += (_, change) => publisher.Publish(Read(change.Payload));
            // Raw SQL reason: PostgreSQL LISTEN and its connection probe keep notifications on the dedicated listener session.
            await using (var listen = new NpgsqlCommand($"LISTEN {BillingChangeHintV1.Channel}", connection))
            {
                // Raw SQL reason: PostgreSQL LISTEN and its connection probe keep notifications on the dedicated listener session.
                await listen.ExecuteNonQueryAsync(ct);
            }

            // Changes committed before this LISTEN, or while a previous connection was down, were not heard.
            publisher.Publish(BillingChangeHintV1.All);
            await HoldAsync(connection, publisher, ct);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            LogInterrupted(logger, error.GetType().Name);
        }
    }

    private static async Task HoldAsync(NpgsqlConnection connection, IBillingChangeHintPublisher publisher, CancellationToken ct)
    {
        var polls = 0;
        while (publisher.HasListeners)
        {
            await connection.WaitAsync(Poll, ct);
            if (++polls % PollsPerProbe != 0)
            {
                continue;
            }

            // An idle wait does not notice a connection the server or network dropped; a query does.
            // Raw SQL reason: PostgreSQL LISTEN and its connection probe keep notifications on the dedicated listener session.
            await using var probe = new NpgsqlCommand("SELECT 1", connection);
            // Raw SQL reason: PostgreSQL LISTEN and its connection probe keep notifications on the dedicated listener session.
            await probe.ExecuteNonQueryAsync(ct);
        }
    }

    private static BillingChangeHintV1 Read(string payload)
    {
        try
        {
            return JsonSerializer.Deserialize<BillingChangeHintV1>(payload, Json) ?? BillingChangeHintV1.All;
        }
        catch (JsonException)
        {
            return BillingChangeHintV1.All;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Billing change hints interrupted ({Cause}); listening again.")]
    private static partial void LogInterrupted(ILogger logger, string cause);
}
