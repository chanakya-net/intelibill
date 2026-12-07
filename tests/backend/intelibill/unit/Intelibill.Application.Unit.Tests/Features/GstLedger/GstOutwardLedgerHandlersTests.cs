using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.GstLedger;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Intelibill.Application.Unit.Tests.Features.GstLedger;

public sealed class GstOutwardLedgerHandlersTests
{
    private static readonly Guid ShopId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid UserId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly SessionClaims ValidSession = new(UserId, Guid.NewGuid(), 1, 1, ShopId, "Owner");

    private readonly IShopRepository _shopRepository = Substitute.For<IShopRepository>();
    private readonly IGstOutwardLedgerReader _ledgerReader = Substitute.For<IGstOutwardLedgerReader>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ILiveSessionAuthority _liveSessionAuthority = Substitute.For<ILiveSessionAuthority>();
    private readonly ITenantWriteScope _tenantWriteScope = Substitute.For<ITenantWriteScope>();
    private readonly IShopLicenceFence _licenceFence = Substitute.For<IShopLicenceFence>();
    private readonly IGstOutwardLineRepository _lineRepository = Substitute.For<IGstOutwardLineRepository>();

    [Theory]
    [InlineData("2026-04", "2026-04", true)]
    [InlineData("2026-04", "2027-03", true)]
    [InlineData("2026-04", "2027-04", false)]
    [InlineData("2026-05", "2026-04", false)]
    [InlineData("202604", "2026-04", false)]
    [InlineData("", "2026-04", false)]
    public async Task GapsValidator_EnforcesMonthFormatOrderAndTwelveMonthCap(
        string from,
        string to,
        bool expectedValid)
    {
        var validator = new GetGstOutwardLedgerGapsQueryValidator();

        var result = await validator.ValidateAsync(new GetGstOutwardLedgerGapsQuery(ShopId, UserId, from, to));

        Assert.Equal(expectedValid, result.IsValid);
        if (!expectedValid)
        {
            Assert.Contains(result.Errors, e => e.ErrorCode == Errors.GstLedger.PeriodInvalid.Code);
        }
    }

    [Fact]
    public async Task GetGaps_StaffIsDenied()
    {
        _shopRepository.GetActiveRoleAsync(UserId, ShopId, Arg.Any<CancellationToken>())
            .Returns(ShopRole.Staff);

        var result = await CreateGapsSut().HandleAsync(
            new GetGstOutwardLedgerGapsQuery(ShopId, UserId, "2026-11", "2026-11"),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.AccessDenied.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task Backfill_NonOwnerIsDenied()
    {
        _liveSessionAuthority.IsValidAsync(ValidSession, Arg.Any<CancellationToken>()).Returns(true);
        _shopRepository.GetActiveRoleAsync(UserId, ShopId, Arg.Any<CancellationToken>()).Returns(ShopRole.Manager);

        var result = await CreateBackfillSut().HandleAsync(
            new BackfillGstOutwardLinesCommand(ShopId, UserId) { Session = ValidSession },
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.AccessDenied.Code, result.FirstError.Code);
        await _unitOfWork.Received(1).RollbackTransactionAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Backfill_ConcurrentWriteFailure_ReturnsBackfillConflict()
    {
        var saleId = Guid.NewGuid();
        var writeFailure = new InvalidOperationException("duplicate key");
        ConfigureAllowedOwnerSession();
        _lineRepository.ListUnprojectedSaleIdsAsync(ShopId, null, 1001, Arg.Any<CancellationToken>())
            .Returns([saleId]);
        _lineRepository.GetSaleSnapshotsAsync(ShopId, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([new UnprojectedSaleSnapshot(saleId, CreateRegularSnapshot())]);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(writeFailure);
        _unitOfWork.IsWriteFailure(writeFailure).Returns(true);

        var result = await CreateBackfillSut().HandleAsync(
            new BackfillGstOutwardLinesCommand(ShopId, UserId) { Session = ValidSession },
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.GstLedger.BackfillConflict.Code, result.FirstError.Code);
        await _unitOfWork.Received(1).RollbackTransactionAsync(Arg.Any<CancellationToken>());
        _unitOfWork.Received(1).ClearChanges();
    }

    private GetGstOutwardLedgerGapsQueryHandler CreateGapsSut() =>
        new(_shopRepository, _ledgerReader);

    private BackfillGstOutwardLinesCommandHandler CreateBackfillSut() =>
        new(
            _unitOfWork,
            _shopRepository,
            _liveSessionAuthority,
            _tenantWriteScope,
            _licenceFence,
            _lineRepository);

    private void ConfigureAllowedOwnerSession()
    {
        _liveSessionAuthority.IsValidAsync(ValidSession, Arg.Any<CancellationToken>()).Returns(true);
        _shopRepository.GetActiveRoleAsync(UserId, ShopId, Arg.Any<CancellationToken>()).Returns(ShopRole.Owner);
        var decision = new LicenceDecision(LicenceOutcome.Allowed, Enforced: false, Denial: null);
        _licenceFence.EnterAsync(ShopId, LicenceAction.OperationalCapacity, Arg.Any<CancellationToken>())
            .Returns(ErrorOrFactory.From(new ShopLicenceLease(ShopId, null, null, null, decision)));
    }

    private static IssuedInvoiceSnapshot CreateRegularSnapshot() =>
        new(
            IssuedInvoiceSnapshot.CurrentVersion,
            InvoiceDocumentType.TaxInvoice,
            new DateTimeOffset(2026, 11, 4, 9, 0, 0, TimeSpan.Zero),
            new DateOnly(2026, 11, 4),
            2026,
            "A",
            "A/2627/000001",
            new InvoiceSeller(
                "Main Shop Pvt Ltd",
                "Main Shop",
                "42 MG Road",
                "29",
                "Karnataka",
                "29AAPFU0939F1ZR",
                TaxRegime.Regular),
            new InvoiceBuyer("Ravi", "9876543210", null, null, null, null),
            "29",
            "Karnataka",
            IsInterstate: false,
            ReverseCharge: false,
            [
                new InvoiceDocumentLine(
                    1,
                    "Soap",
                    "3401",
                    "NOS",
                    1m,
                    100m,
                    0m,
                    100m,
                    18m,
                    IsExempt: false,
                    [
                        new InvoiceTaxComponent(TaxComponentKind.Cgst, 9m, 100m, 9m),
                        new InvoiceTaxComponent(TaxComponentKind.Sgst, 9m, 100m, 9m),
                    ],
                    118m,
                    GstSupplyClass.Taxable),
            ],
            new InvoiceDocumentTotals(
                100m,
                0m,
                [
                    new InvoiceTaxComponent(TaxComponentKind.Cgst, 9m, 100m, 9m),
                    new InvoiceTaxComponent(TaxComponentKind.Sgst, 9m, 100m, 9m),
                ],
                18m,
                0m,
                118m),
            [],
            InvoiceSignatureMode.AuthorisedSignatory,
            "component-split/1");
}
