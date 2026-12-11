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

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public partial class RecordSaleCommandHandlerTests
#pragma warning restore CA1506
{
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
            .Returns(Task.FromException<int>(new DbUpdateConcurrencyException("Simulated concurrent update", (List<IUpdateEntry>)[])));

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
            .Returns(Task.FromException<int>(new DbUpdateConcurrencyException("Simulated concurrent update", (List<IUpdateEntry>)[])));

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
