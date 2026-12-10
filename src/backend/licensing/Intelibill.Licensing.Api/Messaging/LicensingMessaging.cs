using System.Reflection;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Licensing.Application.Changes;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Application.Documents;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Grants;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Refunds;
using Intelibill.Licensing.Application.Registrations;
using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Application.Trials;
using Intelibill.Shared.Web.Messaging;
using JasperFx;
using JasperFx.CodeGeneration;
using Wolverine.Configuration;
using Wolverine.Runtime.Handlers;

namespace Intelibill.Licensing.Api.Messaging;

/// <summary>
/// Licensing's in-process Wolverine dispatch: controllers call <c>IMessageBus.InvokeAsync</c> and a handler in
/// Licensing.Application answers. Nothing else is added to the shared setup but what keeps a dispatched request
/// logged and traced as it was before dispatch.
/// </summary>
internal static class LicensingMessaging
{
    /// <summary>
    /// The handlers controllers dispatch to. Conventional discovery stays off until every route is converted, so a
    /// class named <c>*Handler</c> becomes a Wolverine handler only by being listed here.
    /// </summary>
    internal static readonly Type[] Handlers =
    [
        typeof(ReadAccountStatusQueryHandler),
        typeof(ReadAccountClosuresQueryHandler),
        typeof(ReadDevicePermitsQueryHandler),
        typeof(ReadSubscriptionCancellationQueryHandler),
        typeof(ReadShopStatusQueryHandler),
        typeof(ReadAccessOverviewQueryHandler),
        typeof(ReadAccountTimelineQueryHandler),
        typeof(ReadMoneyReportQueryHandler),
        typeof(ReadFinanceAttentionQueryHandler),
        typeof(ReadAccessAttentionQueryHandler),
        typeof(ReadBillingDescriptorsQueryHandler),
        typeof(ReadProviderBillingLookupQueryHandler),
        typeof(ReadMerchantOrderLookupQueryHandler),
        typeof(ReadAdminAuditQueryHandler),
        typeof(ListAdminCapabilitiesQueryHandler),
        typeof(UpdateAdminCapabilitiesCommandHandler),
        typeof(ListPlanDraftsQueryHandler),
        typeof(SavePlanDraftCommandHandler),
        typeof(ReadTrialPolicyDraftQueryHandler),
        typeof(SaveTrialPolicyDraftCommandHandler),
        typeof(PreviewTrialPolicyPublicationCommandHandler),
        typeof(PublishTrialPolicyVersionCommandHandler),
        typeof(PreviewPlanPublicationCommandHandler),
        typeof(PublishPlanVersionCommandHandler),
        typeof(ReadCatalogueHistoryQueryHandler),
        typeof(RecoverCataloguePublicationQueryHandler),
        typeof(RetirePlanVersionCommandHandler),
        typeof(PreviewComplimentaryGrantCommandHandler),
        typeof(GrantComplimentaryAccessCommandHandler),
        typeof(RecoverComplimentaryGrantQueryHandler),
        typeof(PreviewTrialExtensionCommandHandler),
        typeof(ExtendTrialCommandHandler),
        typeof(RecoverTrialExtensionQueryHandler),
        typeof(PreviewSuspensionCommandHandler),
        typeof(ConfirmSuspensionCommandHandler),
        typeof(ListSuspensionsQueryHandler),
        typeof(ReadSuspensionQueryHandler),
        typeof(PreviewSuspensionReleaseCommandHandler),
        typeof(ConfirmSuspensionReleaseCommandHandler),
        typeof(PreviewReopeningCommandHandler),
        typeof(ConfirmReopeningCommandHandler),
        typeof(ListCoverageExceptionsQueryHandler),
        typeof(PreviewCoverageExceptionCommandHandler),
        typeof(ApproveCoverageExceptionCommandHandler),
        typeof(RecoverCoverageExceptionApprovalQueryHandler),
        typeof(ListCoverageTransfersQueryHandler),
        typeof(PreviewCoverageTransferCommandHandler),
        typeof(ApproveCoverageTransferCommandHandler),
        typeof(RecoverCoverageTransferApprovalQueryHandler),
        typeof(ReadShopLicenseNoticesQueryHandler),
        typeof(ReadAccountLicenseNoticesQueryHandler),
        typeof(ReadProviderLicenseNoticesQueryHandler),
        typeof(ListBillingContactsQueryHandler),
        typeof(ApproveBillingContactCommandHandler),
        typeof(RevokeBillingContactByOwnerCommandHandler),
        typeof(ConfirmBillingContactSelfConsentCommandHandler),
        typeof(RevokeBillingContactByHolderCommandHandler),
        typeof(RecoverPlanRetirementQueryHandler),
        typeof(SignInAdminCommandHandler),
        typeof(RefreshAdminSessionCommandHandler),
        typeof(ListAdminDeviceSessionsQueryHandler),
        typeof(RevokeAdminDeviceSessionCommandHandler),
        typeof(SignOutAdminCommandHandler),
        typeof(RedeemRecoveryCodeCommandHandler),
        typeof(RedeemRecoveryResetCommandHandler),
        typeof(ContinueRecoveryEnrollmentCommandHandler),
        typeof(ReviewRecoveryResetCommandHandler),
        typeof(StartMfaEnrollmentCommandHandler),
        typeof(CompleteMfaEnrollmentCommandHandler),
        typeof(AuthorizeInvitationManagementQueryHandler),
        typeof(InviteAdminCommandHandler),
        typeof(AcceptAdminInvitationCommandHandler),
        typeof(ReadBootstrapContextQueryHandler),
        typeof(ConsumeBootstrapProofCommandHandler),
        typeof(ResumeBootstrapEnrollmentCommandHandler),
        typeof(ReadBillingAccountAccessQueryHandler),
        typeof(ListBillingAccountsQueryHandler),
        typeof(CreateBillingAccountCommandHandler),
        typeof(RemoveBillingManagerCommandHandler),
        typeof(EditBillingMemberNameCommandHandler),
        typeof(LookupBillingMemberQueryHandler),
        typeof(ReadBillingOwnerRevisionQueryHandler),
        typeof(IssueBillingInvitationCommandHandler),
        typeof(ReadBillingRosterQueryHandler),
        typeof(ReadBillingInvitationInboxQueryHandler),
        typeof(IssueBillingInvitationProofCommandHandler),
        typeof(AcceptBillingInvitationCommandHandler),
        typeof(IssueBillingOwnershipTransferCommandHandler),
        typeof(ReadBillingOwnershipInboxQueryHandler),
        typeof(PreviewBillingOwnershipTransferQueryHandler),
        typeof(AcceptBillingOwnershipTransferCommandHandler),
        typeof(RecoverBillingOwnershipIssueQueryHandler),
        typeof(RecoverBillingOwnershipAcceptanceQueryHandler),
        typeof(ListShopAffiliationsQueryHandler),
        typeof(RequestShopAffiliationCommandHandler),
        typeof(ReadShopAffiliationForOwnerQueryHandler),
        typeof(ReadBillingChangeStampsQueryHandler),
        typeof(ReadPublishedCatalogueQueryHandler),
        typeof(ReadPublishedPlanVersionQueryHandler),
        typeof(PreviewShopTrialQueryHandler),
        typeof(ApplyShopTrialConsentCommandHandler),
        typeof(ReadCustomerShopStatusQueryHandler),
        typeof(ReadCustomerAccountStatusQueryHandler),
        typeof(AssignCoverageSlotCommandHandler),
        typeof(ReadCoverageSlotsQueryHandler),
        typeof(RecoverCoverageSlotAssignmentQueryHandler),
        typeof(ReadCoverageSlotForOwnerQueryHandler),
        typeof(ScheduleCoverageReplacementCommandHandler),
        typeof(ReadCoverageReplacementsQueryHandler),
        typeof(RecoverCoverageReplacementQueryHandler),
        typeof(ReadCoverageReplacementForOwnerQueryHandler),
        typeof(RequestCoverageReplacementExceptionCommandHandler),
        typeof(ReadCoverageReplacementExceptionsQueryHandler),
        typeof(RecoverCoverageReplacementExceptionQueryHandler),
        typeof(ReadCoverageReplacementExceptionForOwnerQueryHandler),
        typeof(PreviewCustomerCoverageTransferQueryHandler),
        typeof(RequestCoverageTransferCommandHandler),
        typeof(RecoverCoverageTransferRequestQueryHandler),
        typeof(ListCustomerCoverageTransfersQueryHandler),
        typeof(ReadCoverageTransferQueryHandler),
        typeof(DecideCoverageTransferConsentCommandHandler),
        typeof(RecoverCoverageTransferConsentQueryHandler),
        typeof(ReadCoverageTransferForOwnerQueryHandler),
        typeof(CreateCapacityChangeQuoteCommandHandler),
        typeof(ConvertCapacityQuoteCommandHandler),
        typeof(ReadCapacityChangeShopsQueryHandler),
        typeof(PreviewCapacityReductionCommandHandler),
        typeof(ReadCapacityReductionPreviewShopsQueryHandler),
        typeof(ScheduleCapacityReductionCommandHandler),
        typeof(ReadCapacityReductionQueryHandler),
        typeof(RecoverCapacityReductionQueryHandler),
        typeof(ReadCapacityReductionShopsQueryHandler),
        typeof(CreateCapacityReductionOrderCommandHandler),
        typeof(ResolveCapacityReductionCommandHandler),
        typeof(ReadCustomerSubscriptionCancellationQueryHandler),
        typeof(ScheduleSubscriptionCancellationCommandHandler),
        typeof(RecoverSubscriptionCancellationQueryHandler),
        typeof(WithdrawSubscriptionCancellationCommandHandler),
        typeof(RecoverSubscriptionCancellationWithdrawalQueryHandler),
        typeof(CloseShopCommandHandler),
        typeof(ListShopReopeningChoicesQueryHandler),
        typeof(RecordReopeningConsentCommandHandler),
        typeof(ProposeAccountClosureCommandHandler),
        typeof(ReadAccountClosureQueryHandler),
        typeof(ConfirmAccountClosureCommandHandler),
        typeof(ReadOwnerClosureProposalQueryHandler),
        typeof(RecordOwnerClosureNoticeCommandHandler),
        typeof(ReadPaymentProviderStatusQueryHandler),
        typeof(SelectPaymentProviderCommandHandler),
        typeof(RecoverPaymentProviderSelectionQueryHandler),
        typeof(ReadPaymentRoutingQueryHandler),
        typeof(ListPaymentReviewsQueryHandler),
        typeof(ReadPaymentReviewQueryHandler),
        typeof(DecidePaymentReviewCommandHandler),
        typeof(RecoverPaymentReviewDecisionQueryHandler),
        typeof(ListPaymentConfirmationsQueryHandler),
        typeof(ReadPaymentConfirmationDocumentQueryHandler),
        typeof(ReadManualPaymentQueryHandler),
        typeof(PreviewManualPaymentCommandHandler),
        typeof(ConfirmManualPaymentCommandHandler),
        typeof(RecoverManualPaymentQueryHandler),
        typeof(ReadManualPaymentEvidenceQueryHandler),
        typeof(ListRefundIntakeQueryHandler),
        typeof(RecheckRefundRequestCommandHandler),
        typeof(PreviewRefundApprovalCommandHandler),
        typeof(ApproveRefundCommandHandler),
        typeof(RecoverRefundApprovalQueryHandler),
        typeof(ReadBillingDocumentsQueryHandler),
        typeof(PreviewBillingDocumentUploadCommandHandler),
        typeof(UploadBillingDocumentCommandHandler),
        typeof(RecoverBillingDocumentUploadQueryHandler),
        typeof(PreviewBillingDocumentSupersessionCommandHandler),
        typeof(SupersedeBillingDocumentCommandHandler),
        typeof(ApplyShopAffiliationDecisionCommandHandler),
        typeof(RecordCoverageTransferReceiptCommandHandler),
        typeof(RecordCoverageTransferConsentCommandHandler),
        typeof(RecordCoverageExceptionConsentCommandHandler),
        typeof(RecordCoverageExceptionReceiptCommandHandler),
        typeof(RecordReplacementConsentCommandHandler),
        typeof(RecordCoverageSlotConsentCommandHandler),
        typeof(RecordCapacityReceiptCommandHandler),
        typeof(RecordReductionReceiptCommandHandler),
        typeof(AcknowledgeEntitlementSnapshotCommandHandler),
        typeof(ReconcileEntitlementSnapshotCommandHandler),
        typeof(RecordDeviceObservationCommandHandler),
        typeof(ReceiveShopRegistrationCommandHandler),
        typeof(ReadRegisteredShopsQueryHandler),
        typeof(CreateCheckoutOrderCommandHandler),
        typeof(AcceptCheckoutOrderCommandHandler),
        typeof(ReadCheckoutOrderQueryHandler),
        typeof(ReadCheckoutShopsQueryHandler),
        typeof(ReadCheckoutPaymentQueryHandler),
        typeof(ListCheckoutPaymentConfirmationsQueryHandler),
        typeof(ReadCheckoutPaymentConfirmationDocumentQueryHandler),
        typeof(StartCheckoutPaymentCommandHandler),
        typeof(VerifyCheckoutPaymentCommandHandler),
        typeof(SimulateCheckoutCaptureCommandHandler),
        typeof(CreateRefundRequestCommandHandler),
        typeof(ListRefundRequestsQueryHandler),
        typeof(ListCustomerBillingDocumentsQueryHandler),
        typeof(ReadCustomerBillingDocumentContentQueryHandler),
        typeof(ReceiveGatewayWebhookCommandHandler),
        typeof(ConfirmBillingContactProofCommandHandler),
    ];

    /// <summary>
    /// Production passes <c>typeof(Program).Assembly</c> and <see cref="Handlers"/>. The parameters exist only so the
    /// Api unit tests can run the same setup with their probe handlers; nothing else passes other values.
    /// </summary>
    internal static IServiceCollection AddLicensingMessaging(
        this IServiceCollection services,
        Assembly hostAssembly,
        IReadOnlyCollection<Type> handlers) =>
        services.AddInteliBillWolverine(hostAssembly, opts =>
        {
            opts.Discovery.DisableConventionalDiscovery();
            foreach (var handler in handlers)
                opts.Discovery.IncludeType(handler);
            // A failed handler's exception reaches ExceptionHandlingMiddleware, which logs it through the redactor as
            // it did for a Minimal API endpoint. Wolverine's own failure log would add the message's ToString() (a
            // caller, a signed proof, a payload) and the exception's text.
            opts.Policies.Add(new HandlerFailuresNotLogged());
            // Exception messages can carry request data; the span keeps the error status and exception type only.
            opts.Tracking.RecordExceptionsOnSpans = false;
        });

    private sealed class HandlerFailuresNotLogged : IHandlerPolicy
    {
        public void Apply(IReadOnlyList<HandlerChain> chains, GenerationRules rules, IServiceContainer container)
        {
            foreach (var chain in chains)
                chain.FailureLogLevel = LogLevel.None;
        }
    }
}
