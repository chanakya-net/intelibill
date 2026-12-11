using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Unit.Tests.Common;
using Intelibill.Application.Features.Tills;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.CreditNotes.Services;
using Intelibill.Application.Features.Sales.Commands.RecordSaleReturn;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.Returns;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Infrastructure.Services.Time;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Commands.RecordSaleReturn;

public sealed partial class RecordSaleReturnCommandHandlerTests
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
    private readonly ISaleReturnCalculator _calculator = new SaleReturnCalculator();
    private IReturnAccountingPolicy _accountingPolicy = new ProportionalLineTaxReturnAccountingPolicy();

    public RecordSaleReturnCommandHandlerTests()
    {
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-TEST-DEFAULT");
        _saleRepository.LockForReturnMutationAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.Acquired);
        _invoiceNumberAllocator.AllocateAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>())
            .Returns("CN/2627/000001");
    }

    private RecordSaleReturnCommandHandler CreateHandler()
    {
        var clock = new BusinessClock(_time);
        var dispositions = ExpiryDispositionTestServices.Create(_inventoryBatchRepository, clock);
        var validator = new SaleReturnValidator(
            _userRepository,
            _shopRepository,
            _saleRepository,
            _saleReturnRepository,
            _inventoryBatchRepository,
            _customerLedgerEntryRepository,
            _paymentReceiptRepository,
            _calculator,
            _itemRepository,
            clock,
            ExpiryDispositionTestServices.Create(_inventoryBatchRepository, clock));
        var preparation = new SaleReturnPreparation(
            _saleRepository,
            validator,
            _accountingPolicy,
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

    private readonly MutableTimeProvider _time = new();

    [Fact]
    public async Task HandleAsync_PostsTheReturnNumberReturnAndLedgerOnTheShopBusinessDate()
    {
        _time.Now = DateTimeOffset.Parse("2026-10-20T20:30:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var fixture = ArrangeSale(ShopRole.Owner, dueAmount: 300m, hasCustomer: true);
        _customerLedgerEntryRepository.GetCustomerBalanceAsync(
            fixture.Shop.Id,
            fixture.Sale.CustomerId!.Value,
            Arg.Any<CancellationToken>())
            .Returns(100m);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20261021-BUSINESS");
        SaleReturn? saved = null;
        await _saleReturnRepository.AddAsync(Arg.Do<SaleReturn>(r => saved = r), Arg.Any<CancellationToken>());
        CustomerLedgerEntry? ledger = null;
        await _customerLedgerEntryRepository.AddAsync(Arg.Do<CustomerLedgerEntry>(e => ledger = e), Arg.Any<CancellationToken>());

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund),
            CancellationToken.None);

        Assert.False(result.IsError);
        _returnNumberGenerator.Received(1).Generate(new DateOnly(2026, 10, 21));
        Assert.Equal(new DateOnly(2026, 10, 21), saved!.BusinessDate);
        Assert.Equal("Asia/Kolkata", saved.BusinessTimeZoneId);
        Assert.Equal(_time.Now, saved.ProcessedAt);
        Assert.Equal(new DateOnly(2026, 10, 21), ledger!.EntryDate);
    }

    [Fact]
    public async Task HandleAsync_TakesSaleLockBeforeReadingEntitlementAndCommitsAfterSave()
    {
        var fixture = ArrangeSale(ShopRole.Owner);

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund),
            CancellationToken.None);

        Assert.False(result.IsError);
        Received.InOrder(() =>
        {
            _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>());
            _saleRepository.LockForReturnMutationAsync(fixture.Shop.Id, fixture.Sale.Id, Arg.Any<CancellationToken>());
            _saleRepository.GetByIdAsync(fixture.Sale.Id, fixture.Shop.Id, Arg.Any<CancellationToken>());
            _saleReturnRepository.GetBySaleAsync(fixture.Shop.Id, fixture.Sale.Id, Arg.Any<CancellationToken>());
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
            _unitOfWork.CommitTransactionAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task HandleAsync_WhenSaleLockTimesOut_ReturnsBusyWithoutReadingOrWriting()
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        _saleRepository.LockForReturnMutationAsync(fixture.Shop.Id, fixture.Sale.Id, Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.TimedOut);

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund),
            CancellationToken.None);

        Assert.Equal(Errors.Sale.ReturnSaleBusy.Code, result.FirstError.Code);
        await _saleRepository.DidNotReceive().GetByIdAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _saleReturnRepository.DidNotReceive().AddAsync(Arg.Any<SaleReturn>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).RollbackTransactionAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCompetingReturnCommittedFirst_RefusesUnderTheLock()
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        var competing = MakeSaleReturn(fixture.Shop.Id, fixture.Sale.Id, fixture.SaleItem.Id, fixture.SaleItem.Quantity);
        _saleReturnRepository.GetBySaleAsync(fixture.Shop.Id, fixture.Sale.Id, Arg.Any<CancellationToken>())
            .Returns([competing]);

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund),
            CancellationToken.None);

        Assert.Equal("SaleReturn.QuantityExceedsRemaining", result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().CommitTransactionAsync(Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).RollbackTransactionAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(ShopRole.Owner)]
    [InlineData(ShopRole.Manager)]
    public async Task HandleAsync_ForOwnerOrManager_RestocksAndRecordsReturnAtomically(ShopRole role)
    {
        var fixture = ArrangeSale(role);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-ABC123EF");

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(12m, fixture.Batch.Quantity);
        Assert.Equal(22m, fixture.Inventory.Quantity);

        await _saleReturnRepository.Received(1).AddAsync(
            Arg.Is<SaleReturn>(r =>
                r.ReturnNumber == "RET-20260505-ABC123EF"
                && r.PayoutAmount == 220m
                && r.Items.Count == 1
                && r.Items[0].Condition == SaleReturnCondition.Restockable),
            Arg.Any<CancellationToken>());
        await _stockTransactionRepository.Received(1).AddAsync(
            Arg.Is<StockTransaction>(t =>
                t.TransactionType == StockTransactionType.Ret
                && t.Quantity == 2m
                && t.ReferenceNumber == "RET-20260505-ABC123EF"),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteDestinationAndPaidReturn_CreatesCreditNoteForPayoutAmount()
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-CNPAID1");
        _creditNoteCodeGenerator.GenerateAsync(
            fixture.Shop.Id,
            Arg.Any<DateOnly>(),
            Arg.Any<CancellationToken>()).Returns("CN-20260614-ABC123");

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.CreditNote),
            CancellationToken.None);

        Assert.False(result.IsError);
        await _creditNoteRepository.Received(1).AddAsync(
            Arg.Is<CreditNote>(note =>
                note.ShopId == fixture.Shop.Id
                && note.Code == "CN-20260614-ABC123"
                && note.OriginalAmount == 220m
                && note.AvailableBalance == 220m
                && note.ExpiresAt == null
                && note.Reason == "Customer returned sealed items"
                && note.LinkedCustomerId == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteDestinationAndCustomerSale_CreatesCustomerLinkedCreditNote()
    {
        var fixture = ArrangeSale(ShopRole.Owner, hasCustomer: true);
        CreditNote? savedNote = null;
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-CNPOKER");
        _creditNoteCodeGenerator.GenerateAsync(
            fixture.Shop.Id,
            Arg.Any<DateOnly>(),
            Arg.Any<CancellationToken>()).Returns("CN-20260614-LINK01");

        _creditNoteRepository
            .AddAsync(Arg.Any<CreditNote>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask)
            .AndDoes(x => savedNote = x.ArgAt<CreditNote>(0));

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.CreditNote),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(savedNote);
        Assert.Equal(fixture.Sale.CustomerId, savedNote!.LinkedCustomerId);
        Assert.Equal("CN-20260614-LINK01", savedNote.Code);
        Assert.Equal(220m, savedNote.AvailableBalance);
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteDestinationAndDueFirstSplit_CreatesCreditNoteForRemainingPayoutOnly()
    {
        var fixture = ArrangeSale(ShopRole.Owner, dueAmount: 300m, hasCustomer: true);
        _customerLedgerEntryRepository.GetCustomerBalanceAsync(
            fixture.Shop.Id,
            fixture.Sale.CustomerId!.Value,
            Arg.Any<CancellationToken>())
            .Returns(100m);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-CNDU001");
        _creditNoteCodeGenerator.GenerateAsync(
            fixture.Shop.Id,
            Arg.Any<DateOnly>(),
            Arg.Any<CancellationToken>()).Returns("CN-20260614-DEF456");

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.CreditNote),
            CancellationToken.None);

        Assert.False(result.IsError);
        await _customerLedgerEntryRepository.Received(1).AddAsync(
            Arg.Is<CustomerLedgerEntry>(entry =>
                entry.CustomerId == fixture.Sale.CustomerId
                && entry.EntryType == CustomerLedgerEntryType.ReturnCredit
                && entry.Amount == 100m),
            Arg.Any<CancellationToken>());
        await _creditNoteRepository.Received(1).AddAsync(
            Arg.Is<CreditNote>(note =>
                note.Code == "CN-20260614-DEF456"
                && note.OriginalAmount == 120m
                && note.AvailableBalance == 120m
                && note.Reason == "Customer returned sealed items"),
            Arg.Any<CancellationToken>());
        await _saleReturnRepository.Received(1).AddAsync(
            Arg.Is<SaleReturn>(r =>
                r.DueReductionAmount == 100m
                && r.PayoutAmount == 120m
                && r.CustomerBalanceBefore == 100m
                && r.CustomerBalanceAfter == 0m),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteExpiryMissing_PersistsNullExpiry()
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-CNEXP01");
        _creditNoteCodeGenerator.GenerateAsync(
            fixture.Shop.Id,
            Arg.Any<DateOnly>(),
            Arg.Any<CancellationToken>()).Returns("CN-20260614-GHI789");

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.CreditNote),
            CancellationToken.None);

        Assert.False(result.IsError);
        await _creditNoteRepository.Received(1).AddAsync(
            Arg.Is<CreditNote>(note => note.ExpiresAt == null),
            Arg.Any<CancellationToken>());
    }
}
