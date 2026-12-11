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

public class RecordSaleCommandHandlerTests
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
    private readonly ICreditNoteRedemptionRepository _creditNoteRedemptionRepository = Substitute.For<ICreditNoteRedemptionRepository>();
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

    public RecordSaleCommandHandlerTests()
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
                    new List<ValidatedSaleLine> { line },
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

    private static SalePricingCalculationResult BuildPricingResult(params ValidatedSaleLine[] lines)
    {
        var calculatedLines = lines.Select(line =>
            new SalePricingLineCalculation(
                line.Batch!.Id,
                line.Command.Quantity,
                line.Batch!.CostPrice,
                line.Batch!.SalesPrice,
                line.Batch!.TaxRatePercent,
                line.Batch!.TaxIncluded,
                decimal.Round(line.Command.Quantity * line.Batch!.SalesPrice, 2, MidpointRounding.AwayFromZero),
                0m,
                0m,
                decimal.Round(line.Command.Quantity * line.Batch!.SalesPrice, 2, MidpointRounding.AwayFromZero),
                decimal.Round(
                    line.Command.Quantity * line.Batch!.SalesPrice * line.Batch!.TaxRatePercent / 100m,
                    2,
                    MidpointRounding.AwayFromZero),
                decimal.Round(
                    line.Command.Quantity * line.Batch!.SalesPrice * (1 + line.Batch!.TaxRatePercent / 100m),
                    2,
                    MidpointRounding.AwayFromZero),
                0m,
                0m,
                null,
                null)).ToList();

        return new SalePricingCalculationResult(
            calculatedLines,
            calculatedLines.Sum(x => x.TaxableAmount),
            calculatedLines.Sum(x => x.TaxableAmount),
            calculatedLines.Sum(x => x.TaxAmount),
            0m,
            calculatedLines.Sum(x => x.TotalAmount),
            null,
            []);
    }

    [Fact]
    public async Task HandleAsync_WhenValid_CreatesSaleAndDeductsStock()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01", 100m);
        var inventory = MakeInventory(shopId, item.Id, 100m);

        var command = MakeCommand(shopId, actorId);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        var itemNameById = new Dictionary<Guid, string> { { item.Id, item.Name } };
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult(new List<ValidatedSaleLine> { line }, itemNameById));

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("A/2627/000001", result.Value.InvoiceNumber);
        Assert.NotNull(result.Value.Document);
        Assert.Equal(InvoiceDocumentType.TaxInvoice, result.Value.Document!.DocumentType);
        Assert.Equal(result.Value.InvoiceNumber, result.Value.Document.Number);
        Assert.Single(result.Value.Items);
        Assert.Equal("Rice", result.Value.Items[0].ItemName);
        Assert.Equal(95m, batch.Quantity);
        Assert.Equal(95m, inventory.Quantity);
        await _saleRepository.Received(1).AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.Received(1).AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ResponseCarriesTheItemUnitAndQuantityScale()
    {
        var shopId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01", 100m);
        var inventory = MakeInventory(shopId, item.Id, 100m);
        var command = MakeCommand(shopId, Guid.NewGuid(), quantity: 1m);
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
                    new List<ValidatedSaleLine> { line },
                    new Dictionary<Guid, string> { { item.Id, item.Name } }));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("kg", result.Value.Items[0].Uom);
        Assert.Equal(3, result.Value.Items[0].QuantityScale);
    }

    [Fact]
    public async Task HandleAsync_AllocatesTheNumberInsideThePostingTransaction()
    {
        var (command, _, _) = ArrangeSingleLineSale();

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Received.InOrder(() =>
        {
            _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>());
            _saleRepository.LockIdempotencyKeyAsync(
                command.ShopId,
                command.ActorUserId,
                command.IdempotencyKey,
                Arg.Any<CancellationToken>());
            _licenceFence.EnterAsync(command.ShopId, LicenceAction.NewTrading, Arg.Any<CancellationToken>());
            _invoiceNumberAllocator.AllocateAsync(
                Arg.Is<InvoiceSeriesKey>(key => key.SeriesCode == "A" && key.SellerRegistrationKey == "29AAPFU0939F1ZR"),
                Arg.Any<CancellationToken>());
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
            _unitOfWork.CommitTransactionAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task HandleAsync_WhenTaxProfileNotDeclared_RefusesBeforeTakingANumber()
    {
        _shop = Shop.Create("Main Shop", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        var (command, batch, _) = ArrangeSingleLineSale();

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.Equal(Errors.Invoice.TaxProfileRequired.Code, result.FirstError.Code);
        await _unitOfWork.Received(1).RollbackTransactionAsync(Arg.Any<CancellationToken>());
        await _postingPeriods.DidNotReceive().AuthorizeForWriteAsync(Arg.Any<Guid>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());
        await _invoiceNumberAllocator.DidNotReceive().AllocateAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        Assert.Equal(100m, batch.Quantity);
    }

    [Fact]
    public async Task HandleAsync_WhenCompositionSellerChargesTax_RollsBackWithoutPosting()
    {
        _shop = DeclaredShop(TaxRegime.Composition, "29AAPFU0939F1ZR");
        var (command, batch, _) = ArrangeSingleLineSale();

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.Equal(Errors.Invoice.CompositionCannotCollectTax.Code, result.FirstError.Code);
        await _unitOfWork.Received(1).RollbackTransactionAsync(Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        Assert.Equal(100m, batch.Quantity);
    }

    [Fact]
    public async Task HandleAsync_WhenSeriesBelongsToAnotherShop_ReturnsTheAllocatorError()
    {
        _invoiceNumberAllocator.AllocateAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<string>>(Errors.Invoice.SeriesRegisteredToAnotherShop));
        var (command, _, _) = ArrangeSingleLineSale();

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.Equal(Errors.Invoice.SeriesRegisteredToAnotherShop.Code, result.FirstError.Code);
        await _unitOfWork.Received(1).RollbackTransactionAsync(Arg.Any<CancellationToken>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WithInterstatePlaceOfSupply_IssuesIgst()
    {
        var (command, _, _) = ArrangeSingleLineSale();

        var result = await CreateHandler().HandleAsync(command with { PlaceOfSupplyStateCode = "33" }, CancellationToken.None);

        Assert.False(result.IsError);
        var document = result.Value.Document!;
        Assert.True(document.IsInterstate);
        Assert.Equal([TaxComponentKind.Igst], document.Totals.Components.Select(c => c.Kind));
        Assert.Equal(document.Totals.TotalTax, document.Totals.Components.Sum(c => c.Amount));
    }

    private (RecordSaleCommand Command, InventoryBatch Batch, Domain.Entities.Inventory Inventory) ArrangeSingleLineSale()
    {
        var shopId = _shop.Id;
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01", 100m);
        var inventory = MakeInventory(shopId, item.Id, 100m);
        var command = MakeCommand(shopId, Guid.NewGuid());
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
                    new List<ValidatedSaleLine> { line },
                    new Dictionary<Guid, string> { { item.Id, item.Name } }));
        return (command, batch, inventory);
    }

    [Fact]
    public async Task HandleAsync_WhenPurchaseTaxIncluded_UsesRecordedCostForPricingAndSaleItem()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01", costPrice: 118m, purchaseTaxIncluded: true);
        var inventory = MakeInventory(shopId, item.Id, 100m);
        var command = MakeCommand(shopId, actorId);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        var itemNameById = new Dictionary<Guid, string> { { item.Id, item.Name } };
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult(new List<ValidatedSaleLine> { line }, itemNameById));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        await _salePricingCalculator.Received(1).CalculateAsync(
            Arg.Is<SalePricingCalculationRequest>(request =>
                request.Lines.Count == 1
                && request.Lines[0].CostPrice == 118m),
            Arg.Any<CancellationToken>());
        await _saleRepository.Received(1).AddAsync(
            Arg.Is<Sale>(sale => sale.Items.Single().CostPrice == 118m),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenSingleCreditNoteRedemption_ReducesBalanceAndPersistsRedemption()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var creditNote = CreditNote.Issue(shopId, Guid.NewGuid(), 500m, "Return", "CN-001", null).Value;

        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id) with
        {
            PaidAmount = 490m,
            CreditNoteAppliedAmount = 100m,
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand(creditNote.Code, 100m)],
        };
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        var itemNameById = new Dictionary<Guid, string> { { item.Id, item.Name } };
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult(new List<ValidatedSaleLine> { line }, itemNameById));
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, creditNote.Code, Arg.Any<CancellationToken>())
            .Returns(creditNote);

        Sale? capturedSale = null;
        await _saleRepository.AddAsync(Arg.Do<Sale>(sale => capturedSale = sale), Arg.Any<CancellationToken>());

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(capturedSale);
        Assert.Equal(100m, capturedSale!.CreditNoteAppliedAmount);
        Assert.Equal(400m, creditNote.AvailableBalance);
        Assert.Single(creditNote.Redemptions);
        await _creditNoteRepository.Received(1).AddRedemptionAsync(Arg.Any<CreditNoteRedemption>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteAppliedAmountHasNoRedemption_ReturnsValidationError()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);

        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id) with
        {
            PaidAmount = 68m,
            CreditNoteAppliedAmount = 50m,
        };
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.CreditNoteRedemptionsSplitMismatch.Code, result.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _creditNoteRepository.DidNotReceive().GetByCodeForUpdateWithRedemptionsAsync(
            Arg.Any<Guid>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
        await _creditNoteRepository.DidNotReceive().AddRedemptionAsync(Arg.Any<CreditNoteRedemption>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenMultipleCreditNoteRedemptions_RedeemsAllNotes()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id) with
        {
            PaidAmount = 490m,
            CreditNoteAppliedAmount = 100m,
            CreditNoteRedemptions =
            [
                new CreditNoteRedemptionCommand("CN-001", 50m),
                new CreditNoteRedemptionCommand("CN-002", 50m),
            ],
        };

        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, "CN-001", Arg.Any<CancellationToken>())
            .Returns(CreditNote.Issue(shopId, Guid.NewGuid(), 50m, "Return", "CN-001", null).Value);
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, "CN-002", Arg.Any<CancellationToken>())
            .Returns(CreditNote.Issue(shopId, Guid.NewGuid(), 50m, "Return", "CN-002", null).Value);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(100m, result.Value.CreditNoteAppliedAmount);
        Assert.Equal(2, result.Value.CreditNoteRedemptions.Count);
        await _creditNoteRepository.Received(2).AddRedemptionAsync(Arg.Any<CreditNoteRedemption>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteBalanceInsufficient_ReturnsError()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var creditNote = CreditNote.Issue(shopId, Guid.NewGuid(), 50m, "Return", "CN-001", null).Value;

        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id) with
        {
            PaidAmount = 490m,
            CreditNoteAppliedAmount = 100m,
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand(creditNote.Code, 100m)],
        };
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        var itemNameById = new Dictionary<Guid, string> { { item.Id, item.Name } };
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult(new List<ValidatedSaleLine> { line }, itemNameById));
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, creditNote.Code, Arg.Any<CancellationToken>())
            .Returns(creditNote);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("CreditNote.InsufficientBalance", result.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteExpiredOrVoided_ReturnsError()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var expiredCreditNote = CreditNote.Issue(shopId, Guid.NewGuid(), 100m, "Return", "CN-EX", DateTimeOffset.UtcNow.AddDays(-1)).Value;
        var voidedCreditNote = CreditNote.Issue(shopId, Guid.NewGuid(), 100m, "Return", "CN-VO", null).Value;
        voidedCreditNote.Void("voided", DateTimeOffset.UtcNow);

        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id) with
        {
            PaidAmount = 490m,
            CreditNoteAppliedAmount = 100m,
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand(expiredCreditNote.Code, 100m)],
        };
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
                    new List<ValidatedSaleLine> { line },
                    new Dictionary<Guid, string> { { item.Id, item.Name } }));

        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, expiredCreditNote.Code, Arg.Any<CancellationToken>())
            .Returns(expiredCreditNote);

        var expiredResult = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(expiredResult.IsError);
        Assert.Equal("CreditNote.ExpiredCannotRedeem", expiredResult.FirstError.Code);

        var voidCommand = command with
        {
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand(voidedCreditNote.Code, 100m)],
        };
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, voidedCreditNote.Code, Arg.Any<CancellationToken>())
            .Returns(voidedCreditNote);

        var voidResult = await CreateHandler().HandleAsync(voidCommand, CancellationToken.None);

        Assert.True(voidResult.IsError);
        Assert.Equal("CreditNote.VoidedCannotRedeem", voidResult.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenIdempotencyKeyReused_ReturnsExistingSale()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var idempotencyKey = $"sale-{Guid.NewGuid():N}";
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id, idempotencyKey: idempotencyKey);
        var requestHash = RecordSaleIdempotencyHasher.ComputeHash(command);

        var lineInput = new SaleLineInput(
            shopId,
            SaleLineType.Goods,
            item.Id,
            batch.Id,
            ServiceId: null,
            LineName: item.Name,
            LineCode: item.Barcode,
            command.Items[0].Quantity,
            batch.CostPrice,
            batch.SalesPrice,
            batch.Mrp,
            batch.TaxRatePercent,
            batch.TaxIncluded,
            HasPriceMismatch: false);

        var sale = Sale.Record(
            shopId,
            actorId,
            idempotencyKey,
            requestHash,
            "INV-TEST-01",
            [lineInput],
            command.CustomerId,
            command.CustomerName,
            command.CustomerPhone,
            command.PaymentMethod,
            command.PaidAmount,
            command.DueAmount,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow)).Value;

        _saleRepository.GetByIdempotencyKeyAsync(shopId, actorId, idempotencyKey, Arg.Any<CancellationToken>())
            .Returns(sale);
        _itemRepository.GetByIdsAsync(shopId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([item]);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(sale.Id, result.Value.SaleId);
        Assert.Single(result.Value.Items);
        Assert.Equal(item.Name, result.Value.Items[0].ItemName);
        await _saleLineValidator.DidNotReceive()
            .ValidateLinesAsync(
                Arg.Any<Guid>(),
                Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
                Arg.Any<List<string>>(),
                Arg.Any<CancellationToken>(),
                false,
                Arg.Any<SalesGstMode>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenIdempotencyKeyConflicts_ReturnsConflict()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var idempotencyKey = $"sale-{Guid.NewGuid():N}";
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id, idempotencyKey: idempotencyKey);

        var lineInput = new SaleLineInput(
            shopId,
            SaleLineType.Goods,
            item.Id,
            batch.Id,
            ServiceId: null,
            LineName: item.Name,
            LineCode: item.Barcode,
            command.Items[0].Quantity,
            batch.CostPrice,
            batch.SalesPrice,
            batch.Mrp,
            batch.TaxRatePercent,
            batch.TaxIncluded,
            HasPriceMismatch: false);

        var sale = Sale.Record(
            shopId,
            actorId,
            idempotencyKey,
            "DIFFERENT-HASH",
            "INV-TEST-02",
            [lineInput],
            command.CustomerId,
            command.CustomerName,
            command.CustomerPhone,
            command.PaymentMethod,
            command.PaidAmount,
            command.DueAmount,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow)).Value;

        _saleRepository.GetByIdempotencyKeyAsync(shopId, actorId, idempotencyKey, Arg.Any<CancellationToken>())
            .Returns(sale);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.IdempotencyConflict.Code, result.FirstError.Code);
        await _saleLineValidator.DidNotReceive()
            .ValidateLinesAsync(
                Arg.Any<Guid>(),
                Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
                Arg.Any<List<string>>(),
                Arg.Any<CancellationToken>(),
                false,
                Arg.Any<SalesGstMode>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ComputeHash_WhenCreditNoteRedemptionChanges_ProducesDifferentHash()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var batchId = Guid.NewGuid();

        var baseCommand = MakeCommand(shopId, actorId, inventoryBatchId: batchId) with
        {
            CreditNoteAppliedAmount = 100m,
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand("CN-001", 100m)],
        };
        var changedCommand = baseCommand with
        {
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand("CN-002", 100m)],
        };

        var baseHash = RecordSaleIdempotencyHasher.ComputeHash(baseCommand);
        var changedHash = RecordSaleIdempotencyHasher.ComputeHash(changedCommand);

        Assert.NotEqual(baseHash, changedHash);
    }

    [Fact]
    public async Task HandleAsync_WhenIdempotencyKeyReusedAndLineHsnCodeDiffers_ReturnsConflict()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var idempotencyKey = $"sale-{Guid.NewGuid():N}";
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id, idempotencyKey: idempotencyKey, hsnCode: "0902");
        var requestHash = RecordSaleIdempotencyHasher.ComputeHash(command);

        var lineInput = new SaleLineInput(
            shopId,
            SaleLineType.Goods,
            item.Id,
            batch.Id,
            ServiceId: null,
            LineName: item.Name,
            LineCode: item.Barcode,
            command.Items[0].Quantity,
            batch.CostPrice,
            batch.SalesPrice,
            batch.Mrp,
            batch.TaxRatePercent,
            batch.TaxIncluded,
            HasPriceMismatch: false,
            HsnCode: "0902");

        var sale = Sale.Record(
            shopId,
            actorId,
            idempotencyKey,
            requestHash,
            "INV-TEST-05",
            [lineInput],
            command.CustomerId,
            command.CustomerName,
            command.CustomerPhone,
            command.PaymentMethod,
            command.PaidAmount,
            command.DueAmount,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow)).Value;

        _saleRepository.GetByIdempotencyKeyAsync(shopId, actorId, idempotencyKey, Arg.Any<CancellationToken>())
            .Returns(sale);

        var changedLineCommand = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id, idempotencyKey: idempotencyKey, hsnCode: "0903");
        var result = await CreateHandler().HandleAsync(changedLineCommand, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.IdempotencyConflict.Code, result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenSaveChangesThrowsAndSameHash_ReturnsExistingSale()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var idempotencyKey = $"sale-{Guid.NewGuid():N}";
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id, idempotencyKey: idempotencyKey);
        var requestHash = RecordSaleIdempotencyHasher.ComputeHash(command);

        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        var itemNameById = new Dictionary<Guid, string> { { item.Id, item.Name } };
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult(new List<ValidatedSaleLine> { line }, itemNameById));

        var lineInput = new SaleLineInput(
            shopId,
            SaleLineType.Goods,
            item.Id,
            batch.Id,
            ServiceId: null,
            LineName: item.Name,
            LineCode: item.Barcode,
            command.Items[0].Quantity,
            batch.CostPrice,
            batch.SalesPrice,
            batch.Mrp,
            batch.TaxRatePercent,
            batch.TaxIncluded,
            HasPriceMismatch: false);

        var concurrentSale = Sale.Record(
            shopId,
            actorId,
            idempotencyKey,
            requestHash,
            "INV-TEST-03",
            [lineInput],
            command.CustomerId,
            command.CustomerName,
            command.CustomerPhone,
            command.PaymentMethod,
            command.PaidAmount,
            command.DueAmount,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow)).Value;

        _saleRepository.GetByIdempotencyKeyAsync(shopId, actorId, idempotencyKey, Arg.Any<CancellationToken>())
            .Returns((Sale?)null, (Sale?)null, concurrentSale);
        _itemRepository.GetByIdsAsync(shopId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([item]);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(new DbUpdateException("Simulated failure")));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(concurrentSale.Id, result.Value.SaleId);
        Assert.Single(result.Value.Items);
        Assert.Equal(item.Name, result.Value.Items[0].ItemName);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _saleRepository.Received(3).GetByIdempotencyKeyAsync(shopId, actorId, idempotencyKey, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenSaveChangesThrowsAndDifferentHash_ReturnsConflict()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var idempotencyKey = $"sale-{Guid.NewGuid():N}";
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id, idempotencyKey: idempotencyKey);

        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        var itemNameById = new Dictionary<Guid, string> { { item.Id, item.Name } };
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult(new List<ValidatedSaleLine> { line }, itemNameById));

        var lineInput = new SaleLineInput(
            shopId,
            SaleLineType.Goods,
            item.Id,
            batch.Id,
            ServiceId: null,
            LineName: item.Name,
            LineCode: item.Barcode,
            command.Items[0].Quantity,
            batch.CostPrice,
            batch.SalesPrice,
            batch.Mrp,
            batch.TaxRatePercent,
            batch.TaxIncluded,
            HasPriceMismatch: false);

        var concurrentSale = Sale.Record(
            shopId,
            actorId,
            idempotencyKey,
            "DIFFERENT-HASH",
            "INV-TEST-04",
            [lineInput],
            command.CustomerId,
            command.CustomerName,
            command.CustomerPhone,
            command.PaymentMethod,
            command.PaidAmount,
            command.DueAmount,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow)).Value;

        _saleRepository.GetByIdempotencyKeyAsync(shopId, actorId, idempotencyKey, Arg.Any<CancellationToken>())
            .Returns((Sale?)null, (Sale?)null, concurrentSale);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(new DbUpdateException("Simulated failure")));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.IdempotencyConflict.Code, result.FirstError.Code);
        await _itemRepository.DidNotReceive()
            .GetByIdsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenBarcodeNotFound_ReturnsError()
    {
        ErrorOr<SaleLineValidationResult> itemNotFound = Errors.Sale.ItemNotFound("BC-001");
        _saleLineValidator.ValidateLinesAsync(
            Arg.Any<Guid>(),
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(itemNotFound);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(MakeCommand(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Sale.ItemNotFound", result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenBatchNotFound_ReturnsError()
    {
        ErrorOr<SaleLineValidationResult> batchNotFound = Errors.Sale.BatchNotFound("BC-001", "B-01");
        _saleLineValidator.ValidateLinesAsync(
            Arg.Any<Guid>(),
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(batchNotFound);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(MakeCommand(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Sale.BatchNotFound", result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenInsufficientStock_ReturnsError()
    {
        ErrorOr<SaleLineValidationResult> insufficientStock = Errors.Sale.InsufficientStock("BC-001", "B-01");
        _saleLineValidator.ValidateLinesAsync(
            Arg.Any<Guid>(),
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(insufficientStock);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(MakeCommand(Guid.NewGuid(), Guid.NewGuid(), quantity: 5m), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Sale.InsufficientStock", result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WithMultipleItems_CallsSaveChangesOnce()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item1 = MakeItem(shopId, "BC-001", "Rice");
        var item2 = MakeItem(shopId, "BC-002", "Dal", hsnCode: "0713");
        var batch1 = MakeBatch(shopId, item1.Id, "B-01");
        var batch2 = MakeBatch(shopId, item2.Id, "B-02");
        var inv1 = MakeInventory(shopId, item1.Id);
        var inv2 = MakeInventory(shopId, item2.Id);

        var command = new RecordSaleCommand(
            TestSession(actorId, shopId),
            $"sale-{Guid.NewGuid():N}",
            null,
            null,
            null,
            PaymentMethod.UPI,
            905m,
            0m,
            [new RecordSaleItemCommand("BC-001", "B-01", "Rice", 5m, 80m, 100m, 120m, 18m, false, batch1.Id, HsnCode: "1006"),
             new RecordSaleItemCommand("BC-002", "B-02", "Dal", 3m, 60m, 80m, 100m, 5m, false, batch2.Id, HsnCode: "0713")]);

        var line1 = new ValidatedSaleLine(command.Items[0], item1, batch1, inv1, false);
        var line2 = new ValidatedSaleLine(command.Items[1], item2, batch2, inv2, false);

        var itemNameById = new Dictionary<Guid, string> { { item1.Id, "Rice" }, { item2.Id, "Dal" } };
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult(new List<ValidatedSaleLine> { line1, line2 }, itemNameById));

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(2, result.Value.Items.Count);
        await _stockTransactionRepository.Received(2).AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _saleRepository.Received(1).AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenNoRegisteredCustomer_SavesGuestNameAndPhone()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = new RecordSaleCommand(
            TestSession(actorId, shopId),
            $"sale-{Guid.NewGuid():N}",
            null,
            "Guest Raj",
            "+919999999999",
            PaymentMethod.Cash,
            590m,
            0m,
            [new RecordSaleItemCommand("BC-001", "B-01", "Rice", 5m, 80m, 100m, 120m, 18m, false, batch.Id, HsnCode: "1006")]);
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
                    new List<ValidatedSaleLine> { line },
                    new Dictionary<Guid, string> { { item.Id, item.Name } }));

        Sale? capturedSale = null;
        await _saleRepository.AddAsync(Arg.Do<Sale>(s => capturedSale = s), Arg.Any<CancellationToken>());

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(capturedSale);
        Assert.Equal("Guest Raj", capturedSale!.CustomerName);
        Assert.Equal("+919999999999", capturedSale!.CustomerPhone);
    }

    [Fact]
    public async Task HandleAsync_WhenSecondLineBatchHasInsufficientStock_ReturnsErrorWithoutSaving()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();

        var item1 = MakeItem(shopId, "BC-001", "Rice");
        var item2 = MakeItem(shopId, "BC-002", "Dal", hsnCode: "0713");
        var batch1 = MakeBatch(shopId, item1.Id, "B-01", quantity: 100m);
        var batch2 = MakeBatch(shopId, item2.Id, "B-02", quantity: 1m);
        var inv1 = MakeInventory(shopId, item1.Id);
        var inv2 = MakeInventory(shopId, item2.Id);

        var command = new RecordSaleCommand(
            TestSession(actorId, shopId),
            $"sale-{Guid.NewGuid():N}",
            null,
            "Guest",
            "+911111111111",
            PaymentMethod.Cash,
            905m,
            0m,
            [
                new RecordSaleItemCommand("BC-001", "B-01", "Rice", 5m, 80m, 100m, 120m, 18m, false, batch1.Id, HsnCode: "1006"),
                new RecordSaleItemCommand("BC-002", "B-02", "Dal", 3m, 60m, 80m, 100m, 5m, false, batch2.Id, HsnCode: "0713"),
            ]);

        var line1 = new ValidatedSaleLine(command.Items[0], item1, batch1, inv1, false);
        var line2 = new ValidatedSaleLine(command.Items[1], item2, batch2, inv2, false);
        var itemNameById = new Dictionary<Guid, string> { { item1.Id, "Rice" }, { item2.Id, "Dal" } };

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult(new List<ValidatedSaleLine> { line1, line2 }, itemNameById));

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("InventoryBatch.InsufficientStock", result.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCustomerResolutionFails_ReturnsErrorWithoutSaving()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);

        var command = new RecordSaleCommand(
            TestSession(actorId, shopId),
            $"sale-{Guid.NewGuid():N}",
            null,
            "Walk In",
            "+919999999999",
            PaymentMethod.Credit,
            78m,
            40m,
            [new RecordSaleItemCommand("BC-001", "B-01", "Rice", 1m, 80m, 100m, 120m, 18m, false, batch.Id, HsnCode: "1006")]);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        var itemNameById = new Dictionary<Guid, string> { { item.Id, item.Name } };

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult(new List<ValidatedSaleLine> { line }, itemNameById));

        _customerResolver.ResolveAsync(
            shopId,
            command.CustomerId,
            command.CustomerPhone,
            true,
            PaymentMethod.Credit,
            Arg.Any<CancellationToken>())
            .Returns(Errors.Sale.CreditCustomerNotFound);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.CreditCustomerNotFound.Code, result.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenPaidAndDueMismatch_DoesNotSaveChanges()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);

        // qty=1, price=100, tax=18% exclusive → total=118, but PaidAmount=999 → mismatch
        var command = new RecordSaleCommand(TestSession(actorId, shopId), $"sale-{Guid.NewGuid():N}", null, "Ravi", "+919876543210",
            PaymentMethod.Cash, PaidAmount: 999m, DueAmount: 0m,
            [new RecordSaleItemCommand("BC-001", "B-01", "Rice", 1m, 80m, 100m, 120m, 18m, false, batch.Id, HsnCode: "1006")]);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        var itemNameById = new Dictionary<Guid, string> { { item.Id, item.Name } };

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult(new List<ValidatedSaleLine> { line }, itemNameById));

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.PaidAndDueAmountMismatch.Code, result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCreditSaleWithResolvedCustomer_CreatesSaleAndLedgerEntry()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var customer = Customer.Create(shopId, "Reg User", "+911234567890", null, true);
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);

        // qty=1, price=100, tax=18% → total=118, paidAmount=78, dueAmount=40
        var command = new RecordSaleCommand(TestSession(actorId, shopId), $"sale-{Guid.NewGuid():N}", customer.Id, null, null,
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
                    new List<ValidatedSaleLine> { line },
                    new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _customerResolver.ResolveAsync(shopId, customer.Id, null, true, PaymentMethod.Credit, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Customer?>>(customer));

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        await _saleRepository.Received(1).AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _customerLedgerEntryRepository.Received(1).AddAsync(Arg.Any<CustomerLedgerEntry>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenPricingFailsBelowCost_DoesNotMutateOrSave()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = MakeCommand(shopId, actorId);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _salePricingCalculator.CalculateAsync(Arg.Any<SalePricingCalculationRequest>(), Arg.Any<CancellationToken>())
            .Returns(Errors.Sale.LineWouldBeBelowCost(batch.Id));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.LineWouldBeBelowCost(batch.Id).Code, result.FirstError.Code);
        Assert.Equal(100m, batch.Quantity);
        Assert.Equal(100m, inventory.Quantity);
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_PersistsConfiguredAndOverrideDiscountSnapshots()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = MakeCommand(shopId, actorId) with
        {
            SaleDiscount = new Intelibill.Domain.ValueObjects.InstantDiscount(
                Intelibill.Domain.ValueObjects.InstantDiscountType.Percentage,
                10m),
            Items = [MakeCommand(shopId, actorId, inventoryBatchId: batch.Id).Items[0] with
            {
                ItemDiscount = new Intelibill.Domain.ValueObjects.InstantDiscount(
                    Intelibill.Domain.ValueObjects.InstantDiscountType.Flat,
                    2m),
            }],
            PaidAmount = 106.2m,
        };
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        var configuredRuleId = Guid.NewGuid();
        var batchRuleId = Guid.NewGuid();

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _salePricingCalculator.CalculateAsync(Arg.Any<SalePricingCalculationRequest>(), Arg.Any<CancellationToken>())
            .Returns(new SalePricingCalculationResult(
                [
                    new SalePricingLineCalculation(
                        batch.Id,
                        1m,
                        80m,
                        100m,
                        18m,
                        false,
                        100m,
                        2m,
                        8m,
                        90m,
                        16.2m,
                        106.2m,
                        10m,
                        10m,
                        batchRuleId,
                        5m),
                ],
                100m, 90m, 16.2m, 10m, 106.2m,
                new SalePricingConfiguredSaleRule(configuredRuleId, DiscountRuleType.SalePercentage, 8m, null),
                []));

        Sale? capturedSale = null;
        await _saleRepository.AddAsync(Arg.Do<Sale>(s => capturedSale = s), Arg.Any<CancellationToken>());

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(capturedSale);
        Assert.Equal(configuredRuleId, capturedSale!.ConfiguredSaleRuleId);
        Assert.Equal(Intelibill.Domain.ValueObjects.InstantDiscountType.Percentage, capturedSale.SaleDiscountOverrideType);
        Assert.Single(capturedSale.Items);
        Assert.Equal(batchRuleId, capturedSale.Items[0].ConfiguredBatchRuleId);
        Assert.Equal(Intelibill.Domain.ValueObjects.InstantDiscountType.Flat, capturedSale.Items[0].ItemDiscountOverrideType);
        Assert.Equal(2m, capturedSale.Items[0].ItemDiscountOverrideValue);
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteConcurrencyConflict_ReturnsConflictError()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var creditNote = CreditNote.Issue(shopId, Guid.NewGuid(), 500m, "Return", "CN-001", null).Value;

        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id) with
        {
            PaidAmount = 490m,
            CreditNoteAppliedAmount = 100m,
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand(creditNote.Code, 100m)],
        };
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, creditNote.Code, Arg.Any<CancellationToken>())
            .Returns(creditNote);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(new DbUpdateConcurrencyException("Simulated concurrent update", new List<IUpdateEntry>())));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.CreditNoteRedemptionConflict.Code, result.FirstError.Code);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenInventoryConcurrencyConflictWithoutCreditNote_RethrowsConcurrencyException()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(new DbUpdateConcurrencyException("Simulated concurrent update", new List<IUpdateEntry>())));

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => CreateHandler().HandleAsync(command, CancellationToken.None));
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteLinksMismatchCustomer_WithoutConfirmation_ReturnsError()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var saleCustomerId = Guid.NewGuid();
        var linkedCustomerId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-MISMATCH");
        var batch = MakeBatch(shopId, item.Id, "B-MISMATCH");
        var inventory = MakeInventory(shopId, item.Id);
        var creditNote = CreditNote.Issue(
            shopId,
            Guid.NewGuid(),
            500m,
            "Return",
            "CN-MISMATCH",
            null,
            linkedCustomerId: linkedCustomerId).Value;
        var command = MakeCommand(
            shopId,
            actorId,
            barcode: item.Barcode,
            batchNumber: batch.BatchNumber,
            inventoryBatchId: batch.Id,
            creditNoteAppliedAmount: 100m,
            creditNoteRedemptions: [new CreditNoteRedemptionCommand(creditNote.Code, 100m)]) with
        {
            CustomerId = saleCustomerId,
            PaidAmount = 490m,
        };
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, creditNote.Code, Arg.Any<CancellationToken>())
            .Returns(creditNote);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.CreditNote.CustomerMismatchRequiresConfirmation.Code, result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteLinksMismatchCustomer_WithConfirmation_Proceeds()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var saleCustomerId = Guid.NewGuid();
        var linkedCustomerId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-CONFIRM");
        var batch = MakeBatch(shopId, item.Id, "B-CONFIRM");
        var inventory = MakeInventory(shopId, item.Id);
        var creditNote = CreditNote.Issue(
            shopId,
            Guid.NewGuid(),
            500m,
            "Return",
            "CN-CONFIRM",
            null,
            linkedCustomerId: linkedCustomerId).Value;
        var command = MakeCommand(
            shopId,
            actorId,
            barcode: item.Barcode,
            batchNumber: batch.BatchNumber,
            inventoryBatchId: batch.Id,
            creditNoteAppliedAmount: 100m,
            creditNoteRedemptions: [new CreditNoteRedemptionCommand(creditNote.Code, 100m)],
            creditNoteCustomerMismatchConfirmed: true) with
        {
            CustomerId = saleCustomerId,
            PaidAmount = 490m,
        };
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, creditNote.Code, Arg.Any<CancellationToken>())
            .Returns(creditNote);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private (RecordSaleCommand Command, Customer Customer) ArrangeCreditSale(
        CreditPolicyMode mode,
        decimal limit,
        decimal currentBalance,
        CreditOverrideRequest? creditOverride = null,
        int? termsDays = null,
        Guid? actorId = null)
    {
        var shopId = Guid.NewGuid();
        var customer = Customer.Create(shopId, "Reg User", "+911234567890", null, true, limit);
        Assert.False(customer.SetCreditPolicy(mode, termsDays).IsError);
        _currentCustomer = customer;

        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);

        // qty=1, price=100, tax=18% → total=118, paid=78, due=40
        var command = new RecordSaleCommand(
            TestSession(actorId ?? Guid.NewGuid(), shopId),
            $"sale-{Guid.NewGuid():N}",
            customer.Id,
            null,
            null,
            PaymentMethod.Credit, PaidAmount: 78m, DueAmount: 40m,
            [new RecordSaleItemCommand("BC-001", "B-01", "Rice", 1m, 80m, 100m, 120m, 18m, false, batch.Id, HsnCode: "1006")],
            CreditOverride: creditOverride);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _customerResolver.ResolveAsync(shopId, customer.Id, null, true, PaymentMethod.Credit, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Customer?>>(customer));
        _customerLedgerEntryRepository.GetCustomerBalanceAsync(shopId, customer.Id, Arg.Any<CancellationToken>())
            .Returns(currentBalance);

        return (command, customer);
    }

    private static User MemberWithRole(Guid shopId, ShopRole role)
    {
        var user = User.CreateWithEmail($"{role}@test.com".ToLowerInvariant(), "hash", role.ToString(), "User");
        user.AddShopMembership(ShopMembership.Create(shopId, user.Id, role, role == ShopRole.Owner));
        return user;
    }

    [Fact]
    public async Task HandleAsync_WhenEnforcedLimitWouldBeExceeded_RefusesWithoutPosting()
    {
        var (command, _) = ArrangeCreditSale(CreditPolicyMode.Enforced, limit: 100m, currentBalance: 70m);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.CustomerCredit.LimitExceeded.Code, result.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _invoiceNumberAllocator.DidNotReceive().AllocateAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().CommitTransactionAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_LocksTheCustomerBeforeTakingAnInvoiceNumber()
    {
        var (command, customer) = ArrangeCreditSale(CreditPolicyMode.Enforced, limit: 100m, currentBalance: 60m);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Received.InOrder(() =>
        {
            _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>());
            _customerRepository.LockForCreditAsync(command.ShopId, customer.Id, Arg.Any<CancellationToken>());
            _customerLedgerEntryRepository.GetCustomerBalanceAsync(command.ShopId, customer.Id, Arg.Any<CancellationToken>());
            _invoiceNumberAllocator.AllocateAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task HandleAsync_WhenCustomerLockTimesOut_ReturnsBusyWithoutPosting()
    {
        var (command, _) = ArrangeCreditSale(CreditPolicyMode.Enforced, limit: 100m, currentBalance: 0m);
        _customerRepository.LockForCreditAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.TimedOut);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.Equal(Errors.CustomerCredit.Busy.Code, result.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCustomerWasDeactivatedBeforeTheLock_RefusesTheDue()
    {
        var (command, customer) = ArrangeCreditSale(CreditPolicyMode.Enforced, limit: 100m, currentBalance: 0m);
        var deactivated = Customer.Create(command.ShopId, customer.Name, customer.PhoneNumber, null, isActive: false, creditLimit: 100m);
        Assert.False(deactivated.SetCreditPolicy(CreditPolicyMode.Enforced, null).IsError);
        _currentCustomer = deactivated;

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.Equal(Errors.CustomerCredit.CustomerInactive.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenStaffOverridesTheLimit_IsRefused()
    {
        var actorId = Guid.NewGuid();
        var (command, _) = ArrangeCreditSale(
            CreditPolicyMode.Enforced,
            100m,
            70m,
            new CreditOverrideRequest("regular", 70m),
            actorId: actorId);
        var staff = MemberWithRole(command.ShopId, ShopRole.Staff);
        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>()).Returns(staff);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.Equal(Errors.CustomerCredit.OverrideNotPermitted.Code, result.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenManagerOverridesTheLimit_PostsAndAuditsTheApproval()
    {
        var actorId = Guid.NewGuid();
        var (command, _) = ArrangeCreditSale(
            CreditPolicyMode.Enforced,
            100m,
            70m,
            new CreditOverrideRequest("  Festival order  ", 75m),
            actorId: actorId);
        var manager = MemberWithRole(command.ShopId, ShopRole.Manager);
        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>()).Returns(manager);
        Sale? posted = null;
        await _saleRepository.AddAsync(Arg.Do<Sale>(sale => posted = sale), Arg.Any<CancellationToken>());

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(posted);
        Assert.Equal("Festival order", posted.CreditOverrideReason);
        Assert.Equal(actorId, posted.CreditOverrideByUserId);
        // What the approver saw, not the live balance it was checked against.
        Assert.Equal(75m, posted.CreditOverrideObservedExposure);
        Assert.Equal(100m, posted.CreditOverrideLimit);
    }

    [Fact]
    public async Task HandleAsync_WithAgreedTerms_FixesTheDueDateFromTheIssueDate()
    {
        var (command, _) = ArrangeCreditSale(CreditPolicyMode.Enforced, 100m, 0m, termsDays: 15);
        Sale? posted = null;
        await _saleRepository.AddAsync(Arg.Do<Sale>(sale => posted = sale), Arg.Any<CancellationToken>());

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(Intelibill.Domain.Common.BusinessCalendar.DateOf(posted!.SoldAt).AddDays(15), posted.DueDate);
    }

    [Fact]
    public async Task HandleAsync_WithoutTerms_LeavesNoDueDate()
    {
        var (command, _) = ArrangeCreditSale(CreditPolicyMode.Enforced, 100m, 0m);
        Sale? posted = null;
        await _saleRepository.AddAsync(Arg.Do<Sale>(sale => posted = sale), Arg.Any<CancellationToken>());

        await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.Null(posted!.DueDate);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validator_RefusesABlankOverrideReason_WithItsOwnCode(string reason)
    {
        var command = MakeCommand(Guid.NewGuid(), Guid.NewGuid()) with { CreditOverride = new CreditOverrideRequest(reason, 0m) };

        var result = new RecordSaleCommandValidator().Validate(command);

        Assert.Contains(result.Errors, e => e.ErrorCode == Errors.CustomerCredit.OverrideReasonRequired.Code);
    }

    [Fact]
    public void IdempotencyHash_IncludesTheOverride_AndIgnoresItWhenAbsent()
    {
        var shopId = Guid.NewGuid();
        var plain = MakeCommand(shopId, Guid.NewGuid());
        var withOverride = plain with { CreditOverride = new CreditOverrideRequest("ok", 10m) };

        Assert.NotEqual(RecordSaleIdempotencyHasher.ComputeHash(plain), RecordSaleIdempotencyHasher.ComputeHash(withOverride));
        Assert.Equal(
            RecordSaleIdempotencyHasher.ComputeHash(plain),
            RecordSaleIdempotencyHasher.ComputeHash(plain with { CreditOverride = null }));
    }
}
