using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Auth;

/// <summary>
/// Retires abandoned invitation placeholder accounts after their retention window expires.
/// Serializes on the same shared identity advisory lock and ascending account row lock order as
/// invitation resend and activation, and preserves all invitation audit rows.
/// </summary>
[LicenceAction(LicenceAction.InternalService)]
public sealed partial class PendingInvitationUserCleanupWorker(
    IServiceScopeFactory scopes,
    IOptions<InvitationOnboardingOptions> options,
    TimeProvider clock,
    ILogger<PendingInvitationUserCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.CleanupInterval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await CleanupAllBatchesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // A failed pass must not stop subsequent work.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                LogCleanupFailure(logger, exception.GetType().Name);
            }
        }
    }

    public async Task<int> CleanupBatchAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var authority = scope.ServiceProvider.GetRequiredService<IMembershipAuthorityRepository>();
        var settings = options.Value;
        var now = clock.GetUtcNow();
        var cutoff = now.AddDays(-settings.AbandonedRetentionDays);

        await using var transaction = await authority.BeginAsync(ct);
        await authority.AcquireIdentityLockAsync(ct);

        var deleted = await authority.CleanupAbandonedPendingUsersAsync(now, cutoff, settings.CleanupBatchSize, ct);
        if (deleted == 0)
        {
            return 0;
        }

        return await authority.CommitAsync(ct) ? deleted : 0;
    }

    private async Task CleanupAllBatchesAsync(CancellationToken ct)
    {
        var batchSize = options.Value.CleanupBatchSize;
        int deleted;
        do
        {
            deleted = await CleanupBatchAsync(ct);
        }
        while (deleted == batchSize);
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Pending invitation user cleanup failed ({Cause}); it will run again at the next interval.")]
    private static partial void LogCleanupFailure(ILogger logger, string cause);
}
