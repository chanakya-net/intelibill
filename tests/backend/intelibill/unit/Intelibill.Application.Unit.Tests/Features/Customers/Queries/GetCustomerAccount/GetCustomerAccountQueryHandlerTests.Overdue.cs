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
    [Fact]
    public async Task Without_an_as_of_date_the_account_is_judged_today_in_the_shops_zone()
    {
        // 20:30 UTC on 6 Nov is already 7 Nov in Kolkata but still 6 Nov in New York.
        _time.Now = DateTimeOffset.Parse("2026-11-06T20:30:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var fixture = BuildFixture();
        typeof(Shop).GetProperty(nameof(Shop.BusinessTimeZoneId))!.SetValue(fixture.shop, "America/New_York");
        Arrange(fixture, [], []);

        var result = await CreateHandler().HandleAsync(
            new GetCustomerAccountQuery(fixture.owner.Id, fixture.shop.Id, fixture.customer.Id), CancellationToken.None);

        Assert.Equal(new DateOnly(2026, 11, 6), result.Value.AsOfBusinessDate);
    }

    [Fact]
    public async Task Account_returns_saved_limit_not_lifetime_revenue()
    {
        // RF1: limit 2,000, lifetime revenue 20,000, balance 500 → exactly 2,000 limit, 1,500 available.
        var fixture = BuildFixture();
        var customer = Customer.Create(fixture.shop.Id, "Customer A", "+919000000001", null, true, 2000m);
        Assert.False(customer.SetCreditPolicy(CreditPolicyMode.Enforced, null).IsError);
        fixture.customer = customer;
        var bigSale = TestSales.Create(
            fixture.shop.Id,
            "INV-BIG",
            customer.Id,
            customer.Name,
            customer.PhoneNumber,
            PaymentMethod.Cash,
            DateTimeOffset.UtcNow,
            19500m,
            500m,
            20000m,
            0m,
            [SaleItem.CreateGoods(
                fixture.shop.Id,
                Guid.NewGuid(),
                Guid.NewGuid(),
                lineName: "Item",
                lineCode: "BC-001",
                1m,
                1m,
                20000m,
                20000m,
                0m,
                false,
                false,
                totalAmount: 20000m)]);
        Arrange(
            fixture,
            [bigSale],
            [Entry(fixture.shop.Id, customer.Id, CustomerLedgerEntryType.SaleDue, 500m, new DateOnly(2026, 10, 1), bigSale.Id)]);

        var result = await CreateHandler().HandleAsync(
            new GetCustomerAccountQuery(fixture.owner.Id, fixture.shop.Id, customer.Id),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(2000m, result.Value.CreditLimit);
        Assert.Equal(CreditPolicyMode.Enforced, result.Value.CreditPolicyMode);
        Assert.Equal(1500m, result.Value.AvailableCredit);
        Assert.True(result.Value.IsActive);
    }

    [Fact]
    public async Task No_credit_customer_has_no_available_credit()
    {
        var fixture = BuildFixture();
        Arrange(fixture, [], []);

        var result = await CreateHandler().HandleAsync(
            new GetCustomerAccountQuery(fixture.owner.Id, fixture.shop.Id, fixture.customer.Id),
            CancellationToken.None);

        Assert.Equal(CreditPolicyMode.NoCredit, result.Value.CreditPolicyMode);
        Assert.Equal(0m, result.Value.AvailableCredit);
    }

    [Theory]
    [InlineData(null, false)]   // RF2: no due date → outstanding, never overdue
    [InlineData(5, false)]      // due date in the future
    [InlineData(0, false)]      // due today is not yet overdue
    [InlineData(-1, true)]      // due date passed
    public async Task Overdue_is_a_due_date_fact(int? dueInDays, bool expectedOverdue)
    {
        var fixture = BuildFixture();
        var asOf = new DateOnly(2026, 11, 6);
        var customer = Customer.Create(fixture.shop.Id, "Customer A", "+919000000001", null, true, 1000m);
        Assert.False(customer.SetCreditPolicy(CreditPolicyMode.Enforced, dueInDays is null ? null : 10).IsError);
        fixture.customer = customer;
        var sale = DueSale(fixture.shop.Id, customer, 500m, Intelibill.Domain.Common.BusinessCalendar.StartOf(asOf).AddHours(12));
        DateOnly? dueDate = dueInDays is null ? null : asOf.AddDays(dueInDays.Value);
        if (dueDate is not null)
        {
            typeof(Sale).GetProperty(nameof(Sale.DueDate))!.SetValue(sale, dueDate);
        }

        Arrange(
            fixture,
            [sale],
            [Entry(fixture.shop.Id, customer.Id, CustomerLedgerEntryType.SaleDue, 500m, asOf, sale.Id)],
            [new CustomerInvoiceBalanceDto(sale.Id, sale.InvoiceNumber, sale.SoldAt, 500m, 0m, 0m, 500m, dueDate)]);

        var result = await CreateHandler().HandleAsync(
            new GetCustomerAccountQuery(fixture.owner.Id, fixture.shop.Id, customer.Id, AsOf: asOf),
            CancellationToken.None);

        Assert.Equal(dueDate, result.Value.Sales[0].DueDate);
        Assert.Equal(expectedOverdue, result.Value.Sales[0].IsOverdue);
        Assert.Equal(expectedOverdue ? 500m : 0m, result.Value.OverdueAmount);
        Assert.Equal(asOf, result.Value.AsOfBusinessDate);
    }

    [Fact]
    public async Task Paid_off_invoice_past_its_due_date_is_not_overdue()
    {
        var fixture = BuildFixture();
        var asOf = new DateOnly(2026, 11, 6);
        var sale = DueSale(fixture.shop.Id, fixture.customer, 500m, DateTimeOffset.UtcNow.AddDays(-40));
        Arrange(
            fixture,
            [sale],
            [],
            [new CustomerInvoiceBalanceDto(sale.Id, sale.InvoiceNumber, sale.SoldAt, 500m, 500m, 0m, 0m, asOf.AddDays(-10))]);

        var result = await CreateHandler().HandleAsync(
            new GetCustomerAccountQuery(fixture.owner.Id, fixture.shop.Id, fixture.customer.Id, AsOf: asOf),
            CancellationToken.None);

        Assert.False(result.Value.Sales[0].IsOverdue);
    }

    [Fact]
    public async Task Overdue_never_exceeds_what_the_account_owes()
    {
        var fixture = BuildFixture();
        var asOf = new DateOnly(2026, 11, 6);
        var sale = DueSale(fixture.shop.Id, fixture.customer, 500m, DateTimeOffset.UtcNow.AddDays(-40));
        typeof(Sale).GetProperty(nameof(Sale.DueDate))!.SetValue(sale, (DateOnly?)asOf.AddDays(-10));
        // 500 due, overdue on the invoice, but a 400 unallocated payment already pays most of it.
        Arrange(
            fixture,
            [sale],
            [
                Entry(fixture.shop.Id, fixture.customer.Id, CustomerLedgerEntryType.SaleDue, 500m, asOf.AddDays(-40), sale.Id),
                Entry(fixture.shop.Id, fixture.customer.Id, CustomerLedgerEntryType.PaymentReceived, 400m, asOf.AddDays(-5)),
            ],
            [new CustomerInvoiceBalanceDto(sale.Id, sale.InvoiceNumber, sale.SoldAt, 500m, 0m, 0m, 500m, asOf.AddDays(-10))]);

        var result = await CreateHandler().HandleAsync(
            new GetCustomerAccountQuery(fixture.owner.Id, fixture.shop.Id, fixture.customer.Id, AsOf: asOf),
            CancellationToken.None);

        Assert.True(result.Value.Sales[0].IsOverdue);
        Assert.Equal(100m, result.Value.OverdueAmount);
    }

    [Fact]
    public async Task Window_that_ends_before_it_starts_is_refused()
    {
        var fixture = BuildFixture();
        Arrange(fixture, [], []);

        var result = await CreateHandler().HandleAsync(
            new GetCustomerAccountQuery(
                fixture.owner.Id,
                fixture.shop.Id,
                fixture.customer.Id,
                From: new DateOnly(2026, 11, 2),
                To: new DateOnly(2026, 11, 1)),
            CancellationToken.None);

        Assert.Equal(Errors.Customer.StatementWindowInvalid.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task First_sale_opens_at_zero_and_closes_at_its_due()
    {
        var fixture = BuildFixture();
        var sale = DueSale(fixture.shop.Id, fixture.customer, 500m, DateTimeOffset.UtcNow);
        Arrange(
            fixture,
            [sale],
            [Entry(fixture.shop.Id, fixture.customer.Id, CustomerLedgerEntryType.SaleDue, 500m, new DateOnly(2026, 10, 1), sale.Id)]);

        var result = await CreateHandler().HandleAsync(
            new GetCustomerAccountQuery(fixture.owner.Id, fixture.shop.Id, fixture.customer.Id),
            CancellationToken.None);

        Assert.Equal(0m, result.Value.OpeningBalance);
        Assert.Equal(500m, result.Value.ClosingBalance);
        Assert.Equal(500m, result.Value.LedgerEntries[0].RunningBalance);
        Assert.Equal(500m, result.Value.LedgerEntries[0].SignedAmount);
    }

    [Fact]
    public async Task Windowed_statement_opens_with_every_prior_fact_and_reconciles()
    {
        // RF5: opening 500 + sale 100 − payment 200 − return 50 + reversed payment 200 = closing 550.
        var fixture = BuildFixture();
        var shopId = fixture.shop.Id;
        var customerId = fixture.customer.Id;
        var from = new DateOnly(2026, 10, 1);
        var entries = new List<CustomerLedgerEntry>
        {
            Entry(shopId, customerId, CustomerLedgerEntryType.SaleDue, 700m, new DateOnly(2026, 9, 1)),
            Entry(shopId, customerId, CustomerLedgerEntryType.PaymentReceived, 200m, new DateOnly(2026, 9, 15)),
            Entry(shopId, customerId, CustomerLedgerEntryType.SaleDue, 100m, new DateOnly(2026, 10, 2)),
            Entry(shopId, customerId, CustomerLedgerEntryType.PaymentReceived, 200m, new DateOnly(2026, 10, 3)),
            Entry(shopId, customerId, CustomerLedgerEntryType.ReturnCredit, 50m, new DateOnly(2026, 10, 4)),
            Entry(shopId, customerId, CustomerLedgerEntryType.PaymentReversal, 200m, new DateOnly(2026, 10, 5)),
            Entry(shopId, customerId, CustomerLedgerEntryType.SaleDue, 999m, new DateOnly(2026, 11, 1)),
        };
        Arrange(fixture, [], entries);

        var result = await CreateHandler().HandleAsync(
            new GetCustomerAccountQuery(fixture.owner.Id, shopId, customerId, From: from, To: new DateOnly(2026, 10, 31)),
            CancellationToken.None);

        var account = result.Value;
        Assert.Equal(500m, account.OpeningBalance);
        Assert.Equal(550m, account.ClosingBalance);
        Assert.Equal(4, account.LedgerEntries.Count);
        Assert.Equal(account.ClosingBalance, account.OpeningBalance + account.LedgerEntries.Sum(e => e.SignedAmount));
        Assert.Equal(550m, account.LedgerEntries[0].RunningBalance);
        Assert.Equal(1549m, account.OutstandingDue);
    }

    [Fact]
    public async Task Same_day_entries_are_ordered_deterministically()
    {
        var fixture = BuildFixture();
        var day = new DateOnly(2026, 10, 1);
        var a = Entry(fixture.shop.Id, fixture.customer.Id, CustomerLedgerEntryType.SaleDue, 100m, day);
        var b = Entry(fixture.shop.Id, fixture.customer.Id, CustomerLedgerEntryType.PaymentReceived, 40m, day);
        typeof(CustomerLedgerEntry).GetProperty("CreatedAt")!.SetValue(b, a.CreatedAt);
        Arrange(fixture, [], [b, a]);

        var first = await CreateHandler().HandleAsync(
            new GetCustomerAccountQuery(fixture.owner.Id, fixture.shop.Id, fixture.customer.Id),
            CancellationToken.None);
        Arrange(fixture, [], [a, b]);
        var second = await CreateHandler().HandleAsync(
            new GetCustomerAccountQuery(fixture.owner.Id, fixture.shop.Id, fixture.customer.Id),
            CancellationToken.None);

        Assert.Equal(first.Value.LedgerEntries.Select(e => e.EntryId), second.Value.LedgerEntries.Select(e => e.EntryId));
        Assert.Equal(60m, first.Value.ClosingBalance);
    }
}
