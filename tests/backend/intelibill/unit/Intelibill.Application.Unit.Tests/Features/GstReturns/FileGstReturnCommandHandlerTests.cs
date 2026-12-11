using ErrorOr;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.GstReturns.Periods.Commands.FileGstReturn;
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

public sealed class FileGstReturnCommandHandlerTests
{
    private const string ValidGstin = "29AAPFU0939F1ZR";
    private const string ValidArn = "AA291026123456A";
    private static readonly string HashA = new('a', 64);
    private static readonly string HashB = new('b', 64);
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
    private readonly IGstReturnFiguresSource _iffSource = Substitute.For<IGstReturnFiguresSource>();
    private readonly IFinancialOperationExecutor _executor = Substitute.For<IFinancialOperationExecutor>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IBusinessClock _clock = Substitute.For<IBusinessClock>();
    private readonly ILiveSessionAuthority _authority = Substitute.For<ILiveSessionAuthority>();
    private readonly GstReturnPeriod _preparedGstr1;
    private readonly PostingPeriod _octPosting;

    public FileGstReturnCommandHandlerTests()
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

        _octPosting = PostingPeriod.Open(_shop.Id, OctStart);
        _preparedGstr1 = GstReturnPeriod.Open(_shop.Id, ValidGstin, GstReturnType.Gstr1, GstPeriodKind.Month, OctStart);
        Assert.False(_preparedGstr1.Prepare(new GstReturnFigures("{\"v\":1}", HashA), _actor, Now, Today).IsError);

        _shops.GetByIdAsync(_shop.Id, Arg.Any<CancellationToken>()).Returns(_shop);
        _shops.GetActiveRoleAsync(_actor, _shop.Id, Arg.Any<CancellationToken>()).Returns(ShopRole.Owner);
        _postingPeriods.LockForTransitionAsync(_shop.Id, OctStart, Arg.Any<CancellationToken>())
            .Returns(new PostingPeriodLock(RowLockOutcome.Acquired, _octPosting));
        _gstPeriods.LockForTransitionAsync(Arg.Any<GstReturnPeriodKey>(), Arg.Any<CancellationToken>())
            .Returns(new GstReturnPeriodLock(RowLockOutcome.Acquired, _preparedGstr1));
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
            .Returns(new GstReturnFigures("{\"v\":1}", HashA));
        _iffSource.Type.Returns(GstReturnType.Iff);
        _iffSource.ComputeAsync(Arg.Any<GstReturnPeriodKey>(), Arg.Any<CancellationToken>())
            .Returns(new GstReturnFigures("{\"iff\":1}", HashA));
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

    private FileGstReturnCommandHandler CreateSut(IEnumerable<IGstReturnFiguresSource>? sources = null) =>
        new(new GstReturnTransitionRunner(
            _shops,
            _filingProfiles,
            _postingPeriods,
            _gstPeriods,
            sources ?? [_gstr1Source, _iffSource],
            _executor,
            _unitOfWork,
            _clock,
            _authority));

    [Fact]
    public async Task File_ByManager_IsForbidden()
    {
        _shops.GetActiveRoleAsync(_actor, _shop.Id, Arg.Any<CancellationToken>()).Returns(ShopRole.Manager);

        var result = await CreateSut().HandleAsync(
            new FileGstReturnCommand(_shop.Id, _actor, GstReturnType.Gstr1, OctStart, HashA, ValidArn, Today, "file-1", null),
            default);

        Assert.Equal("GstReturn.OwnerRequired", result.FirstError.Code);
        await _executor.DidNotReceiveWithAnyArgs()
            .ExecuteAsync<GstReturnPeriodDetailDto>(default!, default, default, default!, default!, default);
    }

    [Fact]
    public async Task File_WhenFiguresSourceMissing_ReturnsFiguresUnavailable()
    {
        var result = await CreateSut(sources: []).HandleAsync(
            new FileGstReturnCommand(_shop.Id, _actor, GstReturnType.Gstr1, OctStart, HashA, ValidArn, Today, "file-2", null),
            default);

        Assert.Equal("GstReturn.FiguresUnavailable", result.FirstError.Code);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task File_Gstr1_LocksPostingMonthsAscendingThenGstRow_AndClosesOpenMonths()
#pragma warning restore CA1506
    {
        var calls = new List<string>();
        _filingProfiles.InForceOnAsync(_shop.Id, OctStart, Arg.Any<CancellationToken>())
            .Returns(new GstFilingProfileInForce(1, OctStart, GstFilingFrequency.Quarterly, AggregateTurnoverBand.UpToFiveCrore));
        var q3 = GstReturnPeriod.Open(_shop.Id, ValidGstin, GstReturnType.Gstr1, GstPeriodKind.Quarter, OctStart);
        var janToday = new DateOnly(2027, 1, 10);
        _clock.Today(Arg.Any<string>()).Returns(janToday);
        Assert.False(q3.Prepare(new GstReturnFigures("{\"v\":1}", HashA), _actor, Now, janToday).IsError);

        var postingByMonth = new Dictionary<DateOnly, PostingPeriod>
        {
            [OctStart] = PostingPeriod.Open(_shop.Id, OctStart),
            [new DateOnly(2026, 11, 1)] = PostingPeriod.Open(_shop.Id, new DateOnly(2026, 11, 1)),
            [new DateOnly(2026, 12, 1)] = PostingPeriod.Open(_shop.Id, new DateOnly(2026, 12, 1)),
        };
        // Pre-close October so only Nov and Dec should receive close events.
        Assert.False(postingByMonth[OctStart].Close(_actor, Now, janToday, "already closed").IsError);

        _postingPeriods.LockForTransitionAsync(_shop.Id, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var month = ci.ArgAt<DateOnly>(1);
                calls.Add($"posting-update:{month:yyyy-MM}");
                return new PostingPeriodLock(RowLockOutcome.Acquired, postingByMonth[month]);
            });
        _gstPeriods.LockForTransitionAsync(Arg.Any<GstReturnPeriodKey>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var key = ci.ArgAt<GstReturnPeriodKey>(0);
                calls.Add($"gst-update:{key.ReturnType}:{key.PeriodStart:yyyy-MM}");
                return new GstReturnPeriodLock(RowLockOutcome.Acquired, q3);
            });

        var result = await CreateSut().HandleAsync(
            new FileGstReturnCommand(_shop.Id, _actor, GstReturnType.Gstr1, OctStart, HashA, ValidArn, janToday, "file-q3", null),
            default);

        Assert.False(result.IsError);
        Assert.Equal(GstReturnStatus.Filed, result.Value.Status);
        Assert.Equal(
            ["posting-update:2026-10", "posting-update:2026-11", "posting-update:2026-12", "gst-update:Gstr1:2026-10"],
            calls);
        Assert.All(postingByMonth.Values, p => Assert.Equal(PostingPeriodState.Closed, p.State));
        await _postingPeriods.Received(2).AddEventAsync(Arg.Any<PostingPeriodEvent>(), Arg.Any<CancellationToken>());
        await _gstPeriods.Received(1).AddEventAsync(
            Arg.Is<GstReturnPeriodEvent>(e => e.Action == GstReturnEventAction.Filed && e.Arn == ValidArn),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task File_Iff_DoesNotClosePostingMonth()
    {
        _filingProfiles.InForceOnAsync(_shop.Id, OctStart, Arg.Any<CancellationToken>())
            .Returns(new GstFilingProfileInForce(1, OctStart, GstFilingFrequency.Quarterly, AggregateTurnoverBand.UpToFiveCrore));
        var iff = GstReturnPeriod.Open(_shop.Id, ValidGstin, GstReturnType.Iff, GstPeriodKind.Month, OctStart);
        Assert.False(iff.Prepare(new GstReturnFigures("{\"iff\":1}", HashA), _actor, Now, Today).IsError);
        _gstPeriods.LockForTransitionAsync(Arg.Any<GstReturnPeriodKey>(), Arg.Any<CancellationToken>())
            .Returns(new GstReturnPeriodLock(RowLockOutcome.Acquired, iff));

        var result = await CreateSut().HandleAsync(
            new FileGstReturnCommand(_shop.Id, _actor, GstReturnType.Iff, OctStart, HashA, ValidArn, Today, "file-iff", null),
            default);

        Assert.False(result.IsError);
        Assert.Equal(GstReturnStatus.Filed, result.Value.Status);
        Assert.Equal(PostingPeriodState.Open, _octPosting.State);
        await _postingPeriods.DidNotReceiveWithAnyArgs().AddEventAsync(default!, default);
    }

    [Fact]
    public async Task File_WhenFiguresChangedSincePrepare_ReturnsFiguresChanged()
    {
        _gstr1Source.ComputeAsync(Arg.Any<GstReturnPeriodKey>(), Arg.Any<CancellationToken>())
            .Returns(new GstReturnFigures("{\"v\":2}", HashB));

        var result = await CreateSut().HandleAsync(
            new FileGstReturnCommand(_shop.Id, _actor, GstReturnType.Gstr1, OctStart, HashA, ValidArn, Today, "file-stale", null),
            default);

        Assert.Equal("GstReturn.FiguresChanged", result.FirstError.Code);
        Assert.Equal(PostingPeriodState.Open, _octPosting.State);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }
}
