namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// The log categories the invitation and recovery events have always been written under. They name the classes that
/// wrote the events before the routes dispatched through Wolverine, so a level override or a log query keyed on a
/// category keeps matching.
/// </summary>
internal static class AdminIdentityLogCategories
{
    internal const string GatewayWebhook = "Intelibill.Licensing.Application.Payments.ReceiveGatewayWebhookHandler";
    internal const string Invite = "Intelibill.Licensing.Application.AdminIdentities.InviteAdminHandler";
    internal const string Acceptance = "Intelibill.Licensing.Application.AdminIdentities.AcceptAdminInvitationHandler";
    internal const string Recovery = "Intelibill.Licensing.Application.AdminIdentities.AdminRecoveryHandler";
}
