using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Features.OfflineReconciliation.DTOs;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.OfflineReconciliation.Commands.SubmitRecoveryBundle;

/// <summary>
/// Accepts a support recovery bundle exported from a retired or revoked cashier's browser and files
/// every verifiable invoice in it for review. Nothing is posted here: an owner or manager approves
/// each case later (<c>RetryHistoricalLease</c>), which replays the stored envelope as frozen.
/// </summary>
public sealed partial class SubmitRecoveryBundleCommandHandler(
    RecoveryOperatorAuthorizer operatorAuthorizer,
    RecoveryInvoiceReceiver invoiceReceiver,
    IOfflineSubmissionRepository submissionRepository,
    ISaleRepository saleRepository,
    IReconciliationIssueRepository issueRepository,
    IReconciliationCaseEventRepository caseEventRepository,
    IOfflineSaleVarianceAnalyzer varianceAnalyzer,
    IUnitOfWork unitOfWork,
    IFinancialOperationExecutor operationExecutor,
    TimeProvider timeProvider,
    IOfflineExpiryAuthority expiryAuthority,
    IShopLicenceFence? licenceFence = null,
    IOfflineLicenceHistoryAuthority? licenceHistory = null)
{
    public const string BundleFormat = "intelibill.offline-recovery";
    public const int BundleVersion = 1;
    public const int MaxInvoices = 100;

    private static readonly SubmitRecoveryBundleCommandValidator Validator = new();

    private static readonly JsonSerializerOptions InvoiceSerializerOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.Recovery)]
    public async Task<ErrorOr<RecoverySubmissionResultDto>> HandleAsync(
        SubmitRecoveryBundleCommand command,
        CancellationToken cancellationToken)
    {
        var validation = Validator.Validate(command);
        if (!validation.IsValid)
        {
            return validation.Errors
                .Select(e => Error.Validation(e.ErrorCode, e.ErrorMessage))
                .ToList();
        }

        var operatorRole = await operatorAuthorizer.AuthorizeOperatorWithRoleAsync(
            command.ShopId,
            command.ActorUserId,
            command.Session,
            cancellationToken);
        if (operatorRole.IsError)
        {
            return operatorRole.Errors;
        }

        var bundle = command.Bundle;
        if (!string.Equals(bundle.Format, BundleFormat, StringComparison.Ordinal) || bundle.Version != BundleVersion)
        {
            return Errors.Recovery.BundleFormatUnsupported;
        }

        if (bundle.ShopId != command.ShopId)
        {
            return Errors.Recovery.BundleShopMismatch;
        }

        return await SubmitValidatedBundleAsync(command, operatorRole, bundle, cancellationToken);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<RecoverySubmissionResultDto>> SubmitValidatedBundleAsync(
        SubmitRecoveryBundleCommand command,
        ErrorOr<ShopRole> operatorRole,
        RecoveryBundle bundle,
        CancellationToken cancellationToken)
    {
        var checksum = ComputeChecksum(bundle.InvoicesJson);
        if (!string.Equals(checksum, bundle.Checksum, StringComparison.OrdinalIgnoreCase))
        {
            return Errors.Recovery.BundleChecksumMismatch;
        }

        var invoices = ReadInvoices(bundle.InvoicesJson);
        if (invoices is null)
        {
            return Errors.Recovery.BundleInvalid;
        }

        if (invoices.Count == 0)
        {
            return Errors.Recovery.BundleEmpty;
        }

        if (invoices.Count > MaxInvoices)
        {
            return Errors.Recovery.BundleTooLarge;
        }

        var context = new RecoveryContext(
            command.ShopId,
            command.ActorUserId,
            bundle.DeviceId.Trim(),
            FinancialOperationHasher.NormalizeKey(command.OperationId)!);

        var requestHash = FinancialOperationHasher.Compute(new RecoveryPayload(context.DeviceId, checksum));
        var scope = new FinancialOperationScope(command.ShopId, FinancialOperationType.OfflineRecoverySubmission, context.OperationKey)
        {
            SuspensionAction = LicenceAction.Recovery,
            RecheckReplayAuthority = ct => operatorAuthorizer.AuthorizeOperatorAsync(
                command.ShopId,
                command.ActorUserId,
                command.Session,
                ct),
            RecheckBeforeCommit = ct => operatorAuthorizer.AuthorizeOperatorAsync(command.ShopId, command.ActorUserId, command.Session, ct),
        };

        using var deviceAuditScope = invoiceReceiver.BeginDeviceAuditScope(
            command.ActorUserId,
            operatorRole.Value,
            context.DeviceId);

        return await operationExecutor.ExecuteAsync(
            scope,
            command.ActorUserId,
            command.ShopId,
            requestHash,
            ct => RecoverAsync(context, invoices, ct),
            cancellationToken);
    }

    private async Task<ErrorOr<RecoverySubmissionResultDto>> RecoverAsync(
        RecoveryContext context,
        List<OfflineSaleSyncCommand> invoices,
        CancellationToken cancellationToken)
    {
        if (await submissionRepository.LockDeviceIntakeAsync(
            context.ShopId,
            context.DeviceId,
            cancellationToken) == RowLockOutcome.TimedOut)
        {
            return Errors.Reconciliation.ConcurrentChange;
        }

        ShopLicenceLease? fencedLicence = null;
        if (licenceFence is not null)
        {
            var entered = await licenceFence.EnterAsync(context.ShopId, LicenceAction.Recovery, cancellationToken);
            if (entered.IsError)
            {
                return entered.Errors;
            }

            if (entered.Value.CurrentDecision().EnforcedDenial() is { } denial)
            {
                return denial;
            }

            fencedLicence = entered.Value;
        }

        var now = timeProvider.GetUtcNow();
        var results = new List<RecoveryInvoiceResultDto>(invoices.Count);
        foreach (var invoice in invoices)
        {
            var outcome = await RecoverInvoiceAsync(context, invoice, now, fencedLicence, cancellationToken);
            if (outcome.IsError)
            {
                return outcome.Errors;
            }

            results.Add(outcome.Value);
        }

        return new RecoverySubmissionResultDto(context.OperationKey, results);
    }

    private async Task<ErrorOr<RecoveryInvoiceResultDto>> RecoverInvoiceAsync(
        RecoveryContext context,
        OfflineSaleSyncCommand sale,
        DateTimeOffset now,
        ShopLicenceLease? fencedLicence,
        CancellationToken cancellationToken)
    {
        var (received, rejection) = await invoiceReceiver.ReceiveSubmissionAsync(context, sale, now, cancellationToken);
        if (rejection is not null)
        {
            return rejection;
        }

        var submission = received!.Submission;
        var incomingLease = received.IncomingLease;

        var held = new HeldInvoice(
            context,
            submission.ClientSaleId,
            submission.InvoiceNumber,
            submission.Id,
            submission.SubmittedByUserId,
            now);
        var storedSale = OfflineSubmissionPayload.TryReadValidated(context.ShopId, submission);
        if (storedSale is null)
        {
            var corrupted = await OpenLicenceHistoryAsync(held, Errors.OfflineLicenceHistory.EvidenceInvalid,
                new(Errors.OfflineLicenceHistory.EvidenceInvalid.Code, "PayloadCorrupted", "payloadJson"), cancellationToken);
            return corrupted;
        }

        var lease = await invoiceReceiver.ResolveEffectiveLeaseAsync(context.ShopId, submission, incomingLease, cancellationToken);
        var review = new ReviewInput(fencedLicence, submission, storedSale, lease, now);

        // Existing canonical history hold takes precedence immediately after receipt capture, including linked envelopes.
        var existingHistory = await issueRepository.FindCanonicalHistoryCaseAsync(
                context.ShopId, submission.Id, includeResolvedTypedCase: false, cancellationToken);
        if (existingHistory is not null)
        {
            return await AttachToExistingHistoryAsync(held, review, existingHistory, cancellationToken);
        }

        // Prior non-history unresolved case on an unlinked envelope keeps that case; attach any licence conflict to it.
        if (submission.SaleId is null)
        {
            var open = await issueRepository.FindUnresolvedPrePostingByEnvelopeAsync(context.ShopId, submission.Id, cancellationToken)
                ?? await issueRepository.FindUnresolvedByEnvelopeAsync(context.ShopId, submission.Id, cancellationToken);
            if (open is not null)
            {
                return await AttachToOpenCaseAsync(held, review, open, cancellationToken);
            }
        }

        var existing = await saleRepository.GetByClientSaleIdAsync(
            context.ShopId,
            submission.DeviceId,
            submission.ClientSaleId,
            cancellationToken);
        if (existing is not null)
        {
            return await ResolveAlreadyPostedAsync(held, submission, existing, cancellationToken);
        }

        return await FileForReviewAsync(held, review, cancellationToken);
    }

    private static string ComputeChecksum(string invoicesJson) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(invoicesJson)));

    private static List<OfflineSaleSyncCommand>? ReadInvoices(string invoicesJson)
    {
        List<OfflineSaleSyncCommand?>? invoices;
        try
        {
            invoices = JsonSerializer.Deserialize<List<OfflineSaleSyncCommand?>>(invoicesJson, InvoiceSerializerOptions);
        }
        catch (JsonException)
        {
            return null;
        }

        if (invoices is null || invoices.Any(invoice => invoice is null || (invoice.Items?.Any(line => line is null) ?? false)))
        {
            return null;
        }

        return [.. invoices.Select(invoice => AsSyncEndpointReadsIt(invoice!))];
    }

    private static OfflineSaleSyncCommand AsSyncEndpointReadsIt(OfflineSaleSyncCommand invoice)
    {
        if (invoice.Items is null)
        {
            return invoice;
        }

        return invoice with
        {
            Items = [.. invoice.Items.Select(line => line.NormalizeForSubmission(invoice.FrozenReceipt))],
        };
    }

    internal sealed record RecoveryContext(Guid ShopId, Guid OperatorUserId, string DeviceId, string OperationKey);

    private sealed record HeldInvoice(
        RecoveryContext Context,
        string ClientSaleId,
        string InvoiceNumber,
        Guid SubmissionId,
        Guid CaseCreatedByUserId,
        DateTimeOffset Now);

    internal sealed record ReceivedInvoice(OfflineSubmission Submission, InvoiceLease IncomingLease);

    private sealed record ReviewInput(
        ShopLicenceLease? FencedLicence,
        OfflineSubmission Submission,
        OfflineSaleSyncCommand StoredSale,
        InvoiceLease Lease,
        DateTimeOffset Now);

    private sealed record RecoveryPayload(string DeviceId, string Checksum);
}
