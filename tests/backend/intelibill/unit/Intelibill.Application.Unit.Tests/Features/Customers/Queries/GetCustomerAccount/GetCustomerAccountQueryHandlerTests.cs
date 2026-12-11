using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Customers.Queries.GetCustomerAccount;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Infrastructure.Services.Time;
using Intelibill.Application.Features.Payments.DTOs;
using Intelibill.Application.Features.Payments.Services;

namespace Intelibill.Application.Unit.Tests.Features.Customers.Queries.GetCustomerAccount;

public partial class GetCustomerAccountQueryHandlerTests
{
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly ICustomerRepository _customerRepository = Substitute.For<ICustomerRepository>();
    private readonly ISaleRepository _saleRepository = Substitute.For<ISaleRepository>();
    private readonly ICustomerLedgerEntryRepository _customerLedgerEntryRepository = Substitute.For<ICustomerLedgerEntryRepository>();

    private readonly IShopRepository _shopRepository = Substitute.For<IShopRepository>();
    private readonly MutableTimeProvider _time = new();
    private readonly IInvoiceBalanceReader _balanceReader = Substitute.For<IInvoiceBalanceReader>();

    public GetCustomerAccountQueryHandlerTests()
    {
        _shopRepository.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<Shop?>(Shop.Create("Main", "Address", "City", "State", "560001", null, null, null)));
        _balanceReader.GetForCustomerAsync(
            Arg.Any<Guid>(),
            Arg.Any<Guid>(),
            Arg.Any<IReadOnlyCollection<Guid>?>(),
            Arg.Any<CancellationToken>())
            .Returns(Array.Empty<CustomerInvoiceBalanceDto>());
        _balanceReader.GetReceiptsAsync(Arg.Any<Guid>(), Arg.Any<PaymentPartyType>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<PaymentReceiptSummaryDto>());
    }

    private GetCustomerAccountQueryHandler CreateHandler() =>
        new(_userRepository, _customerRepository, _saleRepository, _customerLedgerEntryRepository, _balanceReader,
            _shopRepository, new BusinessClock(_time));

    private static (User owner, User manager, User staff, Shop shop, Customer customer) BuildFixture()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var manager = User.CreateWithEmail("manager@test.com", "hash", "Manager", "User");
        var staff = User.CreateWithEmail("staff@test.com", "hash", "Staff", "User");

        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        var ownerMembership = ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true);
        var managerMembership = ShopMembership.Create(shop.Id, manager.Id, ShopRole.Manager, false);
        var staffMembership = ShopMembership.Create(shop.Id, staff.Id, ShopRole.Staff, false);

        owner.AddShopMembership(ownerMembership);
        manager.AddShopMembership(managerMembership);
        staff.AddShopMembership(staffMembership);
        shop.AddMembership(ownerMembership);
        shop.AddMembership(managerMembership);
        shop.AddMembership(staffMembership);

        var customer = Customer.Create(shop.Id, "Customer A", "+919000000001", null, true);

        return (owner, manager, staff, shop, customer);
    }

    [Fact]
    public async Task HandleAsync_ManagerRole_ReturnsAccountDtoWithSortedLedger()
    {
        var fixture = BuildFixture();
        var query = new GetCustomerAccountQuery(fixture.manager.Id, fixture.shop.Id, fixture.customer.Id);

        var sale = CreateCustomerSale(fixture);

        var dueEntry = CustomerLedgerEntry.Create(
            fixture.shop.Id,
            fixture.customer.Id,
            sale.Id,
            CustomerLedgerEntryType.SaleDue,
            20m,
            new DateOnly(2026, 4, 20),
            "Due from sale",
            fixture.owner.Id).Value;

        var paymentEntry = CustomerLedgerEntry.Create(
            fixture.shop.Id,
            fixture.customer.Id,
            null,
            CustomerLedgerEntryType.PaymentReceived,
            5m,
            new DateOnly(2026, 4, 22),
            "Part payment",
            fixture.manager.Id).Value;

        var returnCreditEntry = CustomerLedgerEntry.Create(
            fixture.shop.Id,
            fixture.customer.Id,
            sale.Id,
            CustomerLedgerEntryType.ReturnCredit,
            3m,
            new DateOnly(2026, 4, 21),
            "Return credit",
            fixture.manager.Id).Value;

        var returnCreditReversalEntry = CustomerLedgerEntry.Create(
            fixture.shop.Id,
            fixture.customer.Id,
            sale.Id,
            CustomerLedgerEntryType.ReturnCreditReversal,
            2m,
            new DateOnly(2026, 4, 23),
            "Return reversal",
            fixture.manager.Id).Value;

        _userRepository.GetByIdWithDetailsAsync(fixture.manager.Id, Arg.Any<CancellationToken>()).Returns(fixture.manager);
        _customerRepository.GetByShopAndIdAsync(
            fixture.shop.Id,
            fixture.customer.Id,
            Arg.Any<CancellationToken>()).Returns(fixture.customer);
        _saleRepository.GetByCustomerAsync(fixture.shop.Id, fixture.customer.Id, Arg.Any<CancellationToken>()).Returns([sale]);
        _customerLedgerEntryRepository.GetByCustomerAsync(fixture.shop.Id, fixture.customer.Id, Arg.Any<CancellationToken>())
            .Returns([dueEntry, paymentEntry, returnCreditEntry, returnCreditReversalEntry]);
        _customerLedgerEntryRepository.GetCustomerBalanceAsync(fixture.shop.Id, fixture.customer.Id, Arg.Any<CancellationToken>())
            .Returns(14m);

        var result = await CreateHandler().HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(14m, result.Value.OutstandingDue);
        var accountSale = Assert.Single(result.Value.Sales);
        Assert.Equal(returnCreditReversalEntry.Id, result.Value.LedgerEntries[0].EntryId);
        Assert.Equal(CustomerLedgerEntryType.ReturnCreditReversal, result.Value.LedgerEntries[0].EntryType);
        Assert.Equal(sale.Id, result.Value.LedgerEntries[0].SaleId);
        Assert.Equal(14m, result.Value.LedgerEntries[0].RunningBalance);
        Assert.Equal(paymentEntry.Id, result.Value.LedgerEntries[1].EntryId);
        Assert.Equal(CustomerLedgerEntryType.PaymentReceived, result.Value.LedgerEntries[1].EntryType);
        Assert.Equal(12m, result.Value.LedgerEntries[1].RunningBalance);
        Assert.Equal(returnCreditEntry.Id, result.Value.LedgerEntries[2].EntryId);
        Assert.Equal(CustomerLedgerEntryType.ReturnCredit, result.Value.LedgerEntries[2].EntryType);
        Assert.Equal(sale.Id, result.Value.LedgerEntries[2].SaleId);
        Assert.Equal(17m, result.Value.LedgerEntries[2].RunningBalance);
        Assert.Equal(CustomerLedgerEntryType.SaleDue, result.Value.LedgerEntries[3].EntryType);
        var historyEntry = Assert.Single(result.Value.PaymentHistory);
        Assert.Equal(paymentEntry.Id, historyEntry.EntryId);
        Assert.Equal(100m, accountSale.TotalAmount);
    }

    private static Sale CreateCustomerSale(
        (User owner, User manager, User staff, Shop shop, Customer customer) fixture)
    {
        var sale = TestSales.Create(
            fixture.shop.Id,
            "INV-001",
            fixture.customer.Id,
            fixture.customer.Name,
            fixture.customer.PhoneNumber,
            PaymentMethod.Credit,
            DateTimeOffset.UtcNow,
            80m,
            20m,
            100m,
            0m,
            [
                SaleItem.CreateGoods(
                    fixture.shop.Id,
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    lineName: "Item",
                    lineCode: "BC-001",
                    1m,
                    80m,
                    100m,
                    120m,
                    0m,
                    false,
                    false,
                    totalAmount: 100m)
            ]);
        return sale;
    }

    [Fact]
    public async Task HandleAsync_ManagerRole_ReturnsDiscountedSaleTotal()
    {
        var fixture = BuildFixture();
        var query = new GetCustomerAccountQuery(fixture.manager.Id, fixture.shop.Id, fixture.customer.Id);

        var discountedItem = SaleItem.CreateGoods(
            fixture.shop.Id,
            Guid.NewGuid(),
            Guid.NewGuid(),
            lineName: "Item",
            lineCode: "BC-001",
            1m,
            50m,
            100m,
            120m,
            0m,
            false,
            false,
            finalSalesPrice: 80m,
            itemDiscountAmount: 20m,
            taxableAmount: 80m,
            taxAmount: 0m,
            totalAmount: 80m);

        var sale = TestSales.Create(
            fixture.shop.Id,
            "INV-DISC",
            fixture.customer.Id,
            fixture.customer.Name,
            fixture.customer.PhoneNumber,
            PaymentMethod.Credit,
            DateTimeOffset.UtcNow,
            80m,
            20m,
            100m,
            0m,
            [discountedItem]);

        _userRepository.GetByIdWithDetailsAsync(fixture.manager.Id, Arg.Any<CancellationToken>()).Returns(fixture.manager);
        _customerRepository.GetByShopAndIdAsync(
            fixture.shop.Id,
            fixture.customer.Id,
            Arg.Any<CancellationToken>()).Returns(fixture.customer);
        _saleRepository.GetByCustomerAsync(fixture.shop.Id, fixture.customer.Id, Arg.Any<CancellationToken>()).Returns([sale]);
        _customerLedgerEntryRepository.GetByCustomerAsync(fixture.shop.Id, fixture.customer.Id, Arg.Any<CancellationToken>())
            .Returns(Array.Empty<CustomerLedgerEntry>());
        _customerLedgerEntryRepository.GetCustomerBalanceAsync(fixture.shop.Id, fixture.customer.Id, Arg.Any<CancellationToken>())
            .Returns(20m);

        var result = await CreateHandler().HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        var accountSale = Assert.Single(result.Value.Sales);
        Assert.Equal(80m, accountSale.TotalAmount);
    }

    [Fact]
    public async Task HandleAsync_StaffRole_ReturnsForbidden()
    {
        var fixture = BuildFixture();
        var query = new GetCustomerAccountQuery(fixture.staff.Id, fixture.shop.Id, fixture.customer.Id);

        _userRepository.GetByIdWithDetailsAsync(fixture.staff.Id, Arg.Any<CancellationToken>()).Returns(fixture.staff);

        var result = await CreateHandler().HandleAsync(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Customer.UserIsNotOwnerOrManager.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_ActorNotFound_ReturnsUserNotFound()
    {
        var fixture = BuildFixture();
        var query = new GetCustomerAccountQuery(Guid.NewGuid(), fixture.shop.Id, fixture.customer.Id);

        _userRepository.GetByIdWithDetailsAsync(query.UserId, Arg.Any<CancellationToken>())
            .Returns((User?)null);

        var result = await CreateHandler().HandleAsync(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Auth.UserNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_MembershipMissing_ReturnsMembershipNotFound()
    {
        var fixture = BuildFixture();
        var outsider = User.CreateWithEmail("outsider@test.com", "hash", "Out", "Sider");
        var query = new GetCustomerAccountQuery(outsider.Id, fixture.shop.Id, fixture.customer.Id);

        _userRepository.GetByIdWithDetailsAsync(outsider.Id, Arg.Any<CancellationToken>())
            .Returns(outsider);

        var result = await CreateHandler().HandleAsync(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.MembershipNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_CustomerNotFound_ReturnsCustomerNotFound()
    {
        var fixture = BuildFixture();
        var query = new GetCustomerAccountQuery(fixture.manager.Id, fixture.shop.Id, Guid.NewGuid());

        _userRepository.GetByIdWithDetailsAsync(fixture.manager.Id, Arg.Any<CancellationToken>()).Returns(fixture.manager);
        _customerRepository.GetByShopAndIdAsync(fixture.shop.Id, query.CustomerId, Arg.Any<CancellationToken>())
            .Returns((Customer?)null);

        var result = await CreateHandler().HandleAsync(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Customer.CustomerNotFound.Code, result.FirstError.Code);
    }

    private static Sale DueSale(Guid shopId, Customer customer, decimal due, DateTimeOffset soldAt, string invoice = "INV-100") =>
        TestSales.Create(
            shopId,
            invoice,
            customer.Id,
            customer.Name,
            customer.PhoneNumber,
            PaymentMethod.Credit,
            soldAt,
            0m,
            due,
            due,
            0m,
            [
                SaleItem.CreateGoods(
                    shopId,
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    lineName: "Item",
                    lineCode: "BC-001",
                    1m,
                    1m,
                    due,
                    due,
                    0m,
                    false,
                    false,
                    totalAmount: due)
            ]);

    private static CustomerLedgerEntry Entry(
        Guid shopId,
        Guid customerId,
        CustomerLedgerEntryType type,
        decimal amount,
        DateOnly date,
        Guid? saleId = null) =>
        CustomerLedgerEntry.Create(
            shopId,
            customerId,
            saleId ?? (type is CustomerLedgerEntryType.PaymentReceived or CustomerLedgerEntryType.PaymentReversal ? null : Guid.NewGuid()),
            type,
            amount,
            date,
            null,
            Guid.NewGuid()).Value;

    private void Arrange(
        (User owner, User manager, User staff, Shop shop, Customer customer) fixture,
        IReadOnlyList<Sale> sales,
        IReadOnlyList<CustomerLedgerEntry> entries,
        IReadOnlyList<CustomerInvoiceBalanceDto>? balances = null)
    {
        _userRepository.GetByIdWithDetailsAsync(fixture.owner.Id, Arg.Any<CancellationToken>()).Returns(fixture.owner);
        _shopRepository.GetByIdAsync(fixture.shop.Id, Arg.Any<CancellationToken>()).Returns(fixture.shop);
        _customerRepository.GetByShopAndIdAsync(
            fixture.shop.Id,
            fixture.customer.Id,
            Arg.Any<CancellationToken>()).Returns(fixture.customer);
        _saleRepository.GetByCustomerAsync(fixture.shop.Id, fixture.customer.Id, Arg.Any<CancellationToken>()).Returns(sales);
        _customerLedgerEntryRepository.GetByCustomerAsync(
            fixture.shop.Id,
            fixture.customer.Id,
            Arg.Any<CancellationToken>()).Returns(entries);
        _customerLedgerEntryRepository.GetCustomerBalanceAsync(fixture.shop.Id, fixture.customer.Id, Arg.Any<CancellationToken>())
            .Returns(entries.Sum(e => e.EntryType.ToBalanceDelta(e.Amount)));
        if (balances is not null)
        {
            _balanceReader.GetForCustomerAsync(fixture.shop.Id, fixture.customer.Id, null, Arg.Any<CancellationToken>()).Returns(balances);
        }
    }
}
