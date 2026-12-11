using Intelibill.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using System.Net;
using System.Text.Json;
using Intelibill.Application.Common.Licensing;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Infrastructure.Licensing;

[LicenceAction(LicenceAction.InternalService)]
public sealed partial class ShopRegistrationDelivery(ApplicationDbContext db, MerchantEntitlementTransport transport,
    IHttpClientFactory clients, [FromKeyedServices(LeasedHttpDeliveryPump.LeaseClockKey)] TimeProvider clock,
    ILogger<ShopRegistrationDelivery> logger)
{
    public async Task<bool> DeliverOneAsync(CancellationToken ct)
    {
        if (transport.Origin is not { } origin)
        {
            return false;
        }

        var lease = Guid.NewGuid();
        var message = await ClaimAsync(lease, ct);
        if (message is null)
        {
            return false;
        }

        var state = message.Attempts >= 12 ? "NeedsReview" : await SendAsync(origin, message, ct);
        await FinishAsync(message, lease, state, ct);
        return true;
    }

    private async Task<Message?> ClaimAsync(Guid lease, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SetWorkerAsync(ct);
        var now = clock.GetUtcNow();
        var due = await db.Set<ShopRegistrationOutboxRecord>()
            .AsNoTracking()
            .Where(persistedRow => (persistedRow.State == "Pending"
                && persistedRow.DueAt <= now))
            .OrderBy(persistedRow => persistedRow.DueAt)
            .ThenBy(persistedRow => persistedRow.EventId)
            .Take(1)
            .ForUpdateSkipLocked()
            .Select(
                persistedRow => new Message(
                persistedRow.EventId,
                persistedRow.ShopId,
                (long)persistedRow.Revision,
                persistedRow.Payload,
                persistedRow.Digest,
                (int)persistedRow.Attempts,
                persistedRow.CreatedAt))
            .ToListAsync(ct);
        if (due.SingleOrDefault() is not { } row)
        {
            return null;
        }

        await db.Set<ShopRegistrationOutboxRecord>()
            .Where(persistedRow => persistedRow.EventId == row.EventId)
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.Lease, lease)
            .SetProperty(persistedRow => persistedRow.DueAt, now.AddSeconds(30))
            .SetProperty(persistedRow => persistedRow.Attempts, Math.Min(12, row.Attempts + 1)),
                ct);
        await transaction.CommitAsync(ct);
        return row;
    }

    private async Task<string> SendAsync(Uri origin, Message message, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            const string path = ShopRegistrationV1.Path;
            var proof = await transport.SignAsync(SignedServiceAssertion.ShopRegistrations, path, message.Payload, timeout.Token);
            if (proof is null)
            {
                return "Pending";
            }

            using var client = clients.CreateClient(LeasedHttpDeliveryPump.ClientName);
            using var response = await LeasedHttpDeliveryPump.PostAsync(client, origin, path, message.Payload, proof, timeout.Token);
            if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.BadRequest)
            {
                return "NeedsReview";
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                return "Pending";
            }

            if (response.Content.Headers.ContentLength > 1024)
            {
                return "Pending";
            }

            using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var bytes = new byte[1025];
            var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, timeout.Token);
            if (count is 0 or > 1024)
            {
                return "Pending";
            }

            var ack = JsonSerializer.Deserialize<ShopRegistrationReceiptV1>(bytes.AsSpan(0, count), EntitlementSnapshotsV1.Json);
            return ack == new ShopRegistrationReceiptV1(message.EventId, message.ShopId, message.Revision, message.Digest)
                ? "Delivered" : "Pending";
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or JsonException)
        {
            ct.ThrowIfCancellationRequested();
            return "Pending";
        }
    }

    private async Task FinishAsync(Message message, Guid lease, string state, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SetWorkerAsync(ct);
        var now = clock.GetUtcNow();
        var retry = now.AddSeconds(Math.Min(300, 2 << Math.Min(message.Attempts, 8)));
        var changed = await db.Set<ShopRegistrationOutboxRecord>()
            .Where(
                persistedRow => ((persistedRow.EventId == message.EventId
                && (persistedRow.Lease != null
                && persistedRow.Lease == lease))
                && persistedRow.DueAt > now))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.State, state)
            .SetProperty(persistedRow => persistedRow.Lease, (Guid?)null)
            .SetProperty(persistedRow => persistedRow.DueAt, retry),
                ct);
        if (changed == 1
                && state == "Delivered")
        {
            await db.Set<Intelibill.Infrastructure.Data.Records.ShopRegistrationRecord>()
                .Where(row => row.ShopId == message.ShopId)
                .ExecuteUpdateAsync(
                    setters => setters
                .SetProperty(
                    row => row.AckRevision,
                    row => (row.AckRevision > message.Revision ? row.AckRevision : message.Revision)),
                    ct);
        }

        await transaction.CommitAsync(ct);
        if (changed == 1
                && (state == "NeedsReview"
                || state == "Pending"
                && now - message.CreatedAt >= TimeSpan.FromMinutes(1)))
        {
            LogLag(logger, state, message.Attempts + 1);
        }
    }

    private Task<int> SetWorkerAsync(CancellationToken ct) =>
        db.SetLocalConfigAsync("app.registration_worker", "on", ct);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Shop registration delivery delayed ({State}, attempt {Attempt}).")]
    private static partial void LogLag(ILogger logger, string state, int attempt);

    private sealed record Message(Guid EventId, Guid ShopId, long Revision, byte[] Payload, string Digest,
        int Attempts, DateTimeOffset CreatedAt);
}
