using System.Security.Cryptography;
using System.Text;
using ErrorOr;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Features.OfflineReconciliation.Commands.SubmitRecoveryBundle;
using Intelibill.Application.Features.OfflineReconciliation.DTOs;
using Intelibill.Application.Features.Payments.Commands.ReversePayment;
using Intelibill.Application.Features.Payments.DTOs;
using Intelibill.Application.Features.Payments.Services;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Services.Cancellations;
using Intelibill.Application.Features.Tills;
using Intelibill.Application.Features.Tills.Services;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Application.Unit.Tests.Infrastructure;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Services.Time;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Common.Audit;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed class AuditSlice2bSalesTests
#pragma warning restore CA1506
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task SyncOfflineSales_SetsDeviceAuditActorScopeDuringSyncAndRestoresAfterwards()
    {
        var actorScope = new AuditActorScope();
        var user = User.CreateWithEmail("cashier@test.com", "hash", "Cashier", "One");
        user.AddShopMembership(ShopMembership.Create(ShopId, user.Id, ShopRole.Staff, true));

        var userRepo = Substitute.For<IUserRepository>();
        userRepo.GetByIdWithDetailsAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);

        var discountRepo = Substitute.For<IDiscountRuleRepository>();
        discountRepo.GetActiveByShopAsync(ShopId, Now, Arg.Any<CancellationToken>()).Returns([]);

        var submissionRepo = Substitute.For<IOfflineSubmissionRepository>();
        submissionRepo.LockDeviceIntakeAsync(ShopId, "pos-device-9", Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.Acquired);

        AuditActor? observedActor = null;
        submissionRepo.RecordAsync(Arg.Any<OfflineSubmission>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                observedActor = actorScope.CurrentActor;
                return call.Arg<OfflineSubmission>();
            });

        var receiptReader = new OfflineSaleReceiptReader(
            Substitute.For<IInvoiceLeaseRepository>(),
            Substitute.For<IShopRepository>(),
            submissionRepo,
            actorScope);

        var salePoster = Substitute.For<IOfflineSalePoster>();
        salePoster.CheckStructure(Arg.Any<OfflineSaleSyncCommand>()).Returns(Result.Success);

        var handler = new SyncOfflineSalesCommandHandler(
            userRepo,
            receiptReader,
            submissionRepo,
            Substitute.For<ISaleRepository>(),
            discountRepo,
            Substitute.For<IOfflineSaleVarianceAnalyzer>(),
            Substitute.For<IReconciliationIssueRepository>(),
            salePoster,
            Substitute.For<IUnitOfWork>(),
            new MutableTimeProvider(Now));

        var command = new SyncOfflineSalesCommand(
            user.Id,
            ShopId,
            "pos-device-9",
            [
                new OfflineSaleSyncCommand(
                    "client-sale-1",
                    "INV-2026-000001",
                    Now.AddMinutes(-5),
                    null,
                    null,
                    null,
                    PaymentMethod.Cash,
                    100m,
                    0m,
                    100m,
                    100m,
                    0m,
                    0m,
                    100m,
                    InstantDiscountType.None,
                    0m,
                    null,
                    null,
                    null,
                    null,
                    [],
                    IssuedByUserId: user.Id),
            ]);

        var result = await handler.HandleAsync(command, CancellationToken.None);

        VerifyDeviceAuditActor(actorScope, user, observedActor, result);
    }
#pragma warning restore CA1506

    private static void VerifyDeviceAuditActor(
        AuditActorScope actorScope,
        User user,
        AuditActor? observedActor,
        ErrorOr<OfflineSalesSyncResponseDto> result)
    {
        Assert.False(result.IsError);
        Assert.NotNull(observedActor);
        Assert.Equal(AuditActorKind.Device, observedActor.Kind);
        Assert.Equal(user.Id, observedActor.UserId);
        Assert.Equal("Staff", observedActor.Role);
        Assert.Equal("pos-device-9", observedActor.DeviceId);
        Assert.Null(actorScope.CurrentActor);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task SubmitRecoveryBundle_SetsDeviceAuditActorScopeWithOperatorRoleAndRestoresAfterwards()
#pragma warning restore CA1506
    {
        var actorScope = new AuditActorScope();
        var manager = User.CreateWithEmail("manager@test.com", "hash", "Shop", "Manager");
        manager.AddShopMembership(ShopMembership.Create(ShopId, manager.Id, ShopRole.Manager, true));

        var userRepo = Substitute.For<IUserRepository>();
        userRepo.GetByIdWithDetailsAsync(manager.Id, Arg.Any<CancellationToken>()).Returns(manager);

        var executor = Substitute.For<IFinancialOperationExecutor>();
        AuditActor? observedActor = null;
        executor.ExecuteAsync(
                Arg.Any<FinancialOperationScope>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<string>(),
                Arg.Any<Func<CancellationToken, Task<ErrorOr<RecoverySubmissionResultDto>>>>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                observedActor = actorScope.CurrentActor;
                return Task.FromResult<ErrorOr<RecoverySubmissionResultDto>>(
                    new RecoverySubmissionResultDto("op-1", []));
            });

        var receiver = new RecoveryInvoiceReceiver(
            Substitute.For<IOfflineSalePoster>(),
            Substitute.For<IInvoiceLeaseRepository>(),
            Substitute.For<IShopRepository>(),
            Substitute.For<IOfflineSubmissionRepository>(),
            actorScope);

        var handler = new SubmitRecoveryBundleCommandHandler(
            new RecoveryOperatorAuthorizer(userRepo),
            receiver,
            Substitute.For<IOfflineSubmissionRepository>(),
            Substitute.For<ISaleRepository>(),
            Substitute.For<IReconciliationIssueRepository>(),
            Substitute.For<IReconciliationCaseEventRepository>(),
            Substitute.For<IOfflineSaleVarianceAnalyzer>(),
            Substitute.For<IUnitOfWork>(),
            executor,
            new MutableTimeProvider(Now),
            Substitute.For<IOfflineExpiryAuthority>());

        const string invoicesJson = """[{"clientSaleId":"cs-1","invoiceNumber":"INV-1","soldAt":"2026-12-08T09:00:00Z","items":[]}]""";
        var checksum = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(invoicesJson)));
        var bundle = new RecoveryBundle(
            SubmitRecoveryBundleCommandHandler.BundleFormat,
            SubmitRecoveryBundleCommandHandler.BundleVersion,
            ShopId,
            "retired-pos-3",
            Now,
            checksum,
            invoicesJson);

        var result = await handler.HandleAsync(
            new SubmitRecoveryBundleCommand(manager.Id, ShopId, "op-1", bundle),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(observedActor);
        Assert.Equal(AuditActorKind.Device, observedActor.Kind);
        Assert.Equal(manager.Id, observedActor.UserId);
        Assert.Equal("Manager", observedActor.Role);
        Assert.Equal("retired-pos-3", observedActor.DeviceId);
        Assert.Null(actorScope.CurrentActor);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task ReversePayment_EmitsReceiptReversedAndAllocationReleasedDomainEvents()
#pragma warning restore CA1506
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Shop", "Owner");
        owner.AddShopMembership(ShopMembership.Create(ShopId, owner.Id, ShopRole.Owner, true));

        var userRepo = Substitute.For<IUserRepository>();
        userRepo.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);

        var customerId = Guid.NewGuid();
        var saleA = Guid.NewGuid();
        var saleB = Guid.NewGuid();
        var businessDate = new DateOnly(2026, 12, 8);
        var receipt = PaymentReceipt.Record(
            ShopId,
            PaymentPartyType.Customer,
            customerId,
            500m,
            ReceiptTenderMethod.Cash,
            null,
            null,
            businessDate,
            Now,
            null,
            Guid.NewGuid(),
            null,
            owner.Id).Value;
        var allocA = PaymentAllocation.Create(receipt, saleA, 300m, owner.Id).Value;
        var allocB = PaymentAllocation.Create(receipt, saleB, 200m, owner.Id).Value;

        var receiptRepo = Substitute.For<IPaymentReceiptRepository>();
        receiptRepo.GetByShopAndIdAsync(ShopId, receipt.Id, Arg.Any<CancellationToken>()).Returns(receipt);
        receiptRepo.LockPartyAndTargetsAsync(
                ShopId,
                PaymentPartyType.Customer,
                customerId,
                Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.Acquired);
        receiptRepo.GetAllocationsAsync(ShopId, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([allocA, allocB]);
        receiptRepo.GetReversalsAsync(ShopId, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([]);

        PaymentReversal? capturedReversal = null;
        receiptRepo.AddReversalAsync(Arg.Do<PaymentReversal>(r => capturedReversal = r), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var handler = CreatePaymentReversalHandler(userRepo, businessDate, receiptRepo);

        var result = await handler.HandleAsync(
            new ReversePaymentCommand(owner.Id, ShopId, receipt.Id, "Wrong customer credited", "rev-op-1"),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(capturedReversal);
        Assert.Single(capturedReversal.DomainEvents.OfType<PaymentReceiptReversedDomainEvent>());
        var released = capturedReversal.DomainEvents.OfType<PaymentAllocationReleasedDomainEvent>().ToList();
        Assert.Equal(2, released.Count);
        Assert.Contains(released, e => e.AllocationId == allocA.Id && e.TargetId == saleA && e.Amount == 300m);
        Assert.Contains(released, e => e.AllocationId == allocB.Id && e.TargetId == saleB && e.Amount == 200m);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    private static ReversePaymentCommandHandler CreatePaymentReversalHandler(
        IUserRepository userRepo,
        DateOnly businessDate,
        IPaymentReceiptRepository receiptRepo)
#pragma warning restore CA1506
    {
        var shopRepo = Substitute.For<IShopRepository>();
        shopRepo.GetByIdAsync(ShopId, Arg.Any<CancellationToken>())
            .Returns(Shop.Create("Shop", "1 Road", "Bengaluru", "KA", "560001", null, null, null));

        var periodPolicy = Substitute.For<IPostingPeriodPolicy>();
        periodPolicy.AuthorizeForWriteAsync(ShopId, businessDate, Arg.Any<CancellationToken>())
            .Returns(new PostingPeriodLease(Guid.NewGuid(), new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)));

        var txRunner = Substitute.For<IPaymentTransactionRunner>();
        txRunner.RunAsync(
                Arg.Any<FinancialOperationScope?>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<string?>(),
                Arg.Any<Func<CancellationToken, Task<ErrorOr<PaymentReceiptDto>>>>(),
                Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<Func<CancellationToken, Task<ErrorOr<PaymentReceiptDto>>>>(4)(CancellationToken.None));

        var licenceFence = Substitute.For<IShopLicenceFence>();
        var licenceLease = new ShopLicenceLease(
            ShopId,
            null,
            null,
            null,
            new LicenceDecision(LicenceOutcome.Allowed, Enforced: false));
        licenceFence.EnterAsync(ShopId, LicenceAction.ExistingPayment, Arg.Any<CancellationToken>())
            .Returns(licenceLease);

        var customerLedgerRepo = Substitute.For<ICustomerLedgerEntryRepository>();
        var supplierLedgerRepo = Substitute.For<ISupplierLedgerEntryRepository>();
        var expenseRepo = Substitute.For<IExpenseRepository>();
        var balanceReader = Substitute.For<IInvoiceBalanceReader>();
        var businessClock = new BusinessClock(new MutableTimeProvider(Now));
        var tillSettlement = new TillSourceSettlementService(
            Substitute.For<ITillSessionPolicy>(),
            BusinessTestDoubles.DisabledTillPosting(),
            shopRepo,
            businessClock);

        var handler = new ReversePaymentCommandHandler(
            userRepo,
            receiptRepo,
            expenseRepo,
            txRunner,
            new PaymentReceiptDtoBuilder(
                receiptRepo,
                balanceReader,
                Substitute.For<ICustomerRepository>(),
                Substitute.For<ISupplierRepository>(),
                userRepo),
            Substitute.For<IUnitOfWork>(),
            shopRepo,
            periodPolicy,
            businessClock,
            tillSettlement,
            licenceFence,
            new PaymentCompletionPolicy(balanceReader, customerLedgerRepo, supplierLedgerRepo, shopRepo, businessClock),
            new ReversalLedgerEntryPoster(customerLedgerRepo, supplierLedgerRepo, expenseRepo));
        return handler;
    }

    [Fact]
    public async Task SaleCancellationRecorder_PassesReasonAndCancellationIdIntoSaleCancelledEvent()
    {
        var saleRepo = Substitute.For<ISaleRepository>();
        var ledgerRepo = Substitute.For<ICustomerLedgerEntryRepository>();
        var cancellationRepo = Substitute.For<ISaleCancellationRepository>();
        var recorder = new SaleCancellationRecorder(saleRepo, ledgerRepo, cancellationRepo);

        var day = new BusinessDay(new DateOnly(2026, 12, 8), BusinessTimeZones.DefaultId);
        var line = new SaleLineInput(
            ShopId,
            SaleLineType.Goods,
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            "Tea",
            "BAR-T1",
            1m,
            80m,
            100m,
            110m,
            5m,
            true,
            false,
            PreTaxAmountBeforeDiscount: 95.24m,
            TaxableAmount: 95.24m,
            TaxAmount: 4.76m,
            TotalAmount: 100m);
        var sale = Sale.Record(
            ShopId,
            Guid.NewGuid(),
            "idem-1",
            new string('a', 64),
            "INV-001",
            [line],
            null,
            null,
            null,
            PaymentMethod.Cash,
            100m,
            0m,
            Now,
            day).Value;
        sale.ClearDomainEvents();

        await VerifyFrozenCancellationRecordAsync(recorder, day, sale);
    }

    private static async Task VerifyFrozenCancellationRecordAsync(
        SaleCancellationRecorder recorder,
        BusinessDay day,
        Sale sale)
    {
        var seller = new InvoiceSeller("Shop", "Shop", "1 Road, Bengaluru", "29", "Karnataka", null, TaxRegime.Unregistered);
        var buyer = new InvoiceBuyer(null, null, null, null, null, null);
        var cancelLine = new SaleCancellationLineInput(
            ShopId,
            sale.Id,
            sale.Items[0].Id,
            sale.Items[0].ItemId!.Value,
            sale.Items[0].InventoryBatchId!.Value,
            Guid.NewGuid(),
            1m,
            "Tea",
            "NOS",
            80m,
            100m,
            80m);
        var fact = SaleCancellation.Record(new SaleCancellationInput(
            ShopId,
            sale.Id,
            Guid.NewGuid(),
            "cancel-op-1",
            "Duplicate checkout",
            Now,
            day.Date,
            day.TimeZoneId,
            sale.InvoiceNumber,
            sale.BusinessDate,
            100m,
            100m,
            0m,
            0m,
            100m,
            null,
            seller,
            buyer,
            true,
            true,
            [cancelLine])).Value;

        var marked = await recorder.MarkCancelledAndAddAsync(sale, fact, CancellationToken.None);

        Assert.False(marked.IsError);
        var evt = Assert.Single(fact.DomainEvents.OfType<SaleCancelledDomainEvent>());
        Assert.Equal("Duplicate checkout", evt.Reason);
        Assert.Equal(fact.Id, evt.CancellationId);
        Assert.Equal("INV-001", evt.InvoiceNumber);
    }
}
