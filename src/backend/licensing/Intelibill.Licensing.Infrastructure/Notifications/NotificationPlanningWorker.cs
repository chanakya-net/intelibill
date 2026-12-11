using Intelibill.Licensing.Application.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Licensing.Infrastructure.Notifications;

public sealed class NotificationPlanningOptions
{
    public const string SectionName = "Notifications";

    public bool PlanInBackground { get; init; } = true;
    public int IntervalMilliseconds { get; init; } = 5000;
    public int AccountPageSize { get; init; } = 20;
    public int MaxAccountsPerTick { get; init; } = 100;
    public int TermPageSize { get; init; } = 50;
    public int MemberPageSize { get; init; } = 50;

    /// <summary>
    /// When set, a pass plans only accounts with a committed change or a reminder about to fall due, instead of
    /// every account with a live term. Each planned account costs signed merchant lookups, so this removes them
    /// from quiet passes.
    /// </summary>
    public bool ChangeDriven { get; init; } = true;

    /// <summary>How long before a reminder falls due its recipients are read again, in change-driven mode.</summary>
    public int PreDueMinutes { get; init; } = 10;

    /// <summary>How often change-driven mode still marks every live account as due, as a safety net.</summary>
    public int SweepIntervalMinutes { get; init; } = 60;

    internal TimeSpan EffectiveInterval =>
        TimeSpan.FromMilliseconds(Math.Clamp(IntervalMilliseconds, 50, 300_000));

    internal TimeSpan EffectivePreDue => TimeSpan.FromMinutes(Math.Clamp(PreDueMinutes, 1, 1440));

    internal TimeSpan EffectiveSweepInterval => TimeSpan.FromMinutes(Math.Clamp(SweepIntervalMinutes, 1, 1440));
}

internal sealed partial class NotificationPlanningWorker(
    IServiceScopeFactory scopes,
    IOptions<NotificationPlanningOptions> options,
    TimeProvider clock,
    ILogger<NotificationPlanningWorker> logger) : BackgroundService
{
    private Guid? _nextAfterAccount;
    private long? _lastSweepAt;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.PlanInBackground)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.EffectiveInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunPassSafeAsync(stoppingToken);
        }
    }

    private async Task RunPassSafeAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var authority = scope.ServiceProvider.GetRequiredService<IMerchantNoticeRecipientAuthority>();
            if (!authority.Enabled)
            {
                return;
            }

            var settings = options.Value;
            if (settings.ChangeDriven)
            {
                await RunScheduledPassAsync(scope.ServiceProvider, settings, ct);
                return;
            }

            var planner = scope.ServiceProvider.GetRequiredService<NotificationPlanner>();
            var batch = await planner.PlanBatchAsync(
                afterAccount: _nextAfterAccount,
                maxAccounts: Math.Clamp(settings.MaxAccountsPerTick, 1, 1000),
                accountPageSize: Math.Clamp(settings.AccountPageSize, 1, 100),
                termPageSize: Math.Clamp(settings.TermPageSize, 1, 100),
                memberPageSize: Math.Clamp(settings.MemberPageSize, 1, 50),
                ct: ct);
            _nextAfterAccount = batch.NextAfterAccount;
            if (batch.Pass.AccountsSkippedUnavailable > 0)
            {
                LogAccountsDeferred(logger, batch.Pass.AccountsSkippedUnavailable);
            }
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            LogPlanningUnavailable(logger, error.GetType().Name);
        }
    }

    private async Task RunScheduledPassAsync(IServiceProvider services, NotificationPlanningOptions settings, CancellationToken ct)
    {
        var planning = services.GetRequiredService<ScheduledNotificationPlanning>();
        // The first pass after a start marks every live account, so nothing planned before this replica is missed.
        if (_lastSweepAt is not { } last || clock.GetElapsedTime(last) >= settings.EffectiveSweepInterval)
        {
            await planning.RequestLiveAccountsAsync(ct);
            _lastSweepAt = clock.GetTimestamp();
        }

        var pass = await planning.PlanDueAsync(
            new ScheduledPlanningSettings(
                Math.Clamp(settings.MaxAccountsPerTick, 1, 1000),
                Math.Clamp(settings.TermPageSize, 1, 100),
                Math.Clamp(settings.MemberPageSize, 1, 50),
                settings.EffectivePreDue),
            ct);
        if (pass.Deferred > 0)
        {
            LogAccountsDeferred(logger, pass.Deferred);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notice planning deferred for {Count} unavailable accounts.")]
    private static partial void LogAccountsDeferred(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notification planning pass skipped ({Cause}).")]
    private static partial void LogPlanningUnavailable(ILogger logger, string cause);
}
