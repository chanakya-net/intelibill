using Intelibill.Application.Unit.Tests.Infrastructure;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Application.Features.Expiry;
using System.Globalization;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Services.Time;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Commands.SyncOfflineSales;

public partial class SyncOfflineSalesCommandHandlerTests
{
    [Fact]
    public async Task IssueTimeAtSkewAllowance_Posts()
    {
        var result = await SyncAgainstHistoricalLeaseAsync(claimedSoldAt: Day(5).AddMinutes(5), now: Day(5));

        Assert.Equal("created", result.Status);
        await _saleRepository.Received(1).AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task ConflictingEnvelope_Retained()
#pragma warning restore CA1506
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var original = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine()]);
        var originalHash = OfflineSaleSyncIdempotencyHasher.ComputeHash(shopId, deviceId, original);
        var existingSale = Sale.Create(
            shopId,
            actorId,
            OfflineSaleSyncIdempotencyHasher.ComputeKey(deviceId, original.ClientSaleId),
            originalHash,
            original.InvoiceNumber,
            null,
            original.CustomerName,
            original.CustomerPhone,
            original.PaymentMethod,
            original.SoldAt,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(original.SoldAt),
            original.PaidAmount,
            original.DueAmount,
            original.TotalAmount,
            original.TotalTaxAmount,
            [SaleItem.CreateGoods(
                shopId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                lineName: "Item",
                lineCode: "BC-001",
                1m,
                80m,
                100m,
                120m,
                18m,
                false,
                false)],
            source: SaleSource.Offline,
            clientSaleId: original.ClientSaleId,
            deviceId: deviceId,
            syncedAt: Now.AddDays(-1));
        var resend = original with { PaidAmount = 236m, TotalAmount = 236m };
        var resendHash = OfflineSaleSyncIdempotencyHasher.ComputeHash(shopId, deviceId, resend);
        var issues = CaptureReconciliationIssues();
        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>()).Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
        _saleRepository.GetByClientSaleIdAsync(shopId, deviceId, original.ClientSaleId, Arg.Any<CancellationToken>()).Returns(existingSale);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [resend]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        Assert.Equal(Errors.Sale.IdempotencyConflict.Code, Assert.Single(syncResult.Errors).Code);
        Assert.NotEqual(originalHash, resendHash);
        await _offlineSubmissionRepository.Received(1).RecordAsync(
            Arg.Is<OfflineSubmission>(s => s.PayloadHash == resendHash && s.ClientSaleId == original.ClientSaleId),
            Arg.Any<CancellationToken>());
        var envelope = Assert.Single(_recordedSubmissions);
        Assert.Null(envelope.SaleId);
        var replayed = OfflineSubmissionPayload.Deserialize(envelope.PayloadJson);
        Assert.NotNull(replayed);
        Assert.Equal(resendHash, OfflineSaleSyncIdempotencyHasher.ComputeHash(shopId, deviceId, replayed));
        var issue = Assert.Single(issues);
        Assert.Equal(issue.Id, syncResult.ReviewCaseId);
        Assert.Equal(ReconciliationIssueType.ValidationConflict, issue.IssueType);
        Assert.Equal(Errors.Sale.IdempotencyConflict.Code, issue.Code);
        Assert.Equal(existingSale.Id, issue.SaleId);
        Assert.Equal(envelope.Id, issue.OfflineSubmissionId);
        Assert.Equal(original.InvoiceNumber, issue.InvoiceNumber);
        Assert.Equal(118m, existingSale.TotalAmount);
        Assert.Equal(originalHash, existingSale.RequestHash);
        await AssertNothingPostedAsync();
    }

    [Fact]
    public async Task DuplicateOfSaleWithoutEnvelope_LinksTheResentEnvelopeOnce()
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine()]);
        var existingSale = Sale.Create(
            shopId,
            actorId,
            OfflineSaleSyncIdempotencyHasher.ComputeKey(deviceId, sale.ClientSaleId),
            OfflineSaleSyncIdempotencyHasher.ComputeHash(shopId, deviceId, sale),
            sale.InvoiceNumber,
            null,
            sale.CustomerName,
            sale.CustomerPhone,
            sale.PaymentMethod,
            sale.SoldAt,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(sale.SoldAt),
            sale.PaidAmount,
            sale.DueAmount,
            sale.TotalAmount,
            sale.TotalTaxAmount,
            [SaleItem.CreateGoods(
                shopId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                lineName: "Item",
                lineCode: "BC-001",
                1m,
                80m,
                100m,
                120m,
                18m,
                false,
                false)],
            source: SaleSource.Offline,
            clientSaleId: sale.ClientSaleId,
            deviceId: deviceId,
            syncedAt: Now.AddDays(-1));
        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>()).Returns(CreateMemberUser(shopId));
        _saleRepository.GetByClientSaleIdAsync(shopId, deviceId, sale.ClientSaleId, Arg.Any<CancellationToken>()).Returns(existingSale);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("duplicate", syncResult.Status);
        Assert.Equal(existingSale.Id, Assert.Single(_recordedSubmissions).SaleId);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await AssertNothingPostedAsync();
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task IssuerDiffersFromSubmitter_HeldForProvenance(bool issuerWasMember, bool issuerHasDeviceHistory, bool issuerVerified)
#pragma warning restore CA1506
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var issuerId = Guid.NewGuid();
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine(batch.Id)]) with { IssuedByUserId = issuerId };
        var issues = CaptureReconciliationIssues();
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);
        var removedMembership = ShopMembership.Create(shopId, issuerId, ShopRole.Staff, false);
        removedMembership.ChangeAuthority(ShopRole.Staff, MembershipStatus.Removed);
        _shopRepository.GetMembershipsForUsersInShopsAsync(
                Arg.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { issuerId })),
                Arg.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { shopId })),
                Arg.Any<CancellationToken>())
            .Returns(issuerWasMember ? [removedMembership] : []);
        _offlineSubmissionRepository.HasDeviceHistoryAsync(shopId, deviceId, issuerId, Arg.Any<CancellationToken>())
            .Returns(issuerHasDeviceHistory);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        Assert.Equal(Errors.OfflineReconciliation.IssuerNotSubmitter.Code, Assert.Single(syncResult.Errors).Code);
        var envelope = Assert.Single(_recordedSubmissions);
        Assert.Equal(actorId, envelope.SubmittedByUserId);
        Assert.Equal(issuerId, envelope.AssertedIssuerUserId);
        Assert.Equal(issuerVerified ? issuerId : null, envelope.OriginalIssuerUserId);
        Assert.Equal(issuerVerified ? issuerId : null, envelope.AttributableUserId);
        var issue = Assert.Single(issues);
        Assert.Equal(ReconciliationIssueType.ProvenanceReview, issue.IssueType);
        Assert.Equal(Errors.OfflineReconciliation.IssuerNotSubmitter.Code, issue.Code);
        Assert.Equal(envelope.Id, issue.OfflineSubmissionId);
        Assert.Equal(sale.InvoiceNumber, issue.InvoiceNumber);
        Assert.Equal(actorId, issue.CreatedBy);
        await AssertNothingPostedAsync();
    }

    [Fact]
    public async Task IssuerEqualsSubmitter_PostsWithVerifiedIssuer()
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine(batch.Id)]) with { IssuedByUserId = actorId };
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("created", syncResult.Status);
        var envelope = Assert.Single(_recordedSubmissions);
        Assert.Equal(actorId, envelope.AssertedIssuerUserId);
        Assert.Equal(actorId, envelope.OriginalIssuerUserId);
        Assert.Equal(syncResult.SaleId, envelope.SaleId);
        Assert.Equal(OfflineSaleSyncIdempotencyHasher.ComputeHash(shopId, deviceId, sale), envelope.PayloadHash);
        await _saleRepository.Received(1).AddAsync(Arg.Is<Sale>(s => s.ActorUserId == actorId), Arg.Any<CancellationToken>());
        await _shopRepository.DidNotReceive().GetMembershipsForUsersInShopsAsync(
            Arg.Any<IReadOnlyList<Guid>>(),
            Arg.Any<IReadOnlyList<Guid>>(),
            Arg.Any<CancellationToken>());
        await _offlineSubmissionRepository.DidNotReceive().HasDeviceHistoryAsync(
            Arg.Any<Guid>(),
            Arg.Any<string>(),
            Arg.Any<Guid>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PayloadWithoutIssuer_IsHeldForProvenanceReview()
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine(batch.Id)]) with { IssuedByUserId = null };
        var issues = CaptureReconciliationIssues();
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        Assert.Equal(Errors.OfflineReconciliation.ProvenanceUnknown.Code, Assert.Single(syncResult.Errors).Code);
        var envelope = Assert.Single(_recordedSubmissions);
        Assert.Null(envelope.AssertedIssuerUserId);
        Assert.Null(envelope.AttributableUserId);
        var issue = Assert.Single(issues);
        Assert.Equal(ReconciliationIssueType.ProvenanceReview, issue.IssueType);
        Assert.Equal(envelope.Id, issue.OfflineSubmissionId);
        await AssertNothingPostedAsync();
    }

    [Fact]
    public async Task EnvelopeRecordedBeforeStaging()
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine(batch.Id)]);
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        Assert.Equal("created", Assert.Single(result.Value.Results).Status);
        Received.InOrder(() =>
        {
            _offlineSubmissionRepository.RecordAsync(Arg.Any<OfflineSubmission>(), Arg.Any<CancellationToken>());
            _saleRepository.GetByClientSaleIdAsync(shopId, deviceId, sale.ClientSaleId, Arg.Any<CancellationToken>());
            _saleRepository.AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task StagedVarianceIssues_CarryInvoiceNumberAndEnvelope()
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id, quantity: 1m);
        var inventory = CreateInventory(shopId, item.Id, quantity: 1m);
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", paidAmount: 354m, items: [CreateLine(batch.Id, quantity: 3m)]);
        var issues = CaptureReconciliationIssues();
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("SyncedWithWarnings", syncResult.Status);
        var envelope = Assert.Single(_recordedSubmissions);
        var stock = Assert.Single(issues, i => i.IssueType == ReconciliationIssueType.StockVariance);
        Assert.Equal(sale.InvoiceNumber, stock.InvoiceNumber);
        Assert.Equal(envelope.Id, stock.OfflineSubmissionId);
        Assert.Equal(syncResult.SaleId, stock.SaleId);
        Assert.Equal(actorId, stock.CreatedBy);
    }

    private async Task<OfflineSaleSyncResultDto> SyncAgainstHistoricalLeaseAsync(DateTimeOffset claimedSoldAt, DateTimeOffset now)
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine(batch.Id)]) with { SoldAt = claimedSoldAt };
        _clock.UtcNow = now;
        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>()).Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId, reservedAt: Day(1), expiresAt: Day(8)));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        Assert.False(result.IsError);
        return Assert.Single(result.Value.Results);
    }

    private void StubLeases(Guid shopId, string deviceId, params InvoiceLease[] leases) =>
        _invoiceLeaseRepository.FindReservedRangeAsync(shopId, deviceId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(MatchLease(leases, call.ArgAt<string>(2))));

    // Mirrors the repository: the lease whose prefix and range contain the number, expiry ignored.
    private static InvoiceLease? MatchLease(IEnumerable<InvoiceLease> leases, string invoiceNumber) =>
        leases.FirstOrDefault(lease =>
            invoiceNumber.StartsWith(lease.Prefix, StringComparison.Ordinal)
            && int.TryParse(invoiceNumber[lease.Prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && number >= lease.RangeStart
            && number <= lease.RangeEnd);

    /// <summary>The repository stores the candidate and answers the stored (first) row.</summary>
    private void StubRecordedEnvelope(Func<OfflineSubmission, OfflineSubmission> storedRow) =>
        _offlineSubmissionRepository.RecordAsync(Arg.Any<OfflineSubmission>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var candidate = call.Arg<OfflineSubmission>();
                _recordedSubmissions.Add(candidate);
                return Task.FromResult(storedRow(candidate));
            });

    private static OfflineSubmission FirstReceipt(OfflineSubmission candidate, DateTimeOffset receivedAt) =>
        OfflineSubmission.Record(
            candidate.ShopId,
            candidate.DeviceId,
            candidate.ClientSaleId,
            candidate.InvoiceNumber,
            candidate.PayloadHash,
            candidate.PayloadJson,
            candidate.ClaimedSoldAt,
            receivedAt,
            candidate.Source,
            candidate.SubmittedByUserId,
            candidate.AssertedIssuerUserId,
            candidate.OriginalIssuerUserId,
            candidate.OriginalLeaseId,
            candidate.RecoveryOperationId);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private List<ReconciliationIssue> CaptureReconciliationIssues()
    {
        var issues = new List<ReconciliationIssue>();
        _reconciliationIssueRepository
            .When(r => r.AddAsync(Arg.Any<ReconciliationIssue>(), Arg.Any<CancellationToken>()))
            .Do(call => issues.Add(call.Arg<ReconciliationIssue>()));
        return issues;
    }

    private void ArrangeMemberWithLease(Guid shopId, Guid actorId, string deviceId)
    {
        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
    }

    private async Task AssertNothingPostedAsync()
    {
        await _saleLineValidator.DidNotReceive()
            .ValidateLinesAsync(
                Arg.Any<Guid>(),
                Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
                Arg.Any<List<string>>(),
                Arg.Any<CancellationToken>(),
                Arg.Any<bool>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _customerLedgerEntryRepository.DidNotReceive().AddAsync(Arg.Any<CustomerLedgerEntry>(), Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_PendingRecoveryReviewUnderEnforcedLicence_HoldsWithoutPosting()
#pragma warning restore CA1506
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var sale = CreateSale("offline-recovery-hold", items: [CreateLine(batch.Id)]);
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, CreateInventory(shopId, item.Id));

        ReconciliationIssue? pending = null;
        StubRecordedEnvelope(candidate =>
        {
            pending = ReconciliationIssue.Create(
                shopId, null, candidate.ClientSaleId, deviceId, ReconciliationIssueType.RecoveryReview,
                Errors.OfflineReconciliation.RecoveryReviewRequired.Code,
                Errors.OfflineReconciliation.RecoveryReviewRequired.Description,
                actorId, invoiceNumber: candidate.InvoiceNumber, offlineSubmissionId: candidate.Id);
            _reconciliationIssueRepository.FindUnresolvedPrePostingByEnvelopeAsync(shopId, candidate.Id, Arg.Any<CancellationToken>())
                .Returns(pending);
            return candidate;
        });

        var enforcedFence = Substitute.For<Intelibill.Application.Common.Licensing.IShopLicenceFence>();
        enforcedFence.EnterAsync(shopId, Intelibill.Application.Common.Licensing.LicenceAction.Recovery, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Intelibill.Application.Common.Licensing.ShopLicenceLease>>(
                new Intelibill.Application.Common.Licensing.ShopLicenceLease(shopId, null, null, null,
                    new(Intelibill.Application.Common.Licensing.LicenceOutcome.Allowed, true))));
        var handler = new SyncOfflineSalesCommandHandler(
            _userRepository,
            new OfflineSaleReceiptReader(_invoiceLeaseRepository, _shopRepository, _offlineSubmissionRepository),
            _offlineSubmissionRepository,
            _saleRepository, _discountRuleRepository, _varianceAnalyzer, _reconciliationIssueRepository,
            new OfflineSalePoster(_saleLineValidator, new OfflineSaleCustomerReviewer(_customerResolver, _customerLedgerEntryRepository),
                new OfflineSaleStockAndDuePoster(
                    new SaleStockOutPoster(_stockTransactionRepository),
                    _saleRepository,
                    _varianceAnalyzer,
                    _customerLedgerEntryRepository),
                new OfflineSaleIssuingContextReader(_shopRepository, new BusinessClock(_clock), _filingProfileReader),
                _postingPeriods,
                new OfflineSaleTillSettler(
                    BusinessTestDoubles.DisabledTillPosting(),
                    Substitute.For<ITillRepository>(),
                    Substitute.For<IBankAccountRepository>(),
                    new BusinessClock(_clock)), _expiryFence, _expiryAuthority, enforcedFence,
                Substitute.For<IOfflineLicenceHistoryAuthority>()),
            _unitOfWork, _clock, enforcedFence);

        var response = await handler.HandleAsync(new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]), CancellationToken.None);

        Assert.False(response.IsError);
        var row = Assert.Single(response.Value.Results);
        Assert.Equal("NeedsReview", row.Status);
        Assert.Equal(pending!.Id, row.ReviewCaseId);
        Assert.Equal(Errors.OfflineReconciliation.RecoveryReviewRequired.Code, Assert.Single(row.Errors).Code);
        await AssertNothingPostedAsync();
    }
}
