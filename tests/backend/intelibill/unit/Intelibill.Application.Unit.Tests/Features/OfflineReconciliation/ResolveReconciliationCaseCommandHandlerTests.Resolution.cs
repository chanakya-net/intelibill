using Intelibill.Application.Unit.Tests.Infrastructure;
using Intelibill.Application.Features.Expiry;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Features.OfflineReconciliation;
using Intelibill.Application.Features.OfflineReconciliation.Commands.ResolveReconciliationCase;
using Intelibill.Application.Features.OfflineReconciliation.DTOs;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Update;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using DomainInventory = Intelibill.Domain.Entities.Inventory;

namespace Intelibill.Application.Unit.Tests.Features.OfflineReconciliation;

public sealed partial class ResolveReconciliationCaseCommandHandlerTests
{
    [Fact]
    public async Task LinkExistingSale_IdenticalSale_LinksEnvelopeAndCase()
    {
        var envelope = Envelope(OfflineSubmissionSource.Sync, asserted: _staff.Id, original: _staff.Id);
        var issue = Case(ReconciliationIssueType.ProvenanceReview, Errors.OfflineReconciliation.IssuerNotSubmitter.Code, envelope.Id);
        var sale = SaleFor(envelope, envelope.PayloadHash);
        _saleRepository.GetByIdAsync(sale.Id, _shop.Id, Arg.Any<CancellationToken>()).Returns(sale);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.LinkExistingSale, sale.Id));

        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        Assert.Equal(sale.Id, envelope.SaleId);
        Assert.Equal(sale.Id, issue.SaleId);
        Assert.Equal(ReconciliationCaseStatus.Resolved, issue.Status);
    }

    [Fact]
    public async Task LinkExistingSale_EscalatedCaseWhoseEnvelopePostedLater_Links()
    {
        // A recovered legacy invoice escalated for provenance, then synced unchanged by its cashier.
        var envelope = Envelope(OfflineSubmissionSource.Recovery, asserted: null, original: null);
        var issue = Case(ReconciliationIssueType.ProvenanceReview, Errors.OfflineReconciliation.ProvenanceUnknown.Code, envelope.Id);
        issue.Escalate(_owner.Id, Now);
        var sale = SaleFor(envelope, envelope.PayloadHash);
        envelope.LinkSale(sale.Id);
        _saleRepository.GetByIdAsync(sale.Id, _shop.Id, Arg.Any<CancellationToken>()).Returns(sale);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.LinkExistingSale, sale.Id));

        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        Assert.Equal(ReconciliationCaseStatus.Resolved, issue.Status);
        Assert.Equal(sale.Id, issue.SaleId);
        Assert.Equal(sale.Id, envelope.SaleId);
        Assert.Equal(ReconciliationCaseStatus.Escalated, Assert.Single(_events).FromStatus);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("OfflineReconciliation.IssueTimeInFuture")]
    [InlineData("OfflineReconciliation.IssueTimeBeforeLease")]
    [InlineData("OfflineReconciliation.IssueFiscalYearMismatch")]
    [InlineData("OfflineReconciliation.IssuedAfterLeaseExpiry")]
    public async Task RetryHistoricalLease_OnTimingHold_PostsTheClaimedIssueTime(string code)
    {
        var envelope = Envelope(OfflineSubmissionSource.Sync, asserted: _staff.Id, original: _staff.Id);
        var issue = Case(ReconciliationIssueType.IssueTimingReview, code, envelope.Id);
        StubLease();
        var staged = SaleFor(envelope, envelope.PayloadHash);
        OfflineSalePostingRequest? request = null;
        _poster.StageAsync(Arg.Do<OfflineSalePostingRequest>(r => request = r), Arg.Any<CancellationToken>())
            .Returns(new OfflineSalePostingOutcome.Staged(staged, []));

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.RetryHistoricalLease));

        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        // Never rewritten: the bill carries the time the device printed.
        Assert.Equal(envelope.ClaimedSoldAt, request!.Sale.SoldAt);
        Assert.Equal(envelope.PayloadHash, request.PayloadHash);
        Assert.Equal(ReconciliationCaseStatus.Resolved, issue.Status);
        Assert.Equal("Reviewed with the cashier", issue.ResolutionReason);
    }

    [Fact]
    public async Task Acknowledge_ValidationVariance_Resolves()
    {
        var issue = Case(ReconciliationIssueType.ValidationConflict, "offline_sync.validation_variance", saleId: Guid.NewGuid());

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.AcknowledgeVariance));

        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        Assert.Equal(ReconciliationCaseStatus.Resolved, issue.Status);
        Assert.Equal(ReconciliationAction.AcknowledgeVariance, issue.Resolution);
    }

    [Fact]
    public async Task Acknowledge_IdempotencyConflict_Refused()
    {
        var issue = Case(ReconciliationIssueType.ValidationConflict, Errors.Sale.IdempotencyConflict.Code, saleId: Guid.NewGuid());

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.AcknowledgeVariance));

        Assert.Equal(Errors.Reconciliation.ActionNotAllowed.Code, result.FirstError.Code);
        Assert.Equal(ReconciliationCaseStatus.Open, issue.Status);
    }

    [Fact]
    public async Task Acknowledge_InformationalVariance_Resolves()
    {
        var issue = Case(ReconciliationIssueType.PricingVariance, "offline_sync.pricing_variance");

        var result = await Handle(
            Command(_owner.Id, issue, ReconciliationAction.AcknowledgeVariance) with { Reason = "  Price list was stale  " });

        Assert.False(result.IsError);
        Assert.Equal(ReconciliationCaseStatus.Resolved, issue.Status);
        Assert.Equal("Price list was stale", issue.ResolutionReason);
        Assert.Equal("Price list was stale", Assert.Single(_events).Reason);
    }

    [Fact]
    public async Task RunsThroughExecutorScopedToReconciliationResolution()
    {
        var issue = Case(ReconciliationIssueType.PricingVariance, "offline_sync.pricing_variance");
        var command = Command(_owner.Id, issue, ReconciliationAction.AcknowledgeVariance) with { OperationId = " resolve-7 " };

        await Handle(command);
        await Handle(command with { Reason = command.Reason + "  " });

        await _executor.Received(2).ExecuteAsync(
            Arg.Is<FinancialOperationScope>(
                s => s.OperationType == FinancialOperationType.ReconciliationResolution && s.Key == "resolve-7" && s.ShopId == _shop.Id),
            _owner.Id,
            issue.Id,
            Arg.Any<string>(),
            Arg.Any<Func<CancellationToken, Task<ErrorOr<ReconciliationCaseDto>>>>(),
            Arg.Any<CancellationToken>());
        var hashes = _executor.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IFinancialOperationExecutor.ExecuteAsync))
            .Select(c => (string)c.GetArguments()[3]!)
            .ToList();
        Assert.Equal(2, hashes.Count);
        Assert.Equal(hashes[0], hashes[1]);
    }

    [Theory]
    [InlineData("Delete", "Unwanted", "Reconciliation.UnknownAction")]
    [InlineData("1", "Unwanted", "Reconciliation.UnknownAction")]
    [InlineData("Escalate", "   ", "Reconciliation.ReasonRequired")]
    public async Task InvalidCommand_RefusedBeforeAnyLookup(string action, string reason, string code)
    {
        var result = await Handle(
            new ResolveReconciliationCaseCommand(_owner.Id, _shop.Id, Guid.NewGuid(), "op-1", 0u, action, reason, null));

        Assert.Contains(result.Errors, e => e.Code == code);
        await _userRepository.DidNotReceive().GetByIdWithDetailsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReasonWithUnstorableText_ReasonInvalid()
    {
        // PostgreSQL text cannot hold U+0000, and an unpaired surrogate is not UTF-8 at all.
        foreach (var reason in new[] { "Checked\0 twice", "Checked \uD800 twice", "Checked \uDC00", "Checked \uD83D" })
        {
            var result = await Handle(
                new ResolveReconciliationCaseCommand(_owner.Id, _shop.Id, Guid.NewGuid(), "op-1", 0u, "Escalate", reason, null));

            Assert.Equal(Errors.Reconciliation.ReasonInvalid.Code, Assert.Single(result.Errors).Code);
            Assert.Equal(ErrorType.Validation, result.FirstError.Type);
        }

        await _userRepository.DidNotReceive().GetByIdWithDetailsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReasonWithPairedSurrogates_Accepted()
    {
        var issue = Case(ReconciliationIssueType.PricingVariance, "offline_sync.pricing_variance");

        var result = await Handle(
            Command(_owner.Id, issue, ReconciliationAction.AcknowledgeVariance) with { Reason = "Checked \U0001F44D" });

        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
    }

    [Fact]
    public async Task InvalidCommand_LinkWithoutOperationOrBadKey_Refused()
    {
        var noLink = await Handle(new ResolveReconciliationCaseCommand(
            _owner.Id, _shop.Id, Guid.NewGuid(), "op-1", 0u, nameof(ReconciliationAction.LinkStockCorrection), "Found", null));
        var badKey = await Handle(new ResolveReconciliationCaseCommand(
            _owner.Id, _shop.Id, Guid.NewGuid(), new string('k', 129), 0u, nameof(ReconciliationAction.Escalate), "Look", null));
        var longReason = await Handle(new ResolveReconciliationCaseCommand(
            _owner.Id, _shop.Id, Guid.NewGuid(), "op-1", 0u, nameof(ReconciliationAction.Escalate), new string('r', 501), null));

        Assert.Contains(noLink.Errors, e => e.Code == Errors.Reconciliation.LinkedOperationRequired.Code);
        Assert.Contains(badKey.Errors, e => e.Code == Errors.Operation.InvalidKey.Code);
        Assert.Contains(longReason.Errors, e => e.Code == Errors.Reconciliation.ReasonRequired.Code);
    }

    [Fact]
    public async Task InactiveOrMissingMembership_Refused()
    {
        var outsider = User.CreateWithEmail("outsider@test.com", "hash", "Out", "Sider");
        _userRepository.GetByIdWithDetailsAsync(outsider.Id, Arg.Any<CancellationToken>()).Returns(outsider);
        var issue = Case(ReconciliationIssueType.PricingVariance, "offline_sync.pricing_variance");

        var result = await Handle(Command(outsider.Id, issue, ReconciliationAction.Escalate));

        Assert.Equal(Errors.Shop.MembershipNotFound.Code, result.FirstError.Code);
        await _executor.DidNotReceive().ExecuteAsync(
            Arg.Any<FinancialOperationScope>(),
            Arg.Any<Guid>(),
            Arg.Any<Guid>(),
            Arg.Any<string>(),
            Arg.Any<Func<CancellationToken, Task<ErrorOr<ReconciliationCaseDto>>>>(),
            Arg.Any<CancellationToken>());
    }

    private Task<ErrorOr<ReconciliationCaseDto>> Handle(ResolveReconciliationCaseCommand command) =>
        CreateHandler().HandleAsync(command, CancellationToken.None);

    private ResolveReconciliationCaseCommand Command(
        Guid actor,
        ReconciliationIssue issue,
        ReconciliationAction action,
        Guid? linkedOperationId = null) =>
        new(
            actor,
            _shop.Id,
            issue.Id,
            $"op-{Guid.NewGuid():N}",
            issue.Version,
            action.ToString(),
            "Reviewed with the cashier",
            linkedOperationId);

    private ReconciliationIssue Case(
        ReconciliationIssueType type,
        string code,
        Guid? submissionId = null,
        Guid? createdBy = null,
        Guid? saleId = null)
    {
        var issue = ReconciliationIssue.Create(
            _shop.Id,
            saleId,
            "client-1",
            DeviceId,
            type,
            code,
            "message",
            createdBy ?? _staff.Id,
            invoiceNumber: InvoiceNumber,
            offlineSubmissionId: submissionId);
        StubCase(issue);
        return issue;
    }

    private ReconciliationIssue StockCase()
    {
        var issue = ReconciliationIssue.Create(
            _shop.Id,
            Guid.NewGuid(),
            "client-1",
            DeviceId,
            ReconciliationIssueType.StockVariance,
            "offline_sync.stock_shortage",
            "printed 5, consumed 3",
            _staff.Id,
            itemId: _itemId,
            inventoryBatchId: _batch.Id,
            printedQuantity: 5m,
            availableQuantity: 3m,
            consumedQuantity: 3m,
            invoiceNumber: InvoiceNumber);
        StubCase(issue);
        return issue;
    }

    private void StubCase(ReconciliationIssue issue)
    {
        _issueRepository.GetAsync(_shop.Id, issue.Id, Arg.Any<CancellationToken>()).Returns(issue);
        _issueRepository.GetTrackedAsync(_shop.Id, issue.Id, Arg.Any<CancellationToken>()).Returns(issue);
        _issueRepository.LockForResolutionAsync(_shop.Id, issue.Id, Arg.Any<CancellationToken>()).Returns(RowLockOutcome.Acquired);
    }

    private InventoryAdjustment Adjustment(InventoryAdjustmentReason reason, decimal quantity)
    {
        var adjustment = InventoryAdjustment.Create(
            _shop.Id,
            _itemId,
            _batch.Id,
            $"ADJ-{Guid.NewGuid():N}"[..20],
            InventoryAdjustmentDirection.Increase,
            reason,
            quantity,
            80m,
            80m * quantity,
            0m,
            quantity,
            0m,
            quantity,
            Now,
            _owner.Id,
            "Found behind the shelf",
            _owner.Id).Value;
        _adjustmentRepository.GetByIdAsync(adjustment.Id, Arg.Any<CancellationToken>()).Returns(adjustment);
        return adjustment;
    }

    private OfflineSubmission Envelope(OfflineSubmissionSource source, Guid? asserted, Guid? original, string? hash = null)
    {
        var payload = new OfflineSaleSyncCommand(
            "client-1",
            InvoiceNumber,
            Now.AddDays(-5),
            null,
            null,
            null,
            PaymentMethod.Cash,
            118m,
            0m,
            100m,
            118m,
            0m,
            18m,
            118m,
            InstantDiscountType.None,
            0m,
            null,
            null,
            null,
            null,
            [new OfflineSaleSyncLineCommand(
                "BC-1",
                "B-1",
                "Rice",
                1m,
                80m,
                100m,
                120m,
                18m,
                false,
                _batch.Id,
                100m,
                0m,
                0m,
                100m,
                18m,
                118m,
                null,
                null,
                InstantDiscountType.None,
                0m,
                null)],
            CalculationVersion: 1,
            IssuedByUserId: asserted);
        var envelope = OfflineSubmission.Record(
            _shop.Id,
            DeviceId,
            "client-1",
            InvoiceNumber,
            hash ?? OfflineSaleSyncIdempotencyHasher.ComputeHash(_shop.Id, DeviceId, payload),
            OfflineSubmissionPayload.Serialize(payload),
            payload.SoldAt,
            Now.AddDays(-1),
            source,
            source == OfflineSubmissionSource.Recovery ? _owner.Id : _staff.Id,
            asserted,
            original,
            Guid.NewGuid(),
            source == OfflineSubmissionSource.Recovery ? "recovery-1" : null);
        _submissionRepository.GetByIdAsync(envelope.Id, Arg.Any<CancellationToken>()).Returns(envelope);
        return envelope;
    }

    private void StubLease() =>
        _leaseRepository.FindReservedRangeAsync(_shop.Id, DeviceId, InvoiceNumber, Arg.Any<CancellationToken>())
            .Returns(
                InvoiceLease.Create(_shop.Id, Guid.NewGuid(), DeviceId, 2026, "INV-2026-27-", 1, 50, 6, Now.AddDays(-9), Now.AddDays(-2)));

    private Sale SaleFor(OfflineSubmission envelope, string requestHash) =>
        Sale.Create(
            _shop.Id,
            _staff.Id,
            OfflineSaleSyncIdempotencyHasher.ComputeKey(envelope.DeviceId, envelope.ClientSaleId),
            requestHash,
            envelope.InvoiceNumber,
            null,
            null,
            null,
            PaymentMethod.Cash,
            envelope.ClaimedSoldAt,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(envelope.ClaimedSoldAt),
            118m,
            0m,
            118m,
            18m,
            [SaleItem.CreateGoods(
                _shop.Id,
                _itemId,
                _batch.Id,
                lineName: "Rice",
                lineCode: "BC-1",
                1m,
                80m,
                100m,
                120m,
                18m,
                false,
                false)],
            source: SaleSource.Offline,
            clientSaleId: envelope.ClientSaleId,
            deviceId: envelope.DeviceId,
            syncedAt: Now);

    private ResolveReconciliationCaseCommandHandler CreateHandler()
    {
        var expiryAuthority = Substitute.For<IOfflineExpiryAuthority>();
        return new(
            new ReconciliationCaseAuthorizer(_userRepository, _issueRepository),
            _issueRepository,
            _eventRepository,
            _submissionRepository,
            new ReconciliationStockCorrectionLinker(
                _issueRepository,
                _adjustmentRepository,
                _batchRepository,
                _inventoryRepository,
                _stockTransactionRepository,
                _saleRepository),
            new ReconciliationSaleLinker(
                _submissionRepository,
                _saleRepository,
                _leaseRepository,
                _discountRuleRepository,
                _poster,
                expiryAuthority),
            new ReconciliationCaseMapper(
                _eventRepository,
                _userRepository,
                _leaseRepository,
                _adjustmentRepository,
                _saleRepository,
                _submissionRepository,
                Substitute.For<ITillRepository>(),
                Substitute.For<IOfflineExpiryAuthority>(),
                TimeProvider.System,
                TillEligibility()),
            _unitOfWork,
            _executor,
            new FixedClock(Now),
            new ReconciliationExpiryReviewVerifier(_saleRepository, expiryAuthority, TillEligibility()));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
    private static OfflineTillReconciliationEligibility TillEligibility() => new(
        Substitute.For<Intelibill.Application.Features.Tills.ITillSessionPolicy>(),
        Substitute.For<ITillRepository>(),
        Substitute.For<IShopRepository>(),
        Substitute.For<Intelibill.Application.Common.Time.IBusinessClock>());
}
