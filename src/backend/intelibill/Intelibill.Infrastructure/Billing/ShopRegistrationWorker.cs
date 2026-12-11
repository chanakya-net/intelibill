using Intelibill.Application.Common.Licensing;
using System.Security.Cryptography;
using System.Text.Json;
using Azure;
using Azure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Intelibill.Infrastructure.Billing;

[LicenceAction(LicenceAction.InternalService)]
internal sealed partial class ShopRegistrationWorker(IServiceScopeFactory scopes,
    IOptions<MerchantDeliveryPollingOptions> polling, ILogger<ShopRegistrationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(polling.Value.Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var delivery = scope.ServiceProvider.GetRequiredService<Licensing.ShopRegistrationDelivery>();
                for (var i = 0; i < 25 && await delivery.DeliverOneAsync(stoppingToken); i++)
                { }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested &&
                exception is NpgsqlException or HttpRequestException or TimeoutException or OperationCanceledException
                    or JsonException or IOException or CryptographicException or RequestFailedException or AuthenticationFailedException)
            {
                LogDelayed(logger, exception.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Shop registration delivery will retry ({Cause}).")]
    private static partial void LogDelayed(ILogger logger, string cause);
}
