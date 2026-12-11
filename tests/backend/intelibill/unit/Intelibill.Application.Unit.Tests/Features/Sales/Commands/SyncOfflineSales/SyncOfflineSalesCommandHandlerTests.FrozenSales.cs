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
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_ServiceOnlyOfflineSale_CreatesSaleWithoutStockAdjustment()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var serviceId = Guid.NewGuid();
        var service = Service.Create(shopId, "SVC-001", "Repair Service", null, 500m, null, 18m, false, true, Guid.NewGuid());
        var serviceLine = new OfflineSaleSyncLineCommand(
            "SVC-001", "", "Repair Service", 1m, 0m, 500m, 0m, 18m, false, Guid.Empty,
            500m, 0m, 0m, 500m, 90m, 590m, null, null, InstantDiscountType.None, 0m, null,
            LineType: "Service",
            ServiceId: serviceId);
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", paidAmount: 590m, items: [serviceLine]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
        _saleRepository.GetByClientSaleIdAsync(shopId, deviceId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((Sale?)null);
        _saleLineValidator.ValidateLinesAsync(
                shopId,
                Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
                Arg.Any<List<string>>(),
                Arg.Any<CancellationToken>(),
                Arg.Any<bool>())
            .Returns(callInfo =>
            {
                var commands = callInfo.ArgAt<IReadOnlyList<RecordSaleItemCommand>>(1);
                var lines = commands
                    .Select(command => new ValidatedSaleLine(command, SaleLineType.Service, null, null, null, service, false))
                    .ToList();
                return Task.FromResult<ErrorOr<SaleLineValidationResult>>(
                    new SaleLineValidationResult(lines, new Dictionary<Guid, string>()));
            });

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("created", syncResult.Status);
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _saleRepository.Received(1).AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_MixedSale_OnlyAdjustsStockForGoodsLines()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var serviceId = Guid.NewGuid();
        var service = Service.Create(shopId, "SVC-001", "Repair Service", null, 500m, null, 18m, false, true, Guid.NewGuid());
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id, quantity: 10m);
        var inventory = CreateInventory(shopId, item.Id, quantity: 10m);

        var goodsLine = CreateLine(batch.Id);
        var serviceLine = new OfflineSaleSyncLineCommand(
            "SVC-001", "", "Repair Service", 1m, 0m, 500m, 0m, 18m, false, Guid.Empty,
            500m, 0m, 0m, 500m, 90m, 590m, null, null, InstantDiscountType.None, 0m, null,
            LineType: "Service",
            ServiceId: serviceId);
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", paidAmount: 708m, items: [goodsLine, serviceLine]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
        _saleRepository.GetByClientSaleIdAsync(shopId, deviceId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((Sale?)null);
        _saleLineValidator.ValidateLinesAsync(
                shopId,
                Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
                Arg.Any<List<string>>(),
                Arg.Any<CancellationToken>(),
                Arg.Any<bool>())
            .Returns(callInfo =>
            {
                var commands = callInfo.ArgAt<IReadOnlyList<RecordSaleItemCommand>>(1);
                var lines = commands.Select<RecordSaleItemCommand, ValidatedSaleLine>(cmd =>
                    cmd.LineType == SaleLineType.Service
                        ? new ValidatedSaleLine(cmd, SaleLineType.Service, null, null, null, service, false)
                        : new ValidatedSaleLine(cmd, item, batch, inventory, false)).ToList();
                return Task.FromResult<ErrorOr<SaleLineValidationResult>>(
                    new SaleLineValidationResult(lines, new Dictionary<Guid, string> { [item.Id] = item.Name }));
            });

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("created", syncResult.Status);
        await _stockTransactionRepository.Received(1).AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _saleRepository.Received(1).AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenHeaderDisagreesWithLines_QuarantinesWithoutPosting()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale($"offline-{Guid.NewGuid():N}", paidAmount: 1m, items: [CreateLine(batch.Id)]) with
        {
            SubtotalBeforeDiscount = 1m,
            TotalBeforeDiscount = 1m,
            TotalTaxAmount = 0m,
            TotalAmount = 1m,
        };
        var issues = CaptureReconciliationIssues();
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        Assert.Null(syncResult.SaleId);
        Assert.Equal(Errors.Sale.OfflineArithmeticMismatch.Code, Assert.Single(syncResult.Errors).Code);
        var total = Assert.Single(syncResult.Mismatches, m => m.Path == "totalAmount");
        Assert.Equal((1m, 118m, "amount_mismatch"), (total.Supplied!.Value, total.Expected!.Value, total.Code));
        var issue = Assert.Single(issues);
        Assert.Equal(issue.Id, syncResult.ReviewCaseId);
        Assert.Equal(ReconciliationIssueType.ArithmeticConflict, issue.IssueType);
        Assert.Equal(Errors.Sale.OfflineArithmeticMismatch.Code, issue.Code);
        Assert.Null(issue.SaleId);
        Assert.Contains("totalAmount supplied 1.00 expected 118.00", issue.Message, StringComparison.Ordinal);
        await AssertNothingPostedAsync();
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCalculationVersionUnknown_QuarantinesWithoutPosting()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var sale = CreateSale($"offline-{Guid.NewGuid():N}") with { CalculationVersion = 2 };
        var issues = CaptureReconciliationIssues();
        ArrangeMemberWithLease(shopId, actorId, deviceId);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        Assert.Equal(Errors.Sale.OfflineCalculationVersionUnsupported.Code, Assert.Single(syncResult.Errors).Code);
        Assert.Equal(
            new OfflineArithmeticMismatch("calculationVersion", 2m, 1m, "unsupported_version"),
            Assert.Single(syncResult.Mismatches));
        Assert.Equal(Assert.Single(issues).Id, syncResult.ReviewCaseId);
        await AssertNothingPostedAsync();
    }

    [Fact]
    public async Task HandleAsync_WhenHeldSaleIsResent_ReusesItsOpenReviewCase()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var openCaseId = Guid.NewGuid();
        var clientSaleId = $"offline-{Guid.NewGuid():N}";
        var sale = CreateSale(clientSaleId) with { CalculationVersion = 2 };
        var issues = CaptureReconciliationIssues();
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        _reconciliationIssueRepository
            .FindOpenIssueIdAsync(
                shopId,
                clientSaleId,
                deviceId,
                ReconciliationIssueType.ArithmeticConflict,
                Errors.Sale.OfflineCalculationVersionUnsupported.Code,
                Arg.Any<string>(),
                Arg.Any<Guid?>(),
                Arg.Any<CancellationToken>())
            .Returns(openCaseId);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]),
            CancellationToken.None);

        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("NeedsReview", syncResult.Status);
        Assert.Equal(openCaseId, syncResult.ReviewCaseId);
        Assert.Empty(issues);
        await AssertNothingPostedAsync();
    }

    [Fact]
    public async Task ChangedResendHeldForSameReason_GetsItsOwnCase()
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var clientSaleId = $"offline-{Guid.NewGuid():N}";
        var first = CreateSale(clientSaleId) with { CalculationVersion = 2 };
        var second = first with { CalculationVersion = 3 };
        var issues = CaptureReconciliationIssues();
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        StubRecordedEnvelope(candidate => candidate);
        // A case matches only when asked about its own envelope.
        _reconciliationIssueRepository
            .FindOpenIssueIdAsync(
                shopId, clientSaleId, deviceId, Arg.Any<ReconciliationIssueType>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(
                issues.FirstOrDefault(i => i.OfflineSubmissionId == call.ArgAt<Guid?>(6))?.Id));

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [first, second]),
            CancellationToken.None);

        Assert.Equal(2, result.Value.Results.Count);
        var (r1, r2) = (result.Value.Results[0], result.Value.Results[1]);
        Assert.NotEqual(r1.ReviewCaseId, r2.ReviewCaseId);
        Assert.Equal(2, issues.Count);
        Assert.Equal(_recordedSubmissions[1].Id, issues.Single(i => i.Id == r2.ReviewCaseId).OfflineSubmissionId);
        Assert.NotEqual(_recordedSubmissions[0].Id, _recordedSubmissions[1].Id);
    }

    [Fact]
    public async Task IdenticalResendHeld_ReusesCase()
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var clientSaleId = $"offline-{Guid.NewGuid():N}";
        var sale = CreateSale(clientSaleId) with { CalculationVersion = 2 };
        var issues = CaptureReconciliationIssues();
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        OfflineSubmission? stored = null;
        // The repository answers the first stored row for an identical payload.
        StubRecordedEnvelope(candidate => stored ??= candidate);
        _reconciliationIssueRepository
            .FindOpenIssueIdAsync(
                shopId, clientSaleId, deviceId, Arg.Any<ReconciliationIssueType>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(
                issues.FirstOrDefault(i => i.OfflineSubmissionId == call.ArgAt<Guid?>(6))?.Id));

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale, sale]),
            CancellationToken.None);

        Assert.Equal(result.Value.Results[0].ReviewCaseId, result.Value.Results[1].ReviewCaseId);
        Assert.Single(issues);
    }

    [Fact]
    public async Task NulCharacterInText_FailsOnlyThatSale()
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var bad = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            invoiceNumber: "INV-2025-26-000001",
            items: [CreateLine(batch.Id) with { ItemName = "Ri\0ce" }]);
        var good = CreateSale($"offline-{Guid.NewGuid():N}", invoiceNumber: "INV-2025-26-000002", items: [CreateLine(batch.Id)]);
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [bad, good]),
            CancellationToken.None);

        Assert.Equal("failed", result.Value.Results[0].Status);
        Assert.Equal(Errors.Sale.OfflineTextInvalid.Code, Assert.Single(result.Value.Results[0].Errors).Code);
        Assert.Equal("created", result.Value.Results[1].Status);
        Assert.DoesNotContain(_recordedSubmissions, s => s.ClientSaleId == bad.ClientSaleId);
        Assert.Contains(_recordedSubmissions, s => s.ClientSaleId == good.ClientSaleId);
    }

    [Fact]
    public async Task UnpairedSurrogateInText_FailsOnlyThatSale()
    {
        var (shopId, actorId, deviceId) = (Guid.NewGuid(), ActorId, "device-1");
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var loneHigh = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            invoiceNumber: "INV-2025-26-000001",
            items: [CreateLine(batch.Id) with { ItemName = "Rice \uD83D" }]);
        var loneLow = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            invoiceNumber: "INV-2025-26-000002",
            items: [CreateLine(batch.Id)]) with
        { CustomerName = "\uDE00 Ravi" };
        var paired = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            invoiceNumber: "INV-2025-26-000003",
            items: [CreateLine(batch.Id)]) with
        { CustomerName = "Ravi \U0001F600" };
        ArrangeMemberWithLease(shopId, actorId, deviceId);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(
            new SyncOfflineSalesCommand(actorId, shopId, deviceId, [loneHigh, loneLow, paired]),
            CancellationToken.None);

        Assert.Equal(Errors.Sale.OfflineTextInvalid.Code, Assert.Single(result.Value.Results[0].Errors).Code);
        Assert.Equal(Errors.Sale.OfflineTextInvalid.Code, Assert.Single(result.Value.Results[1].Errors).Code);
        Assert.Equal("created", result.Value.Results[2].Status);
        Assert.DoesNotContain(_recordedSubmissions, s => s.ClientSaleId == loneHigh.ClientSaleId || s.ClientSaleId == loneLow.ClientSaleId);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task StageAsync_WhenAttributedAndRecordingUsersDiffer_SplitsAuthorship()
#pragma warning restore CA1506
    {
        var (shopId, attributed, recorder, deviceId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "device-1");
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id, quantity: 1m);
        var inventory = CreateInventory(shopId, item.Id, quantity: 1m);
        var customer = Customer.Create(shopId, "Due Customer", "+919876543210", null);
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            paymentMethod: PaymentMethod.Credit,
            paidAmount: 0m,
            dueAmount: 354m,
            customerId: customer.Id,
            items: [CreateLine(batch.Id, quantity: 3m)]);
        var issues = CaptureReconciliationIssues();
        var stock = new List<StockTransaction>();
        _stockTransactionRepository
            .When(r => r.AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>()))
            .Do(call => stock.Add(call.Arg<StockTransaction>()));
        var ledger = new List<CustomerLedgerEntry>();
        _customerLedgerEntryRepository
            .When(r => r.AddAsync(Arg.Any<CustomerLedgerEntry>(), Arg.Any<CancellationToken>()))
            .Do(call => ledger.Add(call.Arg<CustomerLedgerEntry>()));
        Sale? staged = null;
        _saleRepository
            .When(r => r.AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>()))
            .Do(call => staged = call.Arg<Sale>());
        _customerResolver.ResolveAsync(shopId, customer.Id, sale.CustomerPhone, true, PaymentMethod.Credit, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Customer?>>(customer));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);
        var poster = Poster();

        var outcome = await poster.StageAsync(
            new OfflineSalePostingRequest(
                shopId, deviceId, sale.ClientSaleId, sale, "hash", attributed, recorder, Guid.NewGuid(), Now,
                new Dictionary<Guid, DiscountRule>()),
            CancellationToken.None);

        Assert.IsType<OfflineSalePostingOutcome.Staged>(outcome);
        Assert.Equal(attributed, staged!.ActorUserId);
        var tx = Assert.Single(stock);
        Assert.Equal(attributed, tx.PerformedBy);
        Assert.Equal(recorder, tx.CreatedBy);
        Assert.Equal(recorder, Assert.Single(ledger).CreatedBy);
        Assert.NotEmpty(issues);
        Assert.All(issues, i => Assert.Equal(recorder, i.CreatedBy));
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task StageAsync_IssuesTheDocumentUnderTheLeaseFrozenProfile()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var (sale, item, batch, inventory) = ArrangeStagedSale(shopId, "A/2526/000201");
        var frozen = FrozenProfile(TaxRegime.Regular, "Main Shop Pvt Ltd");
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
            sellerProfile: frozen);
        // The shop has since been renamed; the document keeps the identity the range was reserved under.
        var renamed = Shop.Create("Renamed", "Elsewhere", "Mysuru", "Karnataka", "570001", null, null, null);
        _shopRepository.GetByIdAsync(shopId, Arg.Any<CancellationToken>()).Returns(renamed);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);
        Sale? staged = null;
        _saleRepository.When(r => r.AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>())).Do(call => staged = call.Arg<Sale>());
        var issues = CaptureReconciliationIssues();

        var outcome = await Poster().StageAsync(PostingRequest(shopId, sale, lease), CancellationToken.None);

        Assert.IsType<OfflineSalePostingOutcome.Staged>(outcome);
        var document = staged!.InvoiceDocument!;
        Assert.Equal(InvoiceDocumentType.TaxInvoice, document.DocumentType);
        Assert.Equal("A/2526/000201", document.Number);
        Assert.Equal(2025, document.FiscalYearStart);
        Assert.Equal("Main Shop Pvt Ltd", document.Seller.LegalName);
        Assert.Equal([TaxComponentKind.Cgst, TaxComponentKind.Sgst], document.Totals.Components.Select(c => c.Kind));
        Assert.DoesNotContain(issues, i => i.IssueType == ReconciliationIssueType.DocumentReview);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task StageAsync_WithoutAFrozenProfile_AppliesTheSixDigitHsnRuleOfAShopAboveFiveCrore()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var (sale, item, batch, inventory) = ArrangeStagedSale(shopId, "A/2526/000201");
        var lease = InvoiceLease.Create(shopId, Guid.NewGuid(), "device-1", 2025, "A/2526/", 201, 400, 6, Now.AddDays(-1), Now.AddDays(6));
        var shop = Shop.Create("Main", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, "29AAPFU0939F1ZR");
        Assert.False(shop.DeclareTaxProfile("Main Pvt Ltd", "29", TaxRegime.Regular, "29AAPFU0939F1ZR", null,
            EInvoiceStatus.BelowThreshold, Guid.NewGuid(), Now).IsError);
        _shopRepository.GetByIdAsync(shopId, Arg.Any<CancellationToken>()).Returns(shop);
        _filingProfileReader.InForceOnAsync(shop.Id, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new GstFilingProfileInForce(1, new DateOnly(2025, 4, 1), GstFilingFrequency.Monthly,
                AggregateTurnoverBand.AboveFiveCrore));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);
        Sale? staged = null;
        _saleRepository.When(r => r.AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>())).Do(call => staged = call.Arg<Sale>());
        var issues = CaptureReconciliationIssues();

        var outcome = await Poster().StageAsync(PostingRequest(shopId, sale, lease), CancellationToken.None);

        // The line's four-digit HSN meets the default rule but not the six digits a shop above ₹5 crore must print.
        Assert.IsType<OfflineSalePostingOutcome.Staged>(outcome);
        Assert.Null(staged!.InvoiceDocument);
        var review = Assert.Single(issues, i => i.IssueType == ReconciliationIssueType.DocumentReview);
        Assert.Equal(Errors.Invoice.HsnRequired.Code, review.Code);
    }
}
