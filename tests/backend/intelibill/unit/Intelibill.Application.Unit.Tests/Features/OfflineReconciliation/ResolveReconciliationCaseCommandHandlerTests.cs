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

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class ResolveReconciliationCaseCommandHandlerTests
#pragma warning restore CA1506
{
    private const string DeviceId = "device-1";
    private const string InvoiceNumber = "INV-2026-27-000001";
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 10, 0, 0, TimeSpan.Zero);

    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly IReconciliationIssueRepository _issueRepository = Substitute.For<IReconciliationIssueRepository>();
    private readonly IReconciliationCaseEventRepository _eventRepository = Substitute.For<IReconciliationCaseEventRepository>();
    private readonly IOfflineSubmissionRepository _submissionRepository = Substitute.For<IOfflineSubmissionRepository>();
    private readonly IInventoryAdjustmentRepository _adjustmentRepository = Substitute.For<IInventoryAdjustmentRepository>();
    private readonly IInventoryBatchRepository _batchRepository = Substitute.For<IInventoryBatchRepository>();
    private readonly IInventoryRepository _inventoryRepository = Substitute.For<IInventoryRepository>();
    private readonly IStockTransactionRepository _stockTransactionRepository = Substitute.For<IStockTransactionRepository>();
    private readonly ISaleRepository _saleRepository = Substitute.For<ISaleRepository>();
    private readonly IInvoiceLeaseRepository _leaseRepository = Substitute.For<IInvoiceLeaseRepository>();
    private readonly IDiscountRuleRepository _discountRuleRepository = Substitute.For<IDiscountRuleRepository>();
    private readonly IOfflineSalePoster _poster = Substitute.For<IOfflineSalePoster>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>().ClassifiesFailuresLikeEf();
    private readonly IFinancialOperationExecutor _executor = Substitute.For<IFinancialOperationExecutor>();

    private readonly Shop _shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
    private readonly User _owner = User.CreateWithEmail("owner@test.com", "hash", "Olive", "Owner");
    private readonly User _staff = User.CreateWithEmail("staff@test.com", "hash", "Sam", "Staff");
    private readonly Guid _itemId = Guid.NewGuid();
    private readonly InventoryBatch _batch;
    private readonly DomainInventory _inventory;
    private readonly List<ReconciliationCaseEvent> _events = [];

    public ResolveReconciliationCaseCommandHandlerTests()
    {
        _owner.AddShopMembership(ShopMembership.Create(_shop.Id, _owner.Id, ShopRole.Owner, true));
        _staff.AddShopMembership(ShopMembership.Create(_shop.Id, _staff.Id, ShopRole.Staff, true));
        _userRepository.GetByIdWithDetailsAsync(_owner.Id, Arg.Any<CancellationToken>()).Returns(_owner);
        _userRepository.GetByIdWithDetailsAsync(_staff.Id, Arg.Any<CancellationToken>()).Returns(_staff);
        _userRepository.GetDisplayNamesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [_owner.Id] = "Olive Owner", [_staff.Id] = "Sam Staff" });

        // The batch printed 5 with 3 on hand; a found-stock adjustment has since added 2.
        _batch = InventoryBatch.Create(_shop.Id, _itemId, "B-1", 2m, 80m, 120m, 110m, 5m, false, null, null, null, _owner.Id).Value;
        _inventory = DomainInventory.Create(_shop.Id, _itemId, 2m, 0m, 50m, _owner.Id).Value;
        _batchRepository.GetByIdAsync(_batch.Id, Arg.Any<CancellationToken>()).Returns(_batch);
        _inventoryRepository.GetByItemAsync(_shop.Id, _itemId, Arg.Any<CancellationToken>()).Returns(_inventory);

        _eventRepository.When(r => r.AddAsync(Arg.Any<ReconciliationCaseEvent>(), Arg.Any<CancellationToken>()))
            .Do(call => _events.Add(call.Arg<ReconciliationCaseEvent>()));
        _eventRepository.GetByCaseAsync(_shop.Id, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => _events.ToList());
        _discountRuleRepository.GetActiveByShopAsync(_shop.Id, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((List<DiscountRule>)[]);

        _executor
            .ExecuteAsync(
                Arg.Any<FinancialOperationScope>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<string>(),
                Arg.Any<Func<CancellationToken, Task<ErrorOr<ReconciliationCaseDto>>>>(),
                Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<Func<CancellationToken, Task<ErrorOr<ReconciliationCaseDto>>>>(4)(CancellationToken.None));
    }

    [Fact]
    public async Task Acknowledge_OnStockVariance_Refused()
    {
        var issue = StockCase();

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.AcknowledgeVariance));

        Assert.Equal(Errors.Reconciliation.ActionNotAllowed.Code, result.FirstError.Code);
        Assert.Equal(ReconciliationCaseStatus.Open, issue.Status);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LinkStockCorrection_WithStockCountAdjustment_Refused()
    {
        var issue = StockCase();
        var adjustment = Adjustment(InventoryAdjustmentReason.StockCountCorrection, 2m);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.LinkStockCorrection, adjustment.Id));

        Assert.Equal(Errors.Reconciliation.LinkedAdjustmentInvalid.Code, result.FirstError.Code);
        Assert.Equal(2m, _batch.Quantity);
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LinkStockCorrection_InsufficientQuantity_Refused()
    {
        var issue = StockCase();
        var adjustment = Adjustment(InventoryAdjustmentReason.FoundStock, 1m);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.LinkStockCorrection, adjustment.Id));

        Assert.Equal(Errors.Reconciliation.LinkedAdjustmentInvalid.Code, result.FirstError.Code);
        Assert.Equal(2m, _batch.Quantity);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LinkStockCorrection_OtherBatchOrVoidedAdjustment_Refused()
    {
        var issue = StockCase();
        var otherBatch = InventoryAdjustment.Create(
            _shop.Id, _itemId, Guid.NewGuid(), "ADJ-2", InventoryAdjustmentDirection.Increase, InventoryAdjustmentReason.FoundStock,
            2m, 80m, 160m, 0m, 2m, 0m, 2m, Now, _owner.Id, null, _owner.Id).Value;
        _adjustmentRepository.GetByIdAsync(otherBatch.Id, Arg.Any<CancellationToken>()).Returns(otherBatch);
        var voided = Adjustment(InventoryAdjustmentReason.FoundStock, 2m);
        voided.Void(Now, _owner.Id, "Entered twice", Guid.NewGuid());

        var wrongBatch = await Handle(Command(_owner.Id, issue, ReconciliationAction.LinkStockCorrection, otherBatch.Id));
        var wasVoided = await Handle(Command(_owner.Id, issue, ReconciliationAction.LinkStockCorrection, voided.Id));

        Assert.Equal(Errors.Reconciliation.LinkedAdjustmentInvalid.Code, wrongBatch.FirstError.Code);
        Assert.Equal(Errors.Reconciliation.LinkedAdjustmentInvalid.Code, wasVoided.FirstError.Code);
    }

    [Fact]
    public async Task LinkStockCorrection_FoundStock_PostsOneCatchUpMovement()
    {
        var issue = StockCase();
        var adjustment = Adjustment(InventoryAdjustmentReason.FoundStock, 2m);
        StockTransaction? movement = null;
        _stockTransactionRepository.When(r => r.AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>()))
            .Do(call => movement = call.Arg<StockTransaction>());

        var result = await Handle(
            Command(_owner.Id, issue, ReconciliationAction.LinkStockCorrection, adjustment.Id) with { OperationId = "resolve-1" });

        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        Assert.Equal(0m, _batch.Quantity);
        Assert.Equal(0m, _inventory.Quantity);
        Assert.NotNull(movement);
        Assert.Equal(StockTransactionType.Out, movement!.TransactionType);
        Assert.Equal(-2m, movement.Quantity);
        Assert.Equal(InvoiceNumber, movement.ReferenceNumber);
        Assert.Equal(_owner.Id, movement.PerformedBy);
        Assert.Equal(ReconciliationCaseStatus.Resolved, issue.Status);
        Assert.Equal(ReconciliationAction.LinkStockCorrection, issue.Resolution);
        Assert.Equal(adjustment.Id, issue.LinkedOperationId);
        Assert.Equal(movement.Id, issue.ResolutionStockTransactionId);
        var recorded = Assert.Single(_events);
        Assert.Equal(ReconciliationAction.LinkStockCorrection, recorded.Action);
        Assert.Equal(ReconciliationCaseStatus.Open, recorded.FromStatus);
        Assert.Equal(ReconciliationCaseStatus.Resolved, recorded.ToStatus);
        Assert.Equal("resolve-1", recorded.OperationKey);
        Assert.Equal(adjustment.Id, recorded.LinkedOperationId);
        Assert.Equal("Resolved", result.Value.Status);
        Assert.Equal("LinkStockCorrection", result.Value.Resolution);
        Assert.Empty(result.Value.AvailableActions);
        Assert.Equal("Olive Owner", result.Value.ResolvedBy!.DisplayName);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LinkStockCorrection_AdjustmentLinkedToAnotherCase_Conflicts()
    {
        var issue = StockCase();
        var adjustment = Adjustment(InventoryAdjustmentReason.FoundStock, 2m);
        _issueRepository.IsOperationLinkedAsync(_shop.Id, adjustment.Id, Arg.Any<CancellationToken>()).Returns(true);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.LinkStockCorrection, adjustment.Id));

        Assert.Equal(Errors.Reconciliation.OperationAlreadyLinked.Code, result.FirstError.Code);
        Assert.Equal(2m, _batch.Quantity);
    }

    [Fact]
    public async Task StaleExpectedVersion_Conflicts()
    {
        var issue = Case(ReconciliationIssueType.PricingVariance, "offline_sync.pricing_variance");

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.AcknowledgeVariance) with { ExpectedVersion = 99u });

        Assert.Equal(Errors.Reconciliation.CaseVersionConflict.Code, result.FirstError.Code);
        Assert.Equal(ReconciliationCaseStatus.Open, issue.Status);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveLosesRowVersionRace_Conflicts()
    {
        var issue = Case(ReconciliationIssueType.PricingVariance, "offline_sync.pricing_variance");
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new DbUpdateConcurrencyException("conflict", (List<IUpdateEntry>)[]));

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.AcknowledgeVariance));

        Assert.Equal(Errors.Reconciliation.CaseVersionConflict.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task CaseLockNotGranted_ConcurrentChange()
    {
        var issue = Case(ReconciliationIssueType.PricingVariance, "offline_sync.pricing_variance");
        _issueRepository.LockForResolutionAsync(_shop.Id, issue.Id, Arg.Any<CancellationToken>()).Returns(RowLockOutcome.TimedOut);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.AcknowledgeVariance));

        Assert.Equal(Errors.Reconciliation.ConcurrentChange.Code, result.FirstError.Code);
        Assert.Equal(ReconciliationCaseStatus.Open, issue.Status);
        await _issueRepository.DidNotReceive().GetTrackedAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolvedCase_Refused()
    {
        var issue = Case(ReconciliationIssueType.PricingVariance, "offline_sync.pricing_variance");
        issue.Close(ReconciliationAction.AcknowledgeVariance, _owner.Id, Now, "Checked", null, null);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.AcknowledgeVariance));

        Assert.Equal(Errors.Reconciliation.CaseAlreadyResolved.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task UnknownCase_NotFound()
    {
        var result = await Handle(new ResolveReconciliationCaseCommand(
            _owner.Id, _shop.Id, Guid.NewGuid(), "op-1", 0u, nameof(ReconciliationAction.Escalate), "Look again", null));

        Assert.Equal(Errors.Reconciliation.CaseNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task Staff_ResolveOtherThanEscalate_Forbidden()
    {
        var issue = Case(ReconciliationIssueType.PricingVariance, "offline_sync.pricing_variance", createdBy: _staff.Id);

        var result = await Handle(Command(_staff.Id, issue, ReconciliationAction.AcknowledgeVariance));

        Assert.Equal(Errors.Reconciliation.ActionForbidden.Code, result.FirstError.Code);
        Assert.Equal(ReconciliationCaseStatus.Open, issue.Status);
    }

    [Fact]
    public async Task Staff_EscalateOwnCase_Escalates()
    {
        var issue = Case(ReconciliationIssueType.PricingVariance, "offline_sync.pricing_variance", createdBy: _staff.Id);

        var result = await Handle(Command(_staff.Id, issue, ReconciliationAction.Escalate));

        Assert.False(result.IsError);
        Assert.Equal(ReconciliationCaseStatus.Escalated, issue.Status);
        Assert.False(issue.IsResolved);
        Assert.Equal("Escalated", result.Value.Status);
        Assert.Empty(result.Value.AvailableActions);
        var recorded = Assert.Single(_events);
        Assert.Equal(ReconciliationAction.Escalate, recorded.Action);
        Assert.Equal(ReconciliationCaseStatus.Escalated, recorded.ToStatus);
        Assert.Equal(_staff.Id, recorded.ActorUserId);
    }

    [Fact]
    public async Task Staff_OtherUsersCase_NotFound()
    {
        var issue = Case(ReconciliationIssueType.PricingVariance, "offline_sync.pricing_variance", createdBy: _owner.Id);

        var result = await Handle(Command(_staff.Id, issue, ReconciliationAction.Escalate));

        Assert.Equal(Errors.Reconciliation.CaseNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task RetryHistoricalLease_WithoutAttributableUser_NotAllowed()
    {
        // A recovered envelope whose issuer was never verified: nobody can be attributed the sale.
        var envelope = Envelope(OfflineSubmissionSource.Recovery, asserted: _staff.Id, original: null);
        var issue = Case(ReconciliationIssueType.RecoveryReview, Errors.OfflineReconciliation.RecoveryReviewRequired.Code, envelope.Id);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.RetryHistoricalLease));

        Assert.Equal(Errors.Reconciliation.ActionNotAllowed.Code, result.FirstError.Code);
        await _poster.DidNotReceive().StageAsync(Arg.Any<OfflineSalePostingRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetryHistoricalLease_ExistingIdenticalSale_LinksWithoutStaging()
    {
        var envelope = Envelope(OfflineSubmissionSource.Sync, asserted: _staff.Id, original: _staff.Id);
        var issue = Case(
            ReconciliationIssueType.IssueTimingReview,
            Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code,
            envelope.Id);
        StubLease();
        var existing = SaleFor(envelope, envelope.PayloadHash);
        _saleRepository.GetByClientSaleIdAsync(_shop.Id, DeviceId, envelope.ClientSaleId, Arg.Any<CancellationToken>()).Returns(existing);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.RetryHistoricalLease));

        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        Assert.Equal(existing.Id, envelope.SaleId);
        Assert.Equal(existing.Id, issue.SaleId);
        Assert.Equal(ReconciliationCaseStatus.Resolved, issue.Status);
        Assert.Equal(ReconciliationAction.RetryHistoricalLease, issue.Resolution);
        await _poster.DidNotReceive().StageAsync(Arg.Any<OfflineSalePostingRequest>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        Assert.Equal(existing.Id, result.Value.SaleId);
    }

    [Fact]
    public async Task RetryHistoricalLease_StagesStoredPayloadWithStoredHash()
    {
        var envelope = Envelope(OfflineSubmissionSource.Recovery, asserted: _staff.Id, original: _staff.Id);
        var issue = Case(ReconciliationIssueType.RecoveryReview, Errors.OfflineReconciliation.RecoveryReviewRequired.Code, envelope.Id);
        StubLease();
        var staged = SaleFor(envelope, envelope.PayloadHash);
        OfflineSalePostingRequest? request = null;
        _poster.StageAsync(Arg.Do<OfflineSalePostingRequest>(r => request = r), Arg.Any<CancellationToken>())
            .Returns(new OfflineSalePostingOutcome.Staged(staged, []));

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.RetryHistoricalLease));

        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        Assert.NotNull(request);
        Assert.Equal(envelope.PayloadHash, request!.PayloadHash);
        Assert.Equal(_staff.Id, request.AttributedUserId);
        Assert.Equal(_owner.Id, request.RecordedByUserId);
        Assert.Equal(envelope.Id, request.OfflineSubmissionId);
        Assert.Equal(DeviceId, request.DeviceId);
        Assert.Equal(envelope.ClientSaleId, request.ClientSaleId);
        Assert.Equal(InvoiceNumber, request.Sale.InvoiceNumber);
        Assert.Equal(Now, request.Now);
        Assert.Equal(staged.Id, envelope.SaleId);
        Assert.Equal(staged.Id, issue.SaleId);
        Assert.Equal(ReconciliationCaseStatus.Resolved, issue.Status);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetryHistoricalLease_ReplayHeld_RejectedWithoutSaving()
    {
        var envelope = Envelope(OfflineSubmissionSource.Sync, asserted: _staff.Id, original: _staff.Id);
        var issue = Case(
            ReconciliationIssueType.IssueTimingReview,
            Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code,
            envelope.Id);
        StubLease();
        _poster.StageAsync(Arg.Any<OfflineSalePostingRequest>(), Arg.Any<CancellationToken>())
            .Returns(
                new OfflineSalePostingOutcome.Held(
                    ReconciliationIssueType.ArithmeticConflict,
                    Errors.Sale.OfflineArithmeticMismatch,
                    "mismatch",
                    []));

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.RetryHistoricalLease));

        Assert.Equal(
            [Errors.Reconciliation.ReplayRejected.Code, Errors.Sale.OfflineArithmeticMismatch.Code],
            result.Errors.Select(e => e.Code));
        Assert.Equal(ReconciliationCaseStatus.Open, issue.Status);
        Assert.Null(envelope.SaleId);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetryHistoricalLease_InvoiceNumberUsedByAnotherSale_Refused()
    {
        var envelope = Envelope(OfflineSubmissionSource.Sync, asserted: _staff.Id, original: _staff.Id);
        var issue = Case(
            ReconciliationIssueType.IssueTimingReview,
            Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code,
            envelope.Id);
        StubLease();
        _saleRepository.GetByInvoiceNumberAsync(_shop.Id, InvoiceNumber, Arg.Any<CancellationToken>())
            .Returns(TestSales.Create(_shop.Id, InvoiceNumber, null, null, null, PaymentMethod.Cash, Now, 0m, 0m, 0m, 0m, []));

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.RetryHistoricalLease));

        Assert.Equal(Errors.Sale.InvoiceNumberAlreadyUsed.Code, result.FirstError.Code);
        Assert.Equal(ReconciliationCaseStatus.Open, issue.Status);
        await _poster.DidNotReceive().StageAsync(Arg.Any<OfflineSalePostingRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetryHistoricalLease_LeaseNoLongerFound_Refused()
    {
        var envelope = Envelope(OfflineSubmissionSource.Sync, asserted: _staff.Id, original: _staff.Id);
        var issue = Case(
            ReconciliationIssueType.IssueTimingReview,
            Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code,
            envelope.Id);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.RetryHistoricalLease));

        Assert.Equal(Errors.Sale.InvoiceLeaseNotFound.Code, result.FirstError.Code);
        await _poster.DidNotReceive().StageAsync(Arg.Any<OfflineSalePostingRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LinkExistingSale_OnIdempotencyConflict_KeepsConflictingEnvelopeUnlinked()
    {
        var original = Envelope(OfflineSubmissionSource.Sync, asserted: _staff.Id, original: _staff.Id, hash: "HASH-A");
        var conflicting = Envelope(OfflineSubmissionSource.Sync, asserted: _staff.Id, original: _staff.Id, hash: "HASH-B");
        var sale = SaleFor(original, "HASH-A");
        var issue = Case(ReconciliationIssueType.ValidationConflict, Errors.Sale.IdempotencyConflict.Code, conflicting.Id, saleId: sale.Id);
        _saleRepository.GetByIdAsync(sale.Id, _shop.Id, Arg.Any<CancellationToken>()).Returns(sale);
        _submissionRepository.FindEarliestByHashAsync(
            _shop.Id,
            DeviceId,
            original.ClientSaleId,
            "HASH-A",
            Arg.Any<CancellationToken>()).Returns(original);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.LinkExistingSale, sale.Id));

        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        Assert.Null(conflicting.SaleId);
        Assert.Equal(sale.Id, issue.SaleId);
        Assert.Equal(sale.Id, issue.LinkedOperationId);
        Assert.Equal(ReconciliationAction.LinkExistingSale, issue.Resolution);
    }

    [Fact]
    public async Task LinkExistingSale_OnIdempotencyConflict_OtherSale_Refused()
    {
        var original = Envelope(OfflineSubmissionSource.Sync, asserted: _staff.Id, original: _staff.Id, hash: "HASH-A");
        var conflicting = Envelope(OfflineSubmissionSource.Sync, asserted: _staff.Id, original: _staff.Id, hash: "HASH-B");
        var sale = SaleFor(original, "HASH-A");
        var other = SaleFor(original, "HASH-A");
        var issue = Case(ReconciliationIssueType.ValidationConflict, Errors.Sale.IdempotencyConflict.Code, conflicting.Id, saleId: sale.Id);
        _saleRepository.GetByIdAsync(other.Id, _shop.Id, Arg.Any<CancellationToken>()).Returns(other);
        _submissionRepository.FindEarliestByHashAsync(
            _shop.Id,
            DeviceId,
            original.ClientSaleId,
            "HASH-A",
            Arg.Any<CancellationToken>()).Returns(original);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.LinkExistingSale, other.Id));

        Assert.Equal(Errors.Reconciliation.SaleIdentityMismatch.Code, result.FirstError.Code);
        Assert.Equal(ReconciliationCaseStatus.Open, issue.Status);
    }

    [Fact]
    public async Task LinkExistingSale_HashMismatch_Refused()
    {
        var envelope = Envelope(OfflineSubmissionSource.Sync, asserted: _staff.Id, original: _staff.Id);
        var issue = Case(
            ReconciliationIssueType.IssueTimingReview,
            Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code,
            envelope.Id);
        var sale = SaleFor(envelope, "SOME-OTHER-HASH");
        _saleRepository.GetByIdAsync(sale.Id, _shop.Id, Arg.Any<CancellationToken>()).Returns(sale);

        var result = await Handle(Command(_owner.Id, issue, ReconciliationAction.LinkExistingSale, sale.Id));

        Assert.Equal(Errors.Reconciliation.SaleIdentityMismatch.Code, result.FirstError.Code);
        Assert.Null(envelope.SaleId);
    }
}
