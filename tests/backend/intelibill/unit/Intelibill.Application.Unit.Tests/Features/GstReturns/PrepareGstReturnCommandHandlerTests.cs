using ErrorOr;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.GstReturns.Periods.Commands.PrepareGstReturn;
using Intelibill.Application.Features.GstReturns.Periods.DTOs;
using Intelibill.Application.Features.GstReturns.Periods.Services;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.GstReturns;

public sealed class PrepareGstReturnCommandHandlerTests
{
    private const string ValidGstin = "29AAPFU0939F1ZR";
    private static readonly string HashA = new('a', 64);
    private static readonly DateOnly OctStart = new(2026, 10, 1);
    private static readonly DateTimeOffset Now = new(2026, 11, 5, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 5);

    private readonly Guid _actor = Guid.NewGuid();
    private readonly Shop _shop;
    private readonly IShopRepository _shops = Substitute.For<IShopRepository>();
    private readonly IGstFilingProfileReader _filingProfiles = Substitute.For<IGstFilingProfileReader>();
    private readonly IPostingPeriodRepository _postingPeriods = Substitute.For<IPostingPeriodRepository>();
    private readonly IGstReturnPeriodRepository _gstPeriods = Substitute.For<IGstReturnPeriodRepository>();
    private readonly IGstReturnFiguresSource _gstr1Source = Substitute.For<IGstReturnFiguresSource>();
    private readonly IFinancialOperationExecutor _executor = Substitute.For<IFinancialOperationExecutor>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IBusinessClock _clock = Substitute.For<IBusinessClock>();
    private readonly ILiveSessionAuthority _authority = Substitute.For<ILiveSessionAuthority>();
    private readonly GstReturnPeriod _period;

    public PrepareGstReturnCommandHandlerTests()
    {
        _shop = Shop.Create("Main", "Address", "Bengaluru", "Karnataka", "560001", null, null, null);
        Assert.False(_shop.DeclareTaxProfile(
            "Main Traders",
            "29",
            TaxRegime.Regular,
            ValidGstin,
            "INV",
            EInvoiceStatus.BelowThreshold,
            _actor,
            Now).IsError);

        _period = GstReturnPeriod.Open(_shop.Id, ValidGstin, GstReturnType.Gstr1, GstPeriodKind.Month, OctStart);
        _shops.GetByIdAsync(_shop.Id, Arg.Any<CancellationToken>()).Returns(_shop);
        _shops.GetActiveRoleAsync(_actor, _shop.Id, Arg.Any<CancellationToken>()).Returns(ShopRole.Owner);
        _postingPeriods.LockForShareAsync(_shop.Id, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.Acquired);
        _gstPeriods.LockForTransitionAsync(Arg.Any<GstReturnPeriodKey>(), Arg.Any<CancellationToken>())
            .Returns(new GstReturnPeriodLock(RowLockOutcome.Acquired, _period));
        _gstPeriods.GetEventsAsync(_shop.Id, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([]);
        _gstPeriods.GetCarriedForwardCountsAsync(
                _shop.Id,
                ValidGstin,
                Arg.Any<GstReturnMonth>(),
                Arg.Any<GstReturnMonth>(),
                Arg.Any<CancellationToken>())
            .Returns([]);
        _gstr1Source.Type.Returns(GstReturnType.Gstr1);
        _gstr1Source.ComputeAsync(Arg.Any<GstReturnPeriodKey>(), Arg.Any<CancellationToken>())
            .Returns(new GstReturnFigures("{\"ok\":true}", HashA));
        _clock.UtcNow.Returns(Now);
        _clock.Today(Arg.Any<string>()).Returns(Today);
        _executor.ExecuteAsync(
                Arg.Any<FinancialOperationScope>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<string>(),
                Arg.Any<Func<CancellationToken, Task<ErrorOr<GstReturnPeriodDetailDto>>>>(),
                Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<ErrorOr<GstReturnPeriodDetailDto>>>>()(CancellationToken.None));
    }

    private PrepareGstReturnCommandHandler CreateSut(IEnumerable<IGstReturnFiguresSource>? sources = null) =>
        new(new GstReturnTransitionRunner(
            _shops,
            _filingProfiles,
            _postingPeriods,
            _gstPeriods,
            sources ?? [_gstr1Source],
            _executor,
            _unitOfWork,
            _clock,
            _authority));

    [Fact]
    public async Task Prepare_ByManager_IsForbiddenAndNeverReachesExecutor()
    {
        _shops.GetActiveRoleAsync(_actor, _shop.Id, Arg.Any<CancellationToken>()).Returns(ShopRole.Manager);

        var result = await CreateSut().HandleAsync(
            new PrepareGstReturnCommand(_shop.Id, _actor, GstReturnType.Gstr1, OctStart, HashA, "prep-1", null),
            default);

        Assert.Equal("GstReturn.OwnerRequired", result.FirstError.Code);
        await _executor.DidNotReceiveWithAnyArgs()
            .ExecuteAsync<GstReturnPeriodDetailDto>(default!, default, default, default!, default!, default);
    }

    [Fact]
    public async Task Prepare_WhenFiguresSourceMissing_ReturnsFiguresUnavailable()
    {
        var result = await CreateSut(sources: []).HandleAsync(
            new PrepareGstReturnCommand(_shop.Id, _actor, GstReturnType.Gstr1, OctStart, HashA, "prep-2", null),
            default);

        Assert.Equal("GstReturn.FiguresUnavailable", result.FirstError.Code);
        Assert.Equal(ErrorType.Conflict, result.FirstError.Type);
    }

    [Fact]
    public async Task Prepare_LocksQuarterlyPostingMonthsAscendingThenGstRow()
    {
        var calls = new List<string>();
        _filingProfiles.InForceOnAsync(_shop.Id, OctStart, Arg.Any<CancellationToken>())
            .Returns(new GstFilingProfileInForce(1, OctStart, GstFilingFrequency.Quarterly, AggregateTurnoverBand.UpToFiveCrore));
        var quarterly = GstReturnPeriod.Open(_shop.Id, ValidGstin, GstReturnType.Gstr1, GstPeriodKind.Quarter, OctStart);
        _clock.Today(Arg.Any<string>()).Returns(new DateOnly(2027, 1, 5));

        _postingPeriods.LockForShareAsync(_shop.Id, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                calls.Add($"posting-share:{ci.ArgAt<DateOnly>(1):yyyy-MM}");
                return RowLockOutcome.Acquired;
            });
        _gstPeriods.LockForTransitionAsync(Arg.Any<GstReturnPeriodKey>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                calls.Add($"gst-update:{ci.ArgAt<GstReturnPeriodKey>(0).ReturnType}:{ci.ArgAt<GstReturnPeriodKey>(0).PeriodStart:yyyy-MM}");
                return new GstReturnPeriodLock(RowLockOutcome.Acquired, quarterly);
            });

        var result = await CreateSut().HandleAsync(
            new PrepareGstReturnCommand(_shop.Id, _actor, GstReturnType.Gstr1, OctStart, HashA, "prep-q3", null),
            default);

        Assert.False(result.IsError);
        Assert.Equal(GstReturnStatus.Prepared, result.Value.Status);
        Assert.Equal(
            ["posting-share:2026-10", "posting-share:2026-11", "posting-share:2026-12", "gst-update:Gstr1:2026-10"],
            calls);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Prepare_ReplayReturnsSameOutcomeFromExecutor()
    {
        var cached = new GstReturnPeriodDetailDto(
            GstReturnType.Gstr1,
            GstPeriodKind.Month,
            "2026-10",
            OctStart,
            new DateOnly(2026, 10, 31),
            GstReturnStatus.Prepared,
            Now,
            HashA,
            null,
            null,
            null,
            null,
            0,
            ValidGstin,
            []);
        _executor.ExecuteAsync(
                Arg.Any<FinancialOperationScope>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<string>(),
                Arg.Any<Func<CancellationToken, Task<ErrorOr<GstReturnPeriodDetailDto>>>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<GstReturnPeriodDetailDto>>(cached));

        var result = await CreateSut().HandleAsync(
            new PrepareGstReturnCommand(_shop.Id, _actor, GstReturnType.Gstr1, OctStart, HashA, "prep-replay", null),
            default);

        Assert.False(result.IsError);
        Assert.Equal(cached, result.Value);
        await _gstPeriods.DidNotReceiveWithAnyArgs().LockForTransitionAsync(default!, default);
    }
}
