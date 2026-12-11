using Intelibill.Licensing.Api.Payments;
using Intelibill.Licensing.Api.AdminIdentities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Intelibill.Licensing.Api.Unit.Tests;

/// <summary>
/// The invitation and recovery events keep the categories they were always written under, so a level override or a log
/// query keyed on a category still matches them.
/// </summary>
public sealed class AdminIdentityLogCategoryTests
{
    [Fact]
    public void Invitation_and_recovery_controllers_write_under_their_historical_categories()
    {
        using var loggers = new RecordingLoggerFactory();

        // Only the logger factory is read while a controller is constructed; the other collaborators are never touched.
        _ = new AdminInvitationController(null!, null!, null!, null!, loggers);
        _ = new AdminRecoveryController(null!, null!, null!, null!, loggers);
        _ = new GatewayWebhookController(null!, loggers);

        Assert.Equal(
            [
                "Intelibill.Licensing.Application.AdminIdentities.InviteAdminHandler",
                "Intelibill.Licensing.Application.AdminIdentities.AcceptAdminInvitationHandler",
                "Intelibill.Licensing.Application.AdminIdentities.AdminRecoveryHandler",
                "Intelibill.Licensing.Application.Payments.ReceiveGatewayWebhookHandler",
            ],
            loggers.Categories);
    }

    private sealed class RecordingLoggerFactory : ILoggerFactory
    {
        public List<string> Categories { get; } = [];

        public ILogger CreateLogger(string categoryName)
        {
            Categories.Add(categoryName);
            return NullLogger.Instance;
        }

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }
    }
}
