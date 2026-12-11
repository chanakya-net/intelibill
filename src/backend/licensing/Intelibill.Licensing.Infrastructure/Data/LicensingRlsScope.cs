using Intelibill.Shared.Web.Persistence;

namespace Intelibill.Licensing.Infrastructure.Data;

/// <summary>Names the existing transaction-local policy keys without changing their values or statement order.</summary>
internal enum LicensingSessionSetting
{
    AffiliationRequestId,
    AffiliationShopId,
    BillingAccountId,
    BillingActorId,
    BillingChangeObserver,
    CatalogueAdminId,
    CataloguePublicRead,
    CoverageExceptionId,
    CoverageTransferId,
    DevelopmentGateway,
    EntitlementReplayId,
    ExceptionAdminId,
    ExceptionEvaluatedAt,
    ExceptionSessionId,
    GatewayAccount,
    GatewayConfiguration,
    GatewayEnvironment,
    GrantAdminId,
    ManualAdminId,
    ManualOrderId,
    ManualReceiptId,
    ManualSessionId,
    NoticeEmailWorker,
    NotificationPlanner,
    PaymentAttemptId,
    ProviderAdminId,
    ProviderSessionId,
    ReductionDueScan,
    RegistrationReader,
    RegistrationReceiver,
    RegistrationSession,
    ReplacementEvaluatedAt,
    ReplacementId,
    RestrictionAccountId,
    SlotAssignmentId,
    StatusShopId,
    TrialDeliveryId,
    TrialExtensionAdminId,
    TrialPreviewReplay,
}

internal static class LicensingRlsScope
{

    internal static Task<int> SetLocalConfigAsync(
        this LicensingDbContext db,
        LicensingSessionSetting setting,
        string value,
        CancellationToken cancellationToken) =>
        PostgresSessionSettings.SetLocalConfigAsync(db, Name(setting), value, cancellationToken);

    internal static Task<int> SetLocalConfigAsync(
        this LicensingDbContext db,
        LicensingSessionSetting setting,
        DateTimeOffset value,
        CancellationToken cancellationToken) =>
        PostgresSessionSettings.SetLocalConfigAsync(db, Name(setting), value, cancellationToken);

    internal static Task<int> SetLocalConfigsAsync(
        this LicensingDbContext db,
        ReadOnlySpan<(LicensingSessionSetting Name, string Value)> settings,
        CancellationToken cancellationToken)
    {
        var named = new (string Name, string Value)[settings.Length];
        for (var index = 0; index < settings.Length; index++)
        {
            named[index] = (Name(settings[index].Name), settings[index].Value);
        }

        return PostgresSessionSettings.SetLocalConfigsAsync(db, named, cancellationToken);
    }

    private static string Name(LicensingSessionSetting setting) =>
        setting switch
        {
            LicensingSessionSetting.AffiliationRequestId => "app.affiliation_request_id",
            LicensingSessionSetting.AffiliationShopId => "app.affiliation_shop_id",
            LicensingSessionSetting.BillingAccountId => "app.billing_account_id",
            LicensingSessionSetting.BillingActorId => "app.billing_actor_id",
            LicensingSessionSetting.BillingChangeObserver => "app.billing_change_observer",
            LicensingSessionSetting.CatalogueAdminId => "app.catalogue_admin_id",
            LicensingSessionSetting.CataloguePublicRead => "app.catalogue_public_read",
            LicensingSessionSetting.CoverageExceptionId => "app.coverage_exception_id",
            LicensingSessionSetting.CoverageTransferId => "app.coverage_transfer_id",
            LicensingSessionSetting.DevelopmentGateway => "app.development_gateway",
            LicensingSessionSetting.EntitlementReplayId => "app.entitlement_replay_id",
            LicensingSessionSetting.ExceptionAdminId => "app.exception_admin_id",
            LicensingSessionSetting.ExceptionEvaluatedAt => "app.exception_evaluated_at",
            LicensingSessionSetting.ExceptionSessionId => "app.exception_session_id",
            LicensingSessionSetting.GatewayAccount => "app.gateway_account",
            LicensingSessionSetting.GatewayConfiguration => "app.gateway_configuration",
            LicensingSessionSetting.GatewayEnvironment => "app.gateway_environment",
            LicensingSessionSetting.GrantAdminId => "app.grant_admin_id",
            LicensingSessionSetting.ManualAdminId => "app.manual_admin_id",
            LicensingSessionSetting.ManualOrderId => "app.manual_order_id",
            LicensingSessionSetting.ManualReceiptId => "app.manual_receipt_id",
            LicensingSessionSetting.ManualSessionId => "app.manual_session_id",
            LicensingSessionSetting.NoticeEmailWorker => "app.notice_email_worker",
            LicensingSessionSetting.NotificationPlanner => "app.notification_planner",
            LicensingSessionSetting.PaymentAttemptId => "app.payment_attempt_id",
            LicensingSessionSetting.ProviderAdminId => "app.provider_admin_id",
            LicensingSessionSetting.ProviderSessionId => "app.provider_session_id",
            LicensingSessionSetting.ReductionDueScan => "app.reduction_due_scan",
            LicensingSessionSetting.RegistrationReader => "app.registration_reader",
            LicensingSessionSetting.RegistrationReceiver => "app.registration_receiver",
            LicensingSessionSetting.RegistrationSession => "app.registration_session",
            LicensingSessionSetting.ReplacementEvaluatedAt => "app.replacement_evaluated_at",
            LicensingSessionSetting.ReplacementId => "app.replacement_id",
            LicensingSessionSetting.RestrictionAccountId => "app.restriction_account_id",
            LicensingSessionSetting.SlotAssignmentId => "app.slot_assignment_id",
            LicensingSessionSetting.StatusShopId => "app.status_shop_id",
            LicensingSessionSetting.TrialDeliveryId => "app.trial_delivery_id",
            LicensingSessionSetting.TrialExtensionAdminId => "app.trial_extension_admin_id",
            LicensingSessionSetting.TrialPreviewReplay => "app.trial_preview_replay",
            _ => throw new ArgumentOutOfRangeException(nameof(setting)),
        };
}
