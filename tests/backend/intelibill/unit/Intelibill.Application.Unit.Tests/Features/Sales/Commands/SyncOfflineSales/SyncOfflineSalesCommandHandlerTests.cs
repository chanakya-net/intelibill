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

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public partial class SyncOfflineSalesCommandHandlerTests
#pragma warning restore CA1506
{
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly IInvoiceLeaseRepository _invoiceLeaseRepository = Substitute.For<IInvoiceLeaseRepository>();
    private readonly ISaleLineValidator _saleLineValidator = Substitute.For<ISaleLineValidator>();
    private readonly ICustomerResolver _customerResolver = Substitute.For<ICustomerResolver>();
    private readonly ISaleRepository _saleRepository = Substitute.For<ISaleRepository>();
    private readonly ICustomerLedgerEntryRepository _customerLedgerEntryRepository = Substitute.For<ICustomerLedgerEntryRepository>();
    private readonly IStockTransactionRepository _stockTransactionRepository = Substitute.For<IStockTransactionRepository>();
    private readonly IReconciliationIssueRepository _reconciliationIssueRepository = Substitute.For<IReconciliationIssueRepository>();
    private readonly IDiscountRuleRepository _discountRuleRepository = Substitute.For<IDiscountRuleRepository>();
    private readonly IOfflineSaleVarianceAnalyzer _varianceAnalyzer;
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>().ClassifiesFailuresLikeEf();
    private readonly IShopRepository _shopRepository = Substitute.For<IShopRepository>();
    private readonly IGstFilingProfileReader _filingProfileReader = Substitute.For<IGstFilingProfileReader>();
    private readonly IOfflineSubmissionRepository _offlineSubmissionRepository = Substitute.For<IOfflineSubmissionRepository>();
    private readonly List<OfflineSubmission> _recordedSubmissions = [];
    private readonly IPostingPeriodPolicy _postingPeriods = Substitute.For<IPostingPeriodPolicy>();
    private readonly FixedClock _clock = new(Now);

    // Fiscal year 2025-26 (1 April 2025 to 31 March 2026), matching the leases' "INV-2025-26-" prefix.
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 10, 0, 0, TimeSpan.Zero);

    // The signed-in user who syncs the invoices in these tests; every invoice the web client queues names its issuer.
    private static readonly Guid ActorId = Guid.NewGuid();

    public SyncOfflineSalesCommandHandlerTests()
    {
        _expiryFence.AcquireAsync(
            Arg.Any<Guid>(),
            Arg.Any<bool>(),
            Arg.Any<CancellationToken>()).Returns(Task.FromResult<ErrorOr<Success>>(Result.Success));
        _expiryAuthority.ValidateFrozenAsync(
            Arg.Any<Guid>(),
            Arg.Any<OfflineSaleSyncCommand>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<IReadOnlyList<SaleExpiryDecision>>>(Array.Empty<SaleExpiryDecision>()));

        _varianceAnalyzer = new OfflineSaleVarianceAnalyzer(_reconciliationIssueRepository);
        StubRecordedEnvelope(candidate => candidate);
        _postingPeriods.AuthorizeForWriteAsync(Arg.Any<Guid>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromResult<ErrorOr<PostingPeriodLease>>(
                    new PostingPeriodLease(Guid.NewGuid(), new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31))));
        _shopRepository.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<Shop?>(Shop.Create("Main", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null)));
        _customerResolver.ResolveAsync(
                Arg.Any<Guid>(),
                Arg.Any<Guid?>(),
                Arg.Any<string?>(),
                Arg.Any<bool>(),
                Arg.Any<PaymentMethod>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Customer?>>((Customer?)null));
        _discountRuleRepository.GetActiveByShopAsync(
                Arg.Any<Guid>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DiscountRule>>([]));
    }

    private readonly IOfflineExpiryAuthority _expiryAuthority = Substitute.For<IOfflineExpiryAuthority>();
    private readonly IExpiryPolicyFence _expiryFence = Substitute.For<IExpiryPolicyFence>();
    private SyncOfflineSalesCommandHandler CreateHandler() =>
        new(
            _userRepository,
            new OfflineSaleReceiptReader(_invoiceLeaseRepository, _shopRepository, _offlineSubmissionRepository),
            _offlineSubmissionRepository,
            _saleRepository,
            _discountRuleRepository,
            _varianceAnalyzer,
            _reconciliationIssueRepository,
            new OfflineSalePoster(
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
                Substitute.For<IOfflineLicenceHistoryAuthority>()),
            _unitOfWork,
            _clock);

    private static User CreateMemberUser(Guid shopId)
    {
        var user = User.CreateWithEmail("user@test.com", "hash", "Test", "User");
        user.AddShopMembership(ShopMembership.Create(shopId, user.Id, ShopRole.Owner, true));
        return user;
    }

    private static InvoiceLease CreateLease(
        Guid shopId,
        string deviceId = "device-1",
        int rangeStart = 1,
        int rangeEnd = 50,
        DateTimeOffset? reservedAt = null,
        DateTimeOffset? expiresAt = null) =>
        InvoiceLease.Create(
            shopId,
            Guid.NewGuid(),
            deviceId,
            2025,
            "INV-2025-26-",
            rangeStart,
            rangeEnd,
            6,
            reservedAt ?? Now.AddDays(-1),
            expiresAt ?? Now.AddDays(6));

    private static Item CreateItem(Guid shopId, string barcode = "BC-001", string name = "Rice", string? hsnCode = "1006") =>
        Item.Create(shopId, name, "desc", "kg", barcode, true, Guid.NewGuid(), hsnCode: hsnCode);

    private static InventoryBatch CreateBatch(
        Guid shopId,
        Guid itemId,
        string batchNumber = "B-01",
        decimal quantity = 100m,
        decimal salesPrice = 100m,
        decimal mrp = 120m)
    {
        return InventoryBatch.Create(
            shopId,
            itemId,
            batchNumber,
            quantity,
            costPrice: 80m,
            mrp: mrp,
            salesPrice: salesPrice,
            taxRatePercent: 18m,
            taxIncluded: false,
            expiryDate: null,
            manufacturingDate: null,
            supplierId: null,
            createdBy: Guid.NewGuid()).Value;
    }

    private static Domain.Entities.Inventory CreateInventory(Guid shopId, Guid itemId, decimal quantity = 100m) =>
        Domain.Entities.Inventory.Create(shopId, itemId, quantity, 10m, 500m, Guid.NewGuid()).Value;

    private static OfflineSaleSyncLineCommand CreateLine(
        Guid? inventoryBatchId = null,
        string barcode = "BC-001",
        string batchNumber = "B-01",
        decimal quantity = 1m,
        string? hsnCode = "1006") =>
        new(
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
            100m * quantity,
            0m,
            0m,
            100m * quantity,
            18m * quantity,
            118m * quantity,
            null,
            null,
            InstantDiscountType.None,
            0m,
            hsnCode);

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static OfflineSaleSyncCommand CreateSale(
        string clientSaleId,
        string invoiceNumber = "INV-2025-26-000001",
        PaymentMethod paymentMethod = PaymentMethod.Cash,
        decimal paidAmount = 118m,
        decimal dueAmount = 0m,
        Guid? customerId = null,
        string? customerPhone = "+919876543210",
        IReadOnlyList<OfflineSaleSyncLineCommand>? items = null)
#pragma warning restore IB1004
    {
        var effectiveItems = items ?? [CreateLine()];
        var total = effectiveItems.Sum(x => x.TotalAmount);
        var tax = effectiveItems.Sum(x => x.TaxAmount);
        var subtotal = effectiveItems.Sum(x => x.PreTaxAmountBeforeDiscount);
        var discount = Math.Max(0m, effectiveItems.Sum(x => x.ItemDiscountAmount + x.SaleDiscountAmount));
        var totalBeforeDiscount = effectiveItems.Sum(x =>
            x.IsPriceIncludingTax && x.TaxRatePercent > 0m
                ? decimal.Round(x.Quantity * x.SalesPrice, 2, MidpointRounding.AwayFromZero)
                : x.PreTaxAmountBeforeDiscount
                    + decimal.Round(
                        x.PreTaxAmountBeforeDiscount * x.TaxRatePercent / 100m,
                        2,
                        MidpointRounding.AwayFromZero));

        return new OfflineSaleSyncCommand(
            clientSaleId,
            invoiceNumber,
            Now.AddMinutes(-5),
            customerId,
            "Ravi",
            customerPhone,
            paymentMethod,
            paidAmount,
            dueAmount,
            subtotal,
            totalBeforeDiscount,
            discount,
            tax,
            total,
            InstantDiscountType.None,
            0m,
            null,
            null,
            null,
            null,
            effectiveItems,
            CalculationVersion: 1,
            IssuedByUserId: ActorId);
    }

    private static void SetupSuccessfulLineValidation(
        ISaleLineValidator validator,
        Guid shopId,
        Item item,
        InventoryBatch batch,
        Domain.Entities.Inventory inventory)
    {
        validator.ValidateLinesAsync(
                shopId,
                Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
                Arg.Any<List<string>>(),
                Arg.Any<CancellationToken>(),
                Arg.Any<bool>())
            .Returns(callInfo =>
            {
                var commands = callInfo.ArgAt<IReadOnlyList<RecordSaleItemCommand>>(1);
                var warnings = callInfo.ArgAt<List<string>>(2);
                var lines = commands
                    .Select(command => new ValidatedSaleLine(
                        command,
                        item,
                        batch,
                        inventory,
                        command.CostPrice != batch.CostPrice
                        || command.SalesPrice != batch.SalesPrice
                        || command.Mrp != batch.Mrp
                        || command.TaxRatePercent != batch.TaxRatePercent
                        || command.IsPriceIncludingTax != batch.TaxIncluded))
                    .ToList();

                foreach (var command in commands)
                {
                    if (!string.Equals(command.ItemName.Trim(), item.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add(
                            $"Item name mismatch for barcode '{command.Barcode}': provided '{command.ItemName}', found '{item.Name}'.");
                    }
                }

                return Task.FromResult<ErrorOr<SaleLineValidationResult>>(
                    new SaleLineValidationResult(lines, new Dictionary<Guid, string> { [item.Id] = item.Name }));
            });
    }

    // ---- Envelope-first sync, historical leases and issuer attribution ----

    private static readonly DateTimeOffset Day1 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
}
