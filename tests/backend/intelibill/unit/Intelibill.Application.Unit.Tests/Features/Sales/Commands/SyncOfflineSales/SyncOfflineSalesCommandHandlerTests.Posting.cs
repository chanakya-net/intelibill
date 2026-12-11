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
    public async Task StageAsync_WhenAWeighedQuantityIsSold_PostsItAndPrintsTheKilogramUnit()
    {
        var shopId = Guid.NewGuid();
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id, quantity: 5m);
        var inventory = CreateInventory(shopId, item.Id, quantity: 5m);
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            "A/2526/000201",
            paidAmount: 29.5m,
            items: [CreateLine(batch.Id, quantity: 0.25m)]);
        var lease = InvoiceLease.Create(
            shopId,
            Guid.NewGuid(),
            "device-1",
            2025,
            "A/2526/",
            201,
            400,
            6,
            Now.AddDays(-1),
            Now.AddDays(6),
            sellerProfile: FrozenProfile(TaxRegime.Regular, "Main Shop Pvt Ltd"));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);
        Sale? staged = null;
        _saleRepository.When(r => r.AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>())).Do(call => staged = call.Arg<Sale>());
        CaptureReconciliationIssues();

        var outcome = await Poster().StageAsync(PostingRequest(shopId, sale, lease), CancellationToken.None);

        Assert.IsType<OfflineSalePostingOutcome.Staged>(outcome);
        var line = Assert.Single(staged!.InvoiceDocument!.Lines);
        Assert.Equal("KGS", line.Uom);
        Assert.Equal(0.25m, line.Quantity);
        Assert.Equal(0.25m, Assert.Single(staged.Items).Quantity);
    }

    [Fact]
    public async Task StageAsync_WhenTheFrozenProfileCannotIssue_PostsWithoutADocumentAndFilesAReview()
    {
        var shopId = Guid.NewGuid();
        var (sale, item, batch, inventory) = ArrangeStagedSale(shopId, "A/2526/000201");
        var lease = InvoiceLease.Create(
            shopId,
            Guid.NewGuid(),
            "device-1",
            2025,
            "A/2526/",
            201,
            400,
            6,
            Now.AddDays(-1),
            Now.AddDays(6),
            sellerProfile: FrozenProfile(TaxRegime.Composition, "Main"));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);
        Sale? staged = null;
        _saleRepository.When(r => r.AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>())).Do(call => staged = call.Arg<Sale>());
        var issues = CaptureReconciliationIssues();

        var outcome = await Poster().StageAsync(PostingRequest(shopId, sale, lease), CancellationToken.None);

        Assert.IsType<OfflineSalePostingOutcome.Staged>(outcome);
        Assert.Null(staged!.InvoiceDocument);
        var review = Assert.Single(issues, i => i.IssueType == ReconciliationIssueType.DocumentReview);
        Assert.Equal(Errors.Invoice.CompositionCannotCollectTax.Code, review.Code);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task StageAsync_PostsOnTheBusinessDateOfTheClaimedSoldAtNotTheSyncTime()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var customer = Customer.Create(shopId, "Due Customer", "+919876543210", null);
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id, quantity: 5m);
        var inventory = CreateInventory(shopId, item.Id, quantity: 5m);
        var claimed = DateTimeOffset.Parse("2026-10-20T20:30:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}", "A/2526/000201", PaymentMethod.Credit, paidAmount: 0m, dueAmount: 118m,
            customerId: customer.Id, items: [CreateLine(batch.Id)]) with
        { SoldAt = claimed };
        var lease = CreateLease(shopId);
        _clock.UtcNow = claimed.AddDays(3);
        _customerResolver.ResolveAsync(shopId, customer.Id, sale.CustomerPhone, true, PaymentMethod.Credit, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Customer?>>(customer));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);
        Sale? staged = null;
        _saleRepository.When(r => r.AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>())).Do(call => staged = call.Arg<Sale>());
        CustomerLedgerEntry? ledger = null;
        _customerLedgerEntryRepository.When(r => r.AddAsync(Arg.Any<CustomerLedgerEntry>(), Arg.Any<CancellationToken>()))
            .Do(call => ledger = call.Arg<CustomerLedgerEntry>());
        CaptureReconciliationIssues();

        var outcome = await Poster().StageAsync(PostingRequest(shopId, sale, lease), CancellationToken.None);

        Assert.IsType<OfflineSalePostingOutcome.Staged>(outcome);
        Assert.Equal(new DateOnly(2026, 10, 21), staged!.BusinessDate);
        Assert.Equal("Asia/Kolkata", staged.BusinessTimeZoneId);
        Assert.Equal(new DateOnly(2026, 10, 21), ledger!.EntryDate);
    }

    [Fact]
    public void OfflineStockConsumption_PreservesCurrentQuarantineAndReportsDeficit()
    {
        var shopId = Guid.NewGuid();
        var (_, item, batch, inventory) = ArrangeStagedSale(shopId, "A/2526/000201");
        typeof(InventoryBatch).GetProperty(nameof(InventoryBatch.QuarantinedQuantity))!.SetValue(batch, batch.Quantity);
        var lines = new[] { new ValidatedSaleLine(
            new RecordSaleItemCommand(item.Barcode, batch.BatchNumber, item.Name, 1, 1, 2, 2, 0, false, batch.Id),
            item,
            batch,
            inventory,
            false) };
        var issues = new List<ReconciliationIssue>();
        var plan = OfflineSaleSyncHelpers.BuildStockConsumptionPlan(shopId, Guid.NewGuid(), ("client", "device"), lines, [], issues);
        Assert.Equal(0, Assert.Single(plan).ConsumedQuantity);
        Assert.Equal(ReconciliationIssueType.StockVariance, Assert.Single(issues).IssueType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StageAsync_ExpiryAuthorityFailuresHoldOnlyUntrustedProof(bool transient)
    {
        var shopId = Guid.NewGuid();
        var (sale, _, batch, _) = ArrangeStagedSale(shopId, "A/2526/000201");
        var error = transient ? Error.Failure(
            "Database.Unavailable",
            "Retry the infrastructure operation.") : OfflineExpiryAuthority.ReviewRequired;
        _expiryAuthority.ValidateFrozenAsync(
            Arg.Any<Guid>(),
            Arg.Any<OfflineSaleSyncCommand>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<IReadOnlyList<SaleExpiryDecision>>>(error));
        var quantity = batch.Quantity;
        var result = await Poster().StageAsync(PostingRequest(shopId, sale, CreateLease(shopId)), default);
        if (transient)
        {
            Assert.Equal(error, Assert.IsType<OfflineSalePostingOutcome.Rejected>(result).Error);
        }
        else
        {
            Assert.Equal(ReconciliationIssueType.ExpiryReview, Assert.IsType<OfflineSalePostingOutcome.Held>(result).IssueType);
        }

        Assert.Equal(quantity, batch.Quantity);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _customerLedgerEntryRepository.DidNotReceive().AddAsync(Arg.Any<CustomerLedgerEntry>(), Arg.Any<CancellationToken>());
    }

    private OfflineSalePoster Poster() =>
        new(
            _saleLineValidator,
            new OfflineSaleCustomerReviewer(_customerResolver, _customerLedgerEntryRepository),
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
                new BusinessClock(_clock)),
            _expiryFence,
            _expiryAuthority,
            Substitute.For<Intelibill.Application.Common.Licensing.IShopLicenceFence>(),
            Substitute.For<IOfflineLicenceHistoryAuthority>());

    private static OfflineSalePostingRequest PostingRequest(Guid shopId, OfflineSaleSyncCommand sale, InvoiceLease lease) =>
        new(
            shopId,
            "device-1",
            sale.ClientSaleId,
            sale,
            "hash",
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Now,
            new Dictionary<Guid, DiscountRule>(),
            lease);

    private static (OfflineSaleSyncCommand Sale, Item Item, InventoryBatch Batch, Domain.Entities.Inventory Inventory) ArrangeStagedSale(
        Guid shopId,
        string invoiceNumber)
    {
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id, quantity: 5m);
        var inventory = CreateInventory(shopId, item.Id, quantity: 5m);
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", invoiceNumber, items: [CreateLine(batch.Id)]);
        return (sale, item, batch, inventory);
    }

    private static InvoiceSellerProfile FrozenProfile(TaxRegime regime, string legalName)
    {
        var shop = Shop.Create("Main", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, "29AAPFU0939F1ZR");
        Assert.False(
            shop.DeclareTaxProfile(
                legalName,
                "29",
                regime,
                "29AAPFU0939F1ZR",
                null,
                EInvoiceStatus.BelowThreshold,
                Guid.NewGuid(),
                Now).IsError);
        return InvoiceSellerProfileCapture.Capture(shop).Value;
    }

    [Fact]
    public async Task HandleAsync_WhenItemDiscountExceedsBasis_QuarantinesWithoutPosting()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            paidAmount: 0m,
            items: [CreateLine() with { ItemDiscountAmount = 150m, TaxableAmount = 0m, TaxAmount = 0m, TotalAmount = 0m }]) with
        { CalculationVersion = 1 };
        CaptureReconciliationIssues();
        ArrangeMemberWithLease(shopId, actorId, deviceId);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        var discount = Assert.Single(syncResult.Mismatches, m => m.Path == "items[0].itemDiscountAmount");
        Assert.Equal("discount_exceeds_basis", discount.Code);
        await AssertNothingPostedAsync();
    }

    [Fact]
    public async Task HandleAsync_WhenCatalogPriceChangedAfterIssuance_PreservesFrozenAmounts()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id, salesPrice: 200m, mrp: 250m);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine(batch.Id)]) with { CalculationVersion = 1 };
        var issues = CaptureReconciliationIssues();
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("SyncedWithWarnings", syncResult.Status);
        Assert.Empty(syncResult.Mismatches);
        Assert.Contains(
            syncResult.Warnings,
            w => w.Contains("printed 100", StringComparison.Ordinal) && w.Contains("current 200", StringComparison.Ordinal));
        await _saleRepository.Received(1).AddAsync(
            Arg.Is<Sale>(
                s => s.TotalAmount == 118m
                    && s.TotalTaxAmount == 18m && s.Items.Single().SalesPrice == 100m && s.Items.Single().TotalAmount == 118m),
            Arg.Any<CancellationToken>());
        Assert.Contains(issues, i => i.IssueType == ReconciliationIssueType.PricingVariance);
        Assert.DoesNotContain(issues, i => i.IssueType == ReconciliationIssueType.ArithmeticConflict);
    }

    private static DateTimeOffset Day(int day) => Day1.AddDays(day - 1);

    [Fact]
    public async Task ExpiredLease_UnverifiedIssueTime_RequiresReview()
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var lease = CreateLease(shopId, deviceId, reservedAt: Day(1), expiresAt: Day(8));
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine(batch.Id)]) with { SoldAt = Day(3) };
        _clock.UtcNow = Day(10);
        var issues = CaptureReconciliationIssues();
        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>()).Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, lease);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        Assert.Null(syncResult.SaleId);
        Assert.Equal(Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code, Assert.Single(syncResult.Errors).Code);
        var envelope = Assert.Single(_recordedSubmissions);
        Assert.Equal(Day(10), envelope.ReceivedAt);
        Assert.Equal(Day(3), envelope.ClaimedSoldAt);
        Assert.Equal(lease.Id, envelope.OriginalLeaseId);
        Assert.Equal(sale.InvoiceNumber, envelope.InvoiceNumber);
        Assert.Equal(OfflineSubmissionSource.Sync, envelope.Source);
        Assert.Equal(actorId, envelope.SubmittedByUserId);
        Assert.Null(envelope.SaleId);
        var issue = Assert.Single(issues);
        Assert.Equal(issue.Id, syncResult.ReviewCaseId);
        Assert.Equal(ReconciliationIssueType.IssueTimingReview, issue.IssueType);
        Assert.Equal(Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code, issue.Code);
        Assert.Equal(sale.InvoiceNumber, issue.InvoiceNumber);
        Assert.Equal(envelope.Id, issue.OfflineSubmissionId);
        Assert.Null(issue.SaleId);
        await AssertNothingPostedAsync();
    }

    [Fact]
    public async Task TrustedPriorReceipt_AllowsIdenticalReplay()
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine(batch.Id)]) with { SoldAt = Day(3) };
        _clock.UtcNow = Day(10);
        OfflineSubmission? stored = null;
        StubRecordedEnvelope(candidate => stored = FirstReceipt(candidate, Day(5)));
        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>()).Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId, reservedAt: Day(1), expiresAt: Day(8)));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("created", syncResult.Status);
        await _saleRepository.Received(1).AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        Assert.NotNull(stored);
        Assert.Equal(syncResult.SaleId, stored.SaleId);
    }

    [Fact]
    public async Task BackdatedAfterExpiry_NotAutoAccepted()
    {
        var result = await SyncAgainstHistoricalLeaseAsync(claimedSoldAt: Day(8).AddMinutes(-1), now: Day(8).AddMinutes(1));

        Assert.Equal("NeedsReview", result.Status);
        Assert.Equal(Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code, Assert.Single(result.Errors).Code);
        await AssertNothingPostedAsync();
    }

    [Fact]
    public async Task IssuedAfterExpiry_IsReviewed()
    {
        var issues = CaptureReconciliationIssues();

        var result = await SyncAgainstHistoricalLeaseAsync(claimedSoldAt: Day(9), now: Day(10));

        Assert.Equal("NeedsReview", result.Status);
        Assert.Equal(Errors.OfflineReconciliation.IssuedAfterLeaseExpiry.Code, Assert.Single(result.Errors).Code);
        Assert.Equal(ReconciliationIssueType.IssueTimingReview, Assert.Single(issues).IssueType);
        await AssertNothingPostedAsync();
    }

    [Theory]
    [InlineData(6, "OfflineReconciliation.IssueTimeInFuture")]
    [InlineData(-(4 * 24 * 60) - 60, "OfflineReconciliation.IssueTimeBeforeLease")]
    public async Task FutureOrSkewedIssueTime_IsReviewed(int claimedMinutesFromNow, string expectedCode)
    {
        var issues = CaptureReconciliationIssues();

        var result = await SyncAgainstHistoricalLeaseAsync(claimedSoldAt: Day(5).AddMinutes(claimedMinutesFromNow), now: Day(5));

        Assert.Equal("NeedsReview", result.Status);
        Assert.Equal(expectedCode, Assert.Single(result.Errors).Code);
        var issue = Assert.Single(issues);
        Assert.Equal(ReconciliationIssueType.IssueTimingReview, issue.IssueType);
        Assert.Equal(expectedCode, issue.Code);
        await AssertNothingPostedAsync();
    }

    [Fact]
    public async Task ClosedPeriod_HoldsInvoice_AsClosedPeriodReview()
    {
        var issues = CaptureReconciliationIssues();
        _postingPeriods.AuthorizeForWriteAsync(Arg.Any<Guid>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<PostingPeriodLease>>(Errors.PostingPeriod.Closed(new DateOnly(2026, 1, 1))));

        var result = await SyncAgainstHistoricalLeaseAsync(claimedSoldAt: Day(5), now: Day(5));

        Assert.Equal("NeedsReview", result.Status);
        Assert.Equal("PostingPeriod.Closed", Assert.Single(result.Errors).Code);
        var issue = Assert.Single(issues);
        Assert.Equal(ReconciliationIssueType.ClosedPeriodReview, issue.IssueType);
        Assert.Equal("PostingPeriod.Closed", issue.Code);
        Assert.Equal(issue.Id, result.ReviewCaseId);
        Assert.Contains("January 2026", issue.Message);
        Assert.Null(result.SaleId);

        // The number stays the device's: the hold carries it, and nothing touched the lease.
        Assert.StartsWith("INV-2025-26-", issue.InvoiceNumber, StringComparison.Ordinal);
        Assert.Equal(_recordedSubmissions.Single().InvoiceNumber, issue.InvoiceNumber);
        Assert.All(
            _invoiceLeaseRepository.ReceivedCalls(),
            call => Assert.Equal(nameof(IInvoiceLeaseRepository.FindReservedRangeAsync), call.GetMethodInfo().Name));
        await AssertNothingPostedAsync();
        await _unitOfWork.Received(1).RollbackToSavepointAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResendWithOpenClosedPeriodCase_ReturnsSameCase_WithoutStaging()
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", items: [CreateLine(Guid.NewGuid())]) with { SoldAt = Day(5) };
        _clock.UtcNow = Day(5);
        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>()).Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId, reservedAt: Day(1), expiresAt: Day(8)));
        var openCase = ReconciliationIssue.Create(
            shopId, null, sale.ClientSaleId, deviceId, ReconciliationIssueType.ClosedPeriodReview,
            Errors.PostingPeriod.ClosedCode, "January 2026 is closed.", actorId);
        _reconciliationIssueRepository.FindUnresolvedByEnvelopeAsync(shopId, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ReconciliationIssue?>(openCase));
        var issues = CaptureReconciliationIssues();

        var response = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var result = Assert.Single(response.Value.Results);
        Assert.Equal("NeedsReview", result.Status);
        Assert.Equal(openCase.Id, result.ReviewCaseId);
        Assert.Empty(issues);
        await AssertNothingPostedAsync();
        await _unitOfWork.DidNotReceive().CreateSavepointAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _postingPeriods.DidNotReceive().AuthorizeForWriteAsync(Arg.Any<Guid>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BusyPeriod_RejectsInvoice_ForResend()
    {
        var issues = CaptureReconciliationIssues();
        _postingPeriods.AuthorizeForWriteAsync(Arg.Any<Guid>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<PostingPeriodLease>>(Errors.PostingPeriod.Busy));

        var result = await SyncAgainstHistoricalLeaseAsync(claimedSoldAt: Day(5), now: Day(5));

        Assert.Equal("PostingPeriod.Busy", Assert.Single(result.Errors).Code);
        Assert.Null(result.ReviewCaseId);
        Assert.Empty(issues);
        await AssertNothingPostedAsync();
        await _unitOfWork.Received(1).RollbackTransactionAsync(Arg.Any<CancellationToken>());
    }
}
