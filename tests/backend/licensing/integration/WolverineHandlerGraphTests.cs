using System.Text.RegularExpressions;
using System.Reflection;
using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine.Runtime;
using Wolverine.Runtime.Handlers;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Licensing discovers its handlers by convention in Licensing.Application, as merchant does. The discovered set must be
/// exactly the handlers controllers dispatch to: an inner workflow named <c>*Handler</c> would become a handler too.
/// </summary>
public sealed partial class WolverineHandlerGraphTests
{
    /// <summary>Every handler licensing controllers dispatch to, by full name.</summary>
    private static readonly string[] Expected =
    [
        "Intelibill.Licensing.Application.AdminIdentities.AcceptAdminInvitationCommandHandler",
        "Intelibill.Licensing.Application.AdminIdentities.AuthorizeInvitationManagementQueryHandler",
        "Intelibill.Licensing.Application.AdminIdentities.CompleteMfaEnrollmentCommandHandler",
        "Intelibill.Licensing.Application.AdminIdentities.ContinueRecoveryEnrollmentCommandHandler",
        "Intelibill.Licensing.Application.AdminIdentities.InviteAdminCommandHandler",
        "Intelibill.Licensing.Application.AdminIdentities.ListAdminCapabilitiesQueryHandler",
        "Intelibill.Licensing.Application.AdminIdentities.ListAdminDeviceSessionsQueryHandler",
        "Intelibill.Licensing.Application.AdminIdentities.RedeemRecoveryCodeCommandHandler",
        "Intelibill.Licensing.Application.AdminIdentities.RedeemRecoveryResetCommandHandler",
        "Intelibill.Licensing.Application.AdminIdentities.RefreshAdminSessionCommandHandler",
        "Intelibill.Licensing.Application.AdminIdentities.ReviewRecoveryResetCommandHandler",
        "Intelibill.Licensing.Application.AdminIdentities.RevokeAdminDeviceSessionCommandHandler",
        "Intelibill.Licensing.Application.AdminIdentities.SignInAdminCommandHandler",
        "Intelibill.Licensing.Application.AdminIdentities.SignOutAdminCommandHandler",
        "Intelibill.Licensing.Application.AdminIdentities.StartMfaEnrollmentCommandHandler",
        "Intelibill.Licensing.Application.AdminIdentities.UpdateAdminCapabilitiesCommandHandler",
        "Intelibill.Licensing.Application.Audit.ReadAdminAuditQueryHandler",
        "Intelibill.Licensing.Application.Billing.ReadBillingAccountAccessQueryHandler",
        "Intelibill.Licensing.Application.BillingAccounts.AcceptBillingInvitationCommandHandler",
        "Intelibill.Licensing.Application.BillingAccounts.AcceptBillingOwnershipTransferCommandHandler",
        "Intelibill.Licensing.Application.BillingAccounts.CreateBillingAccountCommandHandler",
        "Intelibill.Licensing.Application.BillingAccounts.EditBillingMemberNameCommandHandler",
        "Intelibill.Licensing.Application.BillingAccounts.IssueBillingInvitationCommandHandler",
        "Intelibill.Licensing.Application.BillingAccounts.IssueBillingInvitationProofCommandHandler",
        "Intelibill.Licensing.Application.BillingAccounts.IssueBillingOwnershipTransferCommandHandler",
        "Intelibill.Licensing.Application.BillingAccounts.ListBillingAccountsQueryHandler",
        "Intelibill.Licensing.Application.BillingAccounts.LookupBillingMemberQueryHandler",
        "Intelibill.Licensing.Application.BillingAccounts.PreviewBillingOwnershipTransferQueryHandler",
        "Intelibill.Licensing.Application.BillingAccounts.ReadBillingInvitationInboxQueryHandler",
        "Intelibill.Licensing.Application.BillingAccounts.ReadBillingOwnerRevisionQueryHandler",
        "Intelibill.Licensing.Application.BillingAccounts.ReadBillingOwnershipInboxQueryHandler",
        "Intelibill.Licensing.Application.BillingAccounts.ReadBillingRosterQueryHandler",
        "Intelibill.Licensing.Application.BillingAccounts.RecoverBillingOwnershipAcceptanceQueryHandler",
        "Intelibill.Licensing.Application.BillingAccounts.RecoverBillingOwnershipIssueQueryHandler",
        "Intelibill.Licensing.Application.BillingAccounts.RemoveBillingManagerCommandHandler",
        "Intelibill.Licensing.Application.Bootstrap.ConsumeBootstrapProofCommandHandler",
        "Intelibill.Licensing.Application.Bootstrap.ReadBootstrapContextQueryHandler",
        "Intelibill.Licensing.Application.Bootstrap.ResumeBootstrapEnrollmentCommandHandler",
        "Intelibill.Licensing.Application.Catalogue.ListPlanDraftsQueryHandler",
        "Intelibill.Licensing.Application.Catalogue.PreviewPlanPublicationCommandHandler",
        "Intelibill.Licensing.Application.Catalogue.PreviewTrialPolicyPublicationCommandHandler",
        "Intelibill.Licensing.Application.Catalogue.PublishPlanVersionCommandHandler",
        "Intelibill.Licensing.Application.Catalogue.PublishTrialPolicyVersionCommandHandler",
        "Intelibill.Licensing.Application.Catalogue.ReadBillingChangeStampsQueryHandler",
        "Intelibill.Licensing.Application.Catalogue.ReadCatalogueHistoryQueryHandler",
        "Intelibill.Licensing.Application.Catalogue.ReadPublishedCatalogueQueryHandler",
        "Intelibill.Licensing.Application.Catalogue.ReadPublishedPlanVersionQueryHandler",
        "Intelibill.Licensing.Application.Catalogue.ReadTrialPolicyDraftQueryHandler",
        "Intelibill.Licensing.Application.Catalogue.RecoverCataloguePublicationQueryHandler",
        "Intelibill.Licensing.Application.Catalogue.RecoverPlanRetirementQueryHandler",
        "Intelibill.Licensing.Application.Catalogue.RetirePlanVersionCommandHandler",
        "Intelibill.Licensing.Application.Catalogue.SavePlanDraftCommandHandler",
        "Intelibill.Licensing.Application.Catalogue.SaveTrialPolicyDraftCommandHandler",
        "Intelibill.Licensing.Application.Changes.CreateCapacityReductionOrderCommandHandler",
        "Intelibill.Licensing.Application.Changes.PreviewCapacityReductionCommandHandler",
        "Intelibill.Licensing.Application.Changes.ReadCapacityReductionPreviewShopsQueryHandler",
        "Intelibill.Licensing.Application.Changes.ReadCapacityReductionQueryHandler",
        "Intelibill.Licensing.Application.Changes.ReadCapacityReductionShopsQueryHandler",
        "Intelibill.Licensing.Application.Changes.RecoverCapacityReductionQueryHandler",
        "Intelibill.Licensing.Application.Changes.ResolveCapacityReductionCommandHandler",
        "Intelibill.Licensing.Application.Changes.ScheduleCapacityReductionCommandHandler",
        "Intelibill.Licensing.Application.Coverage.ApplyShopAffiliationDecisionCommandHandler",
        "Intelibill.Licensing.Application.Coverage.ApproveCoverageExceptionCommandHandler",
        "Intelibill.Licensing.Application.Coverage.ApproveCoverageTransferCommandHandler",
        "Intelibill.Licensing.Application.Coverage.AssignCoverageSlotCommandHandler",
        "Intelibill.Licensing.Application.Coverage.DecideCoverageTransferConsentCommandHandler",
        "Intelibill.Licensing.Application.Coverage.ListCoverageExceptionsQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ListCoverageTransfersQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ListCustomerCoverageTransfersQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ListShopAffiliationsQueryHandler",
        "Intelibill.Licensing.Application.Coverage.PreviewCoverageExceptionCommandHandler",
        "Intelibill.Licensing.Application.Coverage.PreviewCoverageTransferCommandHandler",
        "Intelibill.Licensing.Application.Coverage.PreviewCustomerCoverageTransferQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ReadCoverageReplacementExceptionForOwnerQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ReadCoverageReplacementExceptionsQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ReadCoverageReplacementForOwnerQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ReadCoverageReplacementsQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ReadCoverageSlotForOwnerQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ReadCoverageSlotsQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ReadCoverageTransferForOwnerQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ReadCoverageTransferQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ReadDevicePermitsQueryHandler",
        "Intelibill.Licensing.Application.Coverage.ReadShopAffiliationForOwnerQueryHandler",
        "Intelibill.Licensing.Application.Coverage.RecoverCoverageExceptionApprovalQueryHandler",
        "Intelibill.Licensing.Application.Coverage.RecoverCoverageReplacementExceptionQueryHandler",
        "Intelibill.Licensing.Application.Coverage.RecoverCoverageReplacementQueryHandler",
        "Intelibill.Licensing.Application.Coverage.RecoverCoverageSlotAssignmentQueryHandler",
        "Intelibill.Licensing.Application.Coverage.RecoverCoverageTransferApprovalQueryHandler",
        "Intelibill.Licensing.Application.Coverage.RecoverCoverageTransferConsentQueryHandler",
        "Intelibill.Licensing.Application.Coverage.RecoverCoverageTransferRequestQueryHandler",
        "Intelibill.Licensing.Application.Coverage.RequestCoverageReplacementExceptionCommandHandler",
        "Intelibill.Licensing.Application.Coverage.RequestCoverageTransferCommandHandler",
        "Intelibill.Licensing.Application.Coverage.RequestShopAffiliationCommandHandler",
        "Intelibill.Licensing.Application.Coverage.ScheduleCoverageReplacementCommandHandler",
        "Intelibill.Licensing.Application.Documents.ListCustomerBillingDocumentsQueryHandler",
        "Intelibill.Licensing.Application.Documents.PreviewBillingDocumentSupersessionCommandHandler",
        "Intelibill.Licensing.Application.Documents.PreviewBillingDocumentUploadCommandHandler",
        "Intelibill.Licensing.Application.Documents.ReadBillingDocumentsQueryHandler",
        "Intelibill.Licensing.Application.Documents.ReadCustomerBillingDocumentContentQueryHandler",
        "Intelibill.Licensing.Application.Documents.RecoverBillingDocumentUploadQueryHandler",
        "Intelibill.Licensing.Application.Documents.SupersedeBillingDocumentCommandHandler",
        "Intelibill.Licensing.Application.Documents.UploadBillingDocumentCommandHandler",
        "Intelibill.Licensing.Application.Entitlements.AcknowledgeEntitlementSnapshotCommandHandler",
        "Intelibill.Licensing.Application.Entitlements.ReconcileEntitlementSnapshotCommandHandler",
        "Intelibill.Licensing.Application.Entitlements.RecordCapacityReceiptCommandHandler",
        "Intelibill.Licensing.Application.Entitlements.RecordCoverageExceptionConsentCommandHandler",
        "Intelibill.Licensing.Application.Entitlements.RecordCoverageExceptionReceiptCommandHandler",
        "Intelibill.Licensing.Application.Entitlements.RecordCoverageSlotConsentCommandHandler",
        "Intelibill.Licensing.Application.Entitlements.RecordCoverageTransferConsentCommandHandler",
        "Intelibill.Licensing.Application.Entitlements.RecordCoverageTransferReceiptCommandHandler",
        "Intelibill.Licensing.Application.Entitlements.RecordDeviceObservationCommandHandler",
        "Intelibill.Licensing.Application.Entitlements.RecordReductionReceiptCommandHandler",
        "Intelibill.Licensing.Application.Entitlements.RecordReplacementConsentCommandHandler",
        "Intelibill.Licensing.Application.Grants.GrantComplimentaryAccessCommandHandler",
        "Intelibill.Licensing.Application.Grants.PreviewComplimentaryGrantCommandHandler",
        "Intelibill.Licensing.Application.Grants.RecoverComplimentaryGrantQueryHandler",
        "Intelibill.Licensing.Application.Notifications.ApproveBillingContactCommandHandler",
        "Intelibill.Licensing.Application.Notifications.ConfirmBillingContactProofCommandHandler",
        "Intelibill.Licensing.Application.Notifications.ConfirmBillingContactSelfConsentCommandHandler",
        "Intelibill.Licensing.Application.Notifications.ListBillingContactsQueryHandler",
        "Intelibill.Licensing.Application.Notifications.ReadAccountLicenseNoticesQueryHandler",
        "Intelibill.Licensing.Application.Notifications.ReadProviderLicenseNoticesQueryHandler",
        "Intelibill.Licensing.Application.Notifications.ReadShopLicenseNoticesQueryHandler",
        "Intelibill.Licensing.Application.Notifications.RevokeBillingContactByHolderCommandHandler",
        "Intelibill.Licensing.Application.Notifications.RevokeBillingContactByOwnerCommandHandler",
        "Intelibill.Licensing.Application.Payments.AcceptCheckoutOrderCommandHandler",
        "Intelibill.Licensing.Application.Payments.ConfirmManualPaymentCommandHandler",
        "Intelibill.Licensing.Application.Payments.CreateCheckoutOrderCommandHandler",
        "Intelibill.Licensing.Application.Payments.DecidePaymentReviewCommandHandler",
        "Intelibill.Licensing.Application.Payments.ListCheckoutPaymentConfirmationsQueryHandler",
        "Intelibill.Licensing.Application.Payments.ListPaymentConfirmationsQueryHandler",
        "Intelibill.Licensing.Application.Payments.ListPaymentReviewsQueryHandler",
        "Intelibill.Licensing.Application.Payments.PreviewManualPaymentCommandHandler",
        "Intelibill.Licensing.Application.Payments.ReadCheckoutOrderQueryHandler",
        "Intelibill.Licensing.Application.Payments.ReadCheckoutPaymentConfirmationDocumentQueryHandler",
        "Intelibill.Licensing.Application.Payments.ReadCheckoutPaymentQueryHandler",
        "Intelibill.Licensing.Application.Payments.ReadCheckoutShopsQueryHandler",
        "Intelibill.Licensing.Application.Payments.ReadManualPaymentEvidenceQueryHandler",
        "Intelibill.Licensing.Application.Payments.ReadManualPaymentQueryHandler",
        "Intelibill.Licensing.Application.Payments.ReadPaymentConfirmationDocumentQueryHandler",
        "Intelibill.Licensing.Application.Payments.ReadPaymentProviderStatusQueryHandler",
        "Intelibill.Licensing.Application.Payments.ReadPaymentReviewQueryHandler",
        "Intelibill.Licensing.Application.Payments.ReadPaymentRoutingQueryHandler",
        "Intelibill.Licensing.Application.Payments.ReceiveGatewayWebhookCommandHandler",
        "Intelibill.Licensing.Application.Payments.RecoverManualPaymentQueryHandler",
        "Intelibill.Licensing.Application.Payments.RecoverPaymentProviderSelectionQueryHandler",
        "Intelibill.Licensing.Application.Payments.RecoverPaymentReviewDecisionQueryHandler",
        "Intelibill.Licensing.Application.Payments.SelectPaymentProviderCommandHandler",
        "Intelibill.Licensing.Application.Payments.SimulateCheckoutCaptureCommandHandler",
        "Intelibill.Licensing.Application.Payments.StartCheckoutPaymentCommandHandler",
        "Intelibill.Licensing.Application.Payments.VerifyCheckoutPaymentCommandHandler",
        "Intelibill.Licensing.Application.Refunds.ApproveRefundCommandHandler",
        "Intelibill.Licensing.Application.Refunds.CreateRefundRequestCommandHandler",
        "Intelibill.Licensing.Application.Refunds.ListRefundIntakeQueryHandler",
        "Intelibill.Licensing.Application.Refunds.ListRefundRequestsQueryHandler",
        "Intelibill.Licensing.Application.Refunds.PreviewRefundApprovalCommandHandler",
        "Intelibill.Licensing.Application.Refunds.RecheckRefundRequestCommandHandler",
        "Intelibill.Licensing.Application.Refunds.RecoverRefundApprovalQueryHandler",
        "Intelibill.Licensing.Application.Registrations.ReadRegisteredShopsQueryHandler",
        "Intelibill.Licensing.Application.Registrations.ReceiveShopRegistrationCommandHandler",
        "Intelibill.Licensing.Application.Reporting.ReadAccessAttentionQueryHandler",
        "Intelibill.Licensing.Application.Reporting.ReadAccessOverviewQueryHandler",
        "Intelibill.Licensing.Application.Reporting.ReadAccountTimelineQueryHandler",
        "Intelibill.Licensing.Application.Reporting.ReadBillingDescriptorsQueryHandler",
        "Intelibill.Licensing.Application.Reporting.ReadFinanceAttentionQueryHandler",
        "Intelibill.Licensing.Application.Reporting.ReadMerchantOrderLookupQueryHandler",
        "Intelibill.Licensing.Application.Reporting.ReadMoneyReportQueryHandler",
        "Intelibill.Licensing.Application.Reporting.ReadProviderBillingLookupQueryHandler",
        "Intelibill.Licensing.Application.Restrictions.CloseShopCommandHandler",
        "Intelibill.Licensing.Application.Restrictions.ConfirmAccountClosureCommandHandler",
        "Intelibill.Licensing.Application.Restrictions.ConfirmReopeningCommandHandler",
        "Intelibill.Licensing.Application.Restrictions.ConfirmSuspensionCommandHandler",
        "Intelibill.Licensing.Application.Restrictions.ConfirmSuspensionReleaseCommandHandler",
        "Intelibill.Licensing.Application.Restrictions.ListShopReopeningChoicesQueryHandler",
        "Intelibill.Licensing.Application.Restrictions.ListSuspensionsQueryHandler",
        "Intelibill.Licensing.Application.Restrictions.PreviewReopeningCommandHandler",
        "Intelibill.Licensing.Application.Restrictions.PreviewSuspensionCommandHandler",
        "Intelibill.Licensing.Application.Restrictions.PreviewSuspensionReleaseCommandHandler",
        "Intelibill.Licensing.Application.Restrictions.ProposeAccountClosureCommandHandler",
        "Intelibill.Licensing.Application.Restrictions.ReadAccountClosureQueryHandler",
        "Intelibill.Licensing.Application.Restrictions.ReadOwnerClosureProposalQueryHandler",
        "Intelibill.Licensing.Application.Restrictions.ReadSuspensionQueryHandler",
        "Intelibill.Licensing.Application.Restrictions.RecordOwnerClosureNoticeCommandHandler",
        "Intelibill.Licensing.Application.Restrictions.RecordReopeningConsentCommandHandler",
        "Intelibill.Licensing.Application.Status.ReadAccountClosuresQueryHandler",
        "Intelibill.Licensing.Application.Status.ReadAccountStatusQueryHandler",
        "Intelibill.Licensing.Application.Status.ReadCustomerAccountStatusQueryHandler",
        "Intelibill.Licensing.Application.Status.ReadCustomerShopStatusQueryHandler",
        "Intelibill.Licensing.Application.Status.ReadShopStatusQueryHandler",
        "Intelibill.Licensing.Application.Status.ReadSubscriptionCancellationQueryHandler",
        "Intelibill.Licensing.Application.Subscriptions.ConvertCapacityQuoteCommandHandler",
        "Intelibill.Licensing.Application.Subscriptions.CreateCapacityChangeQuoteCommandHandler",
        "Intelibill.Licensing.Application.Subscriptions.ReadCapacityChangeShopsQueryHandler",
        "Intelibill.Licensing.Application.Subscriptions.ReadCustomerSubscriptionCancellationQueryHandler",
        "Intelibill.Licensing.Application.Subscriptions.RecoverSubscriptionCancellationQueryHandler",
        "Intelibill.Licensing.Application.Subscriptions.RecoverSubscriptionCancellationWithdrawalQueryHandler",
        "Intelibill.Licensing.Application.Subscriptions.ScheduleSubscriptionCancellationCommandHandler",
        "Intelibill.Licensing.Application.Subscriptions.WithdrawSubscriptionCancellationCommandHandler",
        "Intelibill.Licensing.Application.Trials.ApplyShopTrialConsentCommandHandler",
        "Intelibill.Licensing.Application.Trials.ExtendTrialCommandHandler",
        "Intelibill.Licensing.Application.Trials.PreviewShopTrialQueryHandler",
        "Intelibill.Licensing.Application.Trials.PreviewTrialExtensionCommandHandler",
        "Intelibill.Licensing.Application.Trials.RecoverTrialExtensionQueryHandler",
    ];

    [Fact]
    public async Task The_registered_handlers_are_exactly_the_listed_ones()
    {
        await using var api = DispatchHosts.Licensing();

        var handlers = DispatchHosts.Chains(api.Services)
            .SelectMany(chain => chain.Handlers)
            .Select(handler => handler.HandlerType.FullName!)
            .Distinct()
            .Order(StringComparer.Ordinal);

        Assert.Equal(Expected, handlers);
    }

    /// <summary>
    /// A message dispatches to exactly one handler: one chain per message type, one handler call per chain. A second
    /// <c>Handle</c> for the same message (in another class, or an overload) would run both or fail at dispatch.
    /// </summary>
    [Fact]
    public async Task Every_message_type_has_one_chain_with_one_handler()
    {
        await using var api = DispatchHosts.Licensing();

        var chains = DispatchHosts.Chains(api.Services);

        Assert.Equal(Expected.Length, chains.Length);
        Assert.Empty(chains
            .GroupBy(chain => chain.MessageType)
            .Where(type => type.Count() > 1)
            .Select(type => type.Key.Name));
        Assert.Empty(chains.Where(chain => chain.Handlers.Count != 1).Select(chain => chain.MessageType.Name));
    }

    /// <summary>
    /// The messages the licensing controllers construct are exactly the handled ones: none is dispatched without a
    /// handler chain, and no handler waits for a message nothing sends. Only controllers dispatch, so their sources are
    /// the dispatch sites.
    /// </summary>
    [Fact]
    public async Task Controllers_dispatch_exactly_the_handled_messages()
    {
        await using var api = DispatchHosts.Licensing();
        var handled = DispatchHosts.Chains(api.Services)
            .Select(chain => chain.MessageType.Name)
            .ToHashSet(StringComparer.Ordinal);

        var sources = Path.Combine(ProjectPaths.Root, "src/backend/licensing/Intelibill.Licensing.Api");
        var constructed = Directory.EnumerateFiles(sources, "*Controller.cs", SearchOption.AllDirectories)
            .SelectMany(file => ConstructedMessage().Matches(File.ReadAllText(file)))
            .Select(match => match.Groups["type"].Value)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(handled.Order(StringComparer.Ordinal), constructed.Order(StringComparer.Ordinal));
    }

    [GeneratedRegex(@"\bnew\s+(?<type>\w+(?:Command|Query))\s*\(")]
    private static partial Regex ConstructedMessage();

    /// <summary>
    /// Wolverine builds a handler from its constructor and ignores service keys: it resolved an unkeyed
    /// <see cref="TimeProvider"/> to a keyed billing clock. A handler takes such a service through a registered wrapper.
    /// </summary>
    [Fact]
    public async Task No_handler_takes_a_service_that_has_keyed_registrations()
    {
        HashSet<Type> keyed = [];
        await using var api = DispatchHosts.Licensing(services => keyed = services
            .Where(service => service.IsKeyedService)
            .Select(service => service.ServiceType)
            .ToHashSet());

        var parameters = DispatchHosts.Chains(api.Services)
            .SelectMany(chain => chain.Handlers)
            .SelectMany(handler => handler.HandlerType.GetConstructors()
                .SelectMany(constructor => constructor.GetParameters())
                .Concat(handler.Method.GetParameters()));

        Assert.Empty(parameters
            .Where(parameter => keyed.Contains(parameter.ParameterType))
            .Select(parameter => $"{parameter.Member.DeclaringType!.Name}({parameter.Name})"));
    }

    /// <summary>
    /// Wolverine decides per dependency whether to ask the container or to build it itself from its constructor (keys
    /// ignored, a test's lambda override bypassed, a scoped service made twice in one message). The generated code must
    /// construct only the handler and locate every dependency from the message's scope. Compiled at run time here on
    /// every path, from production's registrations, so the source is what <c>codegen write</c> writes.
    /// </summary>
    [Fact]
    public async Task Generated_handlers_locate_every_dependency_from_the_message_scope()
    {
        await using var api = DispatchHosts.Licensing(services => services.CritterStackDefaults(options =>
        {
            options.Production.GeneratedCodeMode = TypeLoadMode.Dynamic;
            options.Production.AssertAllPreGeneratedTypesExist = false;
        }));
        var graph = DispatchHosts.Graph(api.Services);

        Assert.NotEmpty(graph.Chains);
        Assert.All(graph.Chains, chain =>
        {
            var handler = graph.HandlerFor(chain.MessageType)!.GetType();
            var code = SourceCode(chain);
            Assert.Contains($"class {handler.Name}", code, StringComparison.Ordinal);
            var handlerTypes = chain.Handlers.Select(call => call.HandlerType.FullName!).ToHashSet();
            Assert.All(Constructed().Matches(code), match => Assert.Contains(match.Groups["type"].Value, handlerTypes));
            Assert.All(Located().Matches(code), match => Assert.Equal("serviceScope.ServiceProvider", match.Groups["from"].Value));
            Assert.NotEmpty(Located().Matches(code));
        });
    }

    /// <summary>
    /// The handler classes the host loaded (pre-generated on the script and CI path) hold no dependency Wolverine
    /// resolved once for them, as it does for a singleton: their only constructor parameter is the scope factory.
    /// </summary>
    [Fact]
    public async Task Loaded_handler_classes_take_only_the_scope_factory()
    {
        await using var api = DispatchHosts.Licensing();
        var graph = DispatchHosts.Graph(api.Services);

        Assert.NotEmpty(graph.Chains);
        Assert.All(graph.Chains, chain => Assert.Equal(
            [typeof(IServiceScopeFactory)],
            graph.HandlerFor(chain.MessageType)!.GetType().GetConstructors().Single().GetParameters()
                .Select(parameter => parameter.ParameterType)));
    }

    /// <summary>Wolverine keeps the source of a chain it compiled at run time on an internal property.</summary>
    private static string SourceCode(HandlerChain chain) =>
        (string?)typeof(HandlerChain).GetProperty("SourceCode", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(chain)
        ?? throw new InvalidOperationException($"No source was kept for {chain.MessageType.Name}.");

    [GeneratedRegex(@"\bnew\s+(?<type>[A-Za-z_][\w.]*)\s*\(")]
    private static partial Regex Constructed();

    [GeneratedRegex(@"GetRequiredService<[^>]+>\((?<from>[^)]*)\)")]
    private static partial Regex Located();

    [Fact]
    public async Task Dispatch_writes_no_failure_log_and_no_exception_event_of_its_own()
    {
        await using var api = DispatchHosts.Licensing();

        var options = api.Services.GetRequiredService<IWolverineRuntime>().Options;

        Assert.False(options.Tracking.RecordExceptionsOnSpans);
        Assert.All(DispatchHosts.Chains(api.Services), chain => Assert.Equal(LogLevel.None, chain.FailureLogLevel));
    }
}
