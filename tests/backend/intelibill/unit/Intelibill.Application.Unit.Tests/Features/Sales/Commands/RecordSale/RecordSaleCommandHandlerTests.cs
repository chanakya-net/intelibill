using Intelibill.Application.Unit.Tests.Infrastructure;
using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Features.Tills;
using System.Text.Json;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Customers.Services;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.Pricing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Update;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Infrastructure.Services.Time;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Commands.RecordSale;

public partial class RecordSaleCommandHandlerTests
{
    private readonly ITillPostingService _tillPosting = Substitute.For<ITillPostingService>();
    private readonly ISaleLineValidator _saleLineValidator = Substitute.For<ISaleLineValidator>();
    private readonly ISalePricingCalculator _salePricingCalculator = Substitute.For<ISalePricingCalculator>();
    private readonly ICustomerResolver _customerResolver = Substitute.For<ICustomerResolver>();
    private readonly ISaleRepository _saleRepository = Substitute.For<ISaleRepository>();
    private readonly SaleDtoBuilder _saleDtoBuilder;
    private readonly IItemRepository _itemRepository = Substitute.For<IItemRepository>();
    private readonly ICustomerLedgerEntryRepository _customerLedgerEntryRepository = Substitute.For<ICustomerLedgerEntryRepository>();
    private readonly IStockTransactionRepository _stockTransactionRepository = Substitute.For<IStockTransactionRepository>();
    private readonly ICreditNoteRepository _creditNoteRepository = Substitute.For<ICreditNoteRepository>();
    private readonly IShopLicenceFence _licenceFence = Substitute.For<IShopLicenceFence>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>().ClassifiesFailuresLikeEf();
    private readonly ILiveSessionAuthority _sessionAuthority = Substitute.For<ILiveSessionAuthority>();
    private readonly IShopRepository _shopRepository = Substitute.For<IShopRepository>();
    private readonly IMembershipAuthorityRepository _membershipAuthority = Substitute.For<IMembershipAuthorityRepository>();
    private readonly IInvoiceNumberAllocator _invoiceNumberAllocator = Substitute.For<IInvoiceNumberAllocator>();
    private readonly IPostingPeriodPolicy _postingPeriods = Substitute.For<IPostingPeriodPolicy>();
    private readonly ICustomerRepository _customerRepository = Substitute.For<ICustomerRepository>();
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();

    /// <summary>The customer as the credit check reads it under the lock; a customer with ample enforced credit when unset.</summary>
    private Customer? _currentCustomer;
    private Shop _shop = DeclaredShop(TaxRegime.Regular, "29AAPFU0939F1ZR");
    private int _nextInvoiceNumber;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    public RecordSaleCommandHandlerTests()
#pragma warning restore CA1506
    {
        _sessionAuthority.IsValidAsync(Arg.Any<SessionClaims>(), Arg.Any<CancellationToken>()).Returns(true);
        _tillPosting.AcquireAsync(
            Arg.Any<Guid>(),
            Arg.Any<Guid>(),
            Arg.Any<TillPostingContext?>(),
            Arg.Any<DateOnly>(),
            Arg.Any<CancellationToken>()).Returns(Task.FromResult<ErrorOr<TillSession?>>((TillSession?)null));
        _saleDtoBuilder = new SaleDtoBuilder(_itemRepository, Substitute.For<ISaleCancellationRepository>());
        _shopRepository.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<Shop?>(_shop));
        _shopRepository.GetCurrentForSetupAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<Shop?>(_shop));
        _membershipAuthority.TryLockShopAsync(Arg.Any<Guid>(), true, Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.Acquired);
        _invoiceNumberAllocator.AllocateAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<ErrorOr<string>>($"A/2627/{++_nextInvoiceNumber:D6}"));
        _customerResolver.ResolveAsync(
            Arg.Any<Guid>(),
            Arg.Any<Guid?>(),
            Arg.Any<string?>(),
            Arg.Any<bool>(),
            Arg.Any<PaymentMethod>(),
            Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Customer?>>((Customer?)null));
        _salePricingCalculator.CalculateAsync(Arg.Any<SalePricingCalculationRequest>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var request = ci.ArgAt<SalePricingCalculationRequest>(0);
                var lines = request.Lines.Select(line =>
                {
                    var preTax = decimal.Round(line.Quantity * line.SalesPrice, 2, MidpointRounding.AwayFromZero);
                    var tax = decimal.Round(preTax * line.TaxRatePercent / 100m, 2, MidpointRounding.AwayFromZero);
                    var total = decimal.Round(preTax + tax, 2, MidpointRounding.AwayFromZero);
                    return new SalePricingLineCalculation(
                        line.InventoryBatchId,
                        line.Quantity,
                        line.CostPrice,
                        line.SalesPrice,
                        line.TaxRatePercent,
                        line.IsPriceIncludingTax,
                        preTax, 0m, 0m, preTax, tax, total, 0m, 0m, null, null);
                }).ToList();
                return Task.FromResult<ErrorOr<SalePricingCalculationResult>>(new SalePricingCalculationResult(
                    lines,
                    lines.Sum(x => x.TaxableAmount),
                    lines.Sum(x => x.TaxableAmount),
                    lines.Sum(x => x.TaxAmount),
                    0m,
                    lines.Sum(x => x.TotalAmount),
                    null,
                    []));
            });
        _customerRepository.LockForCreditAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.Acquired);
        _customerRepository.GetCurrentAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult<Customer?>(_currentCustomer ?? AmpleCreditCustomer(ci.ArgAt<Guid>(0))));
        _postingPeriods.AuthorizeForWriteAsync(Arg.Any<Guid>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(
                ci => Task.FromResult<ErrorOr<PostingPeriodLease>>(
                    new PostingPeriodLease(Guid.NewGuid(), new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31))));
        _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _unitOfWork.CommitTransactionAsync(Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _unitOfWork.RollbackTransactionAsync(Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
    }

    private RecordSaleCommandHandler CreateHandler()
    {
        var replayReader = new SaleReplayReader(
            _saleRepository,
            _sessionAuthority,
            Substitute.For<ISuspensionAccessReader>(),
            _creditNoteRepository,
            _saleDtoBuilder);
        return new(
            _customerResolver,
            _saleRepository,
            _saleDtoBuilder,
            _invoiceNumberAllocator,
            _unitOfWork,
            _postingPeriods,
            _tillPosting,
            ExpiryTestDoubles.Fence(),
            _licenceFence,
            _sessionAuthority,
            replayReader,
            new SalePostingContextReader(
                _shopRepository,
                _membershipAuthority,
                new BusinessClock(_time),
                Substitute.For<IGstFilingProfileReader>()),
            new SaleLinePricer(_saleLineValidator, ExpiryTestDoubles.Guard(), _salePricingCalculator),
            new SaleCreditDecider(_customerRepository, _customerLedgerEntryRepository, _userRepository, replayReader),
            new SaleCreditNoteRedeemer(_creditNoteRepository),
            new SaleStockAndDuePoster(new SaleStockOutPoster(_stockTransactionRepository), _customerLedgerEntryRepository));
    }

    private readonly MutableTimeProvider _time = new();

    private (RecordSaleCommand Command, Customer Customer) ArrangeDueSale()
    {
        var shopId = _shop.Id;
        var customer = Customer.Create(shopId, "Reg User", "+911234567890", null, true);
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = new RecordSaleCommand(TestSession(Guid.NewGuid(), shopId), $"sale-{Guid.NewGuid():N}", customer.Id, null, null,
            PaymentMethod.Credit, PaidAmount: 78m, DueAmount: 40m,
            [new RecordSaleItemCommand("BC-001", "B-01", "Rice", 1m, 80m, 100m, 120m, 18m, false, batch.Id, HsnCode: "1006")]);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(
                new SaleLineValidationResult(
                    (List<ValidatedSaleLine>)[line],
                    new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _customerResolver.ResolveAsync(shopId, customer.Id, null, true, PaymentMethod.Credit, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Customer?>>(customer));
        return (command, customer);
    }

    [Fact]
    public void TillEvidenceChanged_SameKeyConflicts()
    {
        var (command, _, _) = ArrangeSingleLineSale();
        var node = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(command))!;
        node["Till"] = System.Text.Json.Nodes.JsonNode.Parse($"{{\"SessionId\":\"{Guid.NewGuid()}\",\"OverrideReason\":\"assistance\"}}");
        node[
            "TenderLines"] = System.Text.Json.Nodes.JsonNode.Parse(
                "[{\"Method\":2,\"AppliedAmount\":118,\"CashTendered\":200,\"Change\":82}]");
        var withTill = node.Deserialize<RecordSaleCommand>()!;
        Assert.NotEqual(RecordSaleIdempotencyHasher.ComputeHash(command), RecordSaleIdempotencyHasher.ComputeHash(withTill));
    }

    [Fact]
    public void LegacyHash_Unchanged()
    {
        var command = new RecordSaleCommand(
            TestSession(Guid.Parse("11111111-1111-1111-1111-111111111111"), Guid.Parse("22222222-2222-2222-2222-222222222222")),
            "legacy",
            null,
            null,
            null,
            PaymentMethod.Cash,
            0m,
            0m,
            []);
        Assert.Equal("1F0E553A7AC41E7C2A7D5FFBE327A07347AD8FDC9579C6F10D5B06DE47454DA4", RecordSaleIdempotencyHasher.ComputeHash(command));
        Assert.Equal(
            RecordSaleIdempotencyHasher.ComputeHash(command),
            RecordSaleIdempotencyHasher.ComputeHash(command with { Till = null, TenderLines = null, ExpiryApprovals = null }));
        Assert.NotEqual(
            RecordSaleIdempotencyHasher.ComputeHash(command),
            RecordSaleIdempotencyHasher.ComputeHash(command with { TenderLines = [] }));
        Assert.NotEqual(
            RecordSaleIdempotencyHasher.ComputeHash(command),
            RecordSaleIdempotencyHasher.ComputeHash(command with { ExpiryApprovals = [] }));
        var approval = new ExpiryApprovalRequest(Guid.NewGuid(), 1, 7, 2, 2, "approved lot");
        var approved = command with { ExpiryApprovals = [approval] };
        Assert.NotEqual(RecordSaleIdempotencyHasher.ComputeHash(command), RecordSaleIdempotencyHasher.ComputeHash(approved));
        Assert.NotEqual(
            RecordSaleIdempotencyHasher.ComputeHash(approved),
            RecordSaleIdempotencyHasher.ComputeHash(approved with { ExpiryApprovals = [approval with { Quantity = 2 }] }));
    }

    [Fact]
    public async Task StoreCredit_NotPhysicalCash()
    {
        var (original, _, _) = ArrangeSingleLineSale();
        var amount = original.PaidAmount;
        var note = CreditNote.Issue(original.ShopId, Guid.NewGuid(), amount, "Return", "CN-TILL", null).Value;
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(
            original.ShopId,
            note.Code,
            Arg.Any<CancellationToken>()).Returns(note);
        var session = TillSession.Open(original.ShopId, Guid.NewGuid(), original.ActorUserId, "Front", "Cashier", original.ActorUserId,
            _time.Now, new BusinessClock(_time).Today("Asia/Kolkata"), "Asia/Kolkata", 1000m, null).Value;
        _tillPosting.AcquireAsync(
            original.ShopId,
            original.ActorUserId,
            Arg.Any<TillPostingContext?>(),
            Arg.Any<DateOnly>(),
            Arg.Any<CancellationToken>()).Returns(Task.FromResult<ErrorOr<TillSession?>>(session));
        TillSourcePosting? source = null;
        _tillPosting.AppendAsync(
            session,
            Arg.Do<TillSourcePosting>(x => source = x),
            original.ActorUserId,
            Arg.Any<CancellationToken>()).Returns(Task.FromResult<ErrorOr<Success>>(Result.Success));
        var result = await CreateHandler().HandleAsync(original with
        {
            PaidAmount = 0m,
            CreditNoteAppliedAmount = amount,
            CreditNoteRedemptions = [new(note.Code, amount)],
            Till = new(session.Id),
            TenderLines = []
        }, default);
        Assert.False(result.IsError);
        Assert.Equal(amount, result.Value.CreditNoteAppliedAmount);
        Assert.Equal(0m, result.Value.PaidAmount);
        Assert.Equal(session.Id, result.Value.TillSessionId);
        Assert.Empty(result.Value.TenderLines!);
        Assert.NotNull(source);
        Assert.Empty(source.Lines);
        Assert.Equal(amount, source.StoreCreditRedeemed);
        Assert.Equal(result.Value.SaleId, source.SourceId);
    }

    [Theory]
    [InlineData(PaymentMethod.Cash, ReceiptTenderMethod.Cash)]
    [InlineData(PaymentMethod.UPI, ReceiptTenderMethod.Upi)]
    [InlineData(PaymentMethod.Card, ReceiptTenderMethod.Card)]
    public void SaleTender_ExplicitEnumMapping(PaymentMethod method, ReceiptTenderMethod tender)
    {
        Assert.False(SaleTenderPolicy.Validate(method, 300m, [new(tender, 300m, null, null, null, null)]).IsError);
        Assert.True(SaleTenderPolicy.Validate(PaymentMethod.Credit, 300m, [new(tender, 300m, null, null, null, null)]).IsError);
    }

    [Theory]
    [InlineData(300, 500, 200, false)]
    [InlineData(300, 500, 100, true)]
    [InlineData(299, 500, 201, true)]
    public void SaleTender_ConservesAppliedCash(decimal applied, decimal tendered, decimal change, bool isError)
    {
        Assert.Equal(isError, SaleTenderPolicy.Validate(PaymentMethod.Cash, 300m,
            [new(ReceiptTenderMethod.Cash, applied, tendered, change, null, null)]).IsError);
    }

    [Fact]
    public async Task Replay_StillRequiresLiveShopAuthority()
    {
        var (command, _, _) = ArrangeSingleLineSale();
        _sessionAuthority.IsValidAsync(command.Session, Arg.Any<CancellationToken>()).Returns(false);
        var result = await CreateHandler().HandleAsync(command, default);
        Assert.Equal("Auth.SessionInvalidated", result.FirstError.Code);
        await _saleRepository.DidNotReceive().GetByIdempotencyKeyAsync(
            Arg.Any<Guid>(),
            Arg.Any<Guid>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ClosedPeriod_RefusesSale_BeforeCreditLockOrNumber()
    {
        _time.Now = DateTimeOffset.Parse("2026-10-20T20:30:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var (command, _) = ArrangeDueSale();
        _postingPeriods.AuthorizeForWriteAsync(command.ShopId, new DateOnly(2026, 10, 21), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<PostingPeriodLease>>(Errors.PostingPeriod.Closed(new DateOnly(2026, 10, 1))));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("PostingPeriod.Closed", result.FirstError.Code);
        await _invoiceNumberAllocator.DidNotReceive().AllocateAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>());
        await _customerRepository.DidNotReceive().LockForCreditAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().CommitTransactionAsync(Arg.Any<CancellationToken>());
        await _unitOfWork.Received().RollbackTransactionAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_PostsTheSaleAndItsDueOnTheShopBusinessDate()
    {
        _time.Now = DateTimeOffset.Parse("2026-10-20T20:30:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var (command, _) = ArrangeDueSale();
        Sale? saved = null;
        await _saleRepository.AddAsync(Arg.Do<Sale>(s => saved = s), Arg.Any<CancellationToken>());
        CustomerLedgerEntry? ledger = null;
        await _customerLedgerEntryRepository.AddAsync(Arg.Do<CustomerLedgerEntry>(e => ledger = e), Arg.Any<CancellationToken>());

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(_time.Now, saved!.SoldAt);
        Assert.Equal(new DateOnly(2026, 10, 21), saved.BusinessDate);
        Assert.Equal("Asia/Kolkata", saved.BusinessTimeZoneId);
        Assert.Equal(new DateOnly(2026, 10, 21), ledger!.EntryDate);
        Assert.Equal(new DateOnly(2026, 10, 21), result.Value.Document!.BusinessDate);
    }

    [Theory]
    [InlineData("2026-03-31T18:30:00Z", 2026)]
    [InlineData("2026-03-31T18:29:59Z", 2025)]
    public async Task HandleAsync_AllocatesTheSeriesOfTheBusinessFiscalYear(string nowUtc, int expectedStartYear)
    {
        _time.Now = DateTimeOffset.Parse(nowUtc, System.Globalization.CultureInfo.InvariantCulture);
        var (command, _, _) = ArrangeSingleLineSale();

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        await _invoiceNumberAllocator.Received(1).AllocateAsync(
            Arg.Is<InvoiceSeriesKey>(key => key.FiscalYear == new FiscalYear(expectedStartYear)),
            Arg.Any<CancellationToken>());
    }

    private static Customer AmpleCreditCustomer(Guid shopId)
    {
        var customer = Customer.Create(shopId, "Credit", "+919000000000", null, creditLimit: 99_999_999m);
        Assert.False(customer.SetCreditPolicy(CreditPolicyMode.Enforced, null).IsError);
        return customer;
    }

    private static Shop DeclaredShop(TaxRegime regime, string? gstin)
    {
        var shop = Shop.Create("Main Shop", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, gstin);
        var declared = shop.DeclareTaxProfile(
            null,
            "29",
            regime,
            gstin,
            null,
            EInvoiceStatus.BelowThreshold,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow);
        Assert.False(declared.IsError);
        return shop;
    }

    private static Item MakeItem(Guid shopId, string barcode, string name = "Rice", string? hsnCode = "1006") =>
        Item.Create(shopId, name, "desc", "kg", barcode, true, Guid.NewGuid(), hsnCode: hsnCode);

    private static InventoryBatch MakeBatch(
        Guid shopId,
        Guid itemId,
        string batchNumber,
        decimal quantity = 100m,
        decimal costPrice = 80m,
        bool purchaseTaxIncluded = false)
    {
        var result = InventoryBatch.Create(shopId, itemId, batchNumber,
            quantity, costPrice: costPrice, mrp: 120m, salesPrice: 100m,
            taxRatePercent: 18m, taxIncluded: false, purchaseTaxIncluded: purchaseTaxIncluded, expiryDate: null,
            manufacturingDate: null, supplierId: null, createdBy: Guid.NewGuid());
        return result.Value;
    }

    private static Domain.Entities.Inventory MakeInventory(Guid shopId, Guid itemId, decimal quantity = 100m)
    {
        var result = Domain.Entities.Inventory.Create(shopId, itemId, quantity, 10m, 500m, Guid.NewGuid());
        return result.Value;
    }

    private static SessionClaims TestSession(Guid actorId, Guid shopId) =>
        new(actorId, Guid.NewGuid(), 0, 0, shopId, "Owner");

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static RecordSaleCommand MakeCommand(
        Guid shopId, Guid actorId,
        string barcode = "BC-001", string batchNumber = "B-01",
        decimal quantity = 5m,
        Guid? inventoryBatchId = null,
        string? idempotencyKey = null,
        string? hsnCode = "1006",
        decimal creditNoteAppliedAmount = 0m,
        IReadOnlyList<CreditNoteRedemptionCommand>? creditNoteRedemptions = null,
        bool creditNoteCustomerMismatchConfirmed = false) =>
#pragma warning restore IB1004
        new(TestSession(actorId, shopId), idempotencyKey ?? $"sale-{Guid.NewGuid():N}", null, "Ravi Kumar", "+919876543210",
            PaymentMethod.Cash, quantity * 118m, 0m,
            [new RecordSaleItemCommand(
                barcode,
                batchNumber,
                "Rice",
                quantity,
                80m,
                100m,
                120m,
                18m,
                false,
                inventoryBatchId ?? Guid.NewGuid(),
                HsnCode: hsnCode)],
            CreditNoteAppliedAmount: creditNoteAppliedAmount,
            CreditNoteRedemptions: creditNoteRedemptions ?? [],
            CreditNoteCustomerMismatchConfirmed: creditNoteCustomerMismatchConfirmed);

}
