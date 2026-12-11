using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.CreditNotes.Services;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Features.Inventory.Services;
using Intelibill.Application.Features.Sales.Commands.RecordSaleReturn;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.Returns;
using Intelibill.Application.Unit.Tests.Common;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Services.Time;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Commands.RecordSaleReturn;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed class RecordSaleReturnGstCreditNoteTests
#pragma warning restore CA1506
{
    private readonly IPaymentReceiptRepository _paymentReceiptRepository = Substitute.For<IPaymentReceiptRepository>();
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly IPostingPeriodPolicy _postingPeriods = Substitute.For<IPostingPeriodPolicy>();
    private readonly IShopRepository _shopRepository = Substitute.For<IShopRepository>();
    private readonly ISaleRepository _saleRepository = Substitute.For<ISaleRepository>();
    private readonly ISaleReturnRepository _saleReturnRepository = Substitute.For<ISaleReturnRepository>();
    private readonly IInventoryBatchRepository _inventoryBatchRepository = Substitute.For<IInventoryBatchRepository>();
    private readonly IInventoryRepository _inventoryRepository = Substitute.For<IInventoryRepository>();
    private readonly IStockTransactionRepository _stockTransactionRepository = Substitute.For<IStockTransactionRepository>();
    private readonly ICustomerLedgerEntryRepository _customerLedgerEntryRepository = Substitute.For<ICustomerLedgerEntryRepository>();
    private readonly ICreditNoteRepository _creditNoteRepository = Substitute.For<ICreditNoteRepository>();
    private readonly ICreditNoteCodeGenerator _creditNoteCodeGenerator = Substitute.For<ICreditNoteCodeGenerator>();
    private readonly ISaleReturnNumberGenerator _returnNumberGenerator = Substitute.For<ISaleReturnNumberGenerator>();
    private readonly IFinancialOperationExecutor _executor = Substitute.For<IFinancialOperationExecutor>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IItemRepository _itemRepository = Substitute.For<IItemRepository>();
    private readonly IInvoiceNumberAllocator _invoiceNumberAllocator = Substitute.For<IInvoiceNumberAllocator>();
    private readonly IBatchDispositionRepository _dispositionJournal = Substitute.For<IBatchDispositionRepository>();
    private readonly MutableTimeProvider _time = new();

    public RecordSaleReturnGstCreditNoteTests()
    {
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-TEST-CN");
        _saleRepository.LockForReturnMutationAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.Acquired);
        _invoiceNumberAllocator.AllocateAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>())
            .Returns("CN/2627/000001");
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_RegularInvoiceReturn_AllocatesCreditNoteAfterSaleLockAndBeforeBatchLock()
#pragma warning restore CA1506
    {
        _time.Now = new DateTimeOffset(2026, 11, 10, 10, 0, 0, TimeSpan.Zero);
        var (user, shop, sale, saleItem, batch) = ArrangeDocumentedSale(
            soldAt: new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
            taxRegime: TaxRegime.Regular);
        SaleReturn? saved = null;
        await _saleReturnRepository.AddAsync(Arg.Do<SaleReturn>(r => saved = r), Arg.Any<CancellationToken>());

        var result = await CreateHandler().HandleAsync(Command(user.Id, shop.Id, sale.Id, saleItem.Id, 118m), CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(saved);
        Assert.Equal("CN/2627/000001", saved!.CreditNoteNumber);
        Assert.Equal(GstCreditNoteStatus.Issued, saved.CreditNoteStatus);
        var outwardLine = Assert.Single(saved.GstOutwardLines);
        Assert.Equal(-100m, outwardLine.TaxableValue);

        Received.InOrder(() =>
        {
            _saleRepository.LockForReturnMutationAsync(shop.Id, sale.Id, Arg.Any<CancellationToken>());
            _invoiceNumberAllocator.AllocateAsync(
                Arg.Is<InvoiceSeriesKey>(k =>
                    k.ShopId == shop.Id
                    && k.SeriesCode == "CN"
                    && k.Nature == DocumentNature.CreditNote),
                Arg.Any<CancellationToken>());
            _dispositionJournal.LockBatchesAsync(shop.Id, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
            _stockTransactionRepository.AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task HandleAsync_WhenRefundHasZeroTaxAndTaxable_DoesNotAllocateCreditNote()
    {
        _time.Now = new DateTimeOffset(2026, 11, 10, 10, 0, 0, TimeSpan.Zero);
        var (user, shop, sale, saleItem, _) = ArrangeDocumentedSale(
            soldAt: new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
            taxRegime: TaxRegime.Regular);
        SaleReturn? saved = null;
        await _saleReturnRepository.AddAsync(Arg.Do<SaleReturn>(r => saved = r), Arg.Any<CancellationToken>());

        var result = await CreateHandler().HandleAsync(Command(user.Id, shop.Id, sale.Id, saleItem.Id, 0m), CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Null(saved!.CreditNoteDocument);
        Assert.Empty(saved.GstOutwardLines);
        await _invoiceNumberAllocator.DidNotReceive().AllocateAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_PastStatutoryDeadline_RefusesBeforeAllocatingOrRestoringStock()
    {
        // FY 2025-26 invoice (2026-03-20): deadline is 2026-11-30; returning on 2026-12-01 must fail.
        _time.Now = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var (user, shop, sale, saleItem, batch) = ArrangeDocumentedSale(
            soldAt: new DateTimeOffset(2026, 3, 20, 9, 0, 0, TimeSpan.Zero),
            taxRegime: TaxRegime.Regular);
        var qtyBefore = batch.Quantity;

        var result = await CreateHandler().HandleAsync(Command(user.Id, shop.Id, sale.Id, saleItem.Id, 118m), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("GstCreditNote.TimeLimitExpired", result.FirstError.Code);
        Assert.Equal(qtyBefore, batch.Quantity);
        await _invoiceNumberAllocator.DidNotReceive().AllocateAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>());
        await _saleReturnRepository.DidNotReceive().AddAsync(Arg.Any<SaleReturn>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    private RecordSaleReturnCommandHandler CreateHandler()
#pragma warning restore CA1506
    {
        var clock = new BusinessClock(_time);
        var policies = Substitute.For<IExpiryPolicyRepository>();
        policies.GetEffectiveAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>())
            .Returns(new EffectiveExpiryPolicy(ExpiryPolicy.Default, 1, true, true, DateTimeOffset.MinValue));
        var dispositions = new BatchDispositionService(
            _dispositionJournal,
            policies,
            Substitute.For<IExpiryPolicyFence>(),
            _shopRepository,
            _inventoryBatchRepository,
            new BatchDisposalPoster(
                _inventoryRepository,
                _stockTransactionRepository,
                Substitute.For<IInventoryAdjustmentRepository>(),
                Substitute.For<IInventoryAdjustmentNumberGenerator>()),
            _executor,
            _postingPeriods,
            clock,
            _unitOfWork,
            Substitute.For<IShopLicenceFence>(),
            Substitute.For<ILiveSessionAuthority>());
        var validator = new SaleReturnValidator(
            _userRepository,
            _shopRepository,
            _saleRepository,
            _saleReturnRepository,
            _inventoryBatchRepository,
            _customerLedgerEntryRepository,
            _paymentReceiptRepository,
            new SaleReturnCalculator(),
            _itemRepository,
            clock,
            ExpiryDispositionTestServices.Create(_inventoryBatchRepository, clock));
        var preparation = new SaleReturnPreparation(
            _saleRepository,
            validator,
            new ProportionalLineTaxReturnAccountingPolicy(),
            _returnNumberGenerator,
            clock);
        var creditStaging = new SaleReturnCreditStaging(
            new SaleReturnCreditIssuer(_creditNoteCodeGenerator, _creditNoteRepository, _customerLedgerEntryRepository),
            _saleReturnRepository);
        return new(
            preparation,
            creditStaging,
            new SaleReturnStockPoster(_inventoryRepository, _inventoryBatchRepository, _stockTransactionRepository, dispositions),
            new SaleReturnMutationCoordinator(
                _saleRepository,
                _shopRepository,
                _postingPeriods,
                clock,
                _unitOfWork,
                Substitute.For<IExpiryPolicyFence>(),
                Substitute.For<IShopLicenceFence>()),
            _unitOfWork,
            clock,
            _shopRepository,
            BusinessTestDoubles.DisabledTillPosting(),
            _executor,
            dispositions,
            _invoiceNumberAllocator);
    }

    private static RecordSaleReturnCommand Command(Guid userId, Guid shopId, Guid saleId, Guid saleItemId, decimal approvedRefund) =>
        new(
            userId,
            shopId,
            saleId,
            approvedRefund > 0m ? ReturnPayoutDestination.Refund : null,
            null,
            null,
            approvedRefund == 0m ? "Zero-refund return" : null,
            null,
            null,
            [new RecordSaleReturnItemCommand(
                saleItemId,
                1m,
                SaleLineType.Goods,
                SaleReturnCondition.Restockable,
                approvedRefund,
                approvedRefund == 0m ? "Exchange only" : null)]);

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    private (User User, Shop Shop, Sale Sale, SaleItem SaleItem, InventoryBatch Batch) ArrangeDocumentedSale(
        DateTimeOffset soldAt,
        TaxRegime taxRegime)
#pragma warning restore CA1506
    {
        var user = User.CreateWithEmail("owner@example.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main Shop", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        Assert.False(shop.DeclareTaxProfile(
            "Main Shop Pvt Ltd",
            "29",
            taxRegime,
            taxRegime == TaxRegime.Unregistered ? null : "29AAPFU0939F1ZR",
            "A",
            taxRegime == TaxRegime.Regular ? EInvoiceStatus.BelowThreshold : EInvoiceStatus.NotAttested,
            user.Id,
            soldAt).IsError);

        var itemId = Guid.NewGuid();
        var batch = InventoryBatch.Create(
            shop.Id, itemId, "B-1", 10m, 60m, 120m, 100m, 18m, false, null, null, null, user.Id).Value;
        var inventory = Intelibill.Domain.Entities.Inventory.Create(shop.Id, itemId, 10m, 0m, 100m, user.Id).Value;
        var saleItem = SaleItem.CreateGoods(
            shop.Id, itemId, batch.Id, "Steel Bottle", "BOTTLE", 1m, 60m, 100m, 120m, 18m, false, false, hsnCode: "7323");
        var sale = TestSales.Create(
            shop.Id, "A/2526/000001", null, "Ravi", "9876543210", PaymentMethod.Cash, soldAt,
            118m, 0m, 118m, 18m, [saleItem]);

        var profile = InvoiceSellerProfileCapture.Capture(shop).Value;
        var doc = InvoiceDocumentBuilder.Build(
            new InvoiceIssueContext(profile, null, null, soldAt, FiscalYear.ForDate(soldAt)),
            sale).Value;
        sale.AttachInvoiceDocument(doc, GstReturnMonth.Of(sale.BusinessDate));

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>())
            .Returns(ShopMembership.Create(shop.Id, user.Id, ShopRole.Owner, true));
        _shopRepository.GetActiveRoleAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(ShopRole.Owner);
        _saleRepository.GetByIdAsync(sale.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(sale);
        _saleReturnRepository.GetBySaleAsync(shop.Id, sale.Id, Arg.Any<CancellationToken>()).Returns([]);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _inventoryRepository.GetByItemAsync(shop.Id, itemId, Arg.Any<CancellationToken>()).Returns(inventory);
        _itemRepository.GetByIdsAsync(shop.Id, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns([]);

        return (user, shop, sale, saleItem, batch);
    }
}
