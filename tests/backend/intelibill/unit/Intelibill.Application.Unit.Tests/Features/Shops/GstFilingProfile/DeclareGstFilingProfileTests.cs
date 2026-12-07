using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Shops.GstFilingProfile;

public sealed class DeclareGstFilingProfileTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 9, 0, 0, TimeSpan.Zero);

    private readonly ShopSetupAccessFixture _setup = new();
    private readonly InMemoryProfileRepository _profiles = new();
    private readonly IGstReturnPeriodRepository _returnPeriods = Substitute.For<IGstReturnPeriodRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IBusinessClock _clock = Substitute.For<IBusinessClock>();

    public DeclareGstFilingProfileTests()
    {
        _clock.UtcNow.Returns(Now);
        _clock.GetBusinessDate(Arg.Any<DateTimeOffset>(), Arg.Any<string>()).Returns(Today);
        _clock.Today(Arg.Any<string>()).Returns(Today);
        _users.GetDisplayNamesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.Arg<IReadOnlyCollection<Guid>>();
                return Task.FromResult<IReadOnlyDictionary<Guid, string>>(
                    ids.ToDictionary(id => id, _ => "Asha Rao"));
            });
    }

    private DeclareGstFilingProfileCommandHandler CreateHandlerSut() =>
        new(_setup.Access, _profiles, _returnPeriods, _users, _clock);

    private GetGstFilingProfileQueryHandler CreateQuerySut() =>
        new(_setup.Shops, _profiles, _users, _clock);

    private static DeclareGstFilingProfileCommandValidator CreateValidatorSut() => new();

    private (Shop Shop, User Owner, Application.Common.Security.SessionClaims Session) ArrangeRegularShop()
    {
        var owner = User.CreateWithEmail("owner@example.test", "hash", "Asha", "Rao");
        var shop = Shop.Create("Green Mart", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        var declared = shop.DeclareTaxProfile(
            "Green Mart",
            "29",
            TaxRegime.Regular,
            "29AAPFU0939F1ZR",
            "A",
            EInvoiceStatus.BelowThreshold,
            owner.Id,
            Now);
        Assert.False(declared.IsError);
        var session = _setup.Member(shop.Id, owner, ShopRole.Owner, shop);
        return (shop, owner, session);
    }

    [Fact]
    public void Validator_ValidCommand_Succeeds()
    {
        var sut = CreateValidatorSut();
        var command = new DeclareGstFilingProfileCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            new DateOnly(2026, 4, 1),
            GstFilingFrequency.Monthly,
            AggregateTurnoverBand.UpToFiveCrore,
            new DateOnly(2024, 4, 1),
            0,
            "Initial filing profile");

        var result = sut.Validate(command);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validator_InvalidEnumsNegativeRevisionAndBadReason_FailWithCatalogueCodes()
    {
        var sut = CreateValidatorSut();
        var shopId = Guid.NewGuid();
        var command = new DeclareGstFilingProfileCommand(
            Guid.NewGuid(),
            shopId,
            shopId,
            new DateOnly(2026, 4, 1),
            (GstFilingFrequency)99,
            (AggregateTurnoverBand)99,
            null,
            -1,
            "   ");

        var result = sut.Validate(command);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorCode == Errors.GstFilingProfile.FrequencyRequired.Code);
        Assert.Contains(result.Errors, e => e.ErrorCode == Errors.GstFilingProfile.TurnoverBandRequired.Code);
        Assert.Contains(result.Errors, e => e.ErrorCode == Errors.GstFilingProfile.ReasonRequired.Code);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(DeclareGstFilingProfileCommand.ExpectedRevision));
    }

    [Fact]
    public async Task Declare_ExpectedRevisionMismatch_ReturnsRevisionConflictWithoutAdding()
    {
        var (shop, owner, session) = ArrangeRegularShop();
        _profiles.Add(ShopGstFilingProfileRevision.Record(
            shop.Id,
            1,
            new DateOnly(2026, 4, 1),
            GstFilingFrequency.Monthly,
            AggregateTurnoverBand.UpToFiveCrore,
            owner.Id,
            Now,
            "Initial"));

        var sut = CreateHandlerSut();
        var command = new DeclareGstFilingProfileCommand(
            owner.Id,
            shop.Id,
            shop.Id,
            new DateOnly(2026, 7, 1),
            GstFilingFrequency.Quarterly,
            AggregateTurnoverBand.UpToFiveCrore,
            null,
            0,
            "Stale write")
        {
            Session = session,
        };

        var result = await sut.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.GstFilingProfile.RevisionConflict.Code, result.FirstError.Code);
        Assert.Single(_profiles.Items);
    }

    [Fact]
    public async Task Declare_QuarterlyFromQuarterOfAFiledReturn_IsRefusedWithoutAdding()
    {
        var (shop, owner, session) = ArrangeRegularShop();
        _returnPeriods.GetLatestLockedPeriodEndAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(new DateOnly(2026, 4, 30));
        var sut = CreateHandlerSut();
        var command = new DeclareGstFilingProfileCommand(
            owner.Id,
            shop.Id,
            shop.Id,
            new DateOnly(2026, 4, 1),
            GstFilingFrequency.Quarterly,
            AggregateTurnoverBand.UpToFiveCrore,
            null,
            0,
            "Switch to QRMP after filing April")
        {
            Session = session,
        };

        var result = await sut.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.GstFilingProfile.EffectiveFromCoversLockedReturn.Code, result.FirstError.Code);
        Assert.Empty(_profiles.Items);
    }

    [Fact]
    public async Task Declare_ValidFirstDeclaration_PersistsRevisionAndReturnsInForceDto()
    {
        var (shop, owner, session) = ArrangeRegularShop();
        var sut = CreateHandlerSut();
        var command = new DeclareGstFilingProfileCommand(
            owner.Id,
            shop.Id,
            shop.Id,
            new DateOnly(2026, 4, 1),
            GstFilingFrequency.Quarterly,
            AggregateTurnoverBand.UpToFiveCrore,
            new DateOnly(2025, 1, 15),
            0,
            "Opted into QRMP")
        {
            Session = session,
        };

        var result = await sut.HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(1, result.Value.LatestRevision);
        Assert.Equal(new DateOnly(2025, 1, 15), result.Value.RegistrationDate);
        Assert.NotNull(result.Value.InForceToday);
        Assert.Equal(GstFilingFrequency.Quarterly, result.Value.InForceToday.FilingFrequency);
        Assert.Equal("Asha Rao", result.Value.InForceToday.DeclaredBy);
        Assert.Single(_profiles.Items);
    }

    [Fact]
    public async Task Query_StaffRole_IsDenied()
    {
        var (shop, _, _) = ArrangeRegularShop();
        var staff = User.CreateWithEmail("staff@example.test", "hash", "Sam", "Staff");
        _setup.Member(shop.Id, staff, ShopRole.Staff, shop);

        var sut = CreateQuerySut();
        var result = await sut.HandleAsync(new GetGstFilingProfileQuery(shop.Id, staff.Id, shop.Id), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.AccessDenied.Code, result.FirstError.Code);
    }

    private sealed class InMemoryProfileRepository : IShopGstFilingProfileRepository
    {
        public List<ShopGstFilingProfileRevision> Items { get; } = [];

        public Task<IReadOnlyList<ShopGstFilingProfileRevision>> ListAsync(
            Guid shopId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ShopGstFilingProfileRevision>>(
                Items.Where(item => item.ShopId == shopId).OrderBy(item => item.Revision).ToArray());

        public void Add(ShopGstFilingProfileRevision revision) => Items.Add(revision);
    }
}
